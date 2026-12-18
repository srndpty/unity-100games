using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum Role
    {
        Librarian = 0,
        Operator = 1,
    }

    /// <summary>規則の数値。</summary>
    [Serializable]
    public sealed class CoopConfig
    {
        public int PuzzleCount = 3;

        /// <summary>全体の制限時間（Tick、60Hz で 10 分）。</summary>
        public int TimeLimitTicks = 60 * 600;

        /// <summary>同時確定の窓（Tick）。</summary>
        public int ConfirmWindowTicks = 120;

        /// <summary>切断とみなす無通信 Tick 数。</summary>
        public int DisconnectTicks = 180;

        public CoopConfig Copy() => (CoopConfig)MemberwiseClone();

        public void Validate()
        {
            Check(PuzzleCount == 3, nameof(PuzzleCount));
            Check(TimeLimitTicks is >= 60 and <= 60 * 3600, nameof(TimeLimitTicks));
            Check(ConfirmWindowTicks is >= 1 and <= 600, nameof(ConfirmWindowTicks));
            Check(DisconnectTicks is >= 30 and <= 3600, nameof(DisconnectTicks));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(PuzzleCount);
            hash.Mix(TimeLimitTicks);
            hash.Mix(ConfirmWindowTicks);
            hash.Mix(DisconnectTicks);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    public enum RpcKind
    {
        PressSymbol,
        TurnDial,
        Confirm,
        PressSwitch,
        Heartbeat,
    }

    /// <summary>Guest から Host への操作要求。連番で重複を弾く。</summary>
    public readonly struct Rpc
    {
        public Rpc(Role from, long sequence, RpcKind kind, int arg, int delta)
        {
            From = from;
            Sequence = sequence;
            Kind = kind;
            Arg = arg;
            Delta = delta;
        }

        public Role From { get; }

        public long Sequence { get; }

        public RpcKind Kind { get; }

        public int Arg { get; }

        public int Delta { get; }
    }

    /// <summary>
    /// 役割別ビュー。相手に知らせない情報は -1 / 空で伏せる。
    /// この構造体だけがネットワークを渡るので、答えの漏れはここで止まる。
    /// </summary>
    public sealed class RoleView
    {
        public Role Role { get; set; }
        public int Puzzle { get; set; }
        public bool[] DoorsOpen { get; set; } = new bool[3];
        public int RemainingTicks { get; set; }
        public bool Finished { get; set; }
        public bool Won { get; set; }
        public bool PartnerConnected { get; set; } = true;
        public string Message { get; set; } = string.Empty;

        // 問1：記号の順序（図書係だけ）
        public int[] SymbolOrder { get; set; } = Array.Empty<int>();
        public int SymbolProgress { get; set; }

        // 問2：ダイヤル（現在値は両者、目標は図書係だけ）
        public int[] DialCurrent { get; set; } = new int[3];
        public int[] DialTarget { get; set; } = { -1, -1, -1 };
        public bool MyConfirm { get; set; }
        public bool PartnerConfirm { get; set; }

        // 問3：スイッチ（自分の順序だけ）
        public int[] MySwitchOrder { get; set; } = Array.Empty<int>();
        public int MySwitchProgress { get; set; }
        public int PartnerSwitchProgress { get; set; }
    }

    /// <summary>Host 権威の状態。すべての操作はここを通る。</summary>
    public sealed class CoopSession
    {
        private readonly CoopConfig _config;
        private readonly int[] _symbolOrder;
        private readonly int[] _dialTarget;
        private readonly int[][] _switchOrders;
        private readonly HashSet<long> _seenGuestSequences = new();
        private long _lastGuestSeenTick = -1;
        private long _confirmTickLibrarian = -1;
        private long _confirmTickOperator = -1;

        public CoopSession(CoopConfig config, int seed)
        {
            config.Validate();
            _config = config.Copy();
            var random = new XorShift(seed);
            _symbolOrder = Permutation(ref random, 4);
            _dialTarget = new[] { random.Next(10), random.Next(10), random.Next(10) };
            _switchOrders = new[] { Permutation(ref random, 4), Permutation(ref random, 4) };
            DialCurrent = new int[3];
            RemainingTicks = config.TimeLimitTicks;
        }

        public int Puzzle { get; private set; }

        public bool[] DoorsOpen { get; } = new bool[3];

        public int RemainingTicks { get; private set; }

        public long Tick { get; private set; }

        public bool Finished { get; private set; }

        public bool Won { get; private set; }

        public int SymbolProgress { get; private set; }

        public int[] DialCurrent { get; }

        public int[] SwitchProgress { get; } = new int[2];

        public string Message { get; private set; } = string.Empty;

        public bool GuestConnected => _lastGuestSeenTick >= 0 && Tick - _lastGuestSeenTick <= _config.DisconnectTicks;

        public void ConfirmGuestConnection() => _lastGuestSeenTick = Tick;

        public CoopConfig Config => _config.Copy();

        public void ResetDisconnectedGuestSequences()
        {
            if (!GuestConnected)
            {
                _seenGuestSequences.Clear();
            }
        }

        /// <summary>時間を進める。切断中は制限時間を止める。</summary>
        public void Advance()
        {
            if (Finished)
            {
                return;
            }

            Tick++;
            if (_confirmTickLibrarian >= 0 &&
                Tick - _confirmTickLibrarian > _config.ConfirmWindowTicks)
            {
                _confirmTickLibrarian = -1;
            }

            if (_confirmTickOperator >= 0 &&
                Tick - _confirmTickOperator > _config.ConfirmWindowTicks)
            {
                _confirmTickOperator = -1;
            }

            if (GuestConnected && RemainingTicks > 0)
            {
                RemainingTicks--;
                if (RemainingTicks == 0)
                {
                    Finished = true;
                    Won = false;
                    Message = "時間切れ…";
                }
            }
        }

        /// <summary>
        /// 操作を適用する。Host 自身の操作も Guest の RPC も同じ入口を通り、
        /// 受け付けた順に一意に決着する。重複した連番は無視する。
        /// </summary>
        public bool Apply(Rpc rpc)
        {
            if (rpc.From == Role.Operator)
            {
                if (!_seenGuestSequences.Add(rpc.Sequence))
                {
                    return false;
                }
            }

            if (Finished)
            {
                return false;
            }

            switch (rpc.Kind)
            {
                case RpcKind.Heartbeat:
                    if (rpc.From == Role.Operator)
                    {
                        ConfirmGuestConnection();
                    }

                    return true;
                case RpcKind.PressSymbol:
                    return PressSymbol(rpc);
                case RpcKind.TurnDial:
                    return TurnDial(rpc);
                case RpcKind.Confirm:
                    return Confirm(rpc.From);
                case RpcKind.PressSwitch:
                    return PressSwitch(rpc);
                default:
                    return false;
            }
        }

        public RoleView ViewFor(Role role)
        {
            var view = new RoleView
            {
                Role = role,
                Puzzle = Puzzle,
                DoorsOpen = (bool[])DoorsOpen.Clone(),
                RemainingTicks = RemainingTicks,
                Finished = Finished,
                Won = Won,
                PartnerConnected = GuestConnected,
                Message = Message,
                SymbolProgress = SymbolProgress,
                DialCurrent = (int[])DialCurrent.Clone(),
                MyConfirm = role == Role.Librarian
                    ? _confirmTickLibrarian >= 0
                    : _confirmTickOperator >= 0,
                PartnerConfirm = role == Role.Librarian
                    ? _confirmTickOperator >= 0
                    : _confirmTickLibrarian >= 0,
                MySwitchProgress = SwitchProgress[(int)role],
                PartnerSwitchProgress = SwitchProgress[1 - (int)role],
            };
            if (role == Role.Librarian)
            {
                view.SymbolOrder = (int[])_symbolOrder.Clone();
                view.DialTarget = (int[])_dialTarget.Clone();
            }

            view.MySwitchOrder = (int[])_switchOrders[(int)role].Clone();
            return view;
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Tick);
            hash.Mix(Puzzle);
            hash.Mix(RemainingTicks);
            hash.Mix(SymbolProgress);
            hash.Mix(_confirmTickLibrarian);
            hash.Mix(_confirmTickOperator);
            hash.Mix(_lastGuestSeenTick);
            foreach (var open in DoorsOpen)
            {
                hash.Mix(open);
            }

            MixValues(ref hash, _symbolOrder);
            MixValues(ref hash, _dialTarget);
            foreach (var order in _switchOrders)
            {
                MixValues(ref hash, order);
            }

            var sequences = new List<long>(_seenGuestSequences);
            sequences.Sort();
            hash.Mix(sequences.Count);
            foreach (var sequence in sequences)
            {
                hash.Mix(sequence);
            }

            foreach (var value in DialCurrent)
            {
                hash.Mix(value);
            }

            foreach (var value in SwitchProgress)
            {
                hash.Mix(value);
            }

            hash.Mix(Finished ? 1 : 0);
            hash.Mix(Won ? 1 : 0);
            return hash.Value;
        }

        private static void MixValues(ref StateHash hash, int[] values)
        {
            foreach (var value in values)
            {
                hash.Mix(value);
            }
        }

        private bool PressSymbol(Rpc rpc)
        {
            if (Puzzle != 0 || rpc.From != Role.Operator || rpc.Arg is < 0 or > 3)
            {
                return false;
            }

            if (rpc.Arg == _symbolOrder[SymbolProgress])
            {
                SymbolProgress++;
                Message = "記号が合った！";
                if (SymbolProgress >= 4)
                {
                    OpenDoor();
                }
            }
            else
            {
                SymbolProgress = 0;
                Message = "違う記号…最初から。";
            }

            return true;
        }

        private bool TurnDial(Rpc rpc)
        {
            if (Puzzle != 1 || rpc.From != Role.Operator || rpc.Arg is < 0 or > 2)
            {
                return false;
            }

            DialCurrent[rpc.Arg] = ((DialCurrent[rpc.Arg] + Math.Clamp(rpc.Delta, -1, 1)) % 10 + 10) % 10;
            return true;
        }

        private bool Confirm(Role from)
        {
            if (Puzzle != 1)
            {
                return false;
            }

            if (from == Role.Librarian)
            {
                _confirmTickLibrarian = Tick;
            }
            else
            {
                _confirmTickOperator = Tick;
            }

            if (_confirmTickLibrarian >= 0 && _confirmTickOperator >= 0 &&
                Math.Abs(_confirmTickLibrarian - _confirmTickOperator) <= _config.ConfirmWindowTicks)
            {
                var matched = true;
                for (var i = 0; i < 3; i++)
                {
                    matched &= DialCurrent[i] == _dialTarget[i];
                }

                _confirmTickLibrarian = -1;
                _confirmTickOperator = -1;
                if (matched)
                {
                    OpenDoor();
                }
                else
                {
                    Message = "ダイヤルが合っていない…";
                }
            }

            return true;
        }

        private bool PressSwitch(Rpc rpc)
        {
            if (Puzzle != 2 || rpc.Arg is < 0 or > 3)
            {
                return false;
            }

            var player = (int)rpc.From;
            if (SwitchProgress[player] >= 4)
            {
                return false;
            }

            if (rpc.Arg == _switchOrders[player][SwitchProgress[player]])
            {
                SwitchProgress[player]++;
                Message = "スイッチが入った！";
                if (SwitchProgress[0] >= 4 && SwitchProgress[1] >= 4)
                {
                    OpenDoor();
                }
            }
            else
            {
                SwitchProgress[player] = 0;
                Message = "違うスイッチ…最初から。";
            }

            return true;
        }

        private void OpenDoor()
        {
            DoorsOpen[Puzzle] = true;
            Puzzle++;
            Message = "扉が開いた！";
            if (Puzzle >= _config.PuzzleCount)
            {
                Finished = true;
                Won = true;
                Message = "脱出成功！";
            }
        }

        private static int[] Permutation(ref XorShift random, int count)
        {
            var values = new int[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = i;
            }

            for (var i = count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }

            return values;
        }

        private struct XorShift
        {
            private uint _state;

            public XorShift(int seed) => _state = (uint)(seed * 2654435761u) | 1u;

            public int Next(int count)
            {
                var x = _state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                _state = x;
                return (int)(x % (uint)count);
            }
        }
    }
}
