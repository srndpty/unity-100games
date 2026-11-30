using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 画面の流れ：タイトル → 遊び方 / 英雄選び → 対戦（一時停止・強化の画面）→ 結果 → 再戦。
    /// 人間は青（左）、CPU は赤で、英雄は人間が選んだ方と逆。
    /// 入力は時刻付きの意図で受け、その時刻を含む Tick に当てる。画面が替わったら、前の画面に向けた保留の意図を捨てる。
    /// </summary>
    public sealed class MobaFlow
    {
        public const Team Human = Team.Blue;
        public const Team Computer = Team.Red;

        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        /// <summary>英雄選びの項目：剣士・術士・戻る。</summary>
        public const int SelectBack = 2;
        public const int SelectCount = 3;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;
        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private readonly GameRules _rules;
        private readonly CpuSettings _cpuSettings;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<string> _log = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _budget;
        private bool _dropNextPointer;
        private bool _pointerWhileUnfocused;

        public MobaFlow(GameRules rules, CpuSettings cpu, int firstSeed, FlowSettings? settings = null)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _cpuSettings = (cpu ?? throw new ArgumentNullException(nameof(cpu))).Copy();
            var cpuErrors = _cpuSettings.Validate();
            if (cpuErrors.Count > 0) { throw new ArgumentException(string.Join("、", cpuErrors), nameof(cpu)); }
            _settings = (settings ?? new FlowSettings()).Copy();
            var errors = _settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException(string.Join("、", errors), nameof(settings)); }
            _nextSeed = firstSeed;
            Log = _log.AsReadOnly();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版（画面・強化の画面の開閉・攻撃移動のモードが替わるたびに増える）。マウスと HUD の意図はこの版と照合する。</summary>
        public int Version { get; private set; }

        /// <summary>
        /// 入力の意味を変えるモードの版（強化の画面の開閉と画面の切り替えで増える。攻撃移動の構えでは増えない）。スキルのキーはこの版と照合する。
        /// </summary>
        public int ModeVersion { get; private set; }

        public int MenuCursor { get; private set; }

        /// <summary>表示の書き換えの要否の版（見た目を決める状態が替わるたびに増える）。</summary>
        public int Changes { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MatchSeed { get; private set; }

        /// <summary>試合の通し番号（再戦で増える。表示のキャッシュに試合も含める）。</summary>
        public int MatchSerial { get; private set; }

        public Match? Match { get; private set; }

        public CpuHero? Cpu { get; private set; }

        public HeroKind HumanHero { get; private set; } = HeroKind.Blade;

        public Outcome? Outcome { get; private set; }

        public int FinishTicks { get; private set; }

        /// <summary>出来事の欄（古い順）。</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>次の左クリックを攻撃移動にするか（A）。</summary>
        public bool AttackMoveArmed { get; private set; }

        /// <summary>強化の画面を開いているか（開いている間も試合は進む。開いている間は強化の購入と閉じる操作だけを受け付ける）。</summary>
        public bool ShopOpen { get; private set; }

        /// <summary>人間の命令の通し番号・最後の命令と結果（操縦役が実行を確かめる、048）。</summary>
        public int CommandSerial { get; private set; }

        public Command? LastCommand { get; private set; }

        public Rejection LastRejection { get; private set; }

        /// <summary>CPU を動かすか（テストで止める）。</summary>
        public bool CpuEnabled { get; set; } = true;

        /// <summary>試合を作る関数（テストの場面づくり。null なら既定）。</summary>
        public Func<int, HeroKind, Match>? MatchFactory { get; set; }

        /// <summary>描画の補間の割合（0〜1。対戦中だけ）。</summary>
        public float Alpha { get; private set; } = 1f;

        public GameRules Rules => _rules;

        public bool IsPlaying => Screen == FlowScreen.Playing && Match != null && Match.Status == MatchStatus.Running;

        // ================================================================
        // 入力
        // ================================================================

        /// <summary>
        /// 意図を積む。フォーカスの無い間に届いたマウスの押下は、ウィンドウを選び直す押下なのでその場で捨て、
        /// 戻った後に捨てる物は無いと覚える（復帰の通知と押下のどちらが先に届いても、捨てるのは選び直しの 1 回だけ）。
        /// </summary>
        public void Enqueue(Intent intent)
        {
            if (intent.FromMouse && !HasFocus)
            {
                _pointerWhileUnfocused = true;
                return;
            }

            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        public void Press(InputButton button, double time = double.NaN) => Enqueue(Intent.Press(button, time));

        public void Ui(UiAction action, int index = -1) => Enqueue(Intent.Ui(action, Version, index));

        /// <summary>1 フレーム：入力をその時刻の Tick で当てながら、今の時刻までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now))
            {
                _now = now;
                _origin = now;
            }

            _now = Math.Max(_now, now);
            _budget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                if (!double.IsNaN(intent.Time))
                {
                    // 入力の時刻まで進める間に画面が替わった（決着から結果へ）なら、その入力と後に続く入力は前の画面に向けたものなので捨てる。
                    var screen = Screen;
                    RunTo(TickAt(Math.Min(intent.Time, _now)));
                    if (Screen != screen)
                    {
                        _intents.Clear();
                        break;
                    }
                }

                ApplyOne(intent);
            }

            RunTo(TickAt(_now));
            var fraction = ((_now - _origin) * Lane.TicksPerSecond) - _ticksDone;
            Alpha = Screen == FlowScreen.Playing ? (float)Math.Min(1.0, Math.Max(0.0, fraction)) : 1f;
        }

        private long TickAt(double time) => (long)Math.Floor((time - _origin) * Lane.TicksPerSecond);

        private void RunTo(long target)
        {
            while (_ticksDone < target)
            {
                if (_budget <= 0)
                {
                    // 処理落ち：残りの時間は飛ばす（入力は順に当て続ける）。
                    _ticksDone = target;
                    return;
                }

                _budget--;
                _ticksDone++;
                TickOnce();
            }
        }

        /// <summary>時計を使わずに、入力を当ててから Tick を進める（テスト・撮影）。</summary>
        public void StepTicks(int ticks)
        {
            Alpha = 1f;
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            Apply(intent);
            if (Screen != screen) { _intents.Clear(); }
        }

        /// <summary>フォーカスを失ったら保留の入力とモードを捨てて一時停止し、戻った直後のマウスの押下を 1 つ捨てる。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            if (hasFocus == HasFocus) { return; }
            HasFocus = hasFocus;
            if (hasFocus)
            {
                _dropNextPointer = !_pointerWhileUnfocused;
                return;
            }

            _pointerWhileUnfocused = false;
            _dropNextPointer = false;
            _intents.Clear();
            if (AttackMoveArmed) { SetArmed(false); }
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.FromMouse && _dropNextPointer)
            {
                _dropNextPointer = false;
                return;
            }

            if (intent.Kind is IntentKind.PointerDown or IntentKind.RightClick or IntentKind.Ui && intent.Version != Version) { return; }
            if (intent.Kind == IntentKind.Skill && intent.Version >= 0 && intent.Version != ModeVersion) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Button && intent.Button is InputButton.Confirm or InputButton.Cancel) || (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu))
                    {
                        Cues.Choose++;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.HeroSelect:
                    if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel)
                    {
                        Cues.Choose++;
                        ToTitle();
                    }
                    else { Menu(intent, SelectCount, ConfirmSelect); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                case FlowScreen.Playing:
                    ApplyPlaying(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu && intent.Index >= 0 && intent.Index < count)
            {
                MenuCursor = intent.Index;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Button) { return; }
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Confirm:
                    confirm();
                    break;
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            var match = Match!;

            // 強化の画面はモーダル：開いている間は購入・閉じる（B・Esc・ボタン）だけ（050）。
            if (ShopOpen)
            {
                if ((intent.Kind == IntentKind.Button && intent.Button is InputButton.Shop or InputButton.Cancel) || (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Shop))
                {
                    SetShop(false);
                }
                else if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Buy && intent.Index >= 0 && intent.Index <= (int)UpgradeKind.Speed)
                {
                    var r = Issue(Command.Buy((UpgradeKind)intent.Index));
                    if (r == Rejection.None) { Cues.Buy++; }
                }

                return;
            }

            if (match.Status != MatchStatus.Running) { return; }
            switch (intent.Kind)
            {
                case IntentKind.Button:
                    switch (intent.Button)
                    {
                        case InputButton.Cancel:
                            if (AttackMoveArmed) { SetArmed(false); }
                            else { Pause(); }
                            break;
                        case InputButton.Stop:
                            SetArmed(false);
                            Issue(Command.Stop());
                            break;
                        case InputButton.AttackMove:
                            SetArmed(true);
                            break;
                        case InputButton.Shop:
                            OpenShop();
                            break;
                    }

                    break;
                case IntentKind.Ui:
                    if (intent.Action == UiAction.Pause) { Pause(); }
                    else if (intent.Action == UiAction.Shop) { OpenShop(); }
                    break;
                case IntentKind.PointerDown:
                    if (!AttackMoveArmed) { break; }
                    SetArmed(false);
                    Issue(Command.AttackMove(Clamp(intent.Point)));
                    break;
                case IntentKind.RightClick:
                    {
                        if (AttackMoveArmed) { SetArmed(false); }
                        var enemy = EnemyAt(intent.Point);
                        Issue(enemy != null ? Command.Attack(enemy.Id) : Command.Move(Clamp(intent.Point)));
                        break;
                    }

                case IntentKind.Skill:
                    if (intent.Index < 0 || intent.Index >= SkillBook.Slots) { break; }
                    Issue(Command.Cast(intent.Index, Clamp(intent.Point)));
                    break;
            }
        }

        private static Vec2i Clamp(Vec2i p) => Lane.Clamp(p, 0);

        private void OpenShop()
        {
            var hero = Match!.Hero(Human);
            if (hero == null || !hero.Alive || !Match.InFountain(hero))
            {
                Cues.Reject++;
                AddLog("強化は泉（自陣の基地のまわり）で買える");
                return;
            }

            SetArmed(false);
            SetShop(true);
        }

        /// <summary>位置にいる敵（体の半径 ＋ 余裕の中で最も近いもの、攻撃できるものだけ）。</summary>
        public Actor? EnemyAt(Vec2i p)
        {
            var match = Match;
            if (match == null) { return null; }
            Actor? best = null;
            long bestDist = long.MaxValue;
            foreach (var a in match.Actors)
            {
                if (!match.Targetable(a, Human)) { continue; }
                var d = Vec2i.DistanceSquared(a.Position, p);
                var reach = (long)a.Radius + _settings.PickSlack;
                if (d > reach * reach) { continue; }
                if (d < bestDist || (d == bestDist && best != null && a.Id < best.Id))
                {
                    best = a;
                    bestDist = d;
                }
            }

            return best;
        }

        private Rejection Issue(Command c)
        {
            var match = Match!;
            var start = match.Events.Count;
            var r = match.Issue(Human, c);
            Collect(match, start);
            CommandSerial++;
            LastCommand = c;
            LastRejection = r;
            if (r == Rejection.None)
            {
                if (c.Kind != CommandKind.Buy) { Cues.Order++; }
            }
            else
            {
                Cues.Reject++;
                var text = Explain(r);
                if (text != null) { AddLog(text); }
            }

            Changes++;
            return r;
        }

        private static string? Explain(Rejection r) => r switch
        {
            Rejection.OnCooldown => "スキルはまだ使えない（待ち時間）",
            Rejection.OutOfRange => "射程の外",
            Rejection.NoTarget => "近くに当てる相手がいない",
            Rejection.Stunned => "気絶している",
            Rejection.Invulnerable => "その建物は手前の塔を壊すまで無敵",
            Rejection.NotEnoughGold => "ゴールドが足りない",
            Rejection.MaxTier => "これ以上は強化できない",
            Rejection.NotInFountain => "強化は泉で買える",
            _ => null,
        };

        // ================================================================
        // 進行
        // ================================================================

        private void TickOnce()
        {
            if (Screen != FlowScreen.Playing || Match == null || !HasFocus) { return; }
            var match = Match;
            if (match.Status != MatchStatus.Running)
            {
                if (--FinishTicks <= 0) { ToResult(); }
                return;
            }

            if (CpuEnabled && Cpu != null)
            {
                foreach (var c in Cpu.Think(match))
                {
                    var start = match.Events.Count;
                    match.Issue(Computer, c);
                    Collect(match, start);
                }
            }

            match.Step();
            Collect(match, 0);

            // 泉の外へ出た（倒れた）ら強化の画面を閉じる。
            if (ShopOpen)
            {
                var hero = match.Hero(Human);
                if (hero == null || !hero.Alive || !match.InFountain(hero)) { SetShop(false); }
            }
        }

        /// <summary>
        /// 出来事の <paramref name="start"/> 番目から後を、音の合図と出来事の欄にする。スキルは命令の時点で使われ、その出来事（当たり・とどめ・賞金）は
        /// 次の Step の始めに消えるので、命令の直後にもその命令の分だけを拾う。
        /// </summary>
        private void Collect(Match match, int start)
        {
            var me = match.Hero(Human);
            var events = match.Events;
            for (var i = start; i < events.Count; i++)
            {
                var e = events[i];
                var actor = match.Find(e.Actor);
                switch (e.Kind)
                {
                    case GameEventKind.Attacked:
                        if (me != null && e.Actor == me.Id) { Cues.Attack++; }
                        else if (actor != null && actor.IsTower) { Cues.Tower++; }
                        break;
                    case GameEventKind.SkillCast:
                        if (me != null && e.Actor == me.Id) { Cues.Skill++; }
                        break;
                    case GameEventKind.SkillHit:
                        Cues.Hit++;
                        break;
                    case GameEventKind.GoldEarned:
                        if (me != null && e.Actor == me.Id && e.Other != (int)GoldReason.Passive) { Cues.Gold++; }
                        if (me != null && e.Actor == me.Id && e.Other == (int)GoldReason.HeroKill) { AddLog($"敵の英雄を倒した（+{e.Amount}）"); }
                        if (me != null && e.Actor == me.Id && e.Other == (int)GoldReason.Tower) { AddLog($"敵の塔を壊した（+{e.Amount}）"); }
                        break;
                    case GameEventKind.Died:
                        if (actor == null) { break; }
                        if (actor.IsHero)
                        {
                            Cues.Death++;
                            if (actor.Team == Human) { AddLog($"倒された（復活まで {(actor.RespawnTick - match.Tick + Lane.TicksPerSecond - 1) / Lane.TicksPerSecond} 秒）"); }
                        }
                        else if (actor.IsStructure)
                        {
                            Cues.Destroyed++;
                            if (actor.Team == Human) { AddLog(actor.Kind == ActorKind.Base ? "基地が壊された" : "味方の塔が壊された"); }
                        }

                        break;
                    case GameEventKind.Respawned:
                        if (me != null && e.Actor == me.Id)
                        {
                            Cues.Respawn++;
                            AddLog("泉で復活した");
                        }

                        break;
                    case GameEventKind.LevelUp:
                        if (me != null && e.Actor == me.Id)
                        {
                            Cues.LevelUp++;
                            AddLog($"レベル {e.Amount} になった");
                        }

                        break;
                    case GameEventKind.WaveSpawned:
                        if (e.Amount == 1) { AddLog("ミニオンが出撃した"); }
                        break;
                    case GameEventKind.GameOver:
                        Cues.End++;
                        FinishTicks = _settings.FinishTicks;
                        SetArmed(false);
                        break;
                }
            }

            Changes++;
        }

        private void AddLog(string text)
        {
            _log.Add(text);
            while (_log.Count > _settings.LogLines) { _log.RemoveAt(0); }
            Changes++;
        }

        // ================================================================
        // 画面
        // ================================================================

        private void ConfirmTitle()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleStart:
                    MenuCursor = (int)HumanHero;
                    SetScreen(FlowScreen.HeroSelect);
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                default:
                    QuitRequested = true;
                    break;
            }
        }

        private void ConfirmSelect()
        {
            Cues.Choose++;
            if (MenuCursor == SelectBack)
            {
                ToTitle();
                return;
            }

            HumanHero = (HeroKind)MenuCursor;
            StartMatch();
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
            if (MenuCursor == ResultAgain) { StartMatch(); }
            else { ToTitle(); }
        }

        public static HeroKind Opponent(HeroKind human) => human == HeroKind.Blade ? HeroKind.Mage : HeroKind.Blade;

        private void StartMatch()
        {
            MatchSeed = _nextSeed;

            // 再戦は新しいシード（起動時の値から試合ごとに進める、010）。
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Match = MatchFactory?.Invoke(MatchSeed, HumanHero)
                ?? new Match(_rules, MatchSeed, new MatchSetup { BlueHero = HumanHero, RedHero = Opponent(HumanHero) });
            Cpu = new CpuHero(Computer, _cpuSettings, MatchSeed);
            MatchSerial++;
            Outcome = null;
            FinishTicks = _settings.FinishTicks;
            ResetPlayState();
            SetScreen(FlowScreen.Playing);
            AddLog("右クリックで移動・攻撃、Q/W/E でスキル。敵の基地を壊そう");
        }

        private void ResetPlayState()
        {
            _log.Clear();
            AttackMoveArmed = false;
            ShopOpen = false;
            LastCommand = null;
            LastRejection = Rejection.None;
        }

        private void ToResult()
        {
            var m = Match!;
            Outcome = m.Winner == Human ? App.Outcome.Win : m.Winner == null ? App.Outcome.Draw : App.Outcome.Loss;
            MenuCursor = ResultAgain;
            ResetModes();
            SetScreen(FlowScreen.Result);
        }

        private void ToTitle()
        {
            Match = null;
            Cpu = null;
            ResetPlayState();
            MenuCursor = TitleStart;
            SetScreen(FlowScreen.Title);
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            ResetModes();
            SetScreen(FlowScreen.Paused);
        }

        private void ResetModes()
        {
            AttackMoveArmed = false;
            ShopOpen = false;
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        private void SetArmed(bool armed)
        {
            if (AttackMoveArmed == armed) { return; }
            AttackMoveArmed = armed;
            Version++;
            Changes++;
        }

        private void SetShop(bool open)
        {
            if (ShopOpen == open) { return; }
            ShopOpen = open;
            Version++;
            ModeVersion++;
            Changes++;
            Cues.Choose++;
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Version++;
            ModeVersion++;
            Changes++;
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }
    }
}
