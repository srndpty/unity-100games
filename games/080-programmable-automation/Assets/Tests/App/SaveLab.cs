using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Game.Core;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで共通の操作と見本。操作は全て画面の意図で送る。</summary>
    internal sealed class SaveLab
    {
        public const string Locked = "他のプロセスが使用中です";
        public const string Broken = "kind=synchro-kobo\nversion=1\nこわれた本文\n";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "kind=synchro-kobo\nversion=1\n別のこわれた本文\n";

        public const ScreenId Bench = ScreenId.Workbench;

        /// <summary>結果の画面から一覧へ戻るときにも保存するか。</summary>
        public const bool ResultBackSaves = true;

        private static readonly AutomationRules _rules = new AutomationConfig().ToRules();

        public SaveLab(ISaveStore store) : this(store, new AutomationConfig()) { }

        private SaveLab(ISaveStore store, AutomationConfig config) => Flow = new AutomationFlow(config, store);

        public AutomationFlow Flow { get; }

        public static int MaxFileBytes => AutomationProgress.MaxFileBytes;

        /// <summary>1 問目の正解。</summary>
        public static string Answer => PuzzleCatalog.Get(0).ReferenceSources[0];

        public ScreenId Screen => Flow.Screen;
        public string Current => Flow.Progress.Serialize(_rules);
        public bool Protected => Flow.SaveLoadFailed;
        public bool Failure => Flow.SaveWriteFailed;
        public bool CanStart => Flow.CanStart;
        public bool Unsaved => Flow.HasUnsavedWork;
        public bool Found => Flow.FoundProgress != null;
        public int Version => Flow.SaveConfirmVersion;
        public int Solved => Flow.Progress.ClearedCount;
        public string Message => Flow.SaveLoadFailed ? Flow.SaveLoadError : Flow.SaveWriteError;
        public string ConfirmBody => Texts.SaveConfirmBody(Flow);

        /// <summary>1 問目の下書きと、クリアの有無だけが違うセーブ。画面を通さずに作る。</summary>
        public static string Compose(bool solved, string draft)
        {
            var progress = new AutomationProgress();
            if (solved)
            {
                var trace = Run(0, new[] { Answer }, _rules);
                progress.Entries[0].RecordClear(new[] { Answer }, trace.Cycles, trace.TotalOps, trace.Stars);
            }

            progress.Entries[0].SetDraft(0, draft);
            return progress.Serialize(_rules);
        }

        public bool Start() => Flow.Dispatch(AutomationIntent.OpenSelect());
        public bool Open() => Flow.Dispatch(AutomationIntent.OpenPuzzle(0));
        public bool Edit(string draft) => Flow.Dispatch(AutomationIntent.EditSource(0, draft));

        /// <summary>正解を書いて最後まで実行し、結果の画面へ。</summary>
        public bool Solve() => Edit(Answer) && Flow.Dispatch(AutomationIntent.JumpToEnd());

        public bool Again() => Flow.Dispatch(AutomationIntent.RetryPuzzle());
        public bool Back() => Flow.Dispatch(AutomationIntent.BackToSelect());
        public bool ToTitle() => Flow.Dispatch(AutomationIntent.BackToTitle());
        public bool Retry() => Flow.Dispatch(AutomationIntent.RetrySave());
        public bool Reload() => Flow.Dispatch(AutomationIntent.RecoverReloadSave());
        public bool Reset() => Flow.Dispatch(AutomationIntent.RecoverResetSave());
        public bool Replace(int? version = null) => Flow.Dispatch(AutomationIntent.ReplaceSave(version ?? Version));
        public bool UseFound(int? version = null) => Flow.Dispatch(AutomationIntent.UseFoundSave(version ?? Version));
        public bool Cancel(int? version = null) => Flow.Dispatch(AutomationIntent.CancelSaveConfirm(version ?? Version));
        public bool HowTo() => Flow.Dispatch(AutomationIntent.OpenHowTo());

        /// <summary>確認画面の決定を受け付ける直前まで／受け付けるまで待つ。</summary>
        public void AlmostWait() => Flow.Update(0.0625f, 1f);

        public void Wait() { for (int i = 0; i < 8; i++) { Flow.Update(0.0625f, 1f); } }

        /// <summary>処理落ちした 1 フレーム。</summary>
        public void Hitch() => Flow.Update(10f, 1f);

        /// <summary>設定の上限いっぱいの下書きと最良の解が全問にあり、全ての文字を最も長い書き方にしたセーブ。</summary>
        public static string Widest(out Func<ISaveStore, SaveLab> open)
        {
            var config = new AutomationConfig { MaxCycles = 500, MaxInstructionsPerBot = 256, MaxSourceLength = AutomationConfig.MaxSourceLengthLimit };
            var rules = config.ToRules();
            var body = new StringBuilder(SaveLines.Header(GameInfo.SaveKind, GameInfo.SaveVersion, rules.Fingerprint()));
            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                var sources = PuzzleCatalog.Get(i).ReferenceSources
                    .Select(x => x + "\n#" + new string('あ', rules.MaxSourceLength - x.Length - 2)).ToArray();
                var trace = Run(i, sources, rules);
                var key = "p" + i.ToString(CultureInfo.InvariantCulture) + "_";
                body.Append(SaveLines.Line(key + "cleared", "1"));
                body.Append(SaveLines.Line(key + "cycles", SaveLines.Num(trace.Cycles)));
                body.Append(SaveLines.Line(key + "ops", SaveLines.Num(trace.TotalOps)));
                body.Append(SaveLines.Line(key + "stars", SaveLines.Num(trace.Stars)));
                for (int b = 0; b < sources.Length; b++)
                {
                    var bot = b.ToString(CultureInfo.InvariantCulture);
                    body.Append(SaveLines.Line(key + "draft_" + bot, Escape(new string('下', rules.MaxSourceLength))));
                    body.Append(SaveLines.Line(key + "best_" + bot, Escape(sources[b])));
                }
            }

            open = store => new SaveLab(store, config);
            return SaveLines.Sign(body.ToString()).Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        private static ExecutionTrace Run(int puzzle, string[] sources, AutomationRules rules) =>
            Simulator.Run(PuzzleCatalog.Get(puzzle), sources.Select((x, b) => ProgramParser.Parse(b, x, rules)).ToArray(), rules);

        private static string Escape(string source)
        {
            var text = new StringBuilder();
            foreach (var ch in source) { text.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture)); }
            return text.ToString();
        }
    }
}
