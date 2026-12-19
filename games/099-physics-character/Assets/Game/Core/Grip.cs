using System;
using TileMotion;

namespace Game.Core
{
    public enum Hand
    {
        Left,
        Right,
    }

    public enum GripState
    {
        Free,
        Reaching,
        Gripping,
    }

    /// <summary>規則の数値。</summary>
    [Serializable]
    public sealed class GripConfig
    {
        public float ReachDistance = 1.6f;
        public float MaxStretch = 2.4f;
        public float MaxSpeed = 30f;
        public float MinY = -10f;
        public float MaxCoordinate = 200f;
        public int SectionCount = 3;

        public GripConfig Copy() => (GripConfig)MemberwiseClone();

        public void Validate()
        {
            Check(Finite(ReachDistance) && ReachDistance is > 0.1f and < 10f, nameof(ReachDistance));
            Check(Finite(MaxStretch) && MaxStretch > ReachDistance && MaxStretch < 20f, nameof(MaxStretch));
            Check(Finite(MaxSpeed) && MaxSpeed is > 1f and < 200f, nameof(MaxSpeed));
            Check(Finite(MinY) && MinY is > -100f and < 0f, nameof(MinY));
            Check(Finite(MaxCoordinate) && MaxCoordinate is > 10f and < 10000f, nameof(MaxCoordinate));
            Check(SectionCount == 3, nameof(SectionCount));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(BitConverter.SingleToInt32Bits(ReachDistance));
            hash.Mix(BitConverter.SingleToInt32Bits(MaxStretch));
            hash.Mix(BitConverter.SingleToInt32Bits(MaxSpeed));
            hash.Mix(BitConverter.SingleToInt32Bits(MinY));
            hash.Mix(BitConverter.SingleToInt32Bits(MaxCoordinate));
            hash.Mix(SectionCount);
        }

        private static bool Finite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    /// <summary>掴み対象の観測（Unity 層が物理から作る）。</summary>
    public readonly struct GripObservation
    {
        public GripObservation(bool targetExists, float distance, float stretch)
        {
            TargetExists = targetExists;
            Distance = distance;
            Stretch = stretch;
        }

        public bool TargetExists { get; }

        public float Distance { get; }

        public float Stretch { get; }
    }

    /// <summary>体の観測。暴走判定に使う。</summary>
    public readonly struct BodyObservation
    {
        public BodyObservation(float x, float y, float z, float speed)
        {
            X = x;
            Y = y;
            Z = z;
            Speed = speed;
        }

        public float X { get; }

        public float Y { get; }

        public float Z { get; }

        public float Speed { get; }
    }

    /// <summary>
    /// 掴み状態機械と進行。物理そのものは Unity（PhysX）に委譲し、
    /// ここは拘束の合法性・解放条件・暴走判定を持つ。
    /// </summary>
    public sealed class GripSession
    {
        private readonly GripConfig _config;
        private readonly GripState[] _hands = new GripState[2];
        private readonly int[] _targets = { -1, -1 };

        public GripSession(GripConfig config)
        {
            config.Validate();
            _config = config.Copy();
        }

        public int Section { get; private set; }

        public int Checkpoint { get; private set; }

        public bool DoorOpen { get; private set; }

        public bool Finished { get; private set; }

        public long ElapsedTicks { get; private set; }

        public int Resets { get; private set; }

        public GripConfig Config => _config.Copy();

        public GripState StateOf(Hand hand) => _hands[(int)hand];

        public int TargetOf(Hand hand) => _targets[(int)hand];

        public void SetElapsedTicks(long ticks)
        {
            if (!Finished)
            {
                ElapsedTicks = ticks;
            }
        }

        /// <summary>掴みボタン押下。届く対象があれば拘束する。</summary>
        public bool PressGrip(Hand hand, int targetId, GripObservation observation)
        {
            if (Finished || targetId < 0 || !observation.TargetExists ||
                !IsFinite(observation.Distance) ||
                observation.Distance > _config.ReachDistance)
            {
                _hands[(int)hand] = GripState.Reaching;
                return false;
            }

            _hands[(int)hand] = GripState.Gripping;
            _targets[(int)hand] = targetId;
            return true;
        }

        /// <summary>掴みボタン解放。Joint は即解放される。</summary>
        public void ReleaseGrip(Hand hand)
        {
            _hands[(int)hand] = GripState.Free;
            _targets[(int)hand] = -1;
        }

        /// <summary>
        /// 毎物理ステップの拘束点検。対象消滅・過伸長・NaN では自動解放し、
        /// 操作不能な拘束を残さない。解放したら true。
        /// </summary>
        public bool CheckGrip(Hand hand, GripObservation observation)
        {
            if (_hands[(int)hand] != GripState.Gripping)
            {
                return false;
            }

            if (!observation.TargetExists || !IsFinite(observation.Stretch) ||
                observation.Stretch > _config.MaxStretch)
            {
                ReleaseGrip(hand);
                return true;
            }

            return false;
        }

        /// <summary>物理暴走の判定。true なら安全リセットが必要。</summary>
        public bool IsRunaway(BodyObservation body)
        {
            return !IsFinite(body.X) || !IsFinite(body.Y) || !IsFinite(body.Z) ||
                !IsFinite(body.Speed) || body.Speed > _config.MaxSpeed ||
                body.Y < _config.MinY ||
                Math.Abs(body.X) > _config.MaxCoordinate ||
                Math.Abs(body.Z) > _config.MaxCoordinate;
        }

        /// <summary>安全リセット：掴み全解放＋チェックポイントへ戻す合図。</summary>
        public int SafeReset()
        {
            ReleaseGrip(Hand.Left);
            ReleaseGrip(Hand.Right);
            Resets++;
            return Checkpoint;
        }

        /// <summary>圧力スイッチ。箱が乗ったら扉が開く。</summary>
        public bool SetSwitch(bool pressed)
        {
            if (Section == 0 && pressed && !DoorOpen)
            {
                DoorOpen = true;
                return true;
            }

            return false;
        }

        /// <summary>区間クリアの申告（順序を守る）。</summary>
        public bool CompleteSection(int section)
        {
            if (Finished || section != Section)
            {
                return false;
            }

            if (section == 0 && !DoorOpen)
            {
                return false;
            }

            Section++;
            Checkpoint = Section;
            if (Section >= _config.SectionCount)
            {
                Finished = true;
                ReleaseGrip(Hand.Left);
                ReleaseGrip(Hand.Right);
            }

            return true;
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Section);
            hash.Mix(Checkpoint);
            hash.Mix(DoorOpen ? 1 : 0);
            hash.Mix(Finished ? 1 : 0);
            hash.Mix(ElapsedTicks);
            hash.Mix((int)_hands[0]);
            hash.Mix((int)_hands[1]);
            hash.Mix(_targets[0]);
            hash.Mix(_targets[1]);
            hash.Mix(Resets);
            return hash.Value;
        }

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
