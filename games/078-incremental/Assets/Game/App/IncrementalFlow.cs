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
        Confirm = 5,
    }

    public enum SaveSlotStatus
    {
        Missing = 0,
        Valid = 1,
        Corrupted = 2,
        IoFailed = 3,

        /// <summary>読めない・壊れていた後に、見つからなくなった。</summary>
        Vanished = 4,
    }

    /// <summary>上書きの確認で「はい」を選んだときに行うこと。</summary>
    public enum ConfirmKind
    {
        None = 0,
        StartNew = 1,
        Save = 2,
        SaveAndReturnToTitle = 3,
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
    /// 既存のセーブを守る判定は <see cref="SnapshotSave{T}"/> に任せ、時刻の確定・確認の画面・案内はここで決める。
    /// </summary>
    public sealed class IncrementalFlow
    {
        public const int AutoSaveIntervalTicks = IncrementalConfig.TickRate * 10;
        public const int MaxTicksPerFrame = 12;
        public const double ResultGuardSeconds = 0.8;

        private readonly SnapshotSave<IncrementalGame> _save;
        private readonly IClock _clock;
        private double _tickAccumulator;
        private double _inputGuardRemaining;
        private bool _guardsManualSave;
        private int _ticksSinceAutoSave;
        private FlowEventKind _pendingEvent;

        // 今の進行の、最後の保存に失敗した理由。購入などの文が入る StatusMessage とは分けて持つ
        private string _saveFailure = "";

        // StatusMessage に出した、最後の保存の失敗。保存できたときに、この文だけを消す
        private string _shownFailure = "";

        // 上書きの確認。相手は開いた時点のもの（券がないのは、起動から読めているセーブを新規開始で置き換えるとき）
        private ScreenState _confirmFrom;
        private OverwriteTicket? _confirmTicket;
        private string? _confirmContent;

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
            _clock = clock;
            _save = new SnapshotSave<IncrementalGame>(saveStore, Decode);
            Screen = ScreenState.Title;
        }

        public IncrementalRules Rules { get; }
        public ScreenState Screen { get; private set; }

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public SaveSlotStatus SaveStatus => _save.Existing switch
        {
            ExistingSave.Missing => SaveSlotStatus.Missing,
            ExistingSave.Valid => SaveSlotStatus.Valid,
            ExistingSave.Rejected => SaveSlotStatus.Corrupted,
            ExistingSave.Vanished => SaveSlotStatus.Vanished,
            _ => SaveSlotStatus.IoFailed,
        };

        /// <summary>タイトルに出す、既存のセーブの案内。知らせることがなければ空。</summary>
        public string SaveStatusDetail => _save.Found && _save.Stored != null
            ? Texts.FoundSave(_save.Stored)
            : Texts.CannotRead(SaveStatus, _save.ExistingReason);

        /// <summary>「無い・読めない」と見た後に読めたセーブが、まだ今の進行のものになっていない。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>プレイ中に、既存のセーブを守って保存を保留している理由。保留していなければ空。</summary>
        public string SaveHoldNotice => Game != null && _save.IsProtected ? Texts.SaveHeld(SaveStatus) : "";

        /// <summary>結果画面で、クリア状態をまだ保存できていない理由と次の操作。保存済みなら空。</summary>
        public string ResultSaveNotice => Screen != ScreenState.Result || IsResultSaved ? "" : Texts.ResultUnsaved(_saveFailure, SaveHoldNotice);

        public ConfirmKind Confirming { get; private set; }
        public string ConfirmQuestion { get; private set; } = "";
        public IncrementalGame? Game { get; private set; }
        public int RunId { get; private set; }
        public string StatusMessage { get; private set; } = "";
        public string BannerMessage { get; private set; } = "";
        public OfflineResult? LastOfflineResult { get; private set; }
        public FlowEventKind LastEvent { get; private set; }
        public double ResultGuardRemaining => _inputGuardRemaining;
        public bool IsResultInputReady => Screen == ScreenState.Result && IsInputReady;

        /// <summary>画面や項目が替わった直後の連打・ダブルクリックを捨てる時間が過ぎた。過ぎるまで <see cref="Apply"/> は選ぶ操作を捨てる。</summary>
        public bool IsInputReady => _inputGuardRemaining <= 0.0;

        /// <summary>手動の保存を受け付ける。確認を閉じた直後だけ false で、連打でもう一度確認を開かない。</summary>
        public bool IsManualSaveReady => IsInputReady || !_guardsManualSave;
        public bool IsResultSaved { get; private set; }

        public bool CanContinue => _save.Existing == ExistingSave.Valid;

        /// <summary>タイトルで、読めなかったセーブを読み直せる。</summary>
        public bool CanReread => _save.IsProtected && !CanContinue;

        /// <summary>タイトルで Space・Enter を押したときの操作。読めないセーブがある間は、新規開始ではなく読み直しにする。</summary>
        public Intent DefaultTitleIntent => CanContinue ? Intent.ContinueSave() : CanReread ? Intent.RereadSave() : Intent.StartNew();

        /// <summary>未再生の効果音イベントを取り出して消費する。同じイベントの二重再生を防ぐ。</summary>
        public FlowEventKind ConsumeEvent()
        {
            var ev = _pendingEvent;
            _pendingEvent = FlowEventKind.None;
            return ev;
        }

        public bool Apply(Intent intent)
        {
            LastEvent = FlowEventKind.None;
            _pendingEvent = FlowEventKind.None;
            if (!IsInputReady && !PassesInputGuard(intent.Kind)) { return false; }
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
                    if (Screen == ScreenState.Title) { return StartFromTitle(); }
                    BeginNewGame();
                    return true;

                case IntentKind.ContinueSave:
                    if (Screen != ScreenState.Title) { return false; }
                    return ContinueFromTitle();

                case IntentKind.RereadSave:
                    if (Screen != ScreenState.Title || !CanReread) { return false; }
                    RereadOnTitle();
                    return true;

                case IntentKind.ConfirmYes:
                    if (Screen != ScreenState.Confirm) { return false; }
                    return DecideConfirm();

                case IntentKind.ConfirmNo:
                    if (Screen != ScreenState.Confirm) { return false; }
                    CloseConfirm();
                    _save.CancelOverwrite();
                    return true;

                case IntentKind.ClickProduce:
                    return HandleClick();

                case IntentKind.BuyFacility:
                    return HandleBuyFacility(intent.Index);

                case IntentKind.BuyUpgrade:
                    return HandleBuyUpgrade(intent.Index);

                case IntentKind.ManualSave:
                    if (Screen != ScreenState.Playing && Screen != ScreenState.Paused && Screen != ScreenState.Result) { return false; }
                    return TrySaveCurrent(showSuccessMessage: true, ConfirmKind.Save);

                case IntentKind.AutoSave:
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
                    if (!TrySaveCurrent(showSuccessMessage: false, ConfirmKind.SaveAndReturnToTitle))
                    {
                        // 保存に失敗したら今の進行を捨てる遷移をしない
                        return false;
                    }

                    ReturnToTitleInternal();
                    return true;

                case IntentKind.ReturnToTitle:
                    if (Screen != ScreenState.Result && Screen != ScreenState.Paused) { return false; }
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

        /// <summary>
        /// 受付停止の間も通す操作。選び間違えても失うもののない生産と通知を閉じる操作、プレイヤーの操作ではない自動の保存。
        /// 手動の保存は、確認を閉じた後の停止でだけ捨てる（目標に届いた直後の再保存は待たせない）。
        /// </summary>
        private bool PassesInputGuard(IntentKind kind) =>
            kind is IntentKind.ClickProduce or IntentKind.DismissBanner or IntentKind.AutoSave
            || (kind == IntentKind.ManualSave && IsManualSaveReady);

        /// <summary>描画フレームの経過秒を固定刻み（1/60 秒）に変換して進める。</summary>
        public int StepRealTime(float deltaSeconds)
        {
            if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) || deltaSeconds <= 0f) { return 0; }

            var clamped = Math.Min(deltaSeconds, 0.25f);
            _inputGuardRemaining = Math.Max(0.0, _inputGuardRemaining - clamped);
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
            _inputGuardRemaining = Math.Max(0.0, _inputGuardRemaining - (ticks / (double)IncrementalConfig.TickRate));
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

        /// <summary>
        /// タイトルの新規開始。先に読み直し、失うかもしれないセーブがあれば確かめる。
        /// まだ読めないだけなら、確かめても書かせず、保存を保留したまま始める。
        /// </summary>
        private bool StartFromTitle()
        {
            var existing = _save.Reload();
            if (existing == ExistingSave.Missing || existing == ExistingSave.Unreadable)
            {
                BeginNewGame();
                return true;
            }

            OpenConfirm(ConfirmKind.StartNew);
            return true;
        }

        private void BeginNewGame()
        {
            Enter(new IncrementalGame(Rules, _clock.NowUtcSeconds));
            TrySaveCurrent(showSuccessMessage: false);
        }

        /// <summary>進行を差し替えてプレイを始める。</summary>
        private void Enter(IncrementalGame game)
        {
            Game = game;
            RunId++;
            _tickAccumulator = 0.0;
            _inputGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
            IsResultSaved = false;
            LastOfflineResult = null;
            BannerMessage = "";
            StatusMessage = "";
            Screen = ScreenState.Playing;
        }

        private void RereadOnTitle()
        {
            var before = _save.Existing;
            _save.Reload();
            StatusMessage = "";
            GuardIfItemsChanged(before);
        }

        /// <summary>
        /// 続きから。1 回読み直し、その複製でオフライン進行を精算して、書けたときだけ始める。
        /// 見つけたセーブは、精算が要らないときも同じ中身を書き直して引き継ぐ。<see cref="SnapshotSave{T}.TryTake"/> は
        /// 中で読み直した別のセーブでも守りを外すので、見つけたセーブには使わない。
        /// </summary>
        private bool ContinueFromTitle()
        {
            var before = _save.Existing;
            if (_save.Reload() != ExistingSave.Valid)
            {
                GuardIfItemsChanged(before);
                return Refuse(_save.Existing == ExistingSave.Missing ? "セーブデータがありません。" : SaveStatusDetail);
            }

            var candidate = _save.Stored!.Clone();
            var offline = candidate.ApplyOffline(_clock.NowUtcSeconds);
            var settled = offline.Status == OfflineStatus.Applied || offline.Status == OfflineStatus.AppliedClamped;

            // 見つけたセーブだけが券を持つ。今読んだものと同じときだけ書けて、書けなければ見つけたまま残る
            var ticket = _save.AskOverwrite();
            if (settled || ticket != null)
            {
                // 書く途中の例外でも、始めなかった理由が残るようにする。始められたら Enter が消す
                StatusMessage = Texts.ContinueUnfinished;
                var content = settled ? IncrementalSaveCodec.Encode(candidate) : _save.Content!;
                var result = ticket != null ? _save.WriteConfirmed(ticket, content) : _save.Write(content);
                if (!result.Saved)
                {
                    GuardIfItemsChanged(before);
                    return Refuse((settled ? "オフライン進行の保存に失敗したため読み込みを中止しました：" : "見つけたセーブを引き継げないため読み込みを中止しました：") + result.Reason);
                }
            }

            Enter(candidate);
            LastOfflineResult = offline;
            BannerMessage = Texts.OfflineBanner(offline);
            if (candidate.IsGoalReached) { EnterResult(alreadySaved: true); }
            if (offline.ReachedGoal) { RecordEvent(FlowEventKind.GoalReached); }
            return true;
        }

        private void GuardIfItemsChanged(ExistingSave before)
        {
            if (_save.Existing != before) { _inputGuardRemaining = ResultGuardSeconds; }
        }

        private bool Refuse(string message)
        {
            StatusMessage = message;
            RecordEvent(FlowEventKind.Refused);
            return false;
        }

        /// <summary>今の進行を保存できなかった。結果画面でも出せるように理由を残す。</summary>
        private bool RefuseSave(string message)
        {
            _saveFailure = message;
            _shownFailure = message;
            return Refuse(message);
        }

        /// <summary>
        /// 保存を試す前に、まだ終えられていないことを立てる。符号化・読み直し・書き込みのどこで例外が起きても、
        /// 前の結果（成功・別の失敗）を今の結果のように見せない（F19・F23）。結末が分かったら、理由か <see cref="SettleSave"/> で置き換える。
        /// </summary>
        /// <returns>試す前の案内。</returns>
        private string BeginSave()
        {
            var before = StatusMessage;
            _saveFailure = Texts.SaveUnfinished;
            StatusMessage = Texts.SaveUnfinished;
            if (Screen == ScreenState.Result) { IsResultSaved = false; }
            return before;
        }

        /// <summary>失敗ではなかった。保存と関係のない案内を元に戻す。</summary>
        private void SettleSave(string status)
        {
            _saveFailure = "";
            StatusMessage = status;
        }

        /// <summary>書けた。前の失敗の案内だけを消す。</summary>
        private void SettleSaved(string before)
        {
            SettleSave(before == _shownFailure || before == Texts.SaveUnfinished ? "" : before);
            _shownFailure = "";
        }

        private bool Decode(string content, out IncrementalGame value, out string reason)
        {
            var ok = IncrementalSaveCodec.TryDecode(Rules, content, out var game, out var error);
            value = game!;
            reason = error?.Message ?? "";
            return ok;
        }

        /// <summary>上書きを確かめる。相手は、画面で説明する今の状態と中身に固定する。</summary>
        private void OpenConfirm(ConfirmKind kind)
        {
            _confirmTicket = _save.AskOverwrite();
            _confirmContent = _save.Content;
            _confirmFrom = Screen;
            Confirming = kind;
            ConfirmQuestion = Texts.OverwriteQuestion(kind, SaveStatus, _save.ExistingReason, _save.Stored);
            StatusMessage = "";
            Screen = ScreenState.Confirm;
            _inputGuardRemaining = ResultGuardSeconds;
        }

        private void CloseConfirm()
        {
            Screen = _confirmFrom;
            Confirming = ConfirmKind.None;
            ConfirmQuestion = "";
            _confirmTicket = null;
            _confirmContent = null;
            _inputGuardRemaining = ResultGuardSeconds;
            _guardsManualSave = true;
        }

        /// <summary>「はい」。確かめた相手が今も同じときだけ 1 回書く。書けなければ元の画面に戻り、既存のセーブも今の進行も残す。</summary>
        private bool DecideConfirm()
        {
            var (kind, ticket, target) = (Confirming, _confirmTicket, _confirmContent);
            CloseConfirm();
            var before = BeginSave();
            var now = _clock.NowUtcSeconds;
            var candidate = kind == ConfirmKind.StartNew ? new IncrementalGame(Rules, now) : Game!.Clone();
            var stamped = candidate.TryStampSavedTime(now);
            var content = IncrementalSaveCodec.Encode(candidate);
            if (ticket == null && (_save.Reload() != ExistingSave.Valid || !string.Equals(_save.Content, target, StringComparison.Ordinal)))
            {
                return RefuseSave(Texts.OverwriteStopped("確かめている間に、既存のセーブが変わりました"));
            }

            var result = ticket != null ? _save.WriteConfirmed(ticket, content) : _save.Write(content);
            if (!result.Saved) { return RefuseSave(Texts.OverwriteStopped(result.Reason)); }
            SettleSaved(before);
            if (kind == ConfirmKind.StartNew)
            {
                Enter(candidate);
                return true;
            }

            AcceptSaved(now, stamped, showSuccessMessage: true);
            if (kind == ConfirmKind.SaveAndReturnToTitle) { ReturnToTitleInternal(); }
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
        /// 守っているセーブがあれば書かない。プレイヤーが保存を選んだとき（<paramref name="ask"/>）だけ、上書きを確かめる。
        /// </summary>
        private bool TrySaveCurrent(bool showSuccessMessage, ConfirmKind ask = ConfirmKind.None)
        {
            if (Game == null) { return false; }

            var before = BeginSave();
            var now = _clock.NowUtcSeconds;
            var candidate = Game.Clone();
            var stamped = candidate.TryStampSavedTime(now);
            var result = _save.Write(IncrementalSaveCodec.Encode(candidate));
            if (result.Saved)
            {
                SettleSaved(before);
                AcceptSaved(now, stamped, showSuccessMessage);
                return true;
            }

            if (result.Status != SaveWriteStatus.Blocked) { return RefuseSave($"保存に失敗しました：{result.Reason}"); }
            SettleSave(before);

            // 自動の保存は、遊びを遮らず SaveHoldNotice だけで知らせる
            if (ask == ConfirmKind.None) { return false; }
            if (!_save.CanAskOverwrite) { return RefuseSave($"保存していません。既存のセーブを読めないので、上書きを止めました：{result.Reason}"); }
            OpenConfirm(ask);
            return false;
        }

        private void AcceptSaved(long now, bool stamped, bool showSuccessMessage)
        {
            if (stamped)
            {
                Game!.TryStampSavedTime(now);
            }
            else
            {
                BannerMessage = Texts.Refusal(RefusalReason.NegativeElapsedTime);
            }

            _ticksSinceAutoSave = 0;
            if (Screen == ScreenState.Result)
            {
                IsResultSaved = true;
            }

            if (showSuccessMessage)
            {
                StatusMessage = "セーブしました。";
                RecordEvent(FlowEventKind.Saved);
            }
        }

        private void RecordEvent(FlowEventKind kind)
        {
            LastEvent = kind;
            _pendingEvent = kind;
        }

        private void EnterResult(bool alreadySaved)
        {
            Screen = ScreenState.Result;
            _guardsManualSave &= !IsInputReady;
            _inputGuardRemaining = ResultGuardSeconds;
            IsResultSaved = alreadySaved;
        }

        private void ReturnToTitleInternal()
        {
            Game = null;
            _tickAccumulator = 0.0;
            _inputGuardRemaining = 0.0;
            _ticksSinceAutoSave = 0;
            IsResultSaved = false;
            BannerMessage = "";
            StatusMessage = "";
            Screen = ScreenState.Title;
            _save.Reload();
        }
    }
}
