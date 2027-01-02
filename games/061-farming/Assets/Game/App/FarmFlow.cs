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
        Farm,

        /// <summary>種屋（モーダル。Tick は止まる）。</summary>
        Shop,

        Paused,

        /// <summary>夜の報告（寝た後。Tick は止まる）。</summary>
        Night,

        Result,

        /// <summary>既存のセーブの上書き・保存せずに離れることの確認（初めに選んでいるのは「やめる」）。</summary>
        Confirm,
    }

    /// <summary>何を確かめているか。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>既存のセーブを上書きして、新しい農場を始める。</summary>
        StartNew,

        /// <summary>既存のセーブを上書きして、今の農場を保存しタイトルへ戻る。</summary>
        SaveTitle,

        /// <summary>今の農場を保存せずにタイトルへ戻る。</summary>
        LeaveTitle,
    }

    /// <summary>夜の報告。夜の処理の出来事から作る。</summary>
    public sealed class NightReport
    {
        public NightReport(int day, long sales, int grew, int matured, bool rainTomorrow, bool finished)
        {
            Day = day;
            Sales = sales;
            Grew = grew;
            Matured = matured;
            RainTomorrow = rainTomorrow;
            Finished = finished;
        }

        /// <summary>寝た日。</summary>
        public int Day { get; }

        public long Sales { get; }

        public int Grew { get; }

        public int Matured { get; }

        /// <summary>翌朝が雨だった（耕したマスに水が入った）。</summary>
        public bool RainTomorrow { get; }

        public bool Finished { get; }
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む Tick に効かせる（022・056 と同じ時計）。意図を当てはめて画面が変わったら、同じフレームにたまった残りの意図を捨てる。
    /// 時間で進むのは農場の画面の歩きだけ。店・一時停止・夜の報告・フォーカス喪失の間は Tick が止まる（044）。
    /// セーブは毎朝（夜の報告に移るとき）・はじめた日の朝・「セーブしてタイトルへ」で書き、試合が終わったら消す。
    /// 既存のセーブを守るのは <see cref="SnapshotSave{T}"/>。自動の保存は確認を開かず、守っている間は書かずに <see cref="SaveProblem"/> で知らせる。
    /// </summary>
    public sealed class FarmFlow
    {
        public const int TitleStart = 0;
        public const int TitleContinue = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;

        public const int PauseResume = 0;
        public const int PauseSaveTitle = 1;

        /// <summary>保存できていないときだけ出る項目（<see cref="PauseItems"/>）。</summary>
        public const int PauseLeave = 2;
        public const int PauseCount = 3;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        public const int ConfirmNo = 0;
        public const int ConfirmYes = 1;
        public const int ConfirmCount = 2;

        /// <summary>確認を開いた・閉じた後に、決定・使う・戻るを受け付けない秒数（連打が次の画面へ漏れない）。</summary>
        public const double ConfirmGuardSeconds = 0.5;

        private double _confirmSince = double.MinValue;
        private bool _confirmationDrawn;
        private bool _awaitsRedraw;

        /// <summary>確認で最後に当てた方向と、「はい」を選んでいる間に届いた古い決定の時刻。どちらより前の入力も、後から届くことがある。</summary>
        private double _lastDirection = double.MinValue;
        private double _lateDecision = double.MinValue;

        /// <summary>何を選んでいたか分からなくなり、「やめる」へ戻した。描き直すまでの決定は、その選択を見て押したものではない。</summary>
        private bool _doubted;
        private double _doubtDrawnAt = double.MinValue;
        private readonly FarmRules _rules;
        private readonly SnapshotSave<FarmState> _save;
        private readonly FlowSettings _settings;
        private readonly List<Intent> _intents = new();
        private readonly List<(InputButton Button, int Key, long Device)> _held = new();
        private readonly List<FarmCommand> _pending = new();

        /// <summary>今の農場のセーブ（最後に保存した、続きからなら引き継いだもの）を消す権限。一度も保存できていなければ null。</summary>
        private SaveOwnership? _ownSave;

        /// <summary>消せなかった、終わった試合のセーブを消す権限。消えるまで「続きから」に出さず、次に読むときに消し直す。</summary>
        private SaveOwnership? _staleSave;
        private OverwriteTicket? _confirmTicket;
        private string? _confirmTarget;
        private FlowScreen _confirmFrom;
        private double _guardUntil = double.NegativeInfinity;
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;

        public FarmFlow(FarmConfig config, ISaveStore store, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _rules = FarmRules.Create(config);
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _save = new SnapshotSave<FarmState>(store, Decode);
            DescribeSave();
        }

        public FarmRules Rules => _rules;

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面の切り替え・メニューの値の変化・案内の変化で進む。</summary>
        public int Version { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・操作説明では null）。</summary>
        public FarmState? State { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。読み込みでも進む。</summary>
        public int Serial { get; private set; }

        /// <summary>「続きから」で読めるセーブがある。</summary>
        public bool CanContinue => _staleSave == null && _save.Existing == ExistingSave.Valid;

        /// <summary>今の農場の最後の保存ができていない理由と、やり直し方。保存できていれば空。</summary>
        public string SaveProblem { get; private set; } = "";

        /// <summary>一時停止の項目の数。</summary>
        public int PauseItems => SaveProblem.Length > 0 ? PauseCount : PauseLeave;

        public ConfirmKind Confirming { get; private set; }

        public string ConfirmQuestion { get; private set; } = "";

        /// <summary>画面に出す案内（拒否の理由・セーブの失敗など）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public int NoticeTicks { get; private set; }

        public int ShopCursor { get; private set; }

        public int ShopCount { get; private set; } = 1;

        public NightReport? LastNight { get; private set; }

        /// <summary>今の移動の向き（押している移動キーのうち最後に押したもの）。</summary>
        public int HeldDir => _held.Count == 0 ? Farmer.NoDir : (int)_held[_held.Count - 1].Button;

        /// <summary>次の Tick に Core へ渡す命令。</summary>
        public IReadOnlyList<FarmCommand> Pending => _pending;

        public static string RejectText(Reject reason) => reason switch
        {
            Reject.NoEnergy => "体力が足りません（寝ると戻ります）",
            Reject.Nothing => "ここでは使えません",
            Reject.AlreadyTilled => "もう耕してあります",
            Reject.NotTilled => "先にクワで耕します",
            Reject.AlreadyWatered => "今日はもう水をやりました",
            Reject.HasCrop => "もう作物があります",
            Reject.NotMature => "まだ実っていません",
            Reject.NoSeed => "その種を持っていません（種屋で買えます）",
            Reject.NoProduce => "出荷する収穫物がありません",
            Reject.NoMoney => "お金が足りません",
            Reject.StackFull => "これ以上持てません",
            Reject.Finished => "もう終わりました",
            _ => reason.ToString(),
        };

        // ---- 入力 ----

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は、戻った後にも当てない（捨てる）。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            // 起きた順に当てる。同じ時刻と、時刻のない入力は受け取った順。
            var at = _intents.Count;
            while (at > 0 && _intents[at - 1].Time > intent.Time) { at--; }
            _intents.Insert(at, intent);
        }

        public void Press(InputButton button, int key = 0, double time = double.NaN, long device = 0) => Enqueue(Intent.Press(button, key, time, device));

        public void Release(InputButton button, int key = 0, double time = double.NaN, long device = 0) => Enqueue(Intent.Release(button, key, time, device));

        /// <summary>
        /// 1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。
        /// </summary>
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
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの Tick で画面が変わった（種屋・夜の報告）なら、この入力は前の画面で押したもの。残りも捨てる
                if (Screen != screen)
                {
                    _intents.Clear();
                    break;
                }

                if (!CanApply(intent)) { continue; }
                if (time < _guardUntil && IsDecision(intent)) { continue; }
                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから Tick を進める（テスト・撮影・操縦役）。フォーカスを失っている間は通常の実行と同じく進めない。</summary>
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

        /// <summary>フォーカスを失ったら保留の入力と押しているキーを捨て、農場なら一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            // 復帰しても、描き直すまでは確認への押下を受け付けない（失う前の選択を見たままの操作を当てない）。
            if (hasFocus && !HasFocus && InConfirmation && double.IsFinite(time))
            {
                _confirmSince = Math.Max(_confirmSince, time);
                _awaitsRedraw = true;
            }

            HasFocus = hasFocus;
            if (hasFocus) { return; }
            DropInput();
            if (Screen == FlowScreen.Farm) { Pause(); }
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
            ReleaseAll();
        }

        private static bool IsDecision(Intent intent) =>
            intent.Pressed && intent.Button is InputButton.Confirm or InputButton.Use or InputButton.Cancel;

        // ---- 内部：時計 ----

        private bool IsTicking => Screen == FlowScreen.Farm && State != null;

        private void AdvanceTo(double time)
        {
            if (!IsTicking || !HasFocus) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && IsTicking)
            {
                _ticksDone++;
                _frameBudget--;
                TickOnce();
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
            var s = State!;
            if (NoticeTicks > 0 && --NoticeTicks == 0)
            {
                Notice = "";
                Version++;
            }

            int stepBefore = s.Farmer.StepLeft;
            s.Step(HeldDir, _pending);
            _pending.Clear();
            if (s.Farmer.StepLeft == s.Rules.StepTicks && stepBefore <= 1) { Cues.Step++; }
            Collect(s);
        }

        /// <summary>直前の Step の出来事から音・画面の切り替えを決める。</summary>
        private void Collect(FarmState s)
        {
            bool slept = false, shop = false;
            long sales = 0;
            int grew = 0, matured = 0;
            bool rain = false;
            foreach (var e in s.Events)
            {
                switch (e.Kind)
                {
                    case EventKind.Rejected:
                        Cues.Reject++;
                        SetNotice(RejectText(e.Reason));
                        break;
                    case EventKind.Tilled: Cues.Till++; break;
                    case EventKind.Watered: Cues.Water++; break;
                    case EventKind.Planted: Cues.Plant++; break;
                    case EventKind.Harvested: Cues.Harvest++; break;
                    case EventKind.Shipped:
                        Cues.Ship++;
                        SetNotice($"{e.Amount} 個を出荷箱に入れました（今夜精算）");
                        break;
                    case EventKind.ToolChanged:
                    case EventKind.SeedChanged:
                        Cues.Cursor++;
                        Version++;
                        break;
                    case EventKind.OpenShop: shop = true; break;
                    case EventKind.Slept: slept = true; break;
                    case EventKind.Sold: sales += e.Amount; break;
                    case EventKind.Grew: grew++; break;
                    case EventKind.Matured: matured++; break;
                    case EventKind.Rain: rain = true; break;
                    default: break;
                }
            }

            if (slept)
            {
                Cues.Sleep++;
                if (sales > 0) { Cues.Coins++; }
                LastNight = new NightReport(s.Finished ? s.Day : s.Day - 1, sales, grew, matured, rain, s.Finished);
                Notice = "";
                NoticeTicks = 0;
                ReleaseAll();
                MenuCursor = 0;
                SetScreen(FlowScreen.Night);

                // 保存領域が例外を投げても夜の報告から進められるよう、画面を替えてから保存する
                if (s.Finished) { RetireSave(); }
                else { WriteSave(s, "朝のセーブ"); }
            }
            else if (shop)
            {
                Cues.Choose++;
                ReleaseAll();
                SetScreen(FlowScreen.Shop);
            }
        }

        // ---- 内部：入力 ----

        private bool CanApply(Intent intent) =>
            !InConfirmation || !intent.Pressed || !double.IsFinite(intent.Time) || (!_awaitsRedraw && intent.Time >= _confirmSince);

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            try { Apply(intent); }
            catch
            {
                // 保存失敗で一時停止に留まる場合も、後続の取消や決定を次の更新に持ち越さない。
                _intents.Clear();
                throw;
            }

            if (Screen != screen) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            // フォーカスを失っている間は当てはめない（喪失の通知の後に届いた入力も遷移させない）
            if (!HasFocus) { return; }
            if (intent.Late)
            {
                if (InConfirmation) { ApplyLate(intent.Button, intent.Time); }
                return;
            }

            if (Screen == FlowScreen.Farm)
            {
                ApplyFarm(intent);
                return;
            }

            if (!intent.Pressed) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Use) { ToTitle(); }
                    break;
                case FlowScreen.Shop:
                    ApplyShop(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseItems, ConfirmPause); }
                    break;
                case FlowScreen.Night:
                    if (intent.Button is InputButton.Confirm or InputButton.Use) { EndNight(); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                case FlowScreen.Confirm:
                    if (intent.Button == InputButton.Cancel) { CancelConfirm(); }
                    else if (FollowsChoice(intent.Button, intent.Time)) { Menu(intent, ConfirmCount, DecideConfirm); }
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyFarm(Intent intent)
        {
            switch (intent.Button)
            {
                case InputButton.Up:
                case InputButton.Down:
                case InputButton.Left:
                case InputButton.Right:
                    var held = (intent.Button, intent.Key, intent.Device);
                    _held.Remove(held);
                    if (intent.Pressed) { _held.Add(held); }
                    return;
                case InputButton.Cancel:
                    if (intent.Pressed) { Pause(); }
                    return;
                default:
                    break;
            }

            if (!intent.Pressed) { return; }
            switch (intent.Button)
            {
                case InputButton.Use: _pending.Add(FarmCommand.Use); break;
                case InputButton.ToolHoe: _pending.Add(FarmCommand.Select(Tool.Hoe)); break;
                case InputButton.ToolCan: _pending.Add(FarmCommand.Select(Tool.Can)); break;
                case InputButton.ToolSeeds: _pending.Add(FarmCommand.Select(Tool.Seeds)); break;
                case InputButton.PrevSeed: _pending.Add(FarmCommand.Cycle(-1)); break;
                case InputButton.NextSeed: _pending.Add(FarmCommand.Cycle(1)); break;
                default: break;
            }
        }

        private void ApplyShop(Intent intent)
        {
            var s = State!;
            switch (intent.Button)
            {
                case InputButton.Up:
                    ShopCursor = (ShopCursor + FarmConfig.CropCount - 1) % FarmConfig.CropCount;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Down:
                    ShopCursor = (ShopCursor + 1) % FarmConfig.CropCount;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Left:
                case InputButton.PrevSeed:
                    if (ShopCount > 1) { ShopCount--; Cues.Cursor++; Version++; }
                    break;
                case InputButton.Right:
                case InputButton.NextSeed:
                    if (ShopCount < 99) { ShopCount++; Cues.Cursor++; Version++; }
                    break;
                case InputButton.Use:
                case InputButton.Confirm:
                    var o = s.Buy(ShopCursor, ShopCount);
                    if (o.Accepted)
                    {
                        Cues.Buy++;
                        SetNotice($"{s.Rules.Crop(ShopCursor).Name}の種を {ShopCount} 個買いました");
                    }
                    else
                    {
                        Cues.Reject++;
                        SetNotice(RejectText(o.Reason));
                    }

                    Version++;
                    break;
                case InputButton.Cancel:
                    Cues.Choose++;
                    SetScreen(FlowScreen.Farm);
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// 確認への方向・決定が、今の選択に続けて押されたものか。違えば「やめる」へ戻して選び直しを求める。
        /// 複数の端末の入力は、押した順に届くとは限らない。
        /// </summary>
        private bool FollowsChoice(InputButton button, double time)
        {
            if (!double.IsFinite(time)) { return true; }
            var direction = button is InputButton.Up or InputButton.Down;
            if (!direction && button is not (InputButton.Confirm or InputButton.Use)) { return true; }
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
        private void ApplyLate(InputButton button, double time)
        {
            if (button is InputButton.Up or InputButton.Down)
            {
                if (time >= _lastDirection || time <= _lateDecision) { DoubtChoice(); }
                return;
            }

            if (button is not (InputButton.Confirm or InputButton.Use)) { return; }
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
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Confirm:
                case InputButton.Use:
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
            if (MenuCursor == PauseResume)
            {
                Resume();
                return;
            }

            if (MenuCursor == PauseLeave)
            {
                OpenConfirm(ConfirmKind.LeaveTitle);
                return;
            }

            // 書けなかったら一時停止に留まる（今の農場を捨てない）。理由を出し、やり直すか農場へ戻れる
            if (WriteSave(State!, "セーブ"))
            {
                ToTitle();
                return;
            }

            if (_save.CanAskOverwrite)
            {
                OpenConfirm(ConfirmKind.SaveTitle);
                return;
            }

            Cues.Reject++;
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartNew(); }
            else { ToTitle(); }
        }

        /// <summary>
        /// 新しい農場。失うセーブが無ければすぐ始める。読めないセーブがある間も始められるが、保存は保留する（ファイルに触れない）。
        /// 読めた・壊れた・消えたセーブがあれば確かめる。
        /// </summary>
        private void StartNew()
        {
            RemoveStale();

            // 案内した後の変化（復旧・別のセーブ）を見落とさない
            var existing = _save.Reload();
            var onlyStale = _staleSave != null && existing == ExistingSave.Valid && !_save.Found && Same(_save.Content, _staleSave.Content);
            if (existing != ExistingSave.Missing && existing != ExistingSave.Unreadable && !onlyStale)
            {
                OpenConfirm(ConfirmKind.StartNew);
                return;
            }

            BeginNew(NewFarm(), null);
            WriteSave(State!, "はじめのセーブ");
        }

        private FarmState NewFarm() => new(_rules, _nextSeed);

        private void BeginNew(FarmState s, SaveOwnership? ownSave)
        {
            // 再プレイは新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Begin(s, ownSave);
        }

        private void Continue()
        {
            if (!RemoveStale())
            {
                Cues.Reject++;
                return;
            }

            // 見つけたセーブは TryTake が読み直す
            if (!_save.Found) { _save.Reload(); }
            if (_save.Existing == ExistingSave.Valid && _save.TryTake(out var s, out var ownSave))
            {
                Cues.Choose++;
                Begin(s, ownSave);
                return;
            }

            Cues.Reject++;
            Notice = "";
            if (_save.Existing == ExistingSave.Missing) { SetNotice("続きのセーブがありません"); }
            else { DescribeSave(); }
        }

        private void Begin(FarmState s, SaveOwnership? ownSave)
        {
            State = s;
            Serial++;
            LastNight = null;
            ShopCursor = 0;
            ShopCount = 1;
            _ownSave = ownSave;
            SaveProblem = "";
            Notice = "";
            ReleaseAll();
            SetScreen(FlowScreen.Farm);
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
                return _ownSave == null
                    ? "この農場は一度もセーブできていません。タイトルへ戻ると失われます。"
                    : "最後にセーブした後の進行は、タイトルへ戻ると失われます。";
            }

            var what = _save.Existing switch
            {
                ExistingSave.Valid => _save.Stored == null ? "既存のセーブがあります。" : $"{_save.Stored.Day} 日目（所持金 {_save.Stored.Money} G）のセーブがあります。",
                ExistingSave.Vanished => "読めなかったセーブが見つからなくなりました。戻ってくるかもしれません。",
                _ => $"既存のセーブを読めません：{_save.ExistingReason}",
            };
            return what + (kind == ConfirmKind.StartNew ? "\n新しい農場のセーブで置き換えます。" : "\n今の農場のセーブで置き換えます。") + "元には戻せません。";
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

            MenuCursor = kind == ConfirmKind.LeaveTitle ? PauseLeave : kind == ConfirmKind.SaveTitle ? PauseSaveTitle : ResultAgain;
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

            var s = kind == ConfirmKind.StartNew ? NewFarm() : State!;
            var content = FarmSaveCodec.Encode(s);
            SaveOwnership? saved;
            string reason;
            try { saved = Overwrite(ticket, target, content, out reason); }
            catch
            {
                // 相手を忘れた確認の画面を残さない
                Back(from, kind);
                throw;
            }

            if (saved != null)
            {
                Saved(saved);
                if (kind == ConfirmKind.StartNew) { BeginNew(s, saved); }
                else { ToTitle(); }
                return;
            }

            // 許可はこの 1 回だけ。始めず・離れずに、元の画面で理由を出す
            Cues.Reject++;
            Back(from, kind);
            if (kind == ConfirmKind.SaveTitle)
            {
                SetSaveProblem($"セーブを置き換えませんでした：{reason}");
                return;
            }

            SetNotice($"セーブを置き換えられないので、始めませんでした：{reason}" + (Notice.Length > 0 ? "\n" + Notice : ""));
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

        private void EndNight()
        {
            Cues.Choose++;
            var s = State!;
            if (!s.Finished)
            {
                SetScreen(FlowScreen.Farm);
                return;
            }

            if (s.Succeeded) { Cues.Success++; }
            else { Cues.Failure++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void Pause()
        {
            // 一時停止（フォーカス喪失を含む）の前に押した「使う」の先行入力も忘れる。再開しても、追加の操作なしに体力・種を使ったり寝たりしない
            State?.CancelQueuedUse();
            ReleaseAll();
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            SetScreen(FlowScreen.Farm);
        }

        private void ToTitle()
        {
            State = null;
            LastNight = null;
            MenuCursor = TitleStart;
            ReleaseAll();
            _ownSave = null;
            SaveProblem = "";
            Notice = "";

            // 保存領域が例外を投げても、農場のない一時停止・結果や、相手を忘れた確認の画面を残さない
            SetScreen(FlowScreen.Title);
            try
            {
                if (RemoveStale()) { _save.Reload(); }
            }
            finally
            {
                if (_staleSave == null) { DescribeSave(); }
                else if (Notice.Length == 0) { SetNotice("終わった試合のセーブを消し終えていません（次に始める・続けるときにやり直します）"); }
            }
        }

        private void ReleaseAll()
        {
            _held.Clear();
            _pending.Clear();
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            RestartClock();
            Version++;
        }

        private void SetNotice(string text)
        {
            Notice = text;
            NoticeTicks = _settings.NoticeTicks;
            Version++;
        }

        // ---- 内部：セーブ ----

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        private bool Decode(string content, out FarmState value, out string reason)
        {
            var ok = FarmSaveCodec.TryDecode(_rules, content, out var s, out var error);
            value = s!;
            reason = error?.ToString() ?? "";
            return ok;
        }

        /// <summary>最後に読んだ結果をタイトルの案内にする（読み直さない）。</summary>
        private void DescribeSave()
        {
            switch (_save.Existing)
            {
                case ExistingSave.Unreadable:
                    SetNotice($"セーブを読めません：{_save.ExistingReason}\n「続きから」で読み直せます");
                    break;
                case ExistingSave.Rejected:
                    SetNotice($"セーブを読めません：{_save.ExistingReason}");
                    break;
                case ExistingSave.Vanished:
                    SetNotice(_save.ExistingReason);
                    break;
                case ExistingSave.Valid when _save.Found:
                    SetNotice($"セーブが見つかりました（{_save.Stored!.Day} 日目）。「続きから」で遊べます");
                    break;
                default:
                    break;
            }
        }

        /// <summary>確かめずにセーブを書く。書けたら true。書けなければ理由を出して false（呼び出し側は今の状態を捨てない）。</summary>
        private bool WriteSave(FarmState s, string what)
        {
            // 片付け・書き込みのどちらの例外で抜けても「保存できた」と見せないよう、何より先に印を立てる
            SaveProblem = $"{what}を終えられませんでした";

            // 消せずに残した前の試合のセーブが、読めなかった間に「別のセーブ」扱いになっていれば、先に片付ける
            if (_save.IsProtected) { RemoveStale(); }
            var content = FarmSaveCodec.Encode(s);
            var result = _save.Write(content, out var ownership);
            if (ownership != null)
            {
                Saved(ownership);
                return true;
            }

            SetSaveProblem(result.Status == SaveWriteStatus.Blocked
                ? $"セーブを保留しています：{result.Reason}（一時停止の「セーブしてタイトルへ」でやり直せます）"
                : $"{what}に失敗しました：{result.Reason}");
            return false;
        }

        private void Saved(SaveOwnership ownership)
        {
            _ownSave = ownership;
            _staleSave = null;
            SaveProblem = "";
        }

        private void SetSaveProblem(string text)
        {
            SaveProblem = text;
            SetNotice(text);
        }

        /// <summary>終わった試合のセーブを消す。今の農場のセーブを消す権限を持っていなければ、保存先に何があっても消さない。</summary>
        private void RetireSave()
        {
            SaveProblem = "";
            if (_ownSave != null) { _staleSave = _ownSave; }
            _ownSave = null;
            RemoveStale();
        }

        /// <summary>終わった試合のセーブが残っていれば消す。別のセーブに替わっていれば消さずに忘れる。残っているかもしれなければ false。</summary>
        private bool RemoveStale()
        {
            if (_staleSave == null) { return true; }
            var result = _save.Delete(_staleSave);
            if (result.Completed)
            {
                _staleSave = null;
                return true;
            }

            SetNotice($"終わった試合のセーブを消せません：{result.Reason}");
            return false;
        }
    }
}
