using System;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum ScreenState
    {
        Title = 0,
        HowToPlay = 1,
        Playing = 2,
        Paused = 3,
        Result = 4,
    }

    public enum SaveSlotStatus
    {
        Missing = 0,
        Valid = 1,
        Corrupted = 2,
        IoFailed = 3,
    }

    public enum FlowEventKind
    {
        None = 0,
        Clicked = 1,
        Purchased = 2,
        Refused = 3,
        Saved = 4,
        GoalReached = 5,
    }

    /// <summary>
    /// 画面遷移・固定刻み更新・セーブ/ロード・オフライン進行の永続化を統括する。
    /// </summary>
    public sealed class IncrementalFlow
    {
        public const int AutoSaveIntervalTicks = IncrementalConfig.TickRate * 10;
        public const int MaxTicksPerFrame = 12;
        public const double ResultGuardSeconds = 0.8;

        private readonly ISaveStore _saveStore;
        private readonly IClock _clock;
        private double _tickAccumulator;
        private double _resultGuardRemaining;
        private int _ticksSinceAutoSave;
        private FlowEventKind _pendingEvent;

        public IncrementalFlow(IncrementalConfig config, ISaveStore saveStore, IClock clock)
            : this(IncrementalRules.From(config), saveStore, clock)
        {
        }

        public IncrementalFlow(IncrementalRules rules, ISaveStore saveStore, IClock clock)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (saveStore == null) { throw new ArgumentNullException(nameof(saveStore)); }
            if (clock == null) { throw new ArgumentNullException(nameof(clock)); }

            Rules = rules;
            _saveStore = saveStore;
            _clock = clock;
            Screen = ScreenState.Title;
            RefreshSaveSlotStatus();
        }

        public IncrementalRules Rules { get; }
        public ScreenState Screen { get; private set; }
        public SaveSlotStatus SaveStatus { get; private set; }
        public string SaveStatusDetail { get; private set; } = "";
        public IncrementalGame? Game { get; private set; }
        public int RunId { get; private set; }
        public string StatusMessage { get; private set; } = "";
        public string BannerMessage { get; private set; } = "";
        public OfflineResult? LastOfflineResult { get; private set; }
        public FlowEventKind LastEvent { get; private set; }
        public double ResultGuardRemaining => _resultGuardRemaining;
        public bool IsResultInputReady => Screen == ScreenState.Result && _resultGuardRemaining <= 0.0;
        public bool IsResultSaved { get; private set; }

        public bool CanContinue => SaveStatus == SaveSlotStatus.Valid;

        /// <summary>未再生の効果音イベントを取り出して消費する。同じイベントの二重再生を防ぐ。</summary>
        public FlowEventKind ConsumeEvent()
        {
            var ev = _pendingEvent;
            _pendingEvent = FlowEventKind.None;
            return ev;
        }

        public void RefreshSaveSlotStatus()
        {
            var read = _saveStore.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Missing)
            {
                SaveStatus = SaveSlotStatus.Missing;
                SaveStatusDetail = "";
                return;
            }

            if (read == SaveReadStatus.Failed)
            {
                SaveStatus = SaveSlotStatus.IoFailed;
                SaveStatusDetail = $"セーブの読み込みに失敗しました：{failure}";
                return;
            }

            if (IncrementalSaveCodec.TryDecode(Rules, content, out _, out var error))
            {
                SaveStatus = SaveSlotStatus.Valid;
                SaveStatusDetail = "";
            }
            else
            {
                SaveStatus = SaveSlotStatus.Corrupted;
                SaveStatusDetail = $"セーブデータが壊れています：{error?.Message}";
            }
        }

        public bool Apply(Intent intent)
        {
            LastEvent = FlowEventKind.None;
            _pendingEvent = FlowEventKind.None;
            switch (intent.Kind)
            {
                case IntentKind.OpenHowToPlay:
                    if (Screen != ScreenState.Title) { return false; }
                    Screen = ScreenState.HowToPlay;
                    return true;

                case IntentKind.CloseHowToPlay:
                    if (Screen != ScreenState.HowToPlay) { return false; }
                    Screen = ScreenState.Title;
                    return true;

                case IntentKind.StartNew:
                    if (Screen != ScreenState.Title && Screen != ScreenState.Result) { return false; }
                    if (Screen == ScreenState.Result && _resultGuardRemaining > 0.0) { return false; }
                    StartNewGame();
                    return true;

                case IntentKind.ContinueSave:
                    if (Screen != ScreenState.Title) { return false; }
                    return ContinueFromSave();

                case IntentKind.ClickProduce:
                    return HandleClick();

                case IntentKind.BuyFacility:
                    return HandleBuyFacility(intent.Index);

                case IntentKind.BuyUpgrade:
                    return HandleBuyUpgrade(intent.Index);

                case IntentKind.ManualSave:
                    if (Screen != ScreenState.Playing && Screen != ScreenState.Paused && Screen != ScreenState.Result) { return false; }
                    return TrySaveCurrent(showSuccessMessage: true);

                case IntentKind.Pause:
                    if (Screen != ScreenState.Playing) { return false; }
                    Screen = ScreenState.Paused;
                    StatusMessage = "";
                    return true;

                case IntentKind.Resume:
                    if (Screen != ScreenState.Paused) { return false; }
                    Screen = ScreenState.Playing;
                    StatusMessage = "";
                    return true;

                case IntentKind.SaveAndReturnToTitle:
                    if (Screen != ScreenState.Paused) { return false; }
                    if (!TrySaveCurrent(showSuccessMessage: false))
                    {
                        // 保存に失敗したら今の進行を捨てる遷移をしない
                        return false;
                    }

                    ReturnToTitleInternal();
                    return true;

                case IntentKind.ReturnToTitle:
                    if (Screen != ScreenState.Result && Screen != ScreenState.Paused) { return false; }
                    if (Screen == ScreenState.Result && _resultGuardRemaining > 0.0) { return false; }
                    ReturnToTitleInternal();
                    return true;

                case IntentKind.DismissBanner:
                    if (string.IsNullOrEmpty(BannerMessage)) { return false; }
                    BannerMessage = "";
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>描画フレームの経過秒を固定刻み（1/60 秒）に変換して進める。</summary>
        public int StepRealTime(float deltaSeconds)
        {
            if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) || deltaSeconds <= 0f) { return 0; }

            var clamped = Math.Min(deltaSeconds, 0.25f);
            if (Screen == ScreenState.Result)
            {
                if (_resultGuardRemaining > 0.0)
                {
                    _resultGuardRemaining = Math.Max(0.0, _resultGuardRemaining - clamped);
                }

                return 0;
            }

            if (Screen != ScreenState.Playing || Game == null) { return 0; }

            _tickAccumulator += clamped;
            var step = 1.0 / IncrementalConfig.TickRate;
            var ticks = 0;
            while (_tickAccumulator >= step && ticks < MaxTicksPerFrame && Screen == ScreenState.Playing)
            {
                _tickAccumulator -= step;
                StepSingleTick();
                ticks++;
            }

            return ticks;
        }

        /// <summary>テスト・撮影台本用：指定 Tick 数だけ決定論的に進める。</summary>
        public void StepFixedTicks(int ticks)
        {
            if (ticks < 0) { throw new ArgumentOutOfRangeException(nameof(ticks)); }
            if (Screen == ScreenState.Result)
            {
                if (_resultGuardRemaining > 0.0)
                {
                    _resultGuardRemaining = Math.Max(0.0, _resultGuardRemaining - (ticks / (double)IncrementalConfig.TickRate));
                }

                return;
            }

            for (var i = 0; i < ticks && Screen == ScreenState.Playing; i++)
            {
                StepSingleTick();
            }
        }

        private void StepSingleTick()
        {
            if (Game == null || Screen != ScreenState.Playing) { return; }
            Game.StepTick();
            _ticksSinceAutoSave++;

            if (Game.IsGoalReached)
            {
                EnterResult(alreadySaved: false);
                RecordEvent(FlowEventKind.GoalReached);
                TrySaveCurrent(showSuccessMessage: false);
                return;
            }

            if (_ticksSinceAutoSave >= AutoSaveIntervalTicks)
            {
                // 成否に関わらずカウンタをリセットし、保存障害継続時の毎 Tick リトライを防ぐ
                _ticksSinceAutoSave = 0;
                TrySaveCurrent(showSuccessMessage: false);
            }
        }

        private void StartNewGame()
        {
            Game = new IncrementalGame(Rules, _clock.NowUtcSeconds);
            RunId++;
            _tickAccumulator = 0.0;
            _resultGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
            IsResultSaved = false;
            LastOfflineResult = null;
            BannerMessage = "";
            StatusMessage = "";
            Screen = ScreenState.Playing;
            TrySaveCurrent(showSuccessMessage: false);
        }

        private bool ContinueFromSave()
        {
            var read = _saveStore.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Missing)
            {
                SaveStatus = SaveSlotStatus.Missing;
                StatusMessage = "セーブデータがありません。";
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            if (read == SaveReadStatus.Failed)
            {
                SaveStatus = SaveSlotStatus.IoFailed;
                SaveStatusDetail = $"セーブの読み込みに失敗しました：{failure}";
                StatusMessage = SaveStatusDetail;
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            if (!IncrementalSaveCodec.TryDecode(Rules, content, out var loaded, out var error) || loaded == null)
            {
                SaveStatus = SaveSlotStatus.Corrupted;
                SaveStatusDetail = $"セーブデータが壊れています：{error?.Message}";
                StatusMessage = SaveStatusDetail;
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            var candidate = loaded.Clone();
            var offline = candidate.ApplyOffline(_clock.NowUtcSeconds);

            if (offline.Status == OfflineStatus.Applied || offline.Status == OfflineStatus.AppliedClamped)
            {
                var encoded = IncrementalSaveCodec.Encode(candidate);
                if (!_saveStore.TryWrite(encoded, out var writeFailure))
                {
                    StatusMessage = $"オフライン進行の保存に失敗したため読み込みを中止しました：{writeFailure}";
                    RecordEvent(FlowEventKind.Refused);
                    return false;
                }
            }

            Game = candidate;
            RunId++;
            _tickAccumulator = 0.0;
            _ticksSinceAutoSave = 0;
            LastOfflineResult = offline;
            BannerMessage = Texts.OfflineBanner(offline);
            StatusMessage = "";
            SaveStatus = SaveSlotStatus.Valid;
            SaveStatusDetail = "";
            if (Game.IsGoalReached)
            {
                EnterResult(alreadySaved: true);
            }
            else
            {
                Screen = ScreenState.Playing;
                _resultGuardRemaining = 0.0;
                IsResultSaved = false;
            }

            if (offline.ReachedGoal)
            {
                RecordEvent(FlowEventKind.GoalReached);
            }

            return true;
        }

        private bool HandleClick()
        {
            if (Screen != ScreenState.Playing || Game == null) { return false; }
            var refusal = Game.Click(out _);
            if (refusal != RefusalReason.None)
            {
                StatusMessage = Texts.Refusal(refusal);
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            RecordEvent(FlowEventKind.Clicked);
            if (Game.IsGoalReached)
            {
                EnterResult(alreadySaved: false);
                RecordEvent(FlowEventKind.GoalReached);
                TrySaveCurrent(showSuccessMessage: false);
            }

            return true;
        }

        private bool HandleBuyFacility(int index)
        {
            if (Screen != ScreenState.Playing || Game == null) { return false; }
            var refusal = Game.BuyFacility(index);
            if (refusal != RefusalReason.None)
            {
                StatusMessage = Texts.Refusal(refusal);
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            StatusMessage = $"{Rules.FacilityAt(index).Name} を購入しました。";
            RecordEvent(FlowEventKind.Purchased);
            TrySaveCurrent(showSuccessMessage: false);
            return true;
        }

        private bool HandleBuyUpgrade(int index)
        {
            if (Screen != ScreenState.Playing || Game == null) { return false; }
            var refusal = Game.BuyUpgrade(index);
            if (refusal != RefusalReason.None)
            {
                StatusMessage = Texts.Refusal(refusal);
                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            StatusMessage = $"強化「{Rules.UpgradeAt(index).Name}」を購入しました。";
            RecordEvent(FlowEventKind.Purchased);
            TrySaveCurrent(showSuccessMessage: false);
            return true;
        }

        /// <summary>
        /// 候補状態に保存時刻を刻んで永続化し、書き込み成功後にのみメモリ上の Game へ確定する。
        /// 書き込み失敗時は Game の LastSavedUtcSeconds とハッシュを変更しない。
        /// </summary>
        private bool TrySaveCurrent(bool showSuccessMessage)
        {
            if (Game == null) { return false; }

            var now = _clock.NowUtcSeconds;
            var candidate = Game.Clone();
            var stamped = candidate.TryStampSavedTime(now);
            var encoded = IncrementalSaveCodec.Encode(candidate);

            if (!_saveStore.TryWrite(encoded, out var failure))
            {
                StatusMessage = $"保存に失敗しました：{failure}";
                if (Screen == ScreenState.Result)
                {
                    IsResultSaved = false;
                }

                RecordEvent(FlowEventKind.Refused);
                return false;
            }

            if (stamped)
            {
                Game.TryStampSavedTime(now);
            }
            else
            {
                BannerMessage = Texts.Refusal(RefusalReason.NegativeElapsedTime);
            }

            _ticksSinceAutoSave = 0;
            SaveStatus = SaveSlotStatus.Valid;
            SaveStatusDetail = "";
            if (Screen == ScreenState.Result)
            {
                IsResultSaved = true;
            }

            if (showSuccessMessage)
            {
                StatusMessage = "セーブしました。";
                RecordEvent(FlowEventKind.Saved);
            }

            return true;
        }

        private void RecordEvent(FlowEventKind kind)
        {
            LastEvent = kind;
            _pendingEvent = kind;
        }

        private void EnterResult(bool alreadySaved)
        {
            Screen = ScreenState.Result;
            _resultGuardRemaining = ResultGuardSeconds;
            IsResultSaved = alreadySaved;
        }

        private void ReturnToTitleInternal()
        {
            Game = null;
            _tickAccumulator = 0.0;
            _resultGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
            IsResultSaved = false;
            BannerMessage = "";
            StatusMessage = "";
            Screen = ScreenState.Title;
            RefreshSaveSlotStatus();
        }
    }
}
