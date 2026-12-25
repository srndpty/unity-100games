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

        /// <summary>確認画面を開いてから、上書き・読み込みの決定を受け付けるまで（0.5 秒）。やめるはすぐ効く。</summary>
        public const int SaveConfirmWaitTicks = 30;

        private readonly SnapshotSave<CircuitProgress> _save;
        private readonly Queue<SoundCue> _sounds = new();
        private readonly List<Diagnostic> _diagnostics = new();
        private readonly List<CircuitIntent> _pendingIntents = new();

        private float _accumulator;
        private int _playbackTickCounter;

        /// <summary>最後に読んだ・保存した進行。今の進行と違えば、読み直しで失うものがある。</summary>
        private CircuitProgress _savedProgress;

        private OverwriteTicket? _ticket;
        private ScreenId _saveConfirmReturnScreen;
        private int _saveConfirmWait;

        public CircuitFlow(CircuitRules rules, PuzzleCatalog catalog, ISaveStore store)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Progress = new CircuitProgress(catalog.Count);
            _savedProgress = Progress.Clone();
            Screen = ScreenId.Title;
            ScreenVersion = 1;
            Notice = string.Empty;
            CurrentSource = string.Empty;

            _save = new SnapshotSave<CircuitProgress>(store ?? throw new ArgumentNullException(nameof(store)), Decode);
            if (_save.Existing == ExistingSave.Valid && _save.TryTake(out var stored))
            {
                Progress = stored;
                _savedProgress = Progress.Clone();
            }

            Notice = DescribeProtection();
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

        /// <summary>LoadFailed は「既存のセーブを守っていて、保存を止めている」。遊んでいる途中で別のセーブが見つかったときも含む。</summary>
        public SaveLoadState LoadState =>
            _save.IsProtected ? SaveLoadState.LoadFailed
            : _save.Existing == ExistingSave.Valid ? SaveLoadState.Loaded
            : SaveLoadState.Missing;

        /// <summary>まだ保存していない編集・クリアがある。</summary>
        public bool HasUnsavedWork => !SameProgress(Progress, _savedProgress);

        /// <summary>問題一覧へ進めるか。起動時に読めなければ止めるが、遊んだ後に見つかったセーブでは、今の進行を続けられる。</summary>
        public bool CanStart => LoadState != SaveLoadState.LoadFailed || HasUnsavedWork;

        /// <summary>今の進行とは別に見つかったセーブの中身（案内用）。</summary>
        public CircuitProgress? FoundProgress => _save.Found ? _save.Stored : null;

        public ExistingSave ExistingSave => _save.Existing;
        public string ExistingReason => _save.ExistingReason;

        /// <summary>確認を開くたびに進む。描いた版と違う操作は受け付けない。</summary>
        public int SaveConfirmVersion { get; private set; }

        /// <summary>上書き・読み込みの決定を受け付けるか（開いた入力の連打・長押しで決まらないよう、少し待つ）。</summary>
        public bool CanDecideSave => Screen == ScreenId.SaveConfirm && _saveConfirmWait == 0;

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

                    if (!CanStart)
                    {
                        Notice = DescribeProtection() + "先に、再読み込みか作り直しを選んでください。";
                        EnqueueSound(SoundCue.Error);
                        return false;
                    }

                    ChangeScreen(ScreenId.Select);
                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.BackToTitle:
                    if (Screen == ScreenId.Title || Screen == ScreenId.SaveConfirm)
                    {
                        return false;
                    }

                    if (Screen == ScreenId.Bench || Screen == ScreenId.Trace)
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
                        Progress.SetSource(CurrentPuzzleIndex, CurrentSource);
                        if (!TryPersist())
                        {
                            return false;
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
                    if (!HasSaveFailure || Screen == ScreenId.SaveConfirm)
                    {
                        return false;
                    }

                    if (!TryPersist())
                    {
                        // 守っているセーブを捨ててよいかは、いま読んだ相手に固定して確かめる
                        return _save.CanAskOverwrite && OpenSaveConfirm();
                    }

                    EnqueueSound(SoundCue.Click);
                    return true;

                case IntentKind.ReloadSave:
                    return RecoverSave(replace: false);

                case IntentKind.AcknowledgeResetSave:
                    return RecoverSave(replace: true);

                case IntentKind.ReplaceSave:
                    return CanDecideSave && intent.IntArg == SaveConfirmVersion && ReplaceSave();

                case IntentKind.UseFoundSave:
                    return CanDecideSave && intent.IntArg == SaveConfirmVersion && FoundProgress != null && UseFoundSave();

                case IntentKind.CancelSaveConfirm:
                    if (Screen != ScreenId.SaveConfirm || intent.IntArg != SaveConfirmVersion)
                    {
                        return false;
                    }

                    CancelSaveConfirm();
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
            if (Screen == ScreenId.SaveConfirm && _saveConfirmWait > 0)
            {
                _saveConfirmWait--;
            }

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
            if (Screen == ScreenId.SaveConfirm)
            {
                CancelSaveConfirm();
            }
        }

        private bool Decode(string content, out CircuitProgress value, out string reason)
        {
            var ok = ProgressCodec.TryDecode(content, Rules, Catalog, out var decoded, out var error);
            value = decoded!;
            reason = error?.Message ?? string.Empty;
            return ok;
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
                EnqueueSound(SoundCue.Pass);
            }
            else
            {
                EnqueueSound(SoundCue.Fail);
            }

            // 判定と画面は保存の成否に依らない。保存領域が例外を投げても、結果の画面からやり直せる
            ClearTrace();
            ChangeScreen(ScreenId.Result);
            TryPersist();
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

        /// <summary>タイトルで、守っているセーブを読み直す。作り直しを選んだときも、必ずここを通ってから確かめる。</summary>
        private bool RecoverSave(bool replace)
        {
            if (Screen != ScreenId.Title || LoadState != SaveLoadState.LoadFailed)
            {
                return false;
            }

            Notice = "セーブを読み直せませんでした。既存ファイル保護のため保存を停止しています。";
            _save.Reload();
            Notice = DescribeProtection();

            // 今の進行に失うものがなければ、読めたセーブをそのまま使う
            if (_save.Found && !HasUnsavedWork)
            {
                return TakeStored();
            }

            if (_save.Found || (replace && _save.CanAskOverwrite))
            {
                return OpenSaveConfirm();
            }

            if (_save.IsProtected)
            {
                EnqueueSound(SoundCue.Error);
                return false;
            }

            Notice = "見つかっていたセーブが無くなりました。今の進行を保存できます。";
            EnqueueSound(SoundCue.Click);
            return true;
        }

        private bool TakeStored()
        {
            if (!_save.TryTake(out var stored))
            {
                Notice = DescribeProtection();
                EnqueueSound(SoundCue.Error);
                return false;
            }

            Adopt(stored);
            return true;
        }

        private void Adopt(CircuitProgress stored)
        {
            Progress = stored;
            _savedProgress = Progress.Clone();
            HasSaveFailure = false;
            Notice = string.Empty;
            EnqueueSound(SoundCue.Click);
        }

        /// <summary>確かめる相手を、いま読んだセーブに固定して画面を開く。</summary>
        private bool OpenSaveConfirm()
        {
            _ticket = _save.AskOverwrite();
            if (_ticket == null)
            {
                return false;
            }

            _saveConfirmReturnScreen = Screen;
            _saveConfirmWait = SaveConfirmWaitTicks;
            SaveConfirmVersion++;
            IsAutoPlaying = false;
            ChangeScreen(ScreenId.SaveConfirm);
            EnqueueSound(SoundCue.Click);
            return true;
        }

        /// <summary>確認を閉じる。許可（券）はここで手放すので、次の操作へ持ち越さない。</summary>
        private OverwriteTicket? CloseSaveConfirm()
        {
            var ticket = _ticket;
            _ticket = null;
            ChangeScreen(_saveConfirmReturnScreen);
            return ticket;
        }

        private void CancelSaveConfirm()
        {
            CloseSaveConfirm();
            _save.CancelOverwrite();
        }

        private bool ReplaceSave()
        {
            var ticket = CloseSaveConfirm();
            if (ticket == null)
            {
                return false;
            }

            var encoded = BeginWrite();
            if (!FinishWrite(_save.WriteConfirmed(ticket, encoded)))
            {
                return false;
            }

            Notice = "セーブを作り直しました。以後の進捗は保存されます。";
            EnqueueSound(SoundCue.Click);
            return true;
        }

        private bool UseFoundSave()
        {
            var ticket = CloseSaveConfirm();
            if (ticket == null)
            {
                return false;
            }

            Notice = "セーブを読み直せませんでした。今の進行はそのまま残しています。";
            if (!_save.TryTakeConfirmed(ticket, out var stored))
            {
                Notice = "確かめている間に、既存のセーブが変わりました。今の進行はそのまま残しています。" + DescribeProtection();
                EnqueueSound(SoundCue.Error);
                return false;
            }

            Adopt(stored);

            // 前の進行で開いていた問題を残さない
            ClearTrace();
            LastVerification = null;
            LastPassed = false;
            _diagnostics.Clear();
            CurrentPuzzleIndex = 0;
            SelectedCaseIndex = 0;
            RevealedHintCount = 0;
            CurrentSource = string.Empty;
            if (Screen != ScreenId.Title)
            {
                ChangeScreen(ScreenId.Title);
            }

            Notice = "見つかったセーブを読み込みました。";
            return true;
        }

        private bool TryPersist()
        {
            var before = HasSaveFailure ? string.Empty : Notice;
            var encoded = BeginWrite();
            if (!FinishWrite(_save.Write(encoded)))
            {
                return false;
            }

            Notice = before;
            return true;
        }

        /// <summary>保存領域が例外を投げても「保存できていない」と分かるよう、書く前に印と案内を立てる。</summary>
        private string BeginWrite()
        {
            HasSaveFailure = true;
            Notice = "セーブの保存を終えられませんでした。再保存を試してください。";
            return ProgressCodec.Encode(Progress, Rules, Catalog);
        }

        private bool FinishWrite(SaveWriteResult result)
        {
            if (result.Saved)
            {
                _savedProgress = Progress.Clone();
                HasSaveFailure = false;
                return true;
            }

            Notice = result.Status == SaveWriteStatus.Failed
                ? $"セーブの保存に失敗しました（{Texts.Shorten(result.Reason)}）。再保存を試してください。"
                : _save.IsProtected ? DescribeProtection()
                : $"保存していません（{Texts.Shorten(result.Reason)}）。再保存を試してください。";
            EnqueueSound(SoundCue.Error);
            return false;
        }

        private string DescribeProtection()
        {
            if (!_save.IsProtected)
            {
                return string.Empty;
            }

            const string Stopped = "既存ファイル保護のため保存を停止しています。";
            if (_save.Found)
            {
                return "今の進行とは別のセーブが見つかりました。" + Stopped;
            }

            var reason = Texts.Shorten(_save.ExistingReason);
            switch (_save.Existing)
            {
                case ExistingSave.Rejected:
                    return $"セーブが破損または設定不一致のため読み込めませんでした（{reason}）。" + Stopped;
                case ExistingSave.Vanished:
                    return reason + "。" + Stopped;
                default:
                    return $"セーブを読めませんでした（{reason}）。" + Stopped;
            }
        }

        private static bool SameProgress(CircuitProgress a, CircuitProgress b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                var x = a.Get(i);
                var y = b.Get(i);
                if (x.Solved != y.Solved || x.BestCycles != y.BestCycles || x.BestSize != y.BestSize ||
                    !string.Equals(x.Source, y.Source, StringComparison.Ordinal) ||
                    !string.Equals(x.BestSource, y.BestSource, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
