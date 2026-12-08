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

        public IncrementalFlow(IncrementalConfig config, ISaveStore saveStore, IClock clock)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (saveStore == null) { throw new ArgumentNullException(nameof(saveStore)); }
            if (clock == null) { throw new ArgumentNullException(nameof(clock)); }

            config.Validate();
            Config = config;
            _saveStore = saveStore;
            _clock = clock;
            Screen = ScreenState.Title;
            RefreshSaveSlotStatus();
        }

        public IncrementalConfig Config { get; }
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

        public bool CanContinue => SaveStatus == SaveSlotStatus.Valid;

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

            if (IncrementalSaveCodec.TryDecode(Config, content, out _, out var error))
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
                    if (Screen != ScreenState.Playing && Screen != ScreenState.Paused) { return false; }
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
                EnterResult();
                LastEvent = FlowEventKind.GoalReached;
                TrySaveCurrent(showSuccessMessage: false);
                return;
            }

            if (_ticksSinceAutoSave >= AutoSaveIntervalTicks)
            {
                TrySaveCurrent(showSuccessMessage: false);
            }
        }

        private void StartNewGame()
        {
            Game = new IncrementalGame(Config, _clock.NowUtcSeconds);
            RunId++;
            _tickAccumulator = 0.0;
            _resultGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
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
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            if (read == SaveReadStatus.Failed)
            {
                SaveStatus = SaveSlotStatus.IoFailed;
                SaveStatusDetail = $"セーブの読み込みに失敗しました：{failure}";
                StatusMessage = SaveStatusDetail;
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            if (!IncrementalSaveCodec.TryDecode(Config, content, out var loaded, out var error) || loaded == null)
            {
                SaveStatus = SaveSlotStatus.Corrupted;
                SaveStatusDetail = $"セーブデータが壊れています：{error?.Message}";
                StatusMessage = SaveStatusDetail;
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            var candidate = loaded.Clone();
            var offline = candidate.ApplyOffline(_clock.NowUtcSeconds);

            if (offline.Status == OfflineStatus.Applied || offline.Status == OfflineStatus.AppliedClamped)
            {
                // 再起動で同じ期間を二度加算しないよう、精算直後に新しい LastSavedUtcSeconds を永続化する。
                // 書き込みに失敗した場合は精算を確定せずタイトルに留まる。
                var encoded = IncrementalSaveCodec.Encode(candidate);
                if (!_saveStore.TryWrite(encoded, out var writeFailure))
                {
                    StatusMessage = $"オフライン進行の保存に失敗したため読み込みを中止しました：{writeFailure}";
                    LastEvent = FlowEventKind.Refused;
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
                EnterResult();
            }
            else
            {
                Screen = ScreenState.Playing;
                _resultGuardRemaining = 0.0;
            }

            if (offline.ReachedGoal)
            {
                LastEvent = FlowEventKind.GoalReached;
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
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            LastEvent = FlowEventKind.Clicked;
            if (Game.IsGoalReached)
            {
                EnterResult();
                LastEvent = FlowEventKind.GoalReached;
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
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            StatusMessage = $"{Config.Facilities[index].Name} を購入しました。";
            LastEvent = FlowEventKind.Purchased;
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
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            StatusMessage = $"強化「{Config.Upgrades[index].Name}」を購入しました。";
            LastEvent = FlowEventKind.Purchased;
            TrySaveCurrent(showSuccessMessage: false);
            return true;
        }

        private bool TrySaveCurrent(bool showSuccessMessage)
        {
            if (Game == null) { return false; }
            var now = _clock.NowUtcSeconds;
            if (!Game.TryStampSavedTime(now))
            {
                // 端末時刻が巻き戻っている場合は LastSavedUtcSeconds を維持したまま現在の生産状態だけを保存する
                BannerMessage = Texts.Refusal(RefusalReason.NegativeElapsedTime);
            }

            var encoded = IncrementalSaveCodec.Encode(Game);
            if (!_saveStore.TryWrite(encoded, out var failure))
            {
                StatusMessage = $"保存に失敗しました：{failure}";
                LastEvent = FlowEventKind.Refused;
                return false;
            }

            _ticksSinceAutoSave = 0;
            SaveStatus = SaveSlotStatus.Valid;
            SaveStatusDetail = "";
            if (showSuccessMessage)
            {
                StatusMessage = "セーブしました。";
                LastEvent = FlowEventKind.Saved;
            }

            return true;
        }

        private void EnterResult()
        {
            Screen = ScreenState.Result;
            _resultGuardRemaining = ResultGuardSeconds;
        }

        private void ReturnToTitleInternal()
        {
            Game = null;
            _tickAccumulator = 0.0;
            _resultGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
            BannerMessage = "";
            StatusMessage = "";
            Screen = ScreenState.Title;
            RefreshSaveSlotStatus();
        }
    }
}
