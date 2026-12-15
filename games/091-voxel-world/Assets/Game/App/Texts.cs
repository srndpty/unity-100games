using System.Collections.Generic;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文。</summary>
    public static class Texts
    {
        public const string Title = "CHUNKFIELD";
        public const string Subtitle = "チャンクをつないで、掘って、積む小さな世界";
        public const string KeyGuide = "WASD・矢印 移動　マウス 視点　Space ジャンプ　左クリック 掘る　右クリック 置く　1〜6・ホイール ブロック選択　R スポーンへ　Esc 一時停止";
        public const string MenuGuide = "矢印で選ぶ　Enter・Space・クリックで決定　Esc 戻る";
        public const string GoalAchieved = "目標達成！";
        public const string Saved = "保存しました";
        public const string NoSave = "保存データがありません";

        private static readonly string[] _titleItemsWithSave = { "つづきから", "あたらしい世界", "あそびかた" };
        private static readonly string[] _titleItems = { "あたらしい世界", "あそびかた" };
        private static readonly string[] _howToItems = { "タイトルへ戻る" };
        private static readonly string[] _pauseItems = { "つづける", "保存する", "保存してタイトルへ" };
        private static readonly string[] _resultItems = { "続けて建築する", "あたらしい世界", "タイトルへ" };

        private static readonly string[] _howTo =
        {
            "64×32×64 ブロックの小さな世界です。世界は 16×16×16 のチャンク 32 個に分かれていて、見えている面だけを描きます。",
            "左クリックで照準のブロックを掘り、右クリックでその面に選んだブロックを置きます。置く個数に制限はありません。",
            "目標は 3 つ。6 種類すべてを掘ること、20 個置くこと、チャンクの境界に接する場所に置くことです。",
            "最下層は掘れません。世界の外へは出られません。詰まったら R でスポーン地点に戻れます。",
            "一時停止（Esc）から保存できます。保存はシードと編集の差分だけなので、読み込むと同じ世界に戻ります。",
        };

        private static readonly string[] _blockNames = { "", "草", "土", "石", "原木", "葉", "砂" };

        public static IReadOnlyList<string> TitleItems(bool hasSave) => hasSave ? _titleItemsWithSave : _titleItems;

        public static IReadOnlyList<string> HowToItems => _howToItems;

        public static IReadOnlyList<string> PauseItems => _pauseItems;

        public static IReadOnlyList<string> ResultItems => _resultItems;

        public static IReadOnlyList<string> HowTo => _howTo;

        public static string BlockName(BlockKind kind) =>
            kind >= BlockKind.Grass && kind <= BlockKind.Sand ? _blockNames[(int)kind] : string.Empty;

        /// <summary>Tick を「12.3 秒」の形にする。</summary>
        public static string Seconds(long ticks) =>
            (ticks / (double)FlowSettings.TickRate).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        /// <summary>目標チェックリストの行（達成は ✓、未達成は □）。</summary>
        public static IReadOnlyList<string> GoalLines(VoxelRun run)
        {
            var goal = run.Goal;
            var minedKinds = 0;
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                if (run.HasMined((BlockKind)kind)) { minedKinds++; }
            }

            return new[]
            {
                $"{Mark(goal.MinedAllKinds)} 6 種類すべてを掘る（{minedKinds}/6）",
                $"{Mark(goal.PlacedEnough)} ブロックを {run.Config.PlaceGoalCount} 個置く（{run.PlacedCount}/{run.Config.PlaceGoalCount}）",
                $"{Mark(goal.PlacedAcrossChunk)} チャンクの境界に接する場所に置く",
            };
        }

        /// <summary>結果の画面の数値の行。</summary>
        public static IReadOnlyList<string> ResultLines(VoxelRun run)
        {
            return new[]
            {
                $"かかった時間　{Seconds(run.GoalTick >= 0 ? run.GoalTick : run.Tick)}",
                $"掘った数　{run.MinedCount.ToString(CultureInfo.InvariantCulture)}",
                $"置いた数　{run.PlacedCount.ToString(CultureInfo.InvariantCulture)}",
                $"シード　{run.Seed.ToString(CultureInfo.InvariantCulture)}",
            };
        }

        /// <summary>採掘・設置を断った理由（断っていなければ空）。</summary>
        public static string Refusal(EditRefusal refusal) => refusal switch
        {
            EditRefusal.NoTarget => "届く範囲にブロックがない",
            EditRefusal.Bedrock => "最下層は掘れない",
            EditRefusal.OutsideWorld => "世界の外には置けない",
            EditRefusal.OccupiedByPlayer => "自分の体と重なる場所には置けない",
            EditRefusal.OccupiedByBlock => "そこにはもうブロックがある",
            EditRefusal.NoSafeSpawn => "スポーンへ戻れる場所がない",
            _ => string.Empty,
        };

        private static string Mark(bool done) => done ? "✓" : "□";
    }
}
