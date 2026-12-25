using System;
using System.Globalization;
using System.Text;
using Game.Core;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで共通の操作と見本。操作は全て画面の意図で送る。</summary>
    internal sealed class SaveLab
    {
        public const string Locked = "他のプロセスが使用中です";
        public const string Broken = "kind=circuit-puzzle-save\nversion=1\nこわれた本文\n";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "kind=circuit-puzzle-save\nversion=1\n別のこわれた本文\n";

        public const ScreenId Bench = ScreenId.Bench;

        /// <summary>結果の画面から一覧へ戻るときに保存するか（この作品は検証の時に済ませている）。</summary>
        public const bool ResultBackSaves = false;

        private static readonly CircuitRules _rules = new CircuitConfig().ToRules();
        private static readonly PuzzleCatalog _catalog = PuzzleCatalog.CreateDefault();

        public SaveLab(ISaveStore store) => Flow = new CircuitFlow(_rules, _catalog, store);

        public CircuitFlow Flow { get; }

        public static int MaxFileBytes => ProgressCodec.MaxFileBytes;

        /// <summary>1 問目の正解。</summary>
        public static string Answer => _catalog.GetPuzzle(0).ReferenceSource;

        public ScreenId Screen => Flow.Screen;
        public string Current => ProgressCodec.Encode(Flow.Progress, _rules, _catalog);
        public bool Protected => Flow.LoadState == SaveLoadState.LoadFailed;
        public bool Failure => Flow.HasSaveFailure;
        public bool CanStart => Flow.CanStart;
        public bool Unsaved => Flow.HasUnsavedWork;
        public bool Found => Flow.FoundProgress != null;
        public int Version => Flow.SaveConfirmVersion;
        public int Solved => Flow.Progress.SolvedCount;
        public string Message => Flow.Notice;
        public string ConfirmBody => Texts.SaveConfirmBody(Flow);

        /// <summary>1 問目の下書きと、クリアの有無だけが違うセーブ。画面を通さずに作る。</summary>
        public static string Compose(bool solved, string draft)
        {
            var progress = new CircuitProgress(_catalog.Count);
            if (solved)
            {
                var program = Assembler.Assemble(Answer, _rules.MaxInstructions, _rules.MaxSourceLength).Program!;
                var result = Verifier.VerifyAll(program, _catalog.GetPuzzle(0), _rules.StepLimit);
                progress.RecordPass(0, Answer, result.TotalCycles, result.InstructionCount);
            }

            progress.SetSource(0, draft);
            return ProgressCodec.Encode(progress, _rules, _catalog);
        }

        public bool Start() => Flow.Apply(CircuitIntent.StartSelect());
        public bool Open() => Flow.Apply(CircuitIntent.OpenPuzzle(0));
        public bool Edit(string draft) => Flow.Apply(CircuitIntent.EditSource(draft));

        /// <summary>正解を書いて検証し、結果の画面へ。</summary>
        public bool Solve() => Edit(Answer) && Flow.Apply(CircuitIntent.VerifyAll());

        public bool Again() => Flow.Apply(CircuitIntent.RetryPuzzle());
        public bool Back() => Flow.Apply(CircuitIntent.BackToSelect());
        public bool ToTitle() => Flow.Apply(CircuitIntent.BackToTitle());
        public bool Retry() => Flow.Apply(CircuitIntent.RetrySave());
        public bool Reload() => Flow.Apply(CircuitIntent.ReloadSave());
        public bool Reset() => Flow.Apply(CircuitIntent.AcknowledgeResetSave());
        public bool Replace(int? version = null) => Flow.Apply(CircuitIntent.ReplaceSave(version ?? Version));
        public bool UseFound(int? version = null) => Flow.Apply(CircuitIntent.UseFoundSave(version ?? Version));
        public bool Cancel(int? version = null) => Flow.Apply(CircuitIntent.CancelSaveConfirm(version ?? Version));
        public bool HowTo() => Flow.Apply(CircuitIntent.OpenHowTo());

        /// <summary>確認画面の決定を受け付ける直前まで／受け付けるまで待つ。</summary>
        public void AlmostWait() { for (int i = 1; i < CircuitFlow.SaveConfirmWaitTicks; i++) { Flow.StepFixedTick(); } }

        public void Wait() { AlmostWait(); Flow.StepFixedTick(); }

        /// <summary>処理落ちした 1 フレーム。</summary>
        public void Hitch() => Flow.Tick(10f);

        /// <summary>設定の上限いっぱいの下書きと最良の解が全問にあり、全ての文字を最も長い書き方にしたセーブ。</summary>
        public static string Widest(out Func<ISaveStore, SaveLab> open)
        {
            var rules = new CircuitConfig { StepLimit = CircuitConfig.MaxStepLimit, MaxInstructions = CircuitConfig.MaxInstructionLimit, MaxSourceLength = CircuitConfig.MaxSourceLengthLimit }.ToRules();
            var body = new StringBuilder(SaveLines.Header(ProgressCodec.SaveKind, ProgressCodec.SaveVersion, rules.ComputeFingerprint(_catalog)));
            for (int i = 0; i < _catalog.Count; i++)
            {
                var source = _catalog.GetPuzzle(i).ReferenceSource + "\n#";
                source += new string('z', rules.MaxSourceLength - source.Length);
                var program = Assembler.Assemble(source, rules.MaxInstructions, rules.MaxSourceLength).Program!;
                var result = Verifier.VerifyAll(program, _catalog.GetPuzzle(i), rules.StepLimit);
                var key = "p" + i.ToString(CultureInfo.InvariantCulture);
                body.Append(SaveLines.Line(key + ".src", Escape(new string('下', rules.MaxSourceLength))));
                body.Append(SaveLines.Line(key + ".solved", "1"));
                body.Append(SaveLines.Line(key + ".best_src", Escape(source)));
                body.Append(SaveLines.Line(key + ".cycles", SaveLines.Num(result.TotalCycles)));
                body.Append(SaveLines.Line(key + ".size", SaveLines.Num(result.InstructionCount)));
            }

            open = store => new SaveLab(store, rules);
            return SaveLines.Sign(body.ToString()).Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        private SaveLab(ISaveStore store, CircuitRules rules) => Flow = new CircuitFlow(rules, _catalog, store);

        private static string Escape(string source)
        {
            var text = new StringBuilder();
            foreach (var ch in source) { text.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture)); }
            return text.ToString();
        }
    }
}
