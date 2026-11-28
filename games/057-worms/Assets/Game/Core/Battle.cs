using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>ターンの段階。</summary>
    public enum TurnPhase
    {
        /// <summary>構え：今の人物が歩く・跳ぶ・狙う・武器を選ぶ・撃つ。</summary>
        Aiming = 0,

        /// <summary>撃った後の退避：今の人物が歩く・跳ぶだけ。</summary>
        Retreat,

        /// <summary>落ち着き待ち：誰も操作できない。弾が無くなり全員が止まるまで（上限あり）。</summary>
        Settling,

        /// <summary>決着した。</summary>
        Over,
    }

    /// <summary>命令を受け付けない理由。None なら受け付けた。拒否は状態を変えない。</summary>
    public enum Rejection
    {
        None = 0,
        GameOver,

        /// <summary>今のターンの人物ではない（相手のチーム・同じチームの別の人物を含む）。</summary>
        NotYourTurn,

        /// <summary>今の段階では受け付けない操作（退避中に撃つ・落ち着き待ちの操作など）。</summary>
        WrongPhase,

        /// <summary>このターンに撃てる回数を使い切った。</summary>
        NoShotsLeft,

        /// <summary>武器は最初の発射の後には変えられない。</summary>
        WeaponLocked,

        InvalidValue,
    }

    /// <summary>退場（取り除かれた）の理由。</summary>
    public enum Elimination
    {
        None = 0,

        /// <summary>体力が 0 になった。</summary>
        Defeated,

        Drowned,
        OutOfBounds,
    }

    public enum BattleEventKind
    {
        TurnStarted = 0,
        Fired,
        Rejected,
        Eliminated,
        ForcedSettle,
        Ended,
    }

    public readonly struct BattleEvent
    {
        public BattleEvent(BattleEventKind kind, int worm = -1, int team = -1, Rejection rejection = Rejection.None, Elimination elimination = Elimination.None)
        {
            Kind = kind;
            Worm = worm;
            Team = team;
            Rejection = rejection;
            Elimination = elimination;
        }

        public BattleEventKind Kind { get; }

        public int Worm { get; }

        public int Team { get; }

        public Rejection Rejection { get; }

        public Elimination Elimination { get; }

        public override string ToString() => $"{Kind}(worm {Worm}, team {Team}, {Rejection}, {Elimination})";
    }

    /// <summary>
    /// ターン管理：段階・命令の受付と拒否・風・精算・決着。物理（<see cref="World"/>）の外側にあり、
    /// 世界を 1 Tick 進めた後に段階を進め、命令は段階と今の人物で受け付けるかを決めてから世界に渡す。
    /// 段階：構え（30 秒）→（撃つ）退避（3 秒）→ 落ち着き待ち（弾が無く全員が止まるまで、上限 10 秒で打ち切り）→ 精算。
    /// 構えの時間切れ・今の人物がダメージを受けた・退場した、のどれでも落ち着き待ちへ移る。
    /// 精算で体力 0 の人物と退場した人物を 1 人 1 回だけ取り除き、片方のチームが全滅したら決着、そうでなければ相手のチームの次の人物のターン。
    /// </summary>
    public sealed class Battle
    {
        public const int Teams = 2;

        /// <summary>ターンの始めの狙い（規則の範囲に収める）。</summary>
        public const int DefaultAim = 30;

        private readonly bool[] _eliminated;
        private readonly int[] _lastWorm = { -1, -1 };
        private readonly Weapon[] _teamWeapon = new Weapon[Teams];
        private readonly List<BattleEvent> _events = new();
        private readonly int _seed;
        private int _activeHp;
        private bool _stepped;

        private Battle(World world, int seed, int firstTeam)
        {
            World = world;
            Rules = world.Rules;
            _seed = seed;
            _eliminated = new bool[world.Worms.Count];
            Events = _events.AsReadOnly();
            ActiveTeam = firstTeam;
            Turn = 0;
            Winner = -1;
            BeginTurn(firstTeam);
        }

        private Battle(Battle source)
        {
            World = source.World.Clone();
            Rules = source.Rules;
            _seed = source._seed;
            _eliminated = (bool[])source._eliminated.Clone();
            Array.Copy(source._lastWorm, _lastWorm, Teams);
            Array.Copy(source._teamWeapon, _teamWeapon, Teams);
            _activeHp = source._activeHp;
            Events = _events.AsReadOnly();
            Phase = source.Phase;
            Turn = source.Turn;
            ActiveTeam = source.ActiveTeam;
            ActiveWorm = source.ActiveWorm;
            PhaseTicks = source.PhaseTicks;
            SettleTicks = source.SettleTicks;
            Aim = source.Aim;
            Weapon = source.Weapon;
            ShotsLeft = source.ShotsLeft;
            ShotsFired = source.ShotsFired;
            Winner = source.Winner;
            Tick = source.Tick;
        }

        public World World { get; }

        public BattleRules Rules { get; }

        public TurnPhase Phase { get; private set; }

        /// <summary>ターンの番号（1 から）。</summary>
        public int Turn { get; private set; }

        public int ActiveTeam { get; private set; }

        public int ActiveWorm { get; private set; }

        /// <summary>構え・退避の残り Tick。</summary>
        public int PhaseTicks { get; private set; }

        /// <summary>落ち着き待ちで経った Tick。</summary>
        public int SettleTicks { get; private set; }

        /// <summary>今の人物の狙いの角度（度、水平が 0・上が正）。</summary>
        public int Aim { get; private set; }

        public Weapon Weapon { get; private set; }

        /// <summary>このターンにまだ撃てる回数。</summary>
        public int ShotsLeft { get; private set; }

        /// <summary>このターンに撃った回数。</summary>
        public int ShotsFired { get; private set; }

        /// <summary>勝ったチーム。引き分け・進行中は −1。</summary>
        public int Winner { get; private set; }

        public bool IsOver => Phase == TurnPhase.Over;

        /// <summary>進めた Tick の数。</summary>
        public int Tick { get; private set; }

        public int Wind => World.Wind;

        /// <summary>
        /// 直前の Tick の出来事：前の <see cref="Step"/> の後に受け付けた命令の出来事と、その後の <see cref="Step"/> の出来事。
        /// <see cref="Step"/> の後の最初の命令か次の <see cref="Step"/> で、世界の出来事（<see cref="World.Events"/>）と一緒に消す。
        /// </summary>
        public ReadOnlyCollection<BattleEvent> Events { get; }

        public bool IsEliminated(int worm) => _eliminated[worm];

        /// <summary>残っている（取り除かれていない）人数。</summary>
        public int Remaining(int team)
        {
            var n = 0;
            foreach (var w in World.Worms)
            {
                if (w.Team == team && !_eliminated[w.Id]) { n++; }
            }

            return n;
        }

        /// <summary>残っている人物の体力の合計。</summary>
        public int TotalHp(int team)
        {
            var n = 0;
            foreach (var w in World.Worms)
            {
                if (w.Team == team && !_eliminated[w.Id]) { n += w.Hp; }
            }

            return n;
        }

        /// <summary>シードから地形と人物を作って始める（チーム 0 から）。</summary>
        public static Battle Create(BattleConfig config, int seed)
        {
            var rules = BattleRules.From(config);
            return new Battle(World.Generate(rules, seed), seed, 0);
        }

        /// <summary>決まった世界から始める（テスト・撮影）。</summary>
        public static Battle FromWorld(World world, int seed, int firstTeam = 0)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            if (firstTeam < 0 || firstTeam >= Teams) { throw new ArgumentOutOfRangeException(nameof(firstTeam)); }
            for (var team = 0; team < Teams; team++)
            {
                var any = false;
                foreach (var w in world.Worms) { any |= w.Team == team && !w.Gone; }
                if (!any) { throw new ArgumentException($"チーム {team} の人物がいません。", nameof(world)); }
            }

            return new Battle(world, seed, firstTeam);
        }

        public Battle Clone() => new(this);

        // ---- 命令（受け付けるかを決めてから世界に渡す） ----

        /// <summary>命令が今の段階と人物で受け付けられるか。</summary>
        public Rejection Check(int worm, bool fires = false, bool moves = false)
        {
            Fresh();
            if (IsOver) { return Rejection.GameOver; }
            if (worm != ActiveWorm) { return Rejection.NotYourTurn; }
            if (Phase == TurnPhase.Settling) { return Rejection.WrongPhase; }
            if (fires && Phase != TurnPhase.Aiming) { return Rejection.WrongPhase; }
            if (!fires && !moves && Phase != TurnPhase.Aiming) { return Rejection.WrongPhase; }
            return Rejection.None;
        }

        public Rejection Walk(int worm, int dir)
        {
            if (dir != -1 && dir != 1) { return Reject(worm, Rejection.InvalidValue); }
            var r = Check(worm, moves: true);
            if (r != Rejection.None) { return Reject(worm, r); }
            World.Walk(worm, dir);
            return Rejection.None;
        }

        /// <summary>向きだけを変える（構えと退避）。</summary>
        public Rejection Face(int worm, int dir)
        {
            if (dir != -1 && dir != 1) { return Reject(worm, Rejection.InvalidValue); }
            var r = Check(worm, moves: true);
            if (r != Rejection.None) { return Reject(worm, r); }
            World.Face(worm, dir);
            return Rejection.None;
        }

        public Rejection Jump(int worm)
        {
            var r = Check(worm, moves: true);
            if (r != Rejection.None) { return Reject(worm, r); }
            World.Jump(worm);
            return Rejection.None;
        }

        /// <summary>狙いの角度を決める（構えだけ。範囲の外は拒否）。</summary>
        public Rejection SetAim(int worm, int degrees)
        {
            if (degrees < Rules.AimMin || degrees > Rules.AimMax) { return Reject(worm, Rejection.InvalidValue); }
            var r = Check(worm);
            if (r != Rejection.None) { return Reject(worm, r); }
            Aim = degrees;
            return Rejection.None;
        }

        /// <summary>武器を選ぶ（構えで、まだ撃っていないときだけ）。撃った後に同じ武器を選び直しても何も変えない（撃てる回数を戻さない）。</summary>
        public Rejection Select(int worm, Weapon weapon)
        {
            if (weapon < Weapon.Bazooka || weapon > Weapon.Dynamite) { return Reject(worm, Rejection.InvalidValue); }
            var r = Check(worm);
            if (r != Rejection.None) { return Reject(worm, r); }
            if (ShotsFired > 0) { return weapon == Weapon ? Rejection.None : Reject(worm, Rejection.WeaponLocked); }
            Weapon = weapon;
            _teamWeapon[ActiveTeam] = weapon;
            ShotsLeft = weapon == Weapon.Shotgun ? Rules.ShotgunShots : 1;
            return Rejection.None;
        }

        /// <summary>
        /// 今の武器と狙いで撃つ（<paramref name="power"/> は 1〜100。ショットガン・ダイナマイトは見ない）。
        /// 撃てる回数が残っていれば構えのまま（ショットガンの 2 発目）、使い切ったら退避へ。
        /// </summary>
        public Rejection Fire(int worm, int power)
        {
            if (power < 1 || power > 100) { return Reject(worm, Rejection.InvalidValue); }
            var r = Check(worm, fires: true);
            if (r == Rejection.None && ShotsLeft <= 0) { r = Rejection.NoShotsLeft; }
            if (r != Rejection.None) { return Reject(worm, r); }
            World.Fire(worm, Weapon, Aim, power);
            ShotsLeft--;
            ShotsFired++;
            _events.Add(new BattleEvent(BattleEventKind.Fired, worm, ActiveTeam));
            if (ShotsLeft == 0)
            {
                Phase = TurnPhase.Retreat;
                PhaseTicks = Rules.RetreatTicks;
            }

            return Rejection.None;
        }

        /// <summary>撃たずにターンを終える（構えだけ）。</summary>
        public Rejection Skip(int worm)
        {
            var r = Check(worm);
            if (r != Rejection.None) { return Reject(worm, r); }
            BeginSettling();
            return Rejection.None;
        }

        /// <summary>前の Tick の出来事を消す（<see cref="Step"/> の後の最初の命令か次の Step で）。</summary>
        private void Fresh()
        {
            if (!_stepped) { return; }
            _events.Clear();
            World.ClearEvents();
            _stepped = false;
        }

        private Rejection Reject(int worm, Rejection r)
        {
            Fresh();
            _events.Add(new BattleEvent(BattleEventKind.Rejected, worm, worm >= 0 && worm < World.Worms.Count ? World.Worms[worm].Team : -1, r));
            return r;
        }

        // ---- 進行 ----

        /// <summary>世界を 1 Tick 進め、段階を進める。決着の後は何もしない（出来事も消す）。</summary>
        public void Step()
        {
            Fresh();
            _stepped = true;
            if (IsOver) { return; }
            Tick++;
            World.Step();
            var active = World.Worms[ActiveWorm];

            // 今の人物がダメージを受けた・退場したら、構えと退避を打ち切る
            var hurt = active.Hp < _activeHp || active.Gone;
            switch (Phase)
            {
                case TurnPhase.Aiming:
                case TurnPhase.Retreat:
                    if (hurt || --PhaseTicks <= 0) { BeginSettling(); }
                    break;
                case TurnPhase.Settling:
                    SettleTicks++;
                    if (World.IsQuiet)
                    {
                        Resolve();
                    }
                    else if (SettleTicks >= Rules.SettleCapTicks)
                    {
                        World.ForceSettle();
                        _events.Add(new BattleEvent(BattleEventKind.ForcedSettle));
                        Resolve();
                    }

                    break;
            }
        }

        private void BeginSettling()
        {
            Phase = TurnPhase.Settling;
            PhaseTicks = 0;
            SettleTicks = 0;
        }

        /// <summary>精算：体力 0・退場の人物を 1 人 1 回だけ取り除き、決着か次のターン。</summary>
        private void Resolve()
        {
            foreach (var w in World.Worms)
            {
                if (_eliminated[w.Id]) { continue; }
                var why = w.Gone ? (w.ExitReason == ExitReason.Drowned ? Elimination.Drowned : Elimination.OutOfBounds)
                    : w.Hp == 0 ? Elimination.Defeated
                    : Elimination.None;
                if (why == Elimination.None) { continue; }
                _eliminated[w.Id] = true;
                World.Retire(w.Id);
                _events.Add(new BattleEvent(BattleEventKind.Eliminated, w.Id, w.Team, elimination: why));
            }

            var left0 = Remaining(0);
            var left1 = Remaining(1);
            if (left0 == 0 || left1 == 0)
            {
                Finish(left0 > 0 ? 0 : left1 > 0 ? 1 : -1);
                return;
            }

            if (Turn >= Rules.MaxTurns)
            {
                var hp0 = TotalHp(0);
                var hp1 = TotalHp(1);
                Finish(hp0 > hp1 ? 0 : hp1 > hp0 ? 1 : -1);
                return;
            }

            BeginTurn(1 - ActiveTeam);
        }

        private void Finish(int winner)
        {
            Phase = TurnPhase.Over;
            Winner = winner;
            _events.Add(new BattleEvent(BattleEventKind.Ended, team: winner));
        }

        /// <summary>
        /// チームの次の残っている人物でターンを始める。順番は人物の番号の順で、前回動かした人物の次から回り、取り除かれた人物を飛ばす
        /// （残っている人の並びの添字で持つと、退場で添字の指す人がずれる）。狙いは 30 度を規則の範囲に収めた値。風は（試合シード × ターン × 風）の系列から決める。
        /// </summary>
        private void BeginTurn(int team)
        {
            Turn++;
            ActiveTeam = team;
            var pick = NextMember(team, _lastWorm[team]);
            _lastWorm[team] = pick;
            ActiveWorm = pick;
            _activeHp = World.Worms[pick].Hp;
            Phase = TurnPhase.Aiming;
            PhaseTicks = Rules.TurnTicks;
            SettleTicks = 0;
            Aim = IntMath.Clamp(DefaultAim, Rules.AimMin, Rules.AimMax);
            Weapon = _teamWeapon[team];
            ShotsLeft = Weapon == Weapon.Shotgun ? Rules.ShotgunShots : 1;
            ShotsFired = 0;
            var wind = RandomSeries.Derive(_seed, Turn, RandomPurpose.Wind);
            World.SetWind(wind.Range(-Rules.MaxWind, Rules.MaxWind));
            _events.Add(new BattleEvent(BattleEventKind.TurnStarted, pick, team));
        }

        /// <summary>チームの人物を番号の順に回り、<paramref name="last"/> の次の取り除かれていない人物（last が −1 なら最初の人物）。</summary>
        private int NextMember(int team, int last)
        {
            var worms = World.Worms;
            var n = worms.Count;
            var start = last < 0 ? 0 : last + 1;
            for (var k = 0; k < n; k++)
            {
                var w = worms[(start + k) % n];
                if (w.Team == team && !_eliminated[w.Id]) { return w.Id; }
            }

            throw new InvalidOperationException($"チーム {team} に残っている人物がいません。");
        }

        /// <summary>以後の進行を決める状態全てのハッシュ。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            World.MixInto(ref h);
            h.Mix(_seed);
            h.Mix((int)Phase);
            h.Mix(Turn);
            h.Mix(ActiveTeam);
            h.Mix(ActiveWorm);
            h.Mix(PhaseTicks);
            h.Mix(SettleTicks);
            h.Mix(Aim);
            h.Mix((int)Weapon);
            h.Mix(ShotsLeft);
            h.Mix(ShotsFired);
            h.Mix(Winner);
            h.Mix(Tick);
            h.Mix(_activeHp);
            foreach (var e in _eliminated) { h.Mix(e); }
            foreach (var n in _lastWorm) { h.Mix(n); }
            foreach (var w in _teamWeapon) { h.Mix((int)w); }
            return h.Value;
        }
    }
}
