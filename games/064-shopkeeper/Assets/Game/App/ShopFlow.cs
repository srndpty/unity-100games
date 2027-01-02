using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,

        /// <summary>朝：仕入れ・陳列・値札。</summary>
        Morning,

        /// <summary>営業：客が来て交渉する。</summary>
        Business,

        /// <summary>夜の報告。</summary>
        Night,

        Paused,
        Result,

        /// <summary>上書き・保存せずに離れることの確認（<see cref="ShopFlow.Confirming"/>）。</summary>
        Confirm,
    }

    /// <summary>確かめている操作。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>既存のセーブを新しい店で置き換えて始める。</summary>
        StartNew,

        /// <summary>既存のセーブを今朝の状態で置き換える。</summary>
        SaveMorning,

        /// <summary>今朝のセーブがないままタイトルへ戻る。</summary>
        LeaveTitle,
    }

    /// <summary>今の店をタイトルへ戻ったときに、どこから続けられるか。</summary>
    public enum SaveStanding
    {
        /// <summary>遊んでいない・試合が終わった。</summary>
        None,

        /// <summary>今朝のセーブがあり、その後は何もしていない。</summary>
        Current,

        /// <summary>今朝のセーブはあるが、その後の今日の進みは入っていない。</summary>
        DayInProgress,

        /// <summary>今朝のセーブに失敗し、この店の前の朝のセーブだけがある。</summary>
        Behind,

        /// <summary>この店は 1 度も保存できていない（書き込みの失敗）。</summary>
        NeverSaved,

        /// <summary>この店は 1 度も保存できていない（読めない・別のセーブを守るために保留している）。</summary>
        Held,
    }

    /// <summary>営業の画面の段。客が入ってくる → カウンターで交渉 → 帰る → 次の客。</summary>
    public enum Visit
    {
        /// <summary>客がいない（営業の始め・最後の客が帰った後）。</summary>
        None,

        /// <summary>客が入ってきて棚を見ている（手に取る品は決まっている）。</summary>
        Entering,

        /// <summary>カウンターで交渉中（値段を出せる）。</summary>
        Haggling,

        /// <summary>客が帰っていく（売れた・決まらなかった・見るだけ）。</summary>
        Leaving,
    }

    /// <summary>Flow が Core へ送った命令の種類（操縦役とテストが実行を照合する）。</summary>
    public enum CommandKind
    {
        None,
        Buy,
        Shelve,
        Unshelve,
        SetTag,
        Open,
        NextCustomer,
        Offer,
        Accept,
        Decline,
        NextDay,
    }

    /// <summary>
    /// Flow が Core へ送った命令の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、命令の種類・品だけでなく
    /// 数・値札・値段・交渉の相手・日・試合まで照合する（P2-9）。値札は変えた後の %、値段は提示・受け入れの額、それ以外は 0。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, int day, CommandKind kind, int item, int quantity, int percent, int price, int visitor, Outcome outcome)
        {
            Index = index;
            Serial = serial;
            Day = day;
            Kind = kind;
            Item = item;
            Quantity = quantity;
            Percent = percent;
            Price = price;
            Visitor = visitor;
            Outcome = outcome;
        }

        public int Index { get; }
        public int Serial { get; }
        public int Day { get; }
        public CommandKind Kind { get; }
        public int Item { get; }
        public int Quantity { get; }
        public int Percent { get; }
        public int Price { get; }
        public int Visitor { get; }
        public Outcome Outcome { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・{Day} 日目）{Kind}（品 {Item}・数 {Quantity}・{Percent}%・{Price} G・客 {Visitor}）{Outcome}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む Tick に効かせる（022・056）。その時刻までの Tick で画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// Tick が進むのは朝・営業・夜の画面だけ（客の出入りの演出と案内の時計）。一時停止・フォーカス喪失の間は止まる（044）。
    /// セーブは新しい店の始めと毎朝の始めに書き、試合が終わったら消す。営業の途中は保存しない（続きからは、最後に保存できた朝に戻る）。
    /// 既存のセーブは <see cref="SnapshotSave{T}"/> が守る。読めない・別のセーブには、確かめるまで書かず、書けた・引き継いだセーブだけを消す。
    /// </summary>
    public sealed class ShopFlow
    {
        public const int TitleStart = 0;
        public const int TitleContinue = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;

        /// <summary>今朝のセーブがないときだけ出す。</summary>
        public const int PauseSave = 2;
        public const int PauseCount = 3;

        public const int ConfirmNo = 0;
        public const int ConfirmYes = 1;
        public const int ConfirmCount = 2;

        /// <summary>確認を開いた・閉じた直後に、決定・戻る・クリックを捨てる時間（秒）。ダブルクリックと連打が次の画面に効かない。</summary>
        public const double ConfirmGuardSeconds = 0.5;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private double _confirmSince = double.MinValue;
        private bool _confirmationDrawn;
        private bool _awaitsRedraw;

        /// <summary>確認で最後に当てた方向と、「はい」を選んでいる間に届いた古い決定の時刻。どちらより前の入力も、後から届くことがある。</summary>
        private double _lastDirection = double.MinValue;
        private double _lateDecision = double.MinValue;

        /// <summary>何を選んでいたか分からなくなり、「やめる」へ戻した。描き直すまでの決定は、その選択を見て押したものではない。</summary>
        private bool _doubted;
        private double _doubtDrawnAt = double.MinValue;
        private readonly ShopRules _rules;
        private readonly SnapshotSave<ShopRun> _save;
        private readonly FlowSettings _settings;
        private const int LogSize = 16;

        private readonly List<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();

        /// <summary>今の店が最後に書けた・引き継いだセーブを消す権限。1 度も書けていなければ null。</summary>
        private SaveOwnership? _ownSave;

        /// <summary>終わった試合の、まだ消せていないセーブを消す権限。</summary>
        private SaveOwnership? _staleSave;

        /// <summary>今朝の始めの状態（符号化した文字列）。営業中に保存し直すときも、書くのはこれ。</summary>
        private string _morning = "";
        private int _ownDay;
        private bool _dayTouched;
        private OverwriteTicket? _confirmTicket;
        private string? _confirmTarget;
        private FlowScreen _confirmFrom;
        private double _guardUntil = double.NaN;
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private bool _focusNotified;
        private double _focusRegainedAt = double.NaN;
        private FlowScreen _pausedFrom;

        public ShopFlow(ShopConfig config, ISaveStore store, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _rules = ShopRules.Create(config);
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _save = new SnapshotSave<ShopRun>(store, Decode);
            DescribeSave();
        }

        public ShopRules Rules => _rules;

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面の切り替え・選択・値・案内の変化で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>
        /// クリックの照合に使う版。画面・営業の段・交渉の 1 手ごとに進む（1 回目と 2 回目で意味が変わる操作の二重押しを捨てる、046）。
        /// 朝の品の行のボタンは品の番号を持つので、仕入れ・陳列では進めない（同じフレームの 2 回押しは 2 個になる）。
        /// </summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null）。</summary>
        public ShopRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。読み込みでも進む。</summary>
        public int Serial { get; private set; }

        /// <summary>「続きから」で遊べるセーブがある（終わった試合の消し残しは数えない）。</summary>
        public bool CanContinue => _staleSave == null && _save.Existing == ExistingSave.Valid;

        /// <summary>戻れる朝の日。遊んでいる間は今の店のセーブだけを数え、別の試合のセーブは数えない。なければ 0。</summary>
        public int SavedDay => Run != null ? _ownDay : CanContinue ? _save.Stored?.Day ?? 0 : 0;

        /// <summary>今朝のセーブがない理由。保存できていれば空。取引の案内（<see cref="Notice"/>）とは別に、保存できるまで出し続ける。</summary>
        public string SaveProblem { get; private set; } = "";

        /// <summary>今朝のセーブに失敗した・保留している。</summary>
        public bool SaveFailed => SaveProblem.Length > 0;

        /// <summary>今の店には、遊んでいる日より前の朝のセーブしかない（1 つもない場合を含む）。</summary>
        public bool SaveBehind => Run != null && SavedDay < Run.Day;

        public SaveStanding Standing =>
            Run == null || Run.Finished ? SaveStanding.None
            : !SaveFailed ? (_dayTouched ? SaveStanding.DayInProgress : SaveStanding.Current)
            : _ownDay > 0 ? SaveStanding.Behind
            : _save.IsProtected ? SaveStanding.Held : SaveStanding.NeverSaved;

        /// <summary>一時停止の項目の数。</summary>
        public int PauseItems => SaveFailed ? PauseCount : PauseSave;

        public ConfirmKind Confirming { get; private set; }

        /// <summary>確認の画面に出す文。</summary>
        public string ConfirmQuestion { get; private set; } = "";

        /// <summary>画面に出す案内（拒否の理由・交渉の結果、タイトルと結果ではセーブの読み込み・削除の結果）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        /// <summary>案内が拒否・失敗か（赤で出す）。</summary>
        public bool NoticeIsWarning { get; private set; }

        public int NoticeTicks { get; private set; }

        /// <summary>朝に選んでいる品の行。</summary>
        public int Row { get; private set; }

        public Visit Visit { get; private set; }

        /// <summary>今の段の残り Tick（入ってくる・帰っていく）。</summary>
        public int VisitTicks { get; private set; }

        /// <summary>段の始めの Tick 数（演出の進み具合）。</summary>
        public int VisitLength { get; private set; }

        /// <summary>今の（直前の）客。営業の始めは null。</summary>
        public Visitor? Visitor { get; private set; }

        /// <summary>今の客が手に取った品（見るだけなら -1）。</summary>
        public int VisitItem { get; private set; } = -1;

        /// <summary>交渉で次に出す値段。</summary>
        public int OfferPrice { get; private set; }

        /// <summary>Core へ送った命令の数・最後の命令と結果（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        public CommandKind LastCommand { get; private set; }

        public int LastItem { get; private set; } = -1;

        public Outcome LastOutcome { get; private set; }

        /// <summary>最近送った命令（古い順に最大 16 件）。</summary>
        public IReadOnlyList<CommandRecord> Log => _log;

        /// <summary>通し番号 <paramref name="index"/> の命令の記録（もう残っていない・まだなら null）。</summary>
        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        public static string RejectText(Reject reason) => reason switch
        {
            Reject.WrongPhase => "いまはできません",
            Reject.BadItem => "その品はありません",
            Reject.BadQuantity => "数が正しくありません",
            Reject.NoSupply => "問屋にもう在庫がありません",
            Reject.NoFunds => "お金が足りません",
            Reject.WarehouseFull => "倉庫がいっぱいです",
            Reject.NotInWarehouse => "倉庫にありません（先に仕入れます）",
            Reject.ShelfFull => $"棚に並べられるのは {ShopConfig.ShelfKinds} 種までです",
            Reject.ShelfItemFull => "この品の棚がいっぱいです",
            Reject.NotOnShelf => "棚にありません",
            Reject.BadTag => $"値札は {ShopConfig.MinTag}〜{ShopConfig.MaxTag}% です",
            Reject.DealActive => "お客さまと交渉中です",
            Reject.NoDeal => "交渉中のお客さまがいません",
            Reject.BadPrice => "その値段は出せません",
            Reject.NoOffersLeft => $"値段を出せるのは {ShopConfig.MaxOffers} 回までです（受け入れるか断る）",
            Reject.NoCounter => "お客さまはまだ値段を言っていません",
            _ => reason.ToString(),
        };

        /// <summary>交渉で値段を上げ下げする刻み（基準価格の 5%、1 以上）。</summary>
        public int OfferStep(int item) => Math.Max(1, _rules.Item(item).BasePrice * ShopConfig.TagStep / 100);

        // ---- 入力 ----

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は捨てる。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            // 起きた順に当てる。同じ時刻と、時刻のない入力は受け取った順。
            var at = _intents.Count;
            while (at > 0 && _intents[at - 1].Time > intent.Time) { at--; }
            _intents.Insert(at, intent);
        }

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents[0];
                _intents.RemoveAt(0);
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                var serial = Serial;
                var pick = PickVersion;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの Tick で画面・段が変わった（客が来た・帰った）なら、この入力は前の画面で押したもの。残りも捨てる
                if (Screen != screen || Serial != serial || PickVersion != pick)
                {
                    _intents.Clear();
                    break;
                }

                // 確認を開いた・閉じた直後の決定とクリックは、前の画面に向けた連打とみなす。選ぶ操作は止めない
                if (!CanApply(intent)) { continue; }
                if (time < _guardUntil && (intent.IsPointer || intent.Key is InputKey.Confirm or InputKey.Cancel))
                {
                    // 初めの選択が「やめる」のキーと違い、クリックは「はい」を直に指しうるので、確認の間は連打が続く限り受け付けない
                    if (intent.IsPointer && Screen == FlowScreen.Confirm) { _guardUntil = Math.Max(_guardUntil, time + ConfirmGuardSeconds); }
                    continue;
                }

                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから Tick を進める（テスト・撮影・操縦役）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var intent = _intents[0];
                _intents.RemoveAt(0);
                if (!CanApply(intent)) { continue; }
                var confirming = InConfirmation;
                ApplyOne(intent);
                if (!confirming && InConfirmation && double.IsFinite(intent.Time))
                {
                    _confirmSince = Math.Max(_confirmSince, intent.Time);
                }
            }
        }

        private bool InConfirmation => Screen == FlowScreen.Confirm;

        /// <summary>確認を初めて（フォーカスを取り戻したら、もう一度）HUD に反映した時刻。ふだんの再描画やカーソル移動では更新しない。</summary>
        public void MarkConfirmationDrawn(double time)
        {
            if (!InConfirmation || !double.IsFinite(time)) { return; }
            if (_doubted)
            {
                // 戻した選択が見えた。この後の決定は受け付ける。
                _doubted = false;
                _doubtDrawnAt = time;
            }

            if (_confirmationDrawn && !_awaitsRedraw) { return; }
            _confirmationDrawn = true;
            _awaitsRedraw = false;
            _confirmSince = Math.Max(_confirmSince, time);
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力を捨て、試合中なら一時停止にする（戻っても手で再開する）。
        /// 戻ったときは時刻を覚え、その前後に起きたクリック（ウィンドウを選び直すクリック）を捨てる（010）。
        /// </summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            // 起動時の最初の通知は従来どおり扱い、重複通知では復帰クリックの猶予を動かさない。
            if (_focusNotified && HasFocus == hasFocus) { return; }
            _focusNotified = true;
            // 復帰しても、描き直すまでは確認への押下を受け付けない（失う前の選択を見たままの操作を当てない）。
            if (hasFocus && !HasFocus && InConfirmation && double.IsFinite(time))
            {
                _confirmSince = Math.Max(_confirmSince, time);
                _awaitsRedraw = true;
            }

            HasFocus = hasFocus;
            if (hasFocus)
            {
                _focusRegainedAt = time;
                return;
            }

            DropInput();
            if (IsTicking) { Pause(); }
        }

        /// <summary>入力の受け口が止まった（部品の無効化）。届かない解放・取消・方向があるので、フォーカスを失った時と同じに扱い、確認は描き直すまで受け付けない。</summary>
        public void ResetInput()
        {
            DropInput();
            if (InConfirmation) { _awaitsRedraw = true; }
        }

        private void DropInput()
        {
            _intents.Clear();
            // 消えた入力が「やめる」のつもりだったかもしれないので、見ていない間に承認の選択を残さない（承認には選び直しを求める）。
            if (InConfirmation) { MenuCursor = ConfirmNo; }
        }

        /// <summary>
        /// 新しい店をはじめる（タイトルの「はじめから」・結果の「もう一度」・撮影とテスト）。
        /// 失うかもしれないセーブがあれば、始めずに確かめる。読めないだけなら始めて、保存を保留する。
        /// タイトルと結果のほかでは何もしない（今の店を捨てない。確認中に呼んでも、確認の相手と戻り先を上書きしない）。
        /// </summary>
        public void StartNew()
        {
            if (Screen is not (FlowScreen.Title or FlowScreen.Result)) { return; }
            RemoveStale();

            // 案内した後の変化（復旧・別のセーブ）を見落とさない
            var existing = _save.Reload();
            var onlyStale = _staleSave != null && existing == ExistingSave.Valid && !_save.Found && Same(_save.Content, _staleSave.Content);
            if (existing != ExistingSave.Missing && existing != ExistingSave.Unreadable && !onlyStale)
            {
                // 消し残しが片付いたなら、前の失敗の案内を確認の後ろと戻った先に残さない
                if (_staleSave == null) { ClearNotice(); }
                OpenConfirm(ConfirmKind.StartNew);
                return;
            }

            BeginNew(NewRun(), null);
            WriteMorning();
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Run != null && Screen is FlowScreen.Morning or FlowScreen.Business or FlowScreen.Night;

        private void AdvanceTo(double time)
        {
            if (!IsTicking || !HasFocus) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            var screen = Screen;
            while (_ticksDone < target && IsTicking && _frameBudget > 0)
            {
                _ticksDone++;
                _frameBudget--;
                var origin = _origin;
                var done = _ticksDone;
                TickOnce();

                // Tick の中で画面が替わった（最後の客が帰って夜になった）ら、時計は初期化せず同じ原点と数えた Tick を引き継ぎ、
                // 残りの Tick は次の呼び出しで新しい画面に回す（時間を二重にも数えず、捨てもしない。秒の足し引きで丸めがずれない、062）
                if (Screen != screen)
                {
                    _origin = origin;
                    _ticksDone = done;
                    break;
                }
            }
        }

        private void RestartClock()
        {
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }

        private void TickOnce()
        {
            if (!IsTicking || !HasFocus) { return; }
            if (NoticeTicks > 0 && --NoticeTicks == 0)
            {
                Notice = "";
                Version++;
            }

            if (Screen != FlowScreen.Business || VisitTicks <= 0) { return; }
            VisitTicks--;
            Version++;
            if (VisitTicks > 0) { return; }
            if (Visit == Visit.Entering)
            {
                if (Run!.Deal != null) { BeginHaggle(); }
                else { SetVisit(Visit.Leaving, _settings.LeaveTicks); }
            }
            else if (Visit == Visit.Leaving)
            {
                NextCustomer();
            }
        }

        // ---- 内部：入力 ----

        // 無効なクリックは受付待ちの延長にも使わない。
        private bool CanApply(Intent intent)
        {
            if (InConfirmation && double.IsFinite(intent.Time) && (_awaitsRedraw || intent.Time < _confirmSince)) { return false; }
            if (!intent.IsPointer) { return true; }
            if (intent.Version != PickVersion) { return false; }

            // 取消を取りこぼしたかもしれない間のクリックは、描き直した確認を見て押したものではない。
            if (InConfirmation && double.IsFinite(intent.Time) && (_doubted || intent.Time < _doubtDrawnAt)) { return false; }
            if (double.IsFinite(_focusRegainedAt) && double.IsFinite(intent.Time) &&
                intent.Time >= _focusRegainedAt - _settings.FocusGuardSeconds &&
                intent.Time <= _focusRegainedAt + _settings.FocusGuardSeconds) { return false; }
            return !InConfirmation || (intent.Target == PickTarget.Menu && intent.Value >= 0 && intent.Value < ConfirmCount);
        }

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            var pick = PickVersion;
            try { Apply(intent); }
            finally
            {
                // 保存領域の例外で抜けても、前の画面の入力を残さない
                if (Screen != screen || PickVersion != pick) { _intents.Clear(); }
            }
        }

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.Late)
            {
                if (InConfirmation) { ApplyLate(intent.Key, intent.Time); }
                return;
            }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.IsPointer || intent.Key is InputKey.Confirm or InputKey.Cancel) { ToTitle(); }
                    break;
                case FlowScreen.Morning:
                    ApplyMorning(intent);
                    break;
                case FlowScreen.Business:
                    ApplyBusiness(intent);
                    break;
                case FlowScreen.Night:
                    if (IsKey(intent, InputKey.Cancel)) { Pause(); }
                    else if (IsKey(intent, InputKey.Confirm) || IsPick(intent, PickTarget.Next)) { EndNight(); }
                    break;
                case FlowScreen.Paused:
                    if (IsKey(intent, InputKey.Cancel)) { Resume(); }
                    else { Menu(intent, PauseItems, ConfirmPause); }
                    break;
                case FlowScreen.Confirm:
                    if (IsKey(intent, InputKey.Cancel)) { CancelConfirm(); }
                    else if (intent.IsPointer || FollowsChoice(intent.Key, intent.Time)) { Menu(intent, ConfirmCount, DecideConfirm); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private static bool IsKey(Intent i, InputKey key) => i.Kind == IntentKind.Key && i.Key == key;

        private static bool IsPick(Intent i, PickTarget target) => i.Kind == IntentKind.Pick && i.Target == target;

        private void ApplyMorning(Intent intent)
        {
            var run = Run!;
            if (intent.Kind == IntentKind.Key)
            {
                switch (intent.Key)
                {
                    case InputKey.Up: SelectRow((Row + ShopConfig.ItemCount - 1) % ShopConfig.ItemCount); break;
                    case InputKey.Down: SelectRow((Row + 1) % ShopConfig.ItemCount); break;
                    case InputKey.Left: Tag(Row, -ShopConfig.TagStep); break;
                    case InputKey.Right: Tag(Row, ShopConfig.TagStep); break;
                    case InputKey.Buy: Command(CommandKind.Buy, Row, () => run.Buy(Row, 1), quantity: 1); break;
                    case InputKey.Shelve: Command(CommandKind.Shelve, Row, () => run.Shelve(Row, 1), quantity: 1); break;
                    case InputKey.Unshelve: Command(CommandKind.Unshelve, Row, () => run.Unshelve(Row, 1), quantity: 1); break;
                    case InputKey.Confirm: OpenShop(); break;
                    case InputKey.Cancel: Pause(); break;
                    default: break;
                }

                return;
            }

            var item = intent.Value;
            if (intent.Target is not (PickTarget.Open) && (item < 0 || item >= ShopConfig.ItemCount)) { return; }
            switch (intent.Target)
            {
                case PickTarget.Row: SelectRow(item); break;
                case PickTarget.Buy: SelectRow(item); Command(CommandKind.Buy, item, () => run.Buy(item, 1), quantity: 1); break;
                case PickTarget.Shelve: SelectRow(item); Command(CommandKind.Shelve, item, () => run.Shelve(item, 1), quantity: 1); break;
                case PickTarget.Unshelve: SelectRow(item); Command(CommandKind.Unshelve, item, () => run.Unshelve(item, 1), quantity: 1); break;
                case PickTarget.TagDown: SelectRow(item); Tag(item, -ShopConfig.TagStep); break;
                case PickTarget.TagUp: SelectRow(item); Tag(item, ShopConfig.TagStep); break;
                case PickTarget.Open: OpenShop(); break;
                default: break;
            }
        }

        private void ApplyBusiness(Intent intent)
        {
            if (IsKey(intent, InputKey.Cancel))
            {
                Pause();
                return;
            }

            if (Visit != Visit.Haggling || Run!.Deal == null) { return; }
            var run = Run;
            var deal = run.Deal!;
            var step = OfferStep(deal.Item);
            var target = intent.Kind == IntentKind.Pick ? intent.Target : intent.Key switch
            {
                InputKey.Up or InputKey.Right => PickTarget.OfferUp,
                InputKey.Down or InputKey.Left => PickTarget.OfferDown,
                InputKey.Confirm => PickTarget.Offer,
                InputKey.Accept => PickTarget.Accept,
                InputKey.Decline => PickTarget.Decline,
                _ => PickTarget.Menu,
            };

            switch (target)
            {
                case PickTarget.OfferUp: SetOffer(OfferPrice + step); break;
                case PickTarget.OfferDown: SetOffer(OfferPrice - step); break;
                case PickTarget.Offer:
                    Cues.Offer++;
                    Command(CommandKind.Offer, deal.Item, () => run.Offer(OfferPrice), price: OfferPrice, visitor: deal.Visitor);
                    AfterDealStep(deal);
                    break;
                case PickTarget.Accept:
                    Command(CommandKind.Accept, deal.Item, run.Accept, price: deal.Counter, visitor: deal.Visitor);
                    AfterDealStep(deal);
                    break;
                case PickTarget.Decline:
                    Command(CommandKind.Decline, deal.Item, run.Decline, visitor: deal.Visitor);
                    AfterDealStep(deal);
                    break;
                default:
                    break;
            }
        }

        private void SelectRow(int row)
        {
            if (Row == row) { return; }
            Row = row;
            Cues.Cursor++;
            Version++;
        }

        private void Tag(int item, int delta)
        {
            var run = Run!;
            var next = run.Tags[item] + delta;
            if (next < ShopConfig.MinTag || next > ShopConfig.MaxTag)
            {
                Cues.Reject++;
                SetNotice(RejectText(Reject.BadTag), true);
                return;
            }

            Command(CommandKind.SetTag, item, () => run.SetTag(item, next), percent: next);
        }

        private void SetOffer(int price)
        {
            var deal = Run!.Deal!;
            var clamped = Math.Max(1, Math.Min(_rules.Item(deal.Item).MaxOffer, price));
            if (clamped == OfferPrice) { return; }
            OfferPrice = clamped;
            Cues.Cursor++;
            Version++;
        }

        /// <summary>Core の命令を 1 つ送り、結果を記録して音と案内にする。</summary>
        private Outcome Command(CommandKind kind, int item, Func<Outcome> send, int quantity = 0, int percent = 0, int price = 0, int visitor = -1)
        {
            var day = Run!.Day;
            var o = send();
            Executed++;
            LastCommand = kind;
            LastItem = item;
            LastOutcome = o;
            _log.Add(new CommandRecord(Executed, Serial, day, kind, item, quantity, percent, price, visitor, o));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (!o.Accepted)
            {
                Cues.Reject++;
                SetNotice(RejectText(o.Reason), true);
                return o;
            }

            _dayTouched = true;
            var run = Run!;
            foreach (var e in run.Events)
            {
                switch (e.Kind)
                {
                    case EventKind.Bought:
                        Cues.Buy++;
                        SetNotice($"{_rules.Item(e.Item).Name}を {e.Quantity} 個仕入れました（{e.Amount} G）", false);
                        break;
                    case EventKind.Shelved:
                    case EventKind.Unshelved:
                        Cues.Shelve++;
                        break;
                    case EventKind.TagChanged:
                        Cues.Tag++;
                        break;
                    case EventKind.Countered:
                        Cues.Counter++;
                        break;
                    case EventKind.MoodDown:
                        Cues.MoodDown++;
                        break;
                    case EventKind.Sold:
                        Cues.Sold++;
                        SetNotice($"{_rules.Item(e.Item).Name}が {e.Amount} G で売れました", false);
                        break;
                    case EventKind.Walked:
                        Cues.Walked++;
                        SetNotice("お客さまは買わずに帰りました（品は棚へ戻ります）", true);
                        break;
                    default:
                        break;
                }
            }

            return o;
        }

        private void AfterDealStep(Deal deal)
        {
            PickVersion++;
            if (deal.IsActive) { return; }
            SetVisit(Visit.Leaving, _settings.LeaveTicks);
        }

        /// <summary>
        /// 確認への方向・決定が、今の選択に続けて押されたものか。違えば「やめる」へ戻して選び直しを求める。
        /// 複数の端末の入力は、押した順に届くとは限らない。
        /// </summary>
        private bool FollowsChoice(InputKey key, double time)
        {
            if (!double.IsFinite(time)) { return true; }
            var direction = key is InputKey.Up or InputKey.Down;
            if (!direction && key != InputKey.Confirm) { return true; }
            var follows = direction ? time > _lateDecision : time >= _lastDirection;
            if (direction) { _lastDirection = Math.Max(_lastDirection, time); }

            // 戻した「やめる」を描く前の方向・決定は、戻る前の選択を見て押したもの。届くのが描いた後でも使わない。
            if (_doubted || time < _doubtDrawnAt) { return false; }
            if (follows) { return true; }
            DoubtChoice();
            return false;
        }

        /// <summary>
        /// 端末が採用しない古い押下。押し直しか前の状態の再通知かを区別できないので、方向は選択を戻し、
        /// 決定は「やめる」を選んでいたと分かるときだけ取消にする。どちらも承認にはしない。
        /// </summary>
        private void ApplyLate(InputKey key, double time)
        {
            if (key is InputKey.Up or InputKey.Down)
            {
                if (time >= _lastDirection || time <= _lateDecision) { DoubtChoice(); }
                return;
            }

            if (key != InputKey.Confirm) { return; }
            if (_doubted || time <= _lastDirection) { DoubtChoice(); }
            else if (MenuCursor == ConfirmNo) { CancelConfirm(); }
            else { _lateDecision = Math.Max(_lateDecision, time); }
        }

        private void DoubtChoice()
        {
            MenuCursor = ConfirmNo;
            _doubted = true;
            Version++;
        }

        private void ForgetChoiceTimes()
        {
            _lastDirection = _lateDecision = _doubtDrawnAt = double.MinValue;
            _doubted = false;
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (intent.Target != PickTarget.Menu || intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                Version++;
                confirm();
                return;
            }

            switch (intent.Key)
            {
                case InputKey.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Confirm:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            switch (MenuCursor)
            {
                case TitleStart:
                    Cues.Choose++;
                    StartNew();
                    break;
                case TitleContinue:
                    Continue();
                    break;
                case TitleHowTo:
                    Cues.Choose++;
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmPause()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case PauseResume:
                    Resume();
                    break;
                case PauseTitle:
                    // 今朝のセーブがあれば、失うのは今日の進みだけ（項目の文で知らせる）。なければ確かめる
                    if (SaveFailed) { OpenConfirm(ConfirmKind.LeaveTitle); }
                    else { ToTitle(); }
                    break;
                case PauseSave:
                    RetrySave();
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartNew(); }
            else { ToTitle(); }
        }

        private ShopRun NewRun() => new(_rules, _nextSeed);

        private void BeginNew(ShopRun run, SaveOwnership? ownSave)
        {
            // 再プレイは新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Begin(run, ownSave);
        }

        /// <summary>続きから：読めたセーブを引き継ぐ。セーブはその朝の始めの状態そのものなので、書き直さない。</summary>
        private void Continue()
        {
            if (!RemoveStale())
            {
                Cues.Reject++;
                return;
            }

            // 見つけたセーブは TryTake が読み直す
            if (!_save.Found) { _save.Reload(); }
            if (_save.Existing == ExistingSave.Valid && _save.TryTake(out var run, out var ownSave))
            {
                Cues.Choose++;
                Begin(run, ownSave);
                return;
            }

            Cues.Reject++;
            ClearNotice();
            if (_save.Existing == ExistingSave.Missing) { SetNotice("続きのセーブがありません", true); }
            else { DescribeSave(); }
        }

        /// <summary>試合の始め（どれも朝）。<paramref name="ownSave"/> は、この朝の状態で既に保存されているセーブの権限（なければ null）。</summary>
        private void Begin(ShopRun run, SaveOwnership? ownSave)
        {
            Run = run;
            Serial++;
            ClearVisit();
            _ownSave = ownSave;
            _ownDay = ownSave != null ? run.Day : 0;
            SaveProblem = "";
            EnterMorning(ownSave?.Content ?? ShopSaveCodec.Encode(run));
        }

        /// <summary>朝に入る。保存は、画面を替えた後に呼び出し側が行う。</summary>
        private void EnterMorning(string content)
        {
            _morning = content;
            _dayTouched = false;
            Row = 0;
            ClearNotice();
            SetScreen(FlowScreen.Morning);
        }

        private void OpenShop()
        {
            var run = Run!;
            var o = Command(CommandKind.Open, -1, run.Open);
            if (!o.Accepted) { return; }
            Cues.Choose++;
            ClearNotice();
            SetScreen(FlowScreen.Business);
            NextCustomer();
        }

        /// <summary>次の客を迎える。その日の客が全て来た後なら店を閉めて夜にする。</summary>
        private void NextCustomer()
        {
            var run = Run!;
            var o = Command(CommandKind.NextCustomer, -1, run.NextCustomer);
            if (!o.Accepted) { throw new InvalidOperationException($"次の客を迎えられません：{o.Reason}"); }
            if (run.Phase == Phase.Night)
            {
                ClearVisit();
                Cues.Night++;
                SetScreen(FlowScreen.Night);
                return;
            }

            var index = run.NextVisitor - 1;
            Visitor = run.Plan.Visitors[index];
            VisitItem = run.Deal?.Item ?? -1;
            Cues.Door++;
            SetVisit(Visit.Entering, _settings.EnterTicks);
        }

        private void BeginHaggle()
        {
            var deal = Run!.Deal!;
            OfferPrice = deal.TagPrice;
            SetVisit(Visit.Haggling, 0);
        }

        private void SetVisit(Visit visit, int ticks)
        {
            Visit = visit;
            VisitTicks = ticks;
            VisitLength = ticks;
            PickVersion++;
            Version++;
        }

        private void ClearVisit()
        {
            Visit = Visit.None;
            VisitTicks = 0;
            VisitLength = 0;
            Visitor = null;
            VisitItem = -1;
            OfferPrice = 0;
        }

        private void EndNight()
        {
            var run = Run!;
            var o = Command(CommandKind.NextDay, -1, run.NextDay);
            if (!o.Accepted) { return; }
            Cues.Choose++;
            if (run.Finished)
            {
                ClearNotice();
                if (run.Succeeded) { Cues.Success++; }
                else { Cues.Failure++; }
                MenuCursor = ResultAgain;
                SetScreen(FlowScreen.Result);
                RetireSave();
                return;
            }

            EnterMorning(ShopSaveCodec.Encode(run));
            WriteMorning();
        }

        private void Pause()
        {
            _pausedFrom = Screen;
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            Cues.Choose++;
            SetScreen(_pausedFrom);
        }

        private void ToTitle()
        {
            Run = null;
            ClearVisit();
            MenuCursor = TitleStart;
            _ownSave = null;
            _ownDay = 0;
            SaveProblem = "";
            ClearNotice();

            // 保存領域が例外を投げても、店のない一時停止・結果や、相手を忘れた確認の画面を残さない
            SetScreen(FlowScreen.Title);
            try
            {
                if (RemoveStale()) { _save.Reload(); }
            }
            finally
            {
                if (_staleSave == null) { DescribeSave(); }
                else if (Notice.Length == 0) { SetNotice("終わった試合のセーブを消し終えていません（次に始める・続けるときにやり直します）", true); }
            }
        }

        // ---- 内部：確認 ----

        /// <summary>確認を開く。相手は、今説明するセーブに固定する。</summary>
        private void OpenConfirm(ConfirmKind kind)
        {
            var overwrites = kind != ConfirmKind.LeaveTitle;
            _confirmTicket = overwrites ? _save.AskOverwrite() : null;
            _confirmTarget = overwrites ? _save.Content : null;
            _confirmFrom = Screen;
            _confirmationDrawn = false;
            ForgetChoiceTimes();
            if (double.IsFinite(_now)) { _confirmSince = Math.Max(_confirmSince, _now); }
            Confirming = kind;
            ConfirmQuestion = Question(kind);
            MenuCursor = ConfirmNo;
            _guardUntil = _now + ConfirmGuardSeconds;
            SetScreen(FlowScreen.Confirm);
        }

        private string Question(ConfirmKind kind)
        {
            if (kind == ConfirmKind.LeaveTitle)
            {
                return _ownDay == 0
                    ? "この店は一度もセーブできていません。\nタイトルへ戻ると、この店の進みを全て失います。"
                    : $"今朝のセーブができていません。\nタイトルへ戻ると、{_ownDay} 日目の朝より後の進みを失います。";
            }

            var what = _save.Existing switch
            {
                ExistingSave.Valid => _save.Stored == null ? "既存のセーブがあります。" : $"{_save.Stored.Day} 日目の朝（所持金 {_save.Stored.Funds} G）のセーブがあります。",
                ExistingSave.Vanished => "読めなかったセーブが見つからなくなりました。戻ってくるかもしれません。",
                _ => $"既存のセーブを読めません：{_save.ExistingReason}",
            };
            return what + (kind == ConfirmKind.StartNew ? "\n新しい店のセーブで置き換えます。" : $"\n今の店の {Run!.Day} 日目の朝のセーブで置き換えます。") + "元には戻せません。";
        }

        private FlowScreen CloseConfirm()
        {
            Confirming = ConfirmKind.None;
            ConfirmQuestion = "";
            _confirmTicket = null;
            _confirmTarget = null;
            _guardUntil = _now + ConfirmGuardSeconds;
            return _confirmFrom;
        }

        private void CancelConfirm()
        {
            Cues.Choose++;
            _save.CancelOverwrite();
            var kind = Confirming;
            Back(CloseConfirm(), kind);
        }

        private void Back(FlowScreen from, ConfirmKind kind)
        {
            if (from == FlowScreen.Title)
            {
                ToTitle();
                return;
            }

            MenuCursor = kind == ConfirmKind.LeaveTitle ? PauseTitle : kind == ConfirmKind.SaveMorning ? PauseSave : ResultAgain;
            SetScreen(from);
        }

        private void DecideConfirm()
        {
            if (MenuCursor == ConfirmNo)
            {
                CancelConfirm();
                return;
            }

            Cues.Choose++;
            var (kind, ticket, target) = (Confirming, _confirmTicket, _confirmTarget);
            var from = CloseConfirm();
            if (kind == ConfirmKind.LeaveTitle)
            {
                ToTitle();
                return;
            }

            var run = kind == ConfirmKind.StartNew ? NewRun() : null;
            SaveOwnership? saved;
            string reason;
            try { saved = Overwrite(ticket, target, run != null ? ShopSaveCodec.Encode(run) : _morning, out reason); }
            catch
            {
                // 相手を忘れた確認の画面を残さない
                Back(from, kind);
                throw;
            }

            if (saved != null)
            {
                if (run != null)
                {
                    _staleSave = null;
                    BeginNew(run, saved);
                    return;
                }

                Saved(saved);
                BackToPause();
                return;
            }

            // 許可はこの 1 回だけ。始めずに、元の画面で理由を出す
            Cues.Reject++;
            Back(from, kind);
            if (kind == ConfirmKind.SaveMorning)
            {
                SetSaveProblem($"セーブを置き換えませんでした：{reason}");
                return;
            }

            SetNotice($"セーブを置き換えられないので、始めませんでした：{reason}" + (Notice.Length > 0 ? "\n" + Notice : ""), true);
        }

        /// <summary>確かめた相手と同じときだけ、1 回書く。書けなければ null。</summary>
        private SaveOwnership? Overwrite(OverwriteTicket? ticket, string? target, string content, out string reason)
        {
            // 起動から読めているセーブには券が無いので、同じ相手かをここで比べる
            if (ticket == null && (_save.Reload() != ExistingSave.Valid || !Same(_save.Content, target)))
            {
                reason = "確かめている間に、既存のセーブが変わりました";
                return null;
            }

            var result = ticket != null ? _save.WriteConfirmed(ticket, content, out var ownership) : _save.Write(content, out ownership);
            reason = result.Reason;
            return ownership;
        }

        private void SetScreen(FlowScreen screen)
        {
            // 画面が替わるたびに時計を初期化する（一時停止の間の時間は数えず、再開した時刻から数え直す）
            Screen = screen;
            RestartClock();
            PickVersion++;
            Version++;
        }

        /// <summary>段が替わったら前の段の案内（仕入れた・売れた）を消す。</summary>
        private void ClearNotice()
        {
            Notice = "";
            NoticeTicks = 0;
            Version++;
        }

        private void SetNotice(string text, bool warning)
        {
            Notice = text;
            NoticeIsWarning = warning;
            NoticeTicks = _settings.NoticeTicks;
            Version++;
        }

        // ---- 内部：セーブ ----

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        private bool Decode(string content, out ShopRun value, out string reason)
        {
            var ok = ShopSaveCodec.TryDecode(_rules, content, out var run, out var error);
            value = run!;
            reason = error?.ToString() ?? "";
            return ok;
        }

        /// <summary>最後に読んだ結果をタイトルの案内にする（読み直さない）。</summary>
        private void DescribeSave()
        {
            switch (_save.Existing)
            {
                case ExistingSave.Unreadable:
                    SetNotice($"セーブを読めません：{_save.ExistingReason}\n「続きから」で読み直せます", true);
                    break;
                case ExistingSave.Rejected:
                    SetNotice($"セーブを読めません：{_save.ExistingReason}", true);
                    break;
                case ExistingSave.Vanished:
                    SetNotice(_save.ExistingReason, true);
                    break;
                case ExistingSave.Valid when _save.Found:
                    SetNotice($"セーブが見つかりました（{_save.Stored!.Day} 日目の朝）。「続きから」で遊べます", false);
                    break;
                default:
                    break;
            }
        }

        /// <summary>今朝の始めの状態を、確かめずに書く。書けなければ理由を <see cref="SaveProblem"/> に出して false（今の店は捨てない）。</summary>
        private bool WriteMorning()
        {
            // 例外で抜けたときに「保存できた」と見せない
            SetSaveProblem("朝のセーブを終えられませんでした");

            // 消せずに残した前の試合のセーブが、読めなかった間に「別のセーブ」扱いになっていれば、先に片付ける
            // 片付けられない間は保存も断られ、理由は SaveProblem に出る。取引の案内（Notice）には触れない
            if (_save.IsProtected) { TryRemoveStale(out _); }
            var result = _save.Write(_morning, out var ownership);
            if (ownership != null)
            {
                Saved(ownership);
                return true;
            }

            SetSaveProblem(result.Status == SaveWriteStatus.Blocked ? $"セーブを保留しています：{result.Reason}" : $"朝のセーブに失敗しました：{result.Reason}");
            return false;
        }

        /// <summary>一時停止から、今朝のセーブをやり直す。営業の途中でも、書くのは今朝の始めの状態。</summary>
        private void RetrySave()
        {
            if (WriteMorning())
            {
                BackToPause();
                return;
            }

            Cues.Reject++;
            if (_save.CanAskOverwrite) { OpenConfirm(ConfirmKind.SaveMorning); }
        }

        /// <summary>保存できたので項目が減る。並びがずれた所への 2 回目のクリック・決定は効かせない。</summary>
        private void BackToPause()
        {
            MenuCursor = PauseResume;
            _guardUntil = _now + ConfirmGuardSeconds;
            SetScreen(FlowScreen.Paused);
        }

        private void Saved(SaveOwnership ownership)
        {
            _ownSave = ownership;
            _ownDay = Run!.Day;
            _staleSave = null;
            SaveProblem = "";
            Version++;
        }

        private void SetSaveProblem(string text)
        {
            SaveProblem = text;
            Version++;
        }

        /// <summary>終わった試合のセーブを消す。今の店のセーブを消す権限を持っていなければ、保存先に何があっても消さない。</summary>
        private void RetireSave()
        {
            SaveProblem = "";
            if (_ownSave != null) { _staleSave = _ownSave; }
            _ownSave = null;
            _ownDay = 0;
            RemoveStale();
        }

        /// <summary>消し残しを片付け、残っているかもしれなければ案内に出して false（遊んでいない画面で使う）。</summary>
        private bool RemoveStale()
        {
            if (TryRemoveStale(out var reason)) { return true; }
            SetNotice($"終わった試合のセーブを消せません：{reason}", true);
            return false;
        }

        /// <summary>終わった試合のセーブが残っていれば消す。別のセーブに替わっていれば消さずに忘れる。残っているかもしれなければ false。</summary>
        private bool TryRemoveStale(out string reason)
        {
            reason = "";
            if (_staleSave == null) { return true; }
            var result = _save.Delete(_staleSave);
            if (result.Completed)
            {
                _staleSave = null;
                return true;
            }

            reason = result.Reason;
            return false;
        }
    }
}
