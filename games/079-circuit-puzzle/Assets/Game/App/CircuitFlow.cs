using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum SaveLoadState
    {
        Missing = 0,
        Loaded = 1,
        LoadFailed = 2,
    }

    /// <summary>
    /// 画面遷移・時刻付き意図の適用・トレース履歴カーソルの操作・進捗保存を統括する。
    /// UI のステップ実行は VM を直接動かさず、事前生成した履歴の上でカーソルを動かす。
    /// </summary>
    public sealed class CircuitFlow
    {
        public const int TicksPerSecond = 60;
        public const float FixedDelta = 1f / TicksPerSecond;

        private readonly ISaveStore _store;
        private readonly Queue<SoundCue> _sounds = new();
        private readonly List<Diagnostic> _diagnostics = new();
        private readonly List<CircuitIntent> _pendingIntents = new();

        private float _accumulator;
        private int _playbackTickCounter;

        public CircuitFlow(CircuitRules rules, PuzzleCatalog catalog, ISaveStore store)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            Progress = new CircuitProgress(catalog.Count);
            Screen = ScreenId.Title;
            ScreenVersion = 1;
            Notice = string.Empty;
            CurrentSource = string.Empty;

            LoadProgress();
        }

        public CircuitRules Rules { get; }
        public PuzzleCatalog Catalog { get; }
        public CircuitProgress Progress { get; private set; }
        public ScreenId Screen { get; private set; }
        public ScreenId HowToReturnScreen { get; private set; }
        public ScreenId HintReturnScreen { get; private set; }
        public int RevealedHintCount { get; private set; }
        public int ScreenVersion { get; private set; }
        public int CurrentPuzzleIndex { get; private set; }
        public int SelectedCaseIndex { get; private set; }
        public string CurrentSource { get; private set; }
        public string Notice { get; private set; }
        public bool HasSaveFailure { get; private set; }
        public SaveLoadState LoadState { get; private set; }

        public ChipProgram? ActiveProgram { get; private set; }
        public ExecutionTrace? ActiveTrace { get; private set; }
        public int TraceVersion { get; private set; }
        public int TraceCursor { get; private set; }
        public bool IsAutoPlaying { get; private set; }

        public VerificationResult? LastVerification { get; private set; }
        public bool LastPassed { get; private set; }

        public int DiagnosticCount => _diagnostics.Count;
        public Diagnostic GetDiagnostic(int index) => _diagnostics[index];

        public PuzzleSpec CurrentPuzzle => Catalog.GetPuzzle(CurrentPuzzleIndex);

        public MachineState CurrentTraceState =>
            ActiveTrace != null ? ActiveTrace.GetStateAt(TraceCursor) : default;

        public SoundCue DequeueSound() => _sounds.Count > 0 ? _sounds.Dequeue() : SoundCue.None;

        public void Enqueue(CircuitIntent intent)
        {
            _pendingIntents.Add(intent);
        }

        public void FlushIntents()
        {
            if (_pendingIntents.Count == 0)
            {
                return;
            }

            var batch = _pendingIntents.ToArray();
            _pendingIntents.Clear();
            var startVersion = ScreenVersion;

            for (int i = 0; i < batch.Length; i++)
            {
                // 画面が切り替わったフレームの残りの入力は捨てる
                if (ScreenVersion != startVersion)
                {
                    break;
                }

                Apply(batch[i]);
            }
        }

        public bool Apply(CircuitIntent intent)
        {
            switch (intent.Kind)
            {
                case IntentKind.OpenHowTo:
                    if (Screen != ScreenId.Title &&
                        Screen != ScreenId.Select &&
                        Screen != ScreenId.Bench &&
                        Screen != ScreenId.Trace)
                    {
                        return false;
                    }

                    if (Screen == ScreenId.Trace)
                    {
                        IsAutoPlaying = false;
                    }

                    HowToReturnScreen = Screen;
                    ChangeScreen(ScreenId.HowTo);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.CloseHowTo:
                    if (Screen != ScreenId.HowTo)
                    {
                        return false;
                    }

                    ChangeScreen(HowToReturnScreen);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.OpenHint:
                    if (Screen != ScreenId.Bench && Screen != ScreenId.Trace)
                    {
                        return false;
                    }

                    if (Screen == ScreenId.Trace)
                    {
                        IsAutoPlaying = false;
                    }

                    HintReturnScreen = Screen;
                    if (RevealedHintCount == 0 && CurrentPuzzle.HintCount > 0)
                    {
                        RevealedHintCount = 1;
                    }

                    ChangeScreen(ScreenId.Hint);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.RevealNextHint:
                    if (Screen != ScreenId.Hint)
                    {
                        return false;
                    }

                    if (RevealedHintCount >= CurrentPuzzle.HintCount)
                    {
                        return false;
                    }

                    RevealedHintCount++;
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.CloseHint:
                    if (Screen != ScreenId.Hint)
                    {
                        return false;
                    }

                    ChangeScreen(HintReturnScreen);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.StartSelect:
                    if (Screen != ScreenId.Title && Screen != ScreenId.HowTo)
                    {
                        return false;
                    }

                    if (LoadState == SaveLoadState.LoadFailed)
                    {
                        Notice = "先にセーブの再読み込み、または初期状態で開始（上書き許可）を選んでください。";
                        EnqueueSound(SoundCue.Error);
                        return false;
                    }

                    ChangeScreen(ScreenId.Select);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.BackToTitle:
                    if (Screen == ScreenId.Title)
                    {
                        return false;
                    }

                    if ((Screen == ScreenId.Bench || Screen == ScreenId.Trace) && LoadState != SaveLoadState.LoadFailed)
                    {
                        Progress.SetSource(CurrentPuzzleIndex, CurrentSource);
                        if (!TryPersist())
                        {
                            return false;
                        }
                    }

                    ClearTrace();
                    LastVerification = null;
                    ChangeScreen(ScreenId.Title);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.OpenPuzzle:
                    if (Screen != ScreenId.Select)
                    {
                        return false;
                    }

                    return TryOpenPuzzle(intent.IntArg);

                case IntentKind.EditSource:
                    if (Screen != ScreenId.Bench)
                    {
                        return false;
                    }

                    var nextText = intent.TextArg ?? string.Empty;
                    if (nextText.Length > Rules.MaxSourceLength)
                    {
                        Notice = $"原文は {Rules.MaxSourceLength} 文字以内にしてください。";
                        EnqueueSound(SoundCue.Error);
                        return false;
                    }

                    CurrentSource = nextText;
                    Progress.SetSource(CurrentPuzzleIndex, CurrentSource);
                    _diagnostics.Clear();
                    Notice = string.Empty;
                    return true;

                case IntentKind.SelectCase:
                    if (Screen != ScreenId.Bench && Screen != ScreenId.Trace)
                    {
                        return false;
                    }

                    if (intent.IntArg < 0 || intent.IntArg >= CurrentPuzzle.CaseCount)
                    {
                        return false;
                    }

                    SelectedCaseIndex = intent.IntArg;
                    if (Screen == ScreenId.Trace)
                    {
                        // ケース切替時は現在のプログラムで履歴を作り直す
                        if (!RebuildActiveTrace())
                        {
                            ChangeScreen(ScreenId.Bench);
                            return false;
                        }
                    }

                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.RunToggle:
                    if (Screen == ScreenId.Bench)
                    {
                        if (!EnterTraceMode())
                        {
                            return false;
                        }

                        IsAutoPlaying = true;
                        _playbackTickCounter = 0;
                        EnqueueSound(SoundCue.Click);
                        return true;
                    }

                    if (Screen == ScreenId.Trace)
                    {
                        if (!MatchesTraceVersion(intent.TraceVersion))
                        {
                            return false;
                        }

                        if (ActiveTrace != null && TraceCursor >= ActiveTrace.StepCount)
                        {
                            TraceCursor = 0;
                        }

                        IsAutoPlaying = !IsAutoPlaying;
                        _playbackTickCounter = 0;
                        EnqueueSound(SoundCue.Click);
                        return true;
                    }

                    return false;

                case IntentKind.StepForward:
                    if (Screen == ScreenId.Bench)
                    {
                        if (!EnterTraceMode())
                        {
                            return false;
                        }

                        return AdvanceCursorOne();
                    }

                    if (Screen == ScreenId.Trace)
                    {
                        if (!MatchesTraceVersion(intent.TraceVersion))
                        {
                            return false;
                        }

                        IsAutoPlaying = false;
                        return AdvanceCursorOne();
                    }

                    return false;

                case IntentKind.StepBackward:
                    if (Screen != ScreenId.Trace || !MatchesTraceVersion(intent.TraceVersion))
                    {
                        return false;
                    }

                    IsAutoPlaying = false;
                    if (TraceCursor <= 0)
                    {
                        return false;
                    }

                    TraceCursor--;
                    EnqueueSound(SoundCue.Step);
                    return true;

                case IntentKind.SeekTo:
                    if (Screen != ScreenId.Trace || ActiveTrace == null || !MatchesTraceVersion(intent.TraceVersion))
                    {
                        return false;
                    }

                    IsAutoPlaying = false;
                    var clamped = intent.IntArg < 0 ? 0 : (intent.IntArg > ActiveTrace.StepCount ? ActiveTrace.StepCount : intent.IntArg);
                    if (clamped == TraceCursor)
                    {
                        return false;
                    }

                    TraceCursor = clamped;
                    EnqueueSound(SoundCue.Step);
                    return true;

                case IntentKind.StopTrace:
                    if (Screen != ScreenId.Trace || !MatchesTraceVersion(intent.TraceVersion))
                    {
                        return false;
                    }

                    ClearTrace();
                    ChangeScreen(ScreenId.Bench);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.VerifyAll:
                    if (Screen != ScreenId.Bench && Screen != ScreenId.Trace)
                    {
                        return false;
                    }

                    return RunVerification();

                case IntentKind.RetryPuzzle:
                    if (Screen != ScreenId.Result)
                    {
                        return false;
                    }

                    ClearTrace();
                    ChangeScreen(ScreenId.Bench);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.NextPuzzle:
                    if (Screen != ScreenId.Result)
                    {
                        return false;
                    }

                    var nextIdx = CurrentPuzzleIndex + 1;
                    if (nextIdx < Catalog.Count && Progress.IsUnlocked(nextIdx))
                    {
                        return TryOpenPuzzle(nextIdx);
                    }

                    ClearTrace();
                    ChangeScreen(ScreenId.Select);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.BackToSelect:
                    if (Screen == ScreenId.Bench || Screen == ScreenId.Trace)
                    {
                        if (LoadState != SaveLoadState.LoadFailed)
                        {
                            Progress.SetSource(CurrentPuzzleIndex, CurrentSource);
                            if (!TryPersist())
                            {
                                return false;
                            }
                        }

                        ClearTrace();
                        ChangeScreen(ScreenId.Select);
                        EnqueueSound(SoundCue.Click);
                        return true;
                    }

                    if (Screen == ScreenId.Result || Screen == ScreenId.HowTo)
                    {
                        ClearTrace();
                        ChangeScreen(ScreenId.Select);
                        EnqueueSound(SoundCue.Click);
                        return true;
                    }

                    return false;

                case IntentKind.RetrySave:
                    if (!HasSaveFailure)
                    {
                        return false;
                    }

                    if (!TryPersist())
                    {
                        return false;
                    }

                    Notice = string.Empty;
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.ReloadSave:
                    if (Screen != ScreenId.Title || LoadState != SaveLoadState.LoadFailed)
                    {
                        return false;
                    }

                    LoadProgress();
                    EnqueueSound(LoadState == SaveLoadState.LoadFailed ? SoundCue.Error : SoundCue.Click);
                    return LoadState != SaveLoadState.LoadFailed;

                case IntentKind.AcknowledgeResetSave:
                    if (Screen != ScreenId.Title || LoadState != SaveLoadState.LoadFailed)
                    {
                        return false;
                    }

                    Progress = new CircuitProgress(Catalog.Count);
                    LoadState = SaveLoadState.Missing;
                    HasSaveFailure = false;
                    Notice = "初期状態で開始します。以後の進捗は保存されます。";
                    EnqueueSound(SoundCue.Click);
                    return true;

                default:
                    return false;
            }
        }

        public void Tick(float deltaSeconds)
        {
            FlushIntents();

            if (!float.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
            {
                return;
            }

            var capped = deltaSeconds > 0.25f ? 0.25f : deltaSeconds;
            _accumulator += capped;
            while (_accumulator >= FixedDelta)
            {
                _accumulator -= FixedDelta;
                StepFixedTick();
            }
        }

        public void StepFixedTick()
        {
            if (Screen != ScreenId.Trace || !IsAutoPlaying || ActiveTrace == null)
            {
                return;
            }

            _playbackTickCounter += Rules.PlaybackStepsPerSecond;
            if (_playbackTickCounter >= TicksPerSecond)
            {
                _playbackTickCounter -= TicksPerSecond;
                if (!AdvanceCursorOne())
                {
                    IsAutoPlaying = false;
                }
            }
        }

        public void OnFocusLost()
        {
            // 未処理の編集原文だけは確定し、実行・検証・画面遷移などの操作要求は破棄する
            if (_pendingIntents.Count > 0)
            {
                string? latestEdit = null;
                for (int i = 0; i < _pendingIntents.Count; i++)
                {
                    if (_pendingIntents[i].Kind == IntentKind.EditSource)
                    {
                        latestEdit = _pendingIntents[i].TextArg;
                    }
                }

                _pendingIntents.Clear();
                if (latestEdit != null && Screen == ScreenId.Bench)
                {
                    Apply(CircuitIntent.EditSource(latestEdit));
                }
            }

            IsAutoPlaying = false;
        }

        private bool TryOpenPuzzle(int puzzleIndex)
        {
            if (puzzleIndex < 0 || puzzleIndex >= Catalog.Count || !Progress.IsUnlocked(puzzleIndex))
            {
                Notice = "この問題はまだ解放されていません。";
                EnqueueSound(SoundCue.Error);
                return false;
            }

            CurrentPuzzleIndex = puzzleIndex;
            SelectedCaseIndex = 0;
            RevealedHintCount = 0;
            CurrentSource = Progress.Get(puzzleIndex).Source;
            _diagnostics.Clear();
            ClearTrace();
            LastVerification = null;
            Notice = string.Empty;
            ChangeScreen(ScreenId.Bench);
            EnqueueSound(SoundCue.Click);
            return true;
        }

        private bool EnterTraceMode()
        {
            if (!TryAssembleCurrent(out var program))
            {
                return false;
            }

            ActiveProgram = program;
            RebuildActiveTrace();
            ChangeScreen(ScreenId.Trace);
            return true;
        }

        private bool RebuildActiveTrace()
        {
            if (ActiveProgram == null)
            {
                return false;
            }

            ActiveTrace = TraceRecorder.Run(
                ActiveProgram,
                CurrentPuzzle.GetCase(SelectedCaseIndex),
                Rules.StepLimit);
            TraceVersion++;
            TraceCursor = 0;
            IsAutoPlaying = false;
            _playbackTickCounter = 0;
            return true;
        }

        private bool AdvanceCursorOne()
        {
            if (ActiveTrace == null)
            {
                return false;
            }

            if (TraceCursor >= ActiveTrace.StepCount)
            {
                IsAutoPlaying = false;
                return false;
            }

            var step = ActiveTrace.GetStep(TraceCursor);
            TraceCursor++;

            if (TraceCursor == ActiveTrace.StepCount)
            {
                IsAutoPlaying = false;
                EnqueueSound(ActiveTrace.Passed ? SoundCue.Pass : SoundCue.Fail);
            }
            else if (step.WroteOut)
            {
                EnqueueSound(SoundCue.Output);
            }
            else
            {
                EnqueueSound(SoundCue.Step);
            }

            return true;
        }

        private bool RunVerification()
        {
            if (!TryAssembleCurrent(out var program))
            {
                return false;
            }

            var result = Verifier.VerifyAll(program!, CurrentPuzzle, Rules.StepLimit);
            LastVerification = result;
            LastPassed = result.AllPassed;
            Progress.SetSource(CurrentPuzzleIndex, CurrentSource);

            if (result.AllPassed)
            {
                Progress.RecordPass(CurrentPuzzleIndex, CurrentSource, result.TotalCycles, result.InstructionCount);
                TryPersist();
                EnqueueSound(SoundCue.Pass);
            }
            else
            {
                TryPersist();
                EnqueueSound(SoundCue.Fail);
            }

            ClearTrace();
            ChangeScreen(ScreenId.Result);
            return true;
        }

        private bool TryAssembleCurrent(out ChipProgram? program)
        {
            _diagnostics.Clear();
            var assembled = Assembler.Assemble(CurrentSource, Rules.MaxInstructions, Rules.MaxSourceLength);
            if (!assembled.IsSuccess || assembled.Program == null)
            {
                for (int i = 0; i < assembled.DiagnosticCount; i++)
                {
                    _diagnostics.Add(assembled.GetDiagnostic(i));
                }

                Notice = _diagnostics.Count > 0
                    ? Texts.FormatDiagnostic(_diagnostics[0])
                    : "アセンブルに失敗しました。";
                EnqueueSound(SoundCue.Error);
                program = null;
                return false;
            }

            Notice = string.Empty;
            program = assembled.Program;
            return true;
        }

        private void ClearTrace()
        {
            ActiveProgram = null;
            ActiveTrace = null;
            TraceVersion++;
            TraceCursor = 0;
            IsAutoPlaying = false;
            _playbackTickCounter = 0;
        }

        private bool MatchesTraceVersion(int version) => version < 0 || version == TraceVersion;

        private void ChangeScreen(ScreenId next)
        {
            Screen = next;
            ScreenVersion++;
        }

        private void EnqueueSound(SoundCue cue)
        {
            if (cue != SoundCue.None)
            {
                _sounds.Enqueue(cue);
            }
        }

        private void LoadProgress()
        {
            var status = _store.TryRead(out var content, out var failure);
            if (status == SaveReadStatus.Missing)
            {
                LoadState = SaveLoadState.Missing;
                HasSaveFailure = false;
                Notice = string.Empty;
                return;
            }

            if (status != SaveReadStatus.Loaded)
            {
                LoadState = SaveLoadState.LoadFailed;
                Notice = $"セーブを読めませんでした（{failure}）。既存ファイル保護のため保存を停止しています。";
                return;
            }

            if (ProgressCodec.TryDecode(content, Rules, Catalog, out var decoded, out var error) && decoded != null)
            {
                Progress = decoded;
                LoadState = SaveLoadState.Loaded;
                HasSaveFailure = false;
                Notice = string.Empty;
            }
            else
            {
                LoadState = SaveLoadState.LoadFailed;
                Notice = $"セーブが破損または設定不一致のため読み込めませんでした（{error?.Message}）。既存ファイル保護のため保存を停止しています。";
            }
        }

        private bool TryPersist()
        {
            if (LoadState == SaveLoadState.LoadFailed)
            {
                HasSaveFailure = true;
                Notice = "読み込みに失敗したセーブを保護しているため保存できません。タイトルで再読み込みまたは初期化を行ってください。";
                EnqueueSound(SoundCue.Error);
                return false;
            }

            var encoded = ProgressCodec.Encode(Progress, Rules, Catalog);
            if (_store.TryWrite(encoded, out var failure))
            {
                LoadState = SaveLoadState.Loaded;
                HasSaveFailure = false;
                return true;
            }

            HasSaveFailure = true;
            Notice = $"セーブの保存に失敗しました（{failure}）。再保存を試してください。";
            EnqueueSound(SoundCue.Error);
            return false;
        }
    }
}
