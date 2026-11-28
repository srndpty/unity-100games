using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 対戦の規則の調整値（全て整数）。Unity の設定アセットから写す。
    /// 範囲は <see cref="Validate"/> で検証し、対戦は検証を通った複製だけを使う。
    /// </summary>
    public sealed class MatchConfig
    {
        /// <summary>壊せる壁の候補（標準の盤で 101 マス）のうち、壁を置く割合（%、切り捨て）。</summary>
        public int SoftWallPercent = 75;

        /// <summary>壁の下に隠す火力 +1 の数。</summary>
        public int FireItems = 8;

        /// <summary>壁の下に隠す爆弾数 +1 の数。</summary>
        public int BombItems = 8;

        public int InitialRange = 2;
        public int MaxRange = 8;
        public int InitialBombs = 1;
        public int MaxBombs = 8;

        /// <summary>置いた Tick を含めて、この Tick 目に爆発する。</summary>
        public int FuseTicks = 150;

        /// <summary>爆風のマスが燃える Tick 数（爆発した Tick を含む）。</summary>
        public int FireTicks = 30;

        /// <summary>移動の速さ（単位/Tick、1 マス = 256 単位）。</summary>
        public int Speed = 15;

        /// <summary>角の補助：通路の中心からのずれがこの単位以下なら、曲がるときに中心へ寄せる。</summary>
        public int CornerAssist = 96;

        /// <summary>この Tick に達したら時間切れの引き分け（既定 3 分）。</summary>
        public int TimeLimitTicks = 60 * 180;

        public MatchConfig Copy() => (MatchConfig)MemberwiseClone();

        /// <summary>範囲の外の値を全て挙げる（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(SoftWallPercent), SoftWallPercent, 0, 100);
            Range(nameof(FireItems), FireItems, 0, 50);
            Range(nameof(BombItems), BombItems, 0, 50);
            Range(nameof(MaxRange), MaxRange, 1, Arena.StandardWidth);
            Range(nameof(InitialRange), InitialRange, 1, MaxRange);
            Range(nameof(MaxBombs), MaxBombs, 1, 10);
            Range(nameof(InitialBombs), InitialBombs, 1, MaxBombs);
            Range(nameof(FuseTicks), FuseTicks, 30, 600);
            Range(nameof(FireTicks), FireTicks, 1, 120);

            // 1 Tick に半マスより多く進まない（角の補助と通過の印が 1 Tick ごとに効く）
            Range(nameof(Speed), Speed, 1, 128);
            Range(nameof(CornerAssist), CornerAssist, 0, 127);
            Range(nameof(TimeLimitTicks), TimeLimitTicks, 60, 60 * 600);

            var walls = Arena.SoftWallCount(this);
            if (SoftWallPercent >= 0 && SoftWallPercent <= 100 && FireItems >= 0 && BombItems >= 0 && (long)FireItems + BombItems > walls)
            {
                e.Add($"アイテムの数（{FireItems} + {BombItems}）が壊せる壁の数（{walls}）を超えています");
            }

            return e;
        }
    }

    /// <summary>
    /// 検証済みの規則の写し（変更できない）。<see cref="Match"/> は作るときに設定からこれを作って持ち、複製とも共有する。
    /// 設定アセットから読むための書き換えられる <see cref="MatchConfig"/> とは分ける（作った後に設定を書き換えても、検証を通らない値を入れても試合に効かない）。
    /// </summary>
    public sealed class MatchRules
    {
        internal MatchRules(MatchConfig config)
        {
            SoftWallPercent = config.SoftWallPercent;
            FireItems = config.FireItems;
            BombItems = config.BombItems;
            InitialRange = config.InitialRange;
            MaxRange = config.MaxRange;
            InitialBombs = config.InitialBombs;
            MaxBombs = config.MaxBombs;
            FuseTicks = config.FuseTicks;
            FireTicks = config.FireTicks;
            Speed = config.Speed;
            CornerAssist = config.CornerAssist;
            TimeLimitTicks = config.TimeLimitTicks;
        }

        public int SoftWallPercent { get; }

        public int FireItems { get; }

        public int BombItems { get; }

        public int InitialRange { get; }

        public int MaxRange { get; }

        public int InitialBombs { get; }

        public int MaxBombs { get; }

        /// <summary>置いた Tick を含めて、この Tick 目に爆発する。</summary>
        public int FuseTicks { get; }

        /// <summary>爆風のマスが燃える Tick 数（爆発した Tick を含む）。</summary>
        public int FireTicks { get; }

        /// <summary>移動の速さ（単位/Tick）。</summary>
        public int Speed { get; }

        public int CornerAssist { get; }

        public int TimeLimitTicks { get; }

        /// <summary>同じ値の設定（新しい試合を同じ規則で作るとき）。</summary>
        public MatchConfig ToConfig() => new()
        {
            SoftWallPercent = SoftWallPercent,
            FireItems = FireItems,
            BombItems = BombItems,
            InitialRange = InitialRange,
            MaxRange = MaxRange,
            InitialBombs = InitialBombs,
            MaxBombs = MaxBombs,
            FuseTicks = FuseTicks,
            FireTicks = FireTicks,
            Speed = Speed,
            CornerAssist = CornerAssist,
            TimeLimitTicks = TimeLimitTicks,
        };

        /// <summary>規則の指紋（状態のハッシュに混ぜる）。</summary>
        internal void MixInto(ref TileMotion.StateHash hash)
        {
            hash.Mix(SoftWallPercent);
            hash.Mix(FireItems);
            hash.Mix(BombItems);
            hash.Mix(InitialRange);
            hash.Mix(MaxRange);
            hash.Mix(InitialBombs);
            hash.Mix(MaxBombs);
            hash.Mix(FuseTicks);
            hash.Mix(FireTicks);
            hash.Mix(Speed);
            hash.Mix(CornerAssist);
            hash.Mix(TimeLimitTicks);
        }
    }
}
