using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Playing,
        Paused,
        Result,
    }

    /// <summary>プレイヤーから見た試合の結果。</summary>
    public enum Outcome
    {
        Win,
        Loss,
        Draw,
    }

    /// <summary>
    /// 画面の流れと、人間の操作を <see cref="Battle"/> へ渡す窓口。人間はチーム 0、CPU はチーム 1。
    /// 入力は意図の列にため、時刻つきの意図はその時刻を含む Tick に効く（056 と同じ時計、<see cref="Advance"/>）。
    /// 押している ←→（歩く）・↑↓（狙い）はキーごとに持ち、Space は押している間に強さを溜めて離すと撃つ（ショットガン・ダイナマイトは押した瞬間）。
    /// 人間の命令は、人間のターンでなくても人間の人物の番号で Battle に渡し、受け付けるかは Battle が決める（CPU のターン中は Battle が拒否する）。
    /// 一時停止・フォーカス喪失・試合の外では Tick が止まる。テストと撮影は時計を使わず <see cref="StepTicks"/> で進める。
    /// </summary>
    public sealed class BattleFlow
    {
        public const int HumanTeam = 0;
        public const int CpuTeam = 1;

        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private readonly BattleConfig _config;
        private readonly CpuSettings _cpu;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<(InputButton Button, int Key)> _held = new();
        private readonly List<Blast> _blasts = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private int _evalBudget = int.MaxValue;
        private bool _charging;
        private int _chargeTicks;
        private int _aimTimer;
        private int _humanWorm;

        public BattleFlow(BattleConfig config, CpuSettings cpu, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (cpu == null) { throw new ArgumentNullException(nameof(cpu)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(cpu.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _cpu = cpu.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Version { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        public int MatchSeed { get; private set; }

        public int MatchSerial { get; private set; }

        public Battle? Battle { get; private set; }

        public CpuGunner? Cpu { get; private set; }

        public int FinishTicks { get; private set; }

        public Outcome? Outcome { get; private set; }

        /// <summary>試合中に進めた Tick の数（決着の後の待ちも数える。閃光の歳に使う）。</summary>
        public int FlowTicks { get; private set; }

        /// <summary>最近の爆発（描画の閃光用。<see cref="FlowTicks"/> で歳を取り、<see cref="BlastTicks"/> を過ぎたら消す）。</summary>
        public IReadOnlyList<Blast> RecentBlasts => _blasts;

        /// <summary>爆発の閃光を見せる Tick。</summary>
        public const int BlastTicks = 24;

        /// <summary>試合の作り方。テストと撮影が決まった場面から始めるときに差し替える（引数は試合シード）。</summary>
        public Func<int, Battle>? BattleFactory { get; set; }

        /// <summary>人間の操作の届け先（今のターンの人間の人物か、直前に操作した人間の人物）。</summary>
        public int HumanWorm => _humanWorm;

        /// <summary>人間のターンで、試合が動いている。</summary>
        public bool IsHumanTurn => Screen == FlowScreen.Playing && Battle != null && !Battle.IsOver && Battle.ActiveTeam == HumanTeam;

        /// <summary>Space を押して溜めている強さ（溜めていなければ 0）。</summary>
        public int ChargePower => _charging ? ChargeOf(_chargeTicks) : 0;

        public bool IsCharging => _charging;

        private int ChargeOf(int ticks)
        {
            var power = (int)((long)ticks * 100 / Battle!.Rules.PowerTicks);
            return Math.Max(1, Math.Min(100, power));
        }

        // ---- 入力 ----

        public void Enqueue(Intent intent) => _intents.Enqueue(intent);

        public void Press(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Press(button, key, time));

        public void Release(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Release(button, key, time));

        /// <summary>1 フレームの処理（056 の BombFlow.Advance と同じ時計）。入力を起きた時刻までの Tick を進めてから当てはめ、最後に now までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxTicksPerFrame;

            // CPU の評価は 1 フレームに 1 Tick 分まで（処理落ちして何 Tick も進めるフレームに探索を集めない。回数で止めるので選ぶ手は同じ、055）
            _evalBudget = _cpu.EvalPerTick;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // 時刻まで進める途中で画面が移ったら（決着して結果へ）、前の画面で起きた入力は捨てる
                if (Screen != screen)
                {
                    _intents.Clear();
                    break;
                }

                Apply(intent);
                if (Screen != screen) { _intents.Clear(); }
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
            _evalBudget = int.MaxValue;
        }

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

        /// <summary>時計を使わずに、入力を当ててから Tick を進める（テスト・撮影）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var screen = Screen;
                Apply(_intents.Dequeue());
                if (Screen != screen) { _intents.Clear(); }
            }
        }

        /// <summary>フォーカスを失ったら保留の入力と押しているキーを捨て、試合中なら一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            _intents.Clear();
            ReleaseAll();
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        // ---- 内部 ----

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (Screen == FlowScreen.Playing)
            {
                ApplyPlaying(intent);
                return;
            }

            if (!intent.Pressed) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Fire) { ToTitle(); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            var battle = Battle!;
            switch (intent.Button)
            {
                case InputButton.Left:
                case InputButton.Right:
                case InputButton.Up:
                case InputButton.Down:
                    // 押しているキーは人間のターンの間だけ覚える（CPU のターンの押下を次のターンへ持ち越さない）。離すのはいつでも
                    _held.RemoveAll(h => h.Button == intent.Button && h.Key == intent.Key);
                    if (intent.Pressed && IsHumanTurn) { _held.Add((intent.Button, intent.Key)); }
                    if (intent.Pressed && intent.Button is InputButton.Up or InputButton.Down) { _aimTimer = 0; }
                    return;
                case InputButton.Cancel:
                    if (intent.Pressed) { Pause(); }
                    return;
            }

            if (battle.IsOver) { return; }
            switch (intent.Button)
            {
                case InputButton.Fire when intent.Pressed:
                    if (battle.Weapon is Weapon.Shotgun or Weapon.Dynamite || !IsHumanTurn || battle.Phase != TurnPhase.Aiming)
                    {
                        Command(battle.Fire(_humanWorm, 1));
                    }
                    else
                    {
                        _charging = true;
                        _chargeTicks = 0;
                    }

                    break;
                case InputButton.Fire:
                    if (_charging) { FireCharged(battle); }
                    break;
                case InputButton.Weapon when intent.Pressed:
                    CancelCharge();
                    Command(battle.Select(_humanWorm, (Weapon)Math.Max(0, Math.Min(3, intent.Key))));
                    break;
                case InputButton.NextWeapon when intent.Pressed:
                    CancelCharge();
                    Command(battle.Select(_humanWorm, (Weapon)(((int)battle.Weapon + 1) % 4)));
                    break;
                case InputButton.Confirm when intent.Pressed:
                    Command(battle.Jump(_humanWorm));
                    break;
                case InputButton.Skip when intent.Pressed:
                    CancelCharge();
                    Command(battle.Skip(_humanWorm));
                    break;
            }
        }

        /// <summary>
        /// 溜めを取り消す（武器を替える・パスする）。溜め始めた武器と離したときの武器を必ず揃えるため、
        /// 取り消した後は Space を一度離して押し直すまで撃たない。
        /// </summary>
        private void CancelCharge()
        {
            _charging = false;
            _chargeTicks = 0;
        }

        private void FireCharged(Battle battle)
        {
            var power = ChargeOf(_chargeTicks);
            _charging = false;
            _chargeTicks = 0;
            Command(battle.Fire(_humanWorm, power));
        }

        private void Command(Rejection r)
        {
            if (r == Rejection.None) { return; }
            Cues.Reject++;
            _charging = false;
        }

        private Dir Held(InputButton a, InputButton b)
        {
            for (var i = _held.Count - 1; i >= 0; i--)
            {
                if (_held[i].Button == a) { return Dir.Negative; }
                if (_held[i].Button == b) { return Dir.Positive; }
            }

            return Dir.None;
        }

        private enum Dir
        {
            None = 0,
            Negative,
            Positive,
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
                case InputButton.Fire:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleStart:
                    StartMatch();
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                default:
                    QuitRequested = true;
                    break;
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
            if (MenuCursor == ResultAgain) { StartMatch(); }
            else { ToTitle(); }
        }

        private void StartMatch()
        {
            MatchSeed = _nextSeed;

            // 再戦は新しいシード（起動時の値から試合ごとに進める、010）。
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Battle = BattleFactory?.Invoke(MatchSeed) ?? Battle.Create(_config, MatchSeed);
            _blasts.Clear();
            FlowTicks = 0;
            Cpu = new CpuGunner(CpuTeam, _cpu, MatchSeed);
            _humanWorm = FirstHumanWorm(Battle);
            MatchSerial++;
            FinishTicks = _settings.FinishTicks;
            Outcome = null;
            ReleaseAll();
            Cues.TurnStart++;
            SetScreen(FlowScreen.Playing);
        }

        private static int FirstHumanWorm(Battle battle)
        {
            if (battle.ActiveTeam == HumanTeam) { return battle.ActiveWorm; }
            foreach (var w in battle.World.Worms)
            {
                if (w.Team == HumanTeam) { return w.Id; }
            }

            return 0;
        }

        private bool IsTicking => Screen == FlowScreen.Playing && Battle != null;

        private void TickOnce()
        {
            if (!IsTicking) { return; }
            var battle = Battle!;
            FlowTicks++;
            _blasts.RemoveAll(b => FlowTicks - b.Tick >= BlastTicks);
            if (battle.IsOver)
            {
                if (--FinishTicks <= 0) { ToResult(); }
                return;
            }

            if (IsHumanTurn)
            {
                _humanWorm = battle.ActiveWorm;
                var walk = Held(InputButton.Left, InputButton.Right);
                if (walk != Dir.None) { battle.Walk(_humanWorm, walk == Dir.Negative ? -1 : 1); }
                var aim = Held(InputButton.Down, InputButton.Up);
                if (aim != Dir.None && battle.Phase == TurnPhase.Aiming && ++_aimTimer >= _settings.AimTicksPerDegree)
                {
                    _aimTimer = 0;
                    var next = battle.Aim + (aim == Dir.Positive ? 1 : -1);
                    if (next >= battle.Rules.AimMin && next <= battle.Rules.AimMax) { battle.SetAim(_humanWorm, next); }
                }

                if (_charging)
                {
                    _chargeTicks++;
                    if (battle.Phase != TurnPhase.Aiming) { _charging = false; }
                    else if (ChargeOf(_chargeTicks) >= 100) { FireCharged(battle); }
                }
            }
            else
            {
                _charging = false;
                _evalBudget -= Cpu!.Act(battle, _evalBudget);
            }

            battle.Step();
            CollectCues(battle);
            if (battle.IsOver) { Cues.End++; }
        }

        private void CollectCues(Battle battle)
        {
            foreach (var e in battle.World.Events)
            {
                switch (e.Kind)
                {
                    case WorldEventKind.Fired:
                        Cues.Fire++;
                        break;
                    case WorldEventKind.Exploded:
                        Cues.Explode++;
                        _blasts.Add(new Blast(e.X, e.Y, e.Radius, FlowTicks));
                        break;
                    case WorldEventKind.Damaged:
                        Cues.Hurt++;
                        break;
                    case WorldEventKind.Exited:
                    case WorldEventKind.Sunk:
                        Cues.Splash++;
                        break;
                    case WorldEventKind.Bounced:
                        Cues.Bounce++;
                        break;
                }
            }

            foreach (var e in battle.Events)
            {
                if (e.Kind == BattleEventKind.Eliminated) { Cues.Eliminated++; }
                if (e.Kind == BattleEventKind.TurnStarted)
                {
                    Cues.TurnStart++;

                    // 次の Tick を待たずに操作の届け先を新しい人物にする（ターンの始めから次の Tick までの入力も今の人物へ）
                    if (battle.ActiveTeam == HumanTeam) { _humanWorm = battle.ActiveWorm; }
                    _held.Clear();
                    CancelCharge();
                    _aimTimer = 0;
                }
            }
        }

        private void ToResult()
        {
            var battle = Battle!;
            Outcome = battle.Winner == HumanTeam ? App.Outcome.Win : battle.Winner < 0 ? App.Outcome.Draw : App.Outcome.Loss;
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void Pause()
        {
            ReleaseAll();
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        private void ToTitle()
        {
            Battle = null;
            Cpu = null;
            _blasts.Clear();
            MenuCursor = TitleStart;
            ReleaseAll();
            SetScreen(FlowScreen.Title);
        }

        private void ReleaseAll()
        {
            _held.Clear();
            _charging = false;
            _chargeTicks = 0;
            _aimTimer = 0;
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
            Version++;
        }
    }

    /// <summary>爆発の記録（ピクセルの中心と半径、起きた <see cref="BattleFlow.FlowTicks"/>）。</summary>
    public readonly struct Blast
    {
        public Blast(int x, int y, int radius, int tick)
        {
            X = x;
            Y = y;
            Radius = radius;
            Tick = tick;
        }

        public int X { get; }

        public int Y { get; }

        public int Radius { get; }

        public int Tick { get; }
    }
}
