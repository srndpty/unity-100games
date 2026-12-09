using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面遷移・命令編集・トレース再生・進捗保存を統括するユースケース層。</summary>
    public sealed class AutomationFlow
    {
        private readonly ISaveStore _store;
        private readonly List<ParseDiagnostic> _diagnostics = new();
        private string[] _workingSources = Array.Empty<string>();
        private float _playAccumulator;
        private int _pendingInsertedCursor = -1;

        public AutomationFlow(AutomationConfig config, ISaveStore store)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            _store = store ?? throw new ArgumentNullException(nameof(store));

            Rules = config.ToRules();
            Progress = new AutomationProgress();
            Screen = ScreenId.Title;
            ReturnScreen = ScreenId.Title;
            CurrentPuzzleIndex = 0;
            SelectedBotIndex = 0;
            SpeedMultiplier = 1;
            RevealedHintCount = 0;

            LoadFromStore();
        }

        public AutomationRules Rules { get; }
        public AutomationProgress Progress { get; private set; }
        public ScreenId Screen { get; private set; }
        public ScreenId ReturnScreen { get; private set; }
        public int CurrentPuzzleIndex { get; private set; }
        public int SelectedBotIndex { get; private set; }
        public int SpeedMultiplier { get; private set; }
        public int RevealedHintCount { get; private set; }

        public bool SaveLoadFailed { get; private set; }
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
                    return HandleRecoverResetSave();
                case IntentKind.RecoverReloadSave:
                    return HandleRecoverReloadSave();
                case IntentKind.RetrySave:
                    if (SaveLoadFailed || !SaveWriteFailed) { return false; }
                    return TryPersist();
                case IntentKind.OpenSelect:
                    if (Screen != ScreenId.Title || SaveLoadFailed) { return false; }
                    Screen = ScreenId.Select;
                    return true;
                case IntentKind.BackToTitle:
                    if (Screen == ScreenId.HowTo || Screen == ScreenId.Hint) { return false; }
                    StopTraceInternal();
                    Screen = ScreenId.Title;
                    return true;
                case IntentKind.OpenHowTo:
                    if (Screen == ScreenId.HowTo || Screen == ScreenId.Hint || SaveLoadFailed) { return false; }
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

        /// <summary>自動再生を進める。フレームが進んだら true を返す。</summary>
        public bool Update(float deltaSeconds, float baseStepsPerSecond)
        {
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

        private void LoadFromStore()
        {
            var status = _store.TryRead(out var content, out var failure);
            if (status == SaveReadStatus.Missing)
            {
                Progress = new AutomationProgress();
                SaveLoadFailed = false;
                SaveLoadError = "";
                return;
            }

            if (status == SaveReadStatus.Failed)
            {
                SaveLoadFailed = true;
                SaveLoadError = $"セーブデータの読み込みに失敗しました: {failure}";
                return;
            }

            if (!AutomationProgress.TryDeserialize(content, Rules, out var loaded, out var error))
            {
                SaveLoadFailed = true;
                SaveLoadError = $"セーブデータが破損または不一致です: {error?.Message}";
                return;
            }

            Progress = loaded;
            SaveLoadFailed = false;
            SaveLoadError = "";
        }

        private bool HandleRecoverResetSave()
        {
            if (Screen != ScreenId.Title || !SaveLoadFailed) { return false; }
            if (!_store.TryDelete(out var failure))
            {
                SaveLoadError = $"セーブデータの初期化に失敗しました: {failure}";
                return false;
            }

            Progress = new AutomationProgress();
            SaveLoadFailed = false;
            SaveLoadError = "";
            SaveWriteFailed = false;
            SaveWriteError = "";
            return true;
        }

        private bool HandleRecoverReloadSave()
        {
            if (Screen != ScreenId.Title || !SaveLoadFailed) { return false; }
            LoadFromStore();
            return !SaveLoadFailed;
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
            TryPersist();
            Screen = ScreenId.Result;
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
            if (SaveLoadFailed)
            {
                return false;
            }

            var raw = Progress.Serialize(Rules);
            if (_store.TryWrite(raw, out var failure))
            {
                SaveWriteFailed = false;
                SaveWriteError = "";
                return true;
            }

            SaveWriteFailed = true;
            SaveWriteError = $"セーブの保存に失敗しました: {failure}";
            return false;
        }
    }
}
