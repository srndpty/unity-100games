using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>規則の数値。固定小数点は 256 で 1、フィールドは 160×90。</summary>
    [Serializable]
    public sealed class PongConfig
    {
        public int WinScore = 7;
        public int InputDelayTicks = 2;
        public int SnapshotCapacity = 128;

        /// <summary>パドル速度（/Tick、固定小数点）。</summary>
        public int PaddleSpeed = 384;

        /// <summary>ボールの初期速度（/Tick、固定小数点）。</summary>
        public int BallSpeed = 320;

        public PongConfig Copy() => (PongConfig)MemberwiseClone();

        public void Validate()
        {
            Check(WinScore is >= 1 and <= 99, nameof(WinScore));
            Check(InputDelayTicks is >= 0 and <= 16, nameof(InputDelayTicks));
            Check(SnapshotCapacity is >= 16 and <= 4096, nameof(SnapshotCapacity));
            Check(PaddleSpeed is >= 16 and <= 4096, nameof(PaddleSpeed));
            Check(BallSpeed is >= 16 and <= 4096, nameof(BallSpeed));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(WinScore);
            hash.Mix(InputDelayTicks);
            hash.Mix(SnapshotCapacity);
            hash.Mix(PaddleSpeed);
            hash.Mix(BallSpeed);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    /// <summary>1 Tick の入力。-1 = 下、0 = なし、1 = 上。</summary>
    public static class PongInput
    {
        public static int Clamp(int value) => value < -1 ? -1 : value > 1 ? 1 : value;
    }

    /// <summary>丸ごとコピーできる試合状態。</summary>
    public struct PongState
    {
        public long Tick;
        public int LeftY;
        public int RightY;
        public int BallX;
        public int BallY;
        public int BallVx;
        public int BallVy;
        public int LeftScore;
        public int RightScore;
        public int ServeTimer;
        public int ServeDirection;
        public uint RandomState;
        public bool Finished;
        public int Winner;
    }

    /// <summary>決定論 Pong。同じ入力列ならどのマシンでも同じ状態になる。</summary>
    public sealed class PongMatch
    {
        public const int Scale = 256;
        public const int FieldWidth = 160 * Scale;
        public const int FieldHeight = 90 * Scale;
        public const int PaddleHeight = 18 * Scale;
        public const int PaddleX = 6 * Scale;
        public const int BallRadius = 1 * Scale;

        private readonly PongConfig _config;

        public PongMatch(PongConfig config, int seed)
        {
            config.Validate();
            _config = config.Copy();
            State = new PongState
            {
                LeftY = FieldHeight / 2,
                RightY = FieldHeight / 2,
                BallX = FieldWidth / 2,
                BallY = FieldHeight / 2,
                ServeTimer = 60,
                ServeDirection = (seed & 1) == 0 ? 1 : -1,
                RandomState = (uint)(seed * 2654435761u) | 1u,
                Winner = -1,
            };
        }

        private PongMatch(PongConfig config, PongState state)
        {
            _config = config.Copy();
            State = state;
        }

        public PongState State { get; private set; }

        public PongConfig Config => _config.Copy();

        public void Restore(PongState state) => State = state;

        public PongMatch Clone() => new(_config, State);

        public void Step(int leftInput, int rightInput)
        {
            var state = State;
            if (state.Finished)
            {
                state.Tick++;
                State = state;
                return;
            }

            state.LeftY = ClampPaddle(state.LeftY + (PongInput.Clamp(leftInput) * _config.PaddleSpeed));
            state.RightY = ClampPaddle(state.RightY + (PongInput.Clamp(rightInput) * _config.PaddleSpeed));

            if (state.ServeTimer > 0)
            {
                state.ServeTimer--;
                if (state.ServeTimer == 0)
                {
                    var x = state.RandomState;
                    x ^= x << 13;
                    x ^= x >> 17;
                    x ^= x << 5;
                    state.RandomState = x;
                    var angle = (int)(x % 5) - 2;
                    state.BallVx = _config.BallSpeed * state.ServeDirection;
                    state.BallVy = angle * _config.BallSpeed / 4;
                }

                state.Tick++;
                State = state;
                return;
            }

            state.BallX += state.BallVx;
            state.BallY += state.BallVy;
            if (state.BallY < BallRadius)
            {
                state.BallY = BallRadius;
                state.BallVy = Math.Abs(state.BallVy);
            }
            else if (state.BallY > FieldHeight - BallRadius)
            {
                state.BallY = FieldHeight - BallRadius;
                state.BallVy = -Math.Abs(state.BallVy);
            }

            if (state.BallVx < 0 &&
                state.BallX - BallRadius <= PaddleX &&
                state.BallX > PaddleX - (2 * Scale) &&
                Math.Abs(state.BallY - state.LeftY) <= PaddleHeight / 2)
            {
                Bounce(ref state, state.LeftY, 1);
            }
            else if (state.BallVx > 0 &&
                state.BallX + BallRadius >= FieldWidth - PaddleX &&
                state.BallX < FieldWidth - PaddleX + (2 * Scale) &&
                Math.Abs(state.BallY - state.RightY) <= PaddleHeight / 2)
            {
                Bounce(ref state, state.RightY, -1);
            }

            if (state.BallX < 0)
            {
                Score(ref state, rightScored: true);
            }
            else if (state.BallX > FieldWidth)
            {
                Score(ref state, rightScored: false);
            }

            state.Tick++;
            State = state;
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            var state = State;
            hash.Mix(state.Tick);
            hash.Mix(state.LeftY);
            hash.Mix(state.RightY);
            hash.Mix(state.BallX);
            hash.Mix(state.BallY);
            hash.Mix(state.BallVx);
            hash.Mix(state.BallVy);
            hash.Mix(state.LeftScore);
            hash.Mix(state.RightScore);
            hash.Mix(state.ServeTimer);
            hash.Mix(state.ServeDirection);
            hash.Mix((int)state.RandomState);
            hash.Mix(state.Finished ? 1 : 0);
            hash.Mix(state.Winner);
            return hash.Value;
        }

        private void Bounce(ref PongState state, int paddleY, int direction)
        {
            var offset = state.BallY - paddleY;
            var speed = Math.Min(Math.Abs(state.BallVx) + 8, _config.BallSpeed * 2);
            state.BallVx = speed * direction;
            state.BallVy = offset * _config.BallSpeed / (PaddleHeight / 2);
            state.BallX = direction > 0
                ? PaddleX + BallRadius
                : FieldWidth - PaddleX - BallRadius;
        }

        private void Score(ref PongState state, bool rightScored)
        {
            if (rightScored)
            {
                state.RightScore++;
            }
            else
            {
                state.LeftScore++;
            }

            if (state.LeftScore >= _config.WinScore || state.RightScore >= _config.WinScore)
            {
                state.Finished = true;
                state.Winner = state.LeftScore >= _config.WinScore ? 0 : 1;
                return;
            }

            // 得点後は敗者側へサーブ。
            state.ServeDirection = rightScored ? -1 : 1;
            state.BallX = FieldWidth / 2;
            state.BallY = FieldHeight / 2;
            state.BallVx = 0;
            state.BallVy = 0;
            state.ServeTimer = 60;
        }

        private static int ClampPaddle(int y) =>
            Math.Clamp(y, PaddleHeight / 2, FieldHeight - (PaddleHeight / 2));
    }

    /// <summary>
    /// ロールバックエンジン。ローカル入力は遅らせて確定し、相手の未着入力は
    /// 直前の繰り返しで予測する。本物が届いて予測と違えば巻き戻して再シミュレーションする。
    /// </summary>
    public sealed class RollbackSession
    {
        private readonly PongConfig _config;
        private readonly PongMatch _match;
        private readonly Dictionary<long, int> _localInputs = new();
        private readonly Dictionary<long, int> _remoteConfirmed = new();
        private readonly Dictionary<long, int> _remoteUsed = new();
        private readonly PongState[] _snapshots;

        public RollbackSession(PongConfig config, int seed, int localPlayer)
        {
            config.Validate();
            if (localPlayer is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(localPlayer));
            }

            _config = config.Copy();
            LocalPlayer = localPlayer;
            _match = new PongMatch(config, seed);
            _snapshots = new PongState[config.SnapshotCapacity];
            _snapshots[0] = _match.State;
        }

        public int LocalPlayer { get; }

        public PongState State => _match.State;

        public long CurrentTick => _match.State.Tick;

        public int RollbackCount { get; private set; }

        public int MaxRollbackTicks { get; private set; }

        public int PredictionMisses { get; private set; }

        /// <summary>確定済み相手入力の最新 Tick（-1 = まだ何もない）。</summary>
        public long LatestConfirmedRemoteTick { get; private set; } = -1;

        /// <summary>0 から連続して確定済みの相手入力の最新 Tick。</summary>
        public long ContiguousConfirmedRemoteTick { get; private set; } = -1;

        public uint Hash() => _match.Hash();

        /// <summary>過去 Tick の状態ハッシュ（範囲外は null）。</summary>
        public uint? HashAt(long tick)
        {
            if (tick < 0 || tick > CurrentTick || CurrentTick - tick > _config.SnapshotCapacity)
            {
                return null;
            }

            if (tick == CurrentTick)
            {
                return Hash();
            }

            var clone = new PongMatch(_config, 0);
            clone.Restore(_snapshots[tick % _config.SnapshotCapacity]);
            return clone.Hash();
        }

        /// <summary>ローカル入力を入力遅延ぶん先に確定して 1 Tick 進める。</summary>
        public void Advance(int localInput)
        {
            _localInputs[CurrentTick + _config.InputDelayTicks] = PongInput.Clamp(localInput);
            StepTick(CurrentTick);
        }

        /// <summary>相手の入力を受け取る。予測と違えば巻き戻す。</summary>
        public void ReceiveRemote(long tick, int input)
        {
            input = PongInput.Clamp(input);
            if (_remoteConfirmed.TryGetValue(tick, out var existing))
            {
                if (existing == input)
                {
                    return;
                }

                // 確定済み入力が変わることはない（プロトコル違反は無視）。
                return;
            }

            _remoteConfirmed[tick] = input;
            while (_remoteConfirmed.ContainsKey(ContiguousConfirmedRemoteTick + 1))
            {
                ContiguousConfirmedRemoteTick++;
            }

            if (tick > LatestConfirmedRemoteTick)
            {
                LatestConfirmedRemoteTick = tick;
            }

            if (tick >= CurrentTick)
            {
                return;
            }

            if (_remoteUsed.TryGetValue(tick, out var used) && used == input)
            {
                return;
            }

            // 予測が外れた。スナップショットへ戻して現在まで再シミュレーション。
            PredictionMisses++;
            var distance = CurrentTick - tick;
            if (distance > _config.SnapshotCapacity)
            {
                // 巻き戻し範囲を超えた入力は適用できない（計測だけ残す）。
                return;
            }

            RollbackCount++;
            MaxRollbackTicks = Math.Max(MaxRollbackTicks, (int)distance);
            var target = CurrentTick;
            _match.Restore(_snapshots[tick % _config.SnapshotCapacity]);
            for (var t = tick; t < target; t++)
            {
                StepTick(t);
            }
        }

        /// <summary>送信に載せる直近のローカル入力（古い順）。</summary>
        public List<(long Tick, int Input)> RecentLocalInputs(int count)
        {
            var result = new List<(long, int)>();
            var latest = CurrentTick + _config.InputDelayTicks - 1;
            for (var tick = Math.Max(0, latest - count + 1); tick <= latest; tick++)
            {
                if (_localInputs.TryGetValue(tick, out var input))
                {
                    result.Add((tick, input));
                }
            }

            return result;
        }

        private void StepTick(long tick)
        {
            _snapshots[tick % _config.SnapshotCapacity] = _match.State;
            var local = _localInputs.TryGetValue(tick, out var localInput) ? localInput : 0;
            int remote;
            if (_remoteConfirmed.TryGetValue(tick, out var confirmed))
            {
                remote = confirmed;
            }
            else if (tick > 0 && _remoteUsed.TryGetValue(tick - 1, out var previous))
            {
                remote = previous;
            }
            else
            {
                remote = 0;
            }

            _remoteUsed[tick] = remote;
            if (LocalPlayer == 0)
            {
                _match.Step(local, remote);
            }
            else
            {
                _match.Step(remote, local);
            }
        }
    }
}
