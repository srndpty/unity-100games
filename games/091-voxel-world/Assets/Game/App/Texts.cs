using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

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
        public const string Continue = "つづきから";
        public const string NewWorld = "あたらしい世界";
        public const string Reread = "セーブを読み直す";
        public const string Save = "保存する";
        public const string SaveAndTitle = "保存してタイトルへ";
        public const string RetrySave = "保存をやり直す";
        public const string LeaveWithoutSaving = "保存せずにタイトルへ";
        public const string Cancel = "やめる";

        /// <summary>失敗の理由は OS の文なので長さが分からない。項目を画面の外へ押し出さないように切る。</summary>
        public const int MaxReason = 80;

        private static readonly string[] _titleItemsWithSave = { Continue, NewWorld, "あそびかた" };
        private static readonly string[] _titleItemsProtected = { Reread, NewWorld, "あそびかた" };
        private static readonly string[] _titleItems = { NewWorld, "あそびかた" };
        private static readonly string[] _howToItems = { "タイトルへ戻る" };
        private static readonly string[] _pauseItems = { "つづける", Save, SaveAndTitle };
        private static readonly string[] _pauseItemsUnsaved = { "つづける", Save, SaveAndTitle, LeaveWithoutSaving };
        private static readonly string[] _resultItems = { "続けて建築する", NewWorld, "タイトルへ" };
        private static readonly string[] _resultItemsUnsaved = { "続けて建築する", NewWorld, "タイトルへ", RetrySave, LeaveWithoutSaving };

        private static readonly string[] _howTo =
        {
            "64×32×64 ブロックの小さな世界です。世界は 16×16×16 のチャンク 32 個に分かれていて、見えている面だけを描きます。",
            "左クリックで照準のブロックを掘り、右クリックでその面に選んだブロックを置きます。置く個数に制限はありません。",
            "目標は 3 つ。6 種類すべてを掘ること、20 個置くこと、チャンクの境界に接する場所に置くことです。",
            "最下層は掘れません。世界の外へは出られません。詰まったら R でスポーン地点に戻れます。",
            "一時停止（Esc）から保存できます。保存はシードと編集の差分だけなので、読み込むと同じ世界に戻ります。",
        };

        private static readonly string[] _blockNames = { "", "草", "土", "石", "原木", "葉", "砂" };

        /// <summary>読めないセーブがある間は「つづきから」を出さず、同じ場所で読み直せるようにする。</summary>
        public static IReadOnlyList<string> TitleItems(ExistingSave existing) => existing switch
        {
            ExistingSave.Valid => _titleItemsWithSave,
            ExistingSave.Missing => _titleItems,
            _ => _titleItemsProtected,
        };

        public static IReadOnlyList<string> HowToItems => _howToItems;

        /// <summary>保存できていない間だけ、保存せずに離れる項目を下に足す（ほかの項目の並びは変えない）。</summary>
        public static IReadOnlyList<string> PauseItems(bool saveFailed) => saveFailed ? _pauseItemsUnsaved : _pauseItems;

        public static IReadOnlyList<string> ResultItems(bool saveFailed) => saveFailed ? _resultItemsUnsaved : _resultItems;

        /// <summary>確認の項目。最初に選ばれているのは「やめる」。</summary>
        public static IReadOnlyList<string> ConfirmItems(string yes) => new[] { Cancel, yes };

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

        // ---- 保存 ----

        public static string ConfirmTitle(ConfirmKind kind) => kind switch
        {
            ConfirmKind.NewWorld => "あたらしい世界を始めますか？",
            ConfirmKind.Overwrite => "セーブを置き換えますか？",
            _ => "保存せずに戻りますか？",
        };

        /// <summary>タイトル：読めないセーブがある。</summary>
        public static string CannotRead(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"セーブを読めません：{Short(reason)}\nファイルは残っています。「{Reread}」でもう一度試せます。",
            ExistingSave.Rejected => $"セーブが壊れています：{Short(reason)}\n確かめるまで上書きしません。",
            _ => $"{Short(reason)}。\n確かめるまで新しいセーブを作りません。",
        };

        /// <summary>タイトル：無い・読めないと見ていたセーブが読めた。</summary>
        public static string FoundOnTitle(VoxelRun saved) => $"セーブが見つかりました（{Describe(saved)}）。「{Continue}」で再開できます。";

        /// <summary>タイトル：読み直したが、まだ読めない。</summary>
        public const string StillUnreadable = "読み直しましたが、まだ使えません";

        /// <summary>「新しい世界」で確かめたセーブか、入れ替わっていた別のセーブを、まだ置き換えていない。</summary>
        public const string HeldForExistingSave = "保存を保留しています。既存のセーブを残しています。\nメニューで保存を選ぶと、確かめてから置き換えます。";

        /// <summary>既存のセーブを守るために書いていない。</summary>
        public static string Held(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"保存を保留しています。既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"保存を保留しています。既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Vanished => $"保存を保留しています。{Short(reason)}",
            _ => "保存を保留しています。別のセーブが見つかりました",
        } + "\nメニューで保存を選ぶと、読み直して保存できます。";

        public static string SaveFailed(string reason) => $"保存できませんでした：{Short(reason)}";

        /// <summary>確かめている間に、置き換える相手が変わった。</summary>
        public const string SaveChanged = "保存していません。確かめている間に、既存のセーブが変わりました。\nもう一度保存を選ぶと、改めて確かめます。";

        /// <summary>新規開始の確認の前後に読み直したら、あるはずのセーブが変わっていた。</summary>
        public static string NewWorldStopped(ExistingSave existing, string reason) => existing == ExistingSave.Unreadable
            ? $"始めていません。既存のセーブを読めなくなりました：{Short(reason)}"
            : "始めていません。既存のセーブが変わりました";

        /// <summary>保存領域を呼ぶ前に出しておく。例外で結果が分からないまま抜けたときにだけ残る。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした";

        /// <summary>同じく、読み込みの前に出しておく。</summary>
        public const string ReadUnfinished = "セーブを確かめられませんでした";

        public const string LeftWithoutSaving = "保存せずに戻りました";

        /// <summary>新規開始の確認：失うセーブ。</summary>
        public static string NewWorldQuestion(VoxelRun saved) =>
            $"セーブは 1 つだけです。新しい世界を保存すると、今のセーブは戻せません。\n失うセーブ：{Describe(saved)}\n新しい世界を保存するまでは、今のセーブが残ります。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        public static string OverwriteQuestion(ExistingSave existing, string reason, VoxelRun? saved, VoxelRun current) => existing switch
        {
            ExistingSave.Rejected => $"既存のセーブは壊れています：{Short(reason)}\n置き換えると、元のファイルは戻せません。",
            ExistingSave.Vanished => $"{Short(reason)}。\n今の世界で新しく作ります。",
            _ => $"今の世界とは別のセーブがあります。置き換えると戻せません。\n失うセーブ：{Describe(saved!)}",
        } + $"\n保存する世界：{Describe(current)}";

        /// <summary>破棄の確認：最後に残っている所から後の、失う物。</summary>
        public static string LeaveQuestion(long ticks, int mined, int placed) =>
            $"保存していない分は戻せません。\n失う分：{Seconds(ticks)}、掘った {Count(mined)}、置いた {Count(placed)}\n今あるセーブファイルは変えません。";

        private static string Describe(VoxelRun run) =>
            $"{Seconds(run.Tick)}、掘った {Count(run.MinedCount)}、置いた {Count(run.PlacedCount)}、{(run.GoalTick >= 0 ? "目標達成" : "目標は途中")}";

        private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Short(string reason)
        {
            var line = reason.Replace('\r', ' ').Replace('\n', ' ').TrimEnd('。');
            return line.Length <= MaxReason ? line : line.Substring(0, MaxReason) + "…";
        }

        private static string Mark(bool done) => done ? "✓" : "□";
    }
}
