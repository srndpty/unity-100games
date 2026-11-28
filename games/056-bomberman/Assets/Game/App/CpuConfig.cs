using System.Collections.Generic;

namespace Game.App
{
    public enum CpuLevel
    {
        Weak = 0,
        Normal = 1,
        Strong = 2,
    }

    /// <summary>1 段階の CPU の調整値。</summary>
    public sealed class CpuProfile
    {
        /// <summary>考え直す間隔（Tick）。この間は決めた道を進むだけ。</summary>
        public int ThinkInterval { get; set; } = 8;

        /// <summary>危険の見積もりで連鎖を見るか（見ないなら各爆弾の導火線だけ）。</summary>
        public bool ChainAware { get; set; } = true;

        /// <summary>毎 Tick、次のマスと今のマスの危険を確かめ、危なければすぐ考え直すか。</summary>
        public bool Watchful { get; set; } = true;

        /// <summary>置く条件を満たしたときに置く確率（%）。</summary>
        public int BombChance { get; set; } = 80;

        /// <summary>相手を狙う：相手がこのマス数以内なら、壁より相手を優先して近づく（0 なら狙わない）。</summary>
        public int HuntDistance { get; set; } = 4;

        /// <summary>相手が爆風の十字の隣にいるだけでも置く（逃げ道を塞ぐ）。</summary>
        public bool Cornering { get; set; }

        public CpuProfile Copy() => (CpuProfile)MemberwiseClone();
    }

    /// <summary>CPU の 3 段階の調整値（遊んで決める値。Unity 側は設定アセットから渡す）。</summary>
    public sealed class CpuConfig
    {
        public CpuProfile Weak { get; set; } = new() { ThinkInterval = 20, ChainAware = false, Watchful = false, BombChance = 40, HuntDistance = 0 };
        public CpuProfile Normal { get; set; } = new() { ThinkInterval = 8, ChainAware = true, Watchful = true, BombChance = 80, HuntDistance = 4 };
        public CpuProfile Strong { get; set; } = new() { ThinkInterval = 2, ChainAware = true, Watchful = true, BombChance = 100, HuntDistance = 12, Cornering = true };

        public CpuProfile Of(CpuLevel level) => level switch
        {
            CpuLevel.Weak => Weak,
            CpuLevel.Strong => Strong,
            _ => Normal,
        };

        public CpuConfig Copy() => new() { Weak = Weak.Copy(), Normal = Normal.Copy(), Strong = Strong.Copy() };

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Check(string level, CpuProfile? p)
            {
                if (p == null)
                {
                    e.Add($"{level} がありません");
                    return;
                }

                if (p.ThinkInterval < 1 || p.ThinkInterval > 120) { e.Add($"{level}.ThinkInterval は 1〜120（{p.ThinkInterval}）"); }
                if (p.BombChance < 0 || p.BombChance > 100) { e.Add($"{level}.BombChance は 0〜100（{p.BombChance}）"); }
                if (p.HuntDistance < 0 || p.HuntDistance > 30) { e.Add($"{level}.HuntDistance は 0〜30（{p.HuntDistance}）"); }
            }

            Check(nameof(Weak), Weak);
            Check(nameof(Normal), Normal);
            Check(nameof(Strong), Strong);
            return e;
        }
    }
}
