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
        public long FinishTick;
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

            var nextX = state.BallX + state.BallVx;
            var left = state.BallVx < 0;
            var contactX = left ? PaddleX + BallRadius : FieldWidth - PaddleX - BallRadius;
            var crosses = left
                ? state.BallX > contactX && nextX <= contactX
                : state.BallVx > 0 && state.BallX < contactX && nextX >= contactX;
            var paddleY = left ? state.LeftY : state.RightY;
            if (crosses && TryBounce(ref state, contactX, paddleY, left))
            {
                state.Tick++;
                State = state;
                return;
            }

            state.BallX = nextX;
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
            hash.Mix(state.FinishTick);
            hash.Mix(state.Winner);
            return hash.Value;
        }

        private bool TryBounce(ref PongState state, int contactX, int paddleY, bool left)
        {
            // 接触時点の高さを分数のまま比較する。パドルは Tick の先頭で移動済み。
            var speed = Math.Abs(state.BallVx);
            var distance = Math.Abs(contactX - state.BallX);
            var height = Math.Clamp(
                (state.BallY * speed) + (state.BallVy * distance),
                BallRadius * speed, (FieldHeight - BallRadius) * speed);
            var offset = height - (paddleY * speed);
            if (Math.Abs(offset) > PaddleHeight / 2 * speed)
            {
                return false;
            }

            state.BallX = contactX;
            state.BallY = height / speed;
            state.BallVx = Math.Min(speed + 8, _config.BallSpeed * 2) * (left ? 1 : -1);
            state.BallVy = (int)((long)offset * _config.BallSpeed / (PaddleHeight / 2 * speed));
            return true;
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
                state.FinishTick = state.Tick + 1;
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
            for (var tick = 0; tick < config.InputDelayTicks; tick++)
            {
                _localInputs[tick] = 0;
                _remoteConfirmed[tick] = 0;
            }

            LatestConfirmedRemoteTick = config.InputDelayTicks - 1;
            ContiguousConfirmedRemoteTick = LatestConfirmedRemoteTick;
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

        public long? FailedInputTick { get; private set; }

        internal int RetainedInputCount => _localInputs.Count + _remoteConfirmed.Count + _remoteUsed.Count;

        public uint Hash() => _match.Hash();

        /// <summary>過去 Tick の状態ハッシュ（範囲外は null）。</summary>
        public uint? HashAt(long tick)
        {
            if (!TryGetState(tick, out var state))
            {
                return null;
            }

            var clone = _match.Clone();
            clone.Restore(state);
            return clone.Hash();
        }

        public bool TryGetState(long tick, out PongState state)
        {
            state = default;
            if (tick < 0 || tick > CurrentTick || CurrentTick - tick > _config.SnapshotCapacity)
            {
                return false;
            }

            state = tick == CurrentTick ? State : _snapshots[tick % _snapshots.Length];
            return true;
        }

        /// <summary>両者の入力が揃った最新の状態 Tick。</summary>
        public long ConfirmedStateTick => Math.Min(CurrentTick, ContiguousConfirmedRemoteTick + 1);

        public bool ConfirmedFinished =>
            !FailedInputTick.HasValue && State.Finished && State.FinishTick <= ConfirmedStateTick;

        /// <summary>ローカル入力を入力遅延ぶん先に確定して 1 Tick 進める。</summary>
        public void Advance(int localInput)
        {
            if (FailedInputTick.HasValue)
            {
                return;
            }

            _localInputs[CurrentTick + _config.InputDelayTicks] = PongInput.Clamp(localInput);
            StepTick(CurrentTick);

            // 最古の復元点の直前入力と、冗長送信で参照する入力を残す。
            var expired = CurrentTick - _config.SnapshotCapacity - 2;
            _localInputs.Remove(expired);
            _remoteConfirmed.Remove(expired);
            _remoteUsed.Remove(expired);
        }

        /// <summary>相手の入力を受け取る。適用後に連続確定位置を更新する。</summary>
        public void ReceiveRemote(long tick, int input)
        {
            if (FailedInputTick.HasValue || tick <= ContiguousConfirmedRemoteTick ||
                _remoteConfirmed.ContainsKey(tick) ||
                tick > CurrentTick + _config.SnapshotCapacity + _config.InputDelayTicks)
            {
                return;
            }

            input = PongInput.Clamp(input);
            var past = tick < CurrentTick;
            var matches = past && _remoteUsed.TryGetValue(tick, out var used) && used == input;
            var distance = CurrentTick - tick;
            if (past && !matches)
            {
                PredictionMisses++;
                if (distance > _config.SnapshotCapacity)
                {
                    FailedInputTick = tick;
                    return;
                }
            }

            _remoteConfirmed[tick] = input;
            LatestConfirmedRemoteTick = Math.Max(LatestConfirmedRemoteTick, tick);
            if (past && !matches)
            {
                RollbackCount++;
                MaxRollbackTicks = Math.Max(MaxRollbackTicks, (int)distance);
                var target = CurrentTick;
                _match.Restore(_snapshots[tick % _config.SnapshotCapacity]);
                for (var t = tick; t < target; t++)
                {
                    StepTick(t);
                }
            }

            while (_remoteConfirmed.ContainsKey(ContiguousConfirmedRemoteTick + 1))
            {
                ContiguousConfirmedRemoteTick++;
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
