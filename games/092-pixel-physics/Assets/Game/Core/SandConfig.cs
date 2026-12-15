using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>規則の数値。設定アセットから差し替えられるよう公開フィールドで持つ。</summary>
    [Serializable]
    public sealed class SandConfig
    {
        /// <summary>水が横へ流れる最大距離（セル/Tick）。</summary>
        public int WaterDispersion = 4;

        /// <summary>火の寿命の下限・上限（Tick）。寿命があるので無限に燃え続けない。</summary>
        public int FireLifeMin = 30;
        public int FireLifeMax = 90;

        /// <summary>木が燃え移ったときの火の寿命（Tick）。寿命は short で持つので上限は short.MaxValue。</summary>
        public int WoodBurnLife = 240;

        /// <summary>目標：水の総量。</summary>
        public int WaterGoalCount = 900;

        /// <summary>目標：砂山の高さ（セル）。</summary>
        public int SandGoalHeight = 42;

        /// <summary>火の寿命の取りうる最大（自由な火と木が燃えている火の大きい方）。</summary>
        public int MaxFireLife => Math.Max(FireLifeMax, WoodBurnLife);

        public SandConfig Copy() => (SandConfig)MemberwiseClone();

        public void Validate()
        {
            Check(WaterDispersion is >= 1 and <= 16, nameof(WaterDispersion));
            Check(FireLifeMin is >= 1 and <= 10000, nameof(FireLifeMin));
            Check(FireLifeMax >= FireLifeMin && FireLifeMax <= 10000, nameof(FireLifeMax));
            Check(WoodBurnLife is >= 1 and <= short.MaxValue, nameof(WoodBurnLife));
            Check(WaterGoalCount is >= 1 and <= SandWorld.Width * SandWorld.Height, nameof(WaterGoalCount));
            Check(SandGoalHeight is >= 1 and <= SandWorld.Height, nameof(SandGoalHeight));
        }

        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(WaterDispersion);
            hash.Mix(FireLifeMin);
            hash.Mix(FireLifeMax);
            hash.Mix(WoodBurnLife);
            hash.Mix(WaterGoalCount);
            hash.Mix(SandGoalHeight);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }
}
