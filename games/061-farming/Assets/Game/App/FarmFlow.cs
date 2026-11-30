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
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private readonly FarmRules _rules;
        private readonly ISaveStore _store;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<(InputButton Button, int Key)> _held = new();
        private readonly List<FarmCommand> _pending = new();
        private FarmState? _saved;

        /// <summary>終わった試合のセーブを消せなかった（読み直しても「続きから」に出さず、次に読むときに消し直す）。</summary>
        private bool _staleSave;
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
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            ReadSave();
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
        public bool CanContinue => _saved != null;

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
            _intents.Enqueue(intent);
        }

        public void Press(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Press(button, key, time));

        public void Release(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Release(button, key, time));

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
                var intent = _intents.Dequeue();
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
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>フォーカスを失ったら保留の入力と押しているキーを捨て、農場なら一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            _intents.Clear();
            ReleaseAll();
            if (Screen == FlowScreen.Farm) { Pause(); }
        }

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
                if (s.Finished) { DeleteSave(); }
                else { WriteSave(s, "朝のセーブ"); }
                ReleaseAll();
                MenuCursor = 0;
                SetScreen(FlowScreen.Night);
            }
            else if (shop)
            {
                Cues.Choose++;
                ReleaseAll();
                SetScreen(FlowScreen.Shop);
            }
        }

        // ---- 内部：入力 ----

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            Apply(intent);
            if (Screen != screen) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            // フォーカスを失っている間は当てはめない（喪失の通知の後に届いた入力も遷移させない）
            if (!HasFocus) { return; }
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
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Night:
                    if (intent.Button is InputButton.Confirm or InputButton.Use) { EndNight(); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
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
                    _held.RemoveAll(h => h.Button == intent.Button && h.Key == intent.Key);
                    if (intent.Pressed) { _held.Add((intent.Button, intent.Key)); }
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
                    if (_saved == null)
                    {
                        Cues.Reject++;
                        if (Notice.Length == 0) { SetNotice("続きのセーブがありません"); }
                        break;
                    }

                    Cues.Choose++;
                    Begin(_saved.Clone());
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

            // 書けなかったら一時停止に留まる（今の農場を捨てない）。理由を出し、やり直すか農場へ戻れる
            if (WriteSave(State!, "セーブ"))
            {
                ToTitle();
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

        private void StartNew()
        {
            var seed = _nextSeed;

            // 再プレイは新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            var s = new FarmState(_rules, seed);
            WriteSave(s, "はじめのセーブ");
            Begin(s);
        }

        private void Begin(FarmState s)
        {
            State = s;
            Serial++;
            LastNight = null;
            ShopCursor = 0;
            ShopCount = 1;
            ReleaseAll();
            SetScreen(FlowScreen.Farm);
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
            var notice = Notice;
            ReadSave();
            if (notice.Length > 0 && Notice.Length == 0) { Notice = notice; }
            SetScreen(FlowScreen.Title);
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

        private void ReadSave()
        {
            _saved = null;
            if (_staleSave)
            {
                // 終わった試合のセーブを消せていない。消し直せるまで「続きから」に出さない
                if (!_store.TryDelete(out var deleteFailure))
                {
                    SetNotice($"終わった試合のセーブを消せません：{deleteFailure}");
                    return;
                }

                _staleSave = false;
            }

            switch (_store.TryRead(out var text, out var failure))
            {
                case SaveReadStatus.Missing:
                    return;
                case SaveReadStatus.Failed:
                    SetNotice($"セーブを読めません：{failure}");
                    return;
                default:
                    if (FarmSaveCodec.TryDecode(_rules, text, out var s, out var error))
                    {
                        _saved = s;
                        return;
                    }

                    SetNotice($"セーブを読めません：{error}");
                    return;
            }
        }

        /// <summary>セーブを書く。書けたら true。書けなければ理由を案内に出して false（呼び出し側は今の状態を捨てない）。</summary>
        private bool WriteSave(FarmState s, string what)
        {
            if (_store.TryWrite(FarmSaveCodec.Encode(s), out var failure))
            {
                _saved = s.Clone();
                _staleSave = false;
                return true;
            }

            SetNotice($"{what}に失敗しました：{failure}");
            return false;
        }

        private void DeleteSave()
        {
            _saved = null;
            if (_store.TryDelete(out var failure)) { return; }
            _staleSave = true;
            SetNotice($"セーブを消せませんでした：{failure}");
        }
    }
}
