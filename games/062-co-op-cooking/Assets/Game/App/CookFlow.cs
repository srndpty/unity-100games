using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,

        /// <summary>「よーい」。キッチンを見せて、動けない。</summary>
        Ready,

        Kitchen,
        Paused,

        /// <summary>「そこまで」。時間切れの後、結果へ移るまで。</summary>
        Finish,

        Result,
    }

    /// <summary>2 人で遊ぶか、1 人 ＋ CPU の相方か。</summary>
    public enum TeamMode
    {
        Duo,
        Solo,
    }

    /// <summary>
    /// 画面の流れと、2 人の操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む Tick に効かせる（022・056 と同じ時計）。意図を当てはめて画面が変わったら、同じフレームにたまった残りの意図を捨てる。
    /// 押している移動・作業のキーはプレイヤーとキーごとに持ち（035）、「持つ・置く」は押下の数として次の Tick へ渡す（040）。
    /// 一時停止・フォーカス喪失の間は Tick が止まり、押しているキーと押下を捨てる（044）。
    /// 1 人のときは 2P を操縦役（<see cref="ChefBot"/>）が動かし、2P のキーはキッチンで使わない。
    /// </summary>
    public sealed class CookFlow
    {
        public const int TitleDuo = 0;
        public const int TitleSolo = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        /// <summary>「持つ・置く」の押下を次の Tick 以降へ持ち越す上限（それより多い連打は捨てる）。</summary>
        public const int MaxQueuedGrabs = 2;

        private readonly ShiftConfig _config;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<(InputButton Button, int Key)>[] _held = { new(), new() };
        private readonly List<int>[] _workKeys = { new(), new() };
        private readonly int[] _grabs = new int[2];
        private readonly bool[] _workTapped = new bool[2];
        private readonly string[] _notice = { "", "" };
        private readonly int[] _noticeTicks = new int[2];
        private readonly Brigade _brigade = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private int _phaseTicks;
        private FlowScreen _resumeTo = FlowScreen.Kitchen;

        public CookFlow(ShiftConfig config, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            Bot = new ChefBot(1, _brigade);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面の切り替え・メニューの値の変化・案内の変化で進む。</summary>
        public int Version { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        public TeamMode Mode { get; private set; } = TeamMode.Duo;

        /// <summary>遊んでいる試合（タイトル・操作説明では null）。結果の画面でも最後の試合を持つ。</summary>
        public Shift? Shift { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>1 人のときの 2P の操縦役。</summary>
        public ChefBot Bot { get; }

        /// <summary>「よーい」「そこまで」の残り Tick。</summary>
        public int PhaseTicksLeft => Screen switch
        {
            FlowScreen.Ready => Math.Max(0, _settings.ReadyTicks - _phaseTicks),
            FlowScreen.Finish => Math.Max(0, _settings.FinishTicks - _phaseTicks),
            _ => 0,
        };

        /// <summary>人物の上に出す案内（拒否の理由）。空なら出さない。</summary>
        public string Notice(int player) => _notice[player];

        public static string RefusalText(Refusal r) => r switch
        {
            Refusal.NoStation => "前に台がありません",
            Refusal.NothingToTake => "何もありません",
            Refusal.NotAccepted => "ここには置けません",
            Refusal.NotAPart => "そのままでは盛れません",
            Refusal.DoesNotFit => "どの料理にも合いません",
            Refusal.Occupied => "ふさがっています",
            Refusal.NotPlate => "皿に盛って出します",
            Refusal.NoRecipe => "料理ができていません",
            Refusal.NoOrder => "その注文はありません",
            Refusal.NothingToTrash => "捨てる物がありません",
            Refusal.HandsFull => "手がふさがっています",
            Refusal.Finished => "営業は終わりました",
            _ => r.ToString(),
        };

        // ---- 入力 ----

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は、戻った後にも当てない（捨てる）。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        public void Press(int player, InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Press(player, button, key, time));

        public void Release(int player, InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Release(player, button, key, time));

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。</summary>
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

                // その時刻までの Tick で画面が変わった（終わった）なら、この入力は前の画面で押したもの。残りも捨てる。
                // よーい → キッチンは同じ試合の続きなので捨てない（始まった直後に押した移動を失わない）
                if (Screen != screen && !(screen == FlowScreen.Ready && Screen == FlowScreen.Kitchen))
                {
                    _intents.Clear();
                    break;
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
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>フォーカスを失ったら保留の入力と押しているキーを捨て、キッチン（よーいを含む）なら一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            _intents.Clear();
            ReleaseAll();
            if (Screen is FlowScreen.Kitchen or FlowScreen.Ready) { Pause(); }
        }

        /// <summary>プレイヤーの今の入力（押している移動・作業、持ち越した押下）。次の Tick に Core へ渡す。</summary>
        public ChefInput HumanInput(int player)
        {
            var dx = 0;
            var dy = 0;
            foreach (var (button, _) in _held[player])
            {
                switch (button)
                {
                    case InputButton.Right: dx = 1; break;
                    case InputButton.Left: dx = -1; break;
                    case InputButton.Up: dy = 1; break;
                    case InputButton.Down: dy = -1; break;
                    default: break;
                }
            }

            // 反対の 2 つを押していたら、後に押した方（並びの後ろ）が効く
            return new ChefInput(dx, dy, _grabs[player] > 0, _workKeys[player].Count > 0 || _workTapped[player]);
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Screen is FlowScreen.Ready or FlowScreen.Kitchen or FlowScreen.Finish;

        private void AdvanceTo(double time)
        {
            if (!IsTicking || !HasFocus) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && IsTicking && _frameBudget > 0)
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
            for (var p = 0; p < 2; p++)
            {
                if (_noticeTicks[p] > 0 && --_noticeTicks[p] == 0)
                {
                    _notice[p] = "";
                    Version++;
                }
            }

            switch (Screen)
            {
                case FlowScreen.Ready:
                    if (++_phaseTicks >= _settings.ReadyTicks) { SetScreen(FlowScreen.Kitchen); }
                    return;
                case FlowScreen.Finish:
                    if (++_phaseTicks >= _settings.FinishTicks) { ToResult(); }
                    return;
                default:
                    break;
            }

            var s = Shift!;
            var first = HumanInput(0);
            var second = Mode == TeamMode.Solo ? Bot.Next(s) : HumanInput(1);
            s.Step(first, second);
            for (var p = 0; p < 2; p++)
            {
                if (_grabs[p] > 0) { _grabs[p]--; }
                _workTapped[p] = false;
            }

            Collect(s);
            if (s.IsOver)
            {
                Cues.Finish++;
                ReleaseAll();
                _phaseTicks = 0;
                SetScreen(FlowScreen.Finish);
            }
        }

        /// <summary>直前の Step の出来事から音と案内を決める。</summary>
        private void Collect(Shift s)
        {
            foreach (var e in s.Events)
            {
                switch (e.Kind)
                {
                    case ShiftEventKind.Refused:
                        Cues.Reject++;
                        if (Mode == TeamMode.Duo || e.Chef == 0) { SetNotice(e.Chef, RefusalText(e.Refusal)); }
                        break;
                    case ShiftEventKind.Took: Cues.Take++; break;
                    case ShiftEventKind.Placed:
                    case ShiftEventKind.Plated:
                        Cues.Place++;
                        break;
                    case ShiftEventKind.Chopped: Cues.Chopped++; break;
                    case ShiftEventKind.Cooked: Cues.Cooked++; break;
                    case ShiftEventKind.Burnt: Cues.Burnt++; break;
                    case ShiftEventKind.Trashed: Cues.Trash++; break;
                    case ShiftEventKind.Served:
                        Cues.Served++;
                        Version++;
                        break;
                    case ShiftEventKind.OrderExpired:
                        Cues.Expired++;
                        Version++;
                        break;
                    case ShiftEventKind.OrderAdded:
                        Cues.NewOrder++;
                        Version++;
                        break;
                    default:
                        break;
                }
            }

            // 切っている間は一定の間隔で音を出す
            foreach (var c in s.Chefs)
            {
                if (c.Work == WorkState.Working && s.Tick % 12 == 0) { Cues.Chop++; }
            }

            // 最後の 5 秒は 1 秒ごと
            var left = s.RemainingTicks;
            if (left > 0 && left <= 5 * FlowSettings.TickRate && left % FlowSettings.TickRate == 0) { Cues.Countdown++; }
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
            if (Screen is FlowScreen.Kitchen or FlowScreen.Ready)
            {
                ApplyKitchen(intent);
                return;
            }

            if (!intent.Pressed) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Grab) { ToTitle(); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Finish:
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyKitchen(Intent intent)
        {
            if (intent.Button == InputButton.Cancel)
            {
                if (intent.Pressed) { Pause(); }
                return;
            }

            // 1 人のときは 2P のキーをキッチンで使わない。「よーい」の間は押しているキーだけを覚える（押下は捨てる）
            var p = intent.Player;
            if (Mode == TeamMode.Solo && p == 1) { return; }
            switch (intent.Button)
            {
                case InputButton.Up:
                case InputButton.Down:
                case InputButton.Left:
                case InputButton.Right:
                    _held[p].RemoveAll(h => h.Button == intent.Button && h.Key == intent.Key);
                    if (intent.Pressed) { _held[p].Add((intent.Button, intent.Key)); }
                    return;
                case InputButton.Work:
                    _workKeys[p].Remove(intent.Key);
                    if (intent.Pressed)
                    {
                        _workKeys[p].Add(intent.Key);
                        if (Screen == FlowScreen.Kitchen) { _workTapped[p] = true; }
                    }

                    return;
                case InputButton.Grab:
                    if (intent.Pressed && Screen == FlowScreen.Kitchen && _grabs[p] < MaxQueuedGrabs) { _grabs[p]++; }
                    return;
                default:
                    return;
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
                case InputButton.Grab:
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
                case TitleDuo:
                    Cues.Choose++;
                    StartNew(TeamMode.Duo);
                    break;
                case TitleSolo:
                    Cues.Choose++;
                    StartNew(TeamMode.Solo);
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
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartNew(Mode); }
            else { ToTitle(); }
        }

        /// <summary>新しい試合（1 試合 = 1 シード。時刻を読み直さず、起動時の値から試合ごとに進める、010）。</summary>
        public void StartNew(TeamMode mode)
        {
            var seed = _nextSeed;
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Mode = mode;
            Shift = Game.Core.Shift.Create(_config, seed);
            Serial++;
            _brigade.Clear();
            Bot.Reset();
            ReleaseAll();
            ClearNotices();
            _phaseTicks = 0;
            SetScreen(_settings.ReadyTicks > 0 ? FlowScreen.Ready : FlowScreen.Kitchen);
        }

        private void ToResult()
        {
            var s = Shift!;
            if (s.Succeeded) { Cues.Success++; }
            else { Cues.Failure++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void Pause()
        {
            ReleaseAll();
            MenuCursor = PauseResume;
            _resumeTo = Screen;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            SetScreen(_resumeTo);
        }

        private void ToTitle()
        {
            Shift = null;
            MenuCursor = TitleDuo;
            ReleaseAll();
            ClearNotices();
            SetScreen(FlowScreen.Title);
        }

        private void ReleaseAll()
        {
            for (var p = 0; p < 2; p++)
            {
                _held[p].Clear();
                _workKeys[p].Clear();
                _grabs[p] = 0;
                _workTapped[p] = false;
            }
        }

        private void ClearNotices()
        {
            for (var p = 0; p < 2; p++)
            {
                _notice[p] = "";
                _noticeTicks[p] = 0;
            }
        }

        /// <summary>
        /// 画面を替える。よーい・キッチン・そこまでの間の移り変わりでは時計を初期化しない（1 本の時計を共有する）。
        /// 時計を進めている途中（<see cref="AdvanceTo"/> の中）で画面が替わっても、同じ経過時間を二重に数えない。
        /// </summary>
        private void SetScreen(FlowScreen screen)
        {
            var continuous = IsTicking && screen is FlowScreen.Ready or FlowScreen.Kitchen or FlowScreen.Finish;
            Screen = screen;
            if (!continuous) { RestartClock(); }
            Version++;
        }

        private void SetNotice(int player, string text)
        {
            if (player is < 0 or > 1) { return; }
            _notice[player] = text;
            _noticeTicks[player] = _settings.NoticeTicks;
            Version++;
        }
    }
}
