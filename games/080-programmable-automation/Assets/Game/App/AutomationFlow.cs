using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面遷移・命令編集・トレース再生・進捗保存を統括するユースケース層。</summary>
    public sealed class AutomationFlow
    {
        /// <summary>確認画面を開いてから、上書き・読み込みの決定を受け付けるまで。やめるはすぐ効く。</summary>
        public const float SaveConfirmWaitSeconds = 0.5f;

        private readonly SnapshotSave<AutomationProgress> _save;
        private readonly List<ParseDiagnostic> _diagnostics = new();
        private string[] _workingSources = Array.Empty<string>();
        private float _playAccumulator;
        private int _pendingInsertedCursor = -1;

        /// <summary>最後に読んだ・保存した進行。今の進行と違えば、読み直しで失うものがある。</summary>
        private AutomationProgress _savedProgress = new();

        private OverwriteTicket? _ticket;
        private ScreenId _saveConfirmReturnScreen;
        private float _saveConfirmWait;

        public AutomationFlow(AutomationConfig config, ISaveStore store)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (store == null) { throw new ArgumentNullException(nameof(store)); }

            Rules = config.ToRules();
            Progress = new AutomationProgress();
            Screen = ScreenId.Title;
            ReturnScreen = ScreenId.Title;
            CurrentPuzzleIndex = 0;
            SelectedBotIndex = 0;
            SpeedMultiplier = 1;
            RevealedHintCount = 0;

            _save = new SnapshotSave<AutomationProgress>(store, Decode);
            if (_save.Existing == ExistingSave.Valid) { TakeStored(); }
            SaveLoadError = DescribeProtection();
        }

        public AutomationRules Rules { get; }
        public AutomationProgress Progress { get; private set; }
        public ScreenId Screen { get; private set; }
        public ScreenId ReturnScreen { get; private set; }
        public int CurrentPuzzleIndex { get; private set; }
        public int SelectedBotIndex { get; private set; }
        public int SpeedMultiplier { get; private set; }
        public int RevealedHintCount { get; private set; }

        /// <summary>既存のセーブを守っていて、保存を止めている。遊んでいる途中で別のセーブが見つかったときも含む。</summary>
        public bool SaveLoadFailed => _save.IsProtected;

        /// <summary>まだ保存していない編集・クリアがある。</summary>
        public bool HasUnsavedWork => !Progress.SameAs(_savedProgress);

        /// <summary>問題一覧へ進めるか。起動時に読めなければ止めるが、遊んだ後に見つかったセーブでは、今の進行を続けられる。</summary>
        public bool CanStart => !SaveLoadFailed || HasUnsavedWork;

        /// <summary>今の進行とは別に見つかったセーブの中身（案内用）。</summary>
        public AutomationProgress? FoundProgress => _save.Found ? _save.Stored : null;

        public ExistingSave ExistingSave => _save.Existing;
        public string ExistingReason => _save.ExistingReason;

        /// <summary>確認を開くたびに進む。描いた版と違う操作は受け付けない。</summary>
        public int SaveConfirmVersion { get; private set; }

        /// <summary>上書き・読み込みの決定を受け付けるか（開いた入力の連打・長押しで決まらないよう、少し待つ）。</summary>
        public bool CanDecideSave => Screen == ScreenId.SaveConfirm && _saveConfirmWait <= 0f;

        public string SaveLoadError { get; private set; } = "";
        public bool SaveWriteFailed { get; private set; }
        public string SaveWriteError { get; private set; } = "";

        public ExecutionTrace? ActiveTrace { get; private set; }
        public int TraceCursor { get; private set; }
        public bool IsPlaying { get; private set; }
        public ExecutionTrace? LastClearedTrace { get; private set; }
        public IReadOnlyList<ParseDiagnostic> Diagnostics => _diagnostics;

        public int ConsumeInsertedCursor()
        {
            int pos = _pendingInsertedCursor;
            _pendingInsertedCursor = -1;
            return pos;
        }

        public void OnFocusLost()
        {
            IsPlaying = false;
            if (Screen == ScreenId.SaveConfirm) { CancelSaveConfirm(); }
        }

        public PuzzleSpec CurrentPuzzle => PuzzleCatalog.Get(CurrentPuzzleIndex);

        public IReadOnlyList<string> WorkingSources => _workingSources;

        public CycleFrame? CurrentFrame =>
            ActiveTrace != null && TraceCursor >= 0 && TraceCursor < ActiveTrace.Frames.Count
                ? ActiveTrace.Frames[TraceCursor]
                : null;

        public bool IsAtFailureFrame =>
            ActiveTrace != null &&
            !ActiveTrace.Succeeded &&
            ActiveTrace.Failure != null &&
            TraceCursor == ActiveTrace.Frames.Count - 1;

        public bool Dispatch(AutomationIntent intent)
        {
            switch (intent.Kind)
            {
                case IntentKind.RecoverResetSave:
                    return RecoverSave(replace: true);
                case IntentKind.RecoverReloadSave:
                    return RecoverSave(replace: false);
                case IntentKind.RetrySave:
                    if (Screen == ScreenId.SaveConfirm || !SaveWriteFailed) { return false; }

                    // 守っているセーブを捨ててよいかは、いま読んだ相手に固定して確かめる
                    return TryPersist() || (_save.CanAskOverwrite && OpenSaveConfirm());
                case IntentKind.ReplaceSave:
                    return CanDecideSave && intent.IntArg == SaveConfirmVersion && ReplaceSave();
                case IntentKind.UseFoundSave:
                    return CanDecideSave && intent.IntArg == SaveConfirmVersion && FoundProgress != null && UseFoundSave();
                case IntentKind.CancelSaveConfirm:
                    if (Screen != ScreenId.SaveConfirm || intent.IntArg != SaveConfirmVersion) { return false; }
                    CancelSaveConfirm();
                    return true;
                case IntentKind.OpenSelect:
                    if (Screen != ScreenId.Title || !CanStart) { return false; }
                    Screen = ScreenId.Select;
                    return true;
                case IntentKind.BackToTitle:
                    if (Screen == ScreenId.HowTo || Screen == ScreenId.Hint || Screen == ScreenId.SaveConfirm) { return false; }
                    StopTraceInternal();
                    Screen = ScreenId.Title;
                    return true;
                case IntentKind.OpenHowTo:
                    if (Screen == ScreenId.HowTo || Screen == ScreenId.Hint || Screen == ScreenId.SaveConfirm) { return false; }
                    if (Screen == ScreenId.Title && !CanStart) { return false; }
                    ReturnScreen = Screen;
                    IsPlaying = false;
                    Screen = ScreenId.HowTo;
                    return true;
                case IntentKind.OpenHint:
                    if (Screen != ScreenId.Workbench) { return false; }
                    ReturnScreen = Screen;
                    IsPlaying = false;
                    if (RevealedHintCount == 0) { RevealedHintCount = 1; }
                    Screen = ScreenId.Hint;
                    return true;
                case IntentKind.RevealNextHint:
                    if (Screen != ScreenId.Hint) { return false; }
                    if (RevealedHintCount >= CurrentPuzzle.Hints.Count) { return false; }
                    RevealedHintCount++;
                    return true;
                case IntentKind.CloseModal:
                    if (Screen != ScreenId.HowTo && Screen != ScreenId.Hint) { return false; }
                    Screen = ReturnScreen;
                    return true;
                case IntentKind.OpenPuzzle:
                    if (Screen != ScreenId.Select) { return false; }
                    return OpenPuzzleInternal(intent.IntArg);
                case IntentKind.SelectBot:
                    if (Screen != ScreenId.Workbench) { return false; }
                    if (intent.IntArg < 0 || intent.IntArg >= CurrentPuzzle.Actuators.Count) { return false; }
                    SelectedBotIndex = intent.IntArg;
                    return true;
                case IntentKind.EditSource:
                    return HandleEditSource(intent.IntArg, intent.TextArg);
                case IntentKind.AppendOp:
                    return HandleAppendOp(intent.IntArg, intent.OpArg, intent.CursorStart, intent.CursorEnd);
                case IntentKind.ClearSource:
                    return HandleEditSource(intent.IntArg, "");
                case IntentKind.LoadBestSource:
                    return HandleLoadBestSource();
                case IntentKind.RunAuto:
                    return HandleRunAuto();
                case IntentKind.TogglePlay:
                    return HandleTogglePlay();
                case IntentKind.StepForward:
                    return HandleStepForward();
                case IntentKind.StepBackward:
                    return HandleStepBackward();
                case IntentKind.SeekTo:
                    return HandleSeekTo(intent.IntArg);
                case IntentKind.JumpToEnd:
                    return HandleJumpToEnd();
                case IntentKind.StopTrace:
                    if (Screen != ScreenId.Workbench || ActiveTrace == null) { return false; }
                    StopTraceInternal();
                    return true;
                case IntentKind.CycleSpeed:
                    if (Screen != ScreenId.Workbench) { return false; }
                    SpeedMultiplier = SpeedMultiplier == 1 ? 2 : SpeedMultiplier == 2 ? 4 : 1;
                    return true;
                case IntentKind.RetryPuzzle:
                    if (Screen != ScreenId.Result) { return false; }
                    StopTraceInternal();
                    Screen = ScreenId.Workbench;
                    return true;
                case IntentKind.NextPuzzle:
                    if (Screen != ScreenId.Result) { return false; }
                    int next = CurrentPuzzleIndex + 1;
                    if (next >= PuzzleCatalog.Count || !Progress.IsUnlocked(next)) { return false; }
                    return OpenPuzzleInternal(next);
                case IntentKind.BackToSelect:
                    if (Screen != ScreenId.Workbench && Screen != ScreenId.Result) { return false; }
                    if (!TryPersist()) { return false; }
                    StopTraceInternal();
                    Screen = ScreenId.Select;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>自動再生を進める。フレームが進んだ・確認の決定を受け付けるようになったら true を返す。</summary>
        public bool Update(float deltaSeconds, float baseStepsPerSecond)
        {
            if (Screen == ScreenId.SaveConfirm && _saveConfirmWait > 0f && float.IsFinite(deltaSeconds) && deltaSeconds > 0f)
            {
                // 処理落ちした 1 フレームだけで待ちが終わらないようにする
                _saveConfirmWait -= Math.Min(deltaSeconds, 0.1f);
                return CanDecideSave;
            }

            if (Screen != ScreenId.Workbench || !IsPlaying || ActiveTrace == null)
            {
                return false;
            }

            if (!float.IsFinite(deltaSeconds) || !float.IsFinite(baseStepsPerSecond) || deltaSeconds <= 0f || baseStepsPerSecond <= 0f)
            {
                return false;
            }

            _playAccumulator += deltaSeconds * baseStepsPerSecond * SpeedMultiplier;
            bool advanced = false;

            while (_playAccumulator >= 1f && IsPlaying && ActiveTrace != null)
            {
                _playAccumulator -= 1f;
                if (TraceCursor < ActiveTrace.Frames.Count - 1)
                {
                    TraceCursor++;
                    advanced = true;
                }

                if (TraceCursor >= ActiveTrace.Frames.Count - 1)
                {
                    OnReachedTraceEnd();
                    break;
                }
            }

            return advanced;
        }

        private bool Decode(string content, out AutomationProgress value, out string reason)
        {
            var ok = AutomationProgress.TryDeserialize(content, Rules, out value, out var error);
            reason = error?.Message ?? "";
            return ok;
        }

        /// <summary>タイトルで、守っているセーブを読み直す。作り直しを選んだときも、必ずここを通ってから確かめる。</summary>
        private bool RecoverSave(bool replace)
        {
            if (Screen != ScreenId.Title || !SaveLoadFailed) { return false; }
            SaveLoadError = "セーブデータを読み直せませんでした。既存のファイルを守るため、保存を止めています。";
            _save.Reload();
            SaveLoadError = DescribeProtection();

            // 今の進行に失うものがなければ、読めたセーブをそのまま使う
            if (_save.Found && !HasUnsavedWork) { return TakeStored(); }
            if (_save.Found || (replace && _save.CanAskOverwrite)) { return OpenSaveConfirm(); }

            if (SaveLoadFailed)
            {
                if (SaveWriteFailed) { SaveWriteError = SaveLoadError; }
                return false;
            }

            SaveWriteError = "見つかっていたセーブが無くなりました。今の進行を保存できます。";
            return true;
        }

        private bool TakeStored()
        {
            if (!_save.TryTake(out var stored))
            {
                SaveLoadError = DescribeProtection();
                return false;
            }

            Adopt(stored);
            return true;
        }

        private void Adopt(AutomationProgress stored)
        {
            Progress = stored;
            MarkSaved();
        }

        private void MarkSaved()
        {
            _savedProgress = Progress.Clone();
            SaveLoadError = "";
            SaveWriteFailed = false;
            SaveWriteError = "";
        }

        /// <summary>確かめる相手を、いま読んだセーブに固定して画面を開く。</summary>
        private bool OpenSaveConfirm()
        {
            _ticket = _save.AskOverwrite();
            if (_ticket == null) { return false; }
            _saveConfirmReturnScreen = Screen;
            _saveConfirmWait = SaveConfirmWaitSeconds;
            SaveConfirmVersion++;
            IsPlaying = false;
            Screen = ScreenId.SaveConfirm;
            return true;
        }

        /// <summary>確認を閉じる。許可（券）はここで手放すので、次の操作へ持ち越さない。</summary>
        private OverwriteTicket? CloseSaveConfirm()
        {
            var ticket = _ticket;
            _ticket = null;
            Screen = _saveConfirmReturnScreen;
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
            if (ticket == null) { return false; }
            var raw = BeginWrite();
            return FinishWrite(_save.WriteConfirmed(ticket, raw));
        }

        private bool UseFoundSave()
        {
            var ticket = CloseSaveConfirm();
            if (ticket == null) { return false; }
            SaveLoadError = SaveWriteError = "セーブデータを読み直せませんでした。今の進行はそのまま残しています。";
            SaveWriteFailed = true;
            if (!_save.TryTakeConfirmed(ticket, out var stored))
            {
                SaveLoadError = SaveWriteError = "確かめている間に、既存のセーブが変わりました。今の進行はそのまま残しています。" + DescribeProtection();
                return false;
            }

            Adopt(stored);

            // 前の進行で開いていた問題を残さない
            StopTraceInternal();
            LastClearedTrace = null;
            _diagnostics.Clear();
            _workingSources = Array.Empty<string>();
            _pendingInsertedCursor = -1;
            CurrentPuzzleIndex = 0;
            SelectedBotIndex = 0;
            RevealedHintCount = 0;
            Screen = ScreenId.Title;
            return true;
        }

        private bool OpenPuzzleInternal(int index)
        {
            if (index < 0 || index >= PuzzleCatalog.Count || !Progress.IsUnlocked(index))
            {
                return false;
            }

            CurrentPuzzleIndex = index;
            SelectedBotIndex = 0;
            RevealedHintCount = 0;
            _pendingInsertedCursor = -1;
            StopTraceInternal();
            _diagnostics.Clear();

            var entry = Progress.Entries[index];
            _workingSources = new string[entry.DraftSources.Count];
            for (int i = 0; i < _workingSources.Length; i++)
            {
                _workingSources[i] = entry.DraftSources[i];
            }

            Screen = ScreenId.Workbench;
            return true;
        }

        private bool HandleEditSource(int botIndex, string source)
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (botIndex < 0 || botIndex >= _workingSources.Length) { return false; }

            var normalized = (source ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
            if (normalized.Length > Rules.MaxSourceLength)
            {
                return false;
            }

            _pendingInsertedCursor = -1;
            if (_workingSources[botIndex] == normalized && ActiveTrace == null)
            {
                return true;
            }

            _workingSources[botIndex] = normalized;
            Progress.Entries[CurrentPuzzleIndex].SetDraft(botIndex, normalized);
            StopTraceInternal();
            _diagnostics.Clear();
            return true;
        }

        private bool HandleAppendOp(int botIndex, OpCode op, int cursorStart, int cursorEnd)
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (botIndex < 0 || botIndex >= _workingSources.Length) { return false; }

            var current = _workingSources[botIndex];
            var opText = Texts.OpName(op);
            string updated;
            int nextCursor;

            if (cursorStart < 0)
            {
                if (string.IsNullOrEmpty(current))
                {
                    updated = opText;
                }
                else
                {
                    updated = current[current.Length - 1] == '\n' ? current + opText : current + "\n" + opText;
                }

                nextCursor = updated.Length;
            }
            else
            {
                int rawEnd = cursorEnd < 0 ? cursorStart : cursorEnd;
                int start = Math.Max(0, Math.Min(Math.Min(cursorStart, rawEnd), current.Length));
                int end = Math.Max(0, Math.Min(Math.Max(cursorStart, rawEnd), current.Length));

                string prefix = current.Substring(0, start);
                string suffix = current.Substring(end);

                bool needLeadingNewline = prefix.Length > 0 && prefix[prefix.Length - 1] != '\n';
                bool needTrailingNewline = suffix.Length > 0 && suffix[0] != '\n';

                string inserted = (needLeadingNewline ? "\n" : "") + opText + (needTrailingNewline ? "\n" : "");
                updated = prefix + inserted + suffix;
                nextCursor = prefix.Length + (needLeadingNewline ? 1 : 0) + opText.Length + (needTrailingNewline ? 1 : 0);
            }

            bool ok = HandleEditSource(botIndex, updated);
            if (ok)
            {
                _pendingInsertedCursor = nextCursor;
            }

            return ok;
        }

        private bool HandleLoadBestSource()
        {
            if (Screen != ScreenId.Workbench) { return false; }
            var entry = Progress.Entries[CurrentPuzzleIndex];
            if (!entry.Cleared) { return false; }

            for (int i = 0; i < _workingSources.Length; i++)
            {
                _workingSources[i] = entry.BestSources[i];
                entry.SetDraft(i, entry.BestSources[i]);
            }

            StopTraceInternal();
            _diagnostics.Clear();
            return true;
        }

        private bool HandleRunAuto()
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (!TryBuildTrace()) { return false; }

            TraceCursor = 0;
            _playAccumulator = 0f;
            IsPlaying = true;
            return true;
        }

        private bool HandleTogglePlay()
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (ActiveTrace == null)
            {
                return HandleRunAuto();
            }

            if (IsPlaying)
            {
                IsPlaying = false;
                return true;
            }

            if (TraceCursor >= ActiveTrace.Frames.Count - 1)
            {
                TraceCursor = 0;
            }

            _playAccumulator = 0f;
            IsPlaying = true;
            return true;
        }

        private bool HandleStepForward()
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (ActiveTrace == null)
            {
                if (!TryBuildTrace()) { return false; }
                TraceCursor = 0;
            }

            IsPlaying = false;
            if (TraceCursor < ActiveTrace!.Frames.Count - 1)
            {
                TraceCursor++;
            }

            if (TraceCursor >= ActiveTrace.Frames.Count - 1)
            {
                OnReachedTraceEnd();
            }

            return true;
        }

        private bool HandleStepBackward()
        {
            if (Screen != ScreenId.Workbench || ActiveTrace == null) { return false; }
            IsPlaying = false;
            if (TraceCursor <= 0) { return false; }
            TraceCursor--;
            return true;
        }

        private bool HandleSeekTo(int frameIndex)
        {
            if (Screen != ScreenId.Workbench || ActiveTrace == null) { return false; }
            IsPlaying = false;
            int clamped = Math.Max(0, Math.Min(frameIndex, ActiveTrace.Frames.Count - 1));
            TraceCursor = clamped;
            if (TraceCursor >= ActiveTrace.Frames.Count - 1)
            {
                OnReachedTraceEnd();
            }

            return true;
        }

        private bool HandleJumpToEnd()
        {
            if (Screen != ScreenId.Workbench) { return false; }
            if (ActiveTrace == null && !TryBuildTrace()) { return false; }

            IsPlaying = false;
            TraceCursor = ActiveTrace!.Frames.Count - 1;
            OnReachedTraceEnd();
            return true;
        }

        private bool TryBuildTrace()
        {
            _diagnostics.Clear();
            var spec = CurrentPuzzle;
            var parsed = new ParsedProgram[spec.Actuators.Count];
            for (int i = 0; i < spec.Actuators.Count; i++)
            {
                parsed[i] = ProgramParser.Parse(i, _workingSources[i], Rules);
                if (!parsed[i].IsValid)
                {
                    for (int d = 0; d < parsed[i].Diagnostics.Count; d++)
                    {
                        _diagnostics.Add(parsed[i].Diagnostics[d]);
                    }
                }
            }

            if (_diagnostics.Count > 0)
            {
                ActiveTrace = null;
                TraceCursor = 0;
                IsPlaying = false;
                return false;
            }

            ActiveTrace = Simulator.Run(spec, parsed, Rules);
            TraceCursor = 0;
            return true;
        }

        private void OnReachedTraceEnd()
        {
            IsPlaying = false;
            if (ActiveTrace == null || !ActiveTrace.Succeeded)
            {
                return;
            }

            LastClearedTrace = ActiveTrace;
            Progress.Entries[CurrentPuzzleIndex].RecordClear(_workingSources, ActiveTrace.Cycles, ActiveTrace.TotalOps, ActiveTrace.Stars);

            // 結果の画面は保存の成否に依らない。保存領域が例外を投げても、結果の画面からやり直せる
            Screen = ScreenId.Result;
            TryPersist();
        }

        private void StopTraceInternal()
        {
            ActiveTrace = null;
            TraceCursor = 0;
            IsPlaying = false;
            _playAccumulator = 0f;
        }

        private bool TryPersist()
        {
            var raw = BeginWrite();
            return FinishWrite(_save.Write(raw));
        }

        /// <summary>保存領域が例外を投げても「保存できていない」と分かるよう、書く前に印と案内を立てる。</summary>
        private string BeginWrite()
        {
            SaveWriteFailed = true;
            SaveLoadError = SaveWriteError = "セーブの保存を終えられませんでした。再保存を試してください。";
            return Progress.Serialize(Rules);
        }

        private bool FinishWrite(SaveWriteResult result)
        {
            if (result.Saved)
            {
                MarkSaved();
                return true;
            }

            SaveLoadError = SaveWriteError =
                result.Status == SaveWriteStatus.Failed ? $"セーブの保存に失敗しました: {Texts.Shorten(result.Reason)}"
                : SaveLoadFailed ? DescribeProtection()
                : $"保存していません: {Texts.Shorten(result.Reason)}";
            return false;
        }

        private string DescribeProtection()
        {
            if (!_save.IsProtected) { return ""; }
            const string Stopped = "既存のファイルを守るため、保存を止めています。";
            if (_save.Found) { return "今の進行とは別のセーブが見つかりました。" + Stopped; }
            var reason = Texts.Shorten(_save.ExistingReason);
            switch (_save.Existing)
            {
                case ExistingSave.Rejected:
                    return $"セーブデータが破損または不一致です: {reason}\n" + Stopped;
                case ExistingSave.Vanished:
                    return reason + "。" + Stopped;
                default:
                    return $"セーブデータの読み込みに失敗しました: {reason}\n" + Stopped;
            }
        }
    }
}
