using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>CPU の調整値（遊んで決める値。Unity 側は設定アセットから渡す）。</summary>
    public sealed class CpuSettings
    {
        /// <summary>1 ターンに評価する撃ち方の数（バズーカ・手榴弾の角度 × 強さ × 向きの格子から選ぶ数）。</summary>
        public int Candidates { get; set; } = 120;

        /// <summary>1 Tick に評価する数（回数で止めるので、分け方は結果を変えない）。</summary>
        public int EvalPerTick { get; set; } = 6;

        /// <summary>構えの始めから撃つまでの最小の Tick（考えている間）。</summary>
        public int ThinkTicks { get; set; } = 45;

        /// <summary>狙いのぶれ（± 度）。</summary>
        public int AimError { get; set; } = 2;

        /// <summary>強さのぶれ（±）。</summary>
        public int PowerError { get; set; } = 3;

        /// <summary>1 つの撃ち方を評価するときに進める Tick の上限（ターンの結果まで届かなければ打ち切りとして扱う）。</summary>
        public int SimTicks { get; set; } = 720;

        /// <summary>味方へのダメージの重み（%）。</summary>
        public int AllyPercent { get; set; } = 150;

        /// <summary>取り除ける（体力 0・退場）ときの加点。</summary>
        public int KillBonus { get; set; } = 60;

        /// <summary>良い撃ち方が無いとき、相手へ歩いてからターンを終える Tick。</summary>
        public int ApproachTicks { get; set; } = 90;

        public CpuSettings Copy() => (CpuSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(Candidates), Candidates, 1, 2000);
            Range(nameof(EvalPerTick), EvalPerTick, 1, 2000);
            Range(nameof(ThinkTicks), ThinkTicks, 0, 1200);
            Range(nameof(AimError), AimError, 0, 30);
            Range(nameof(PowerError), PowerError, 0, 50);
            Range(nameof(SimTicks), SimTicks, 30, 3000);
            Range(nameof(AllyPercent), AllyPercent, 0, 1000);
            Range(nameof(KillBonus), KillBonus, 0, 1000);
            Range(nameof(ApproachTicks), ApproachTicks, 0, 1200);
            return e;
        }
    }

    /// <summary>撃ち方（武器・向き・角度・強さ）と、その評価の点。<see cref="Settled"/> は評価がターンの結果まで届いたか（上限で打ち切っていないか）。</summary>
    public readonly struct ShotPlan
    {
        public ShotPlan(Weapon weapon, int facing, int aim, int power, int score, bool settled = true)
        {
            Weapon = weapon;
            Facing = facing;
            Aim = aim;
            Power = power;
            Score = score;
            Settled = settled;
        }

        public Weapon Weapon { get; }

        public int Facing { get; }

        public int Aim { get; }

        public int Power { get; }

        public int Score { get; }

        public bool Settled { get; }

        /// <summary>
        /// 選ぶ順の比較：点 1 以上で結果まで評価した撃ち方 ＞ 点 1 以上で打ち切った撃ち方 ＞ それ以外。同じ組の中は点の高い方。
        /// 打ち切った評価（導火線が長い・吹き飛んだ人物がまだ落ちている）は、確かめた撃ち方と同じには扱わない。
        /// </summary>
        public bool IsBetterThan(ShotPlan other)
        {
            var a = Rank(this);
            var b = Rank(other);
            return a != b ? a > b : Score > other.Score;
        }

        private static int Rank(ShotPlan p) => p.Score < 1 ? 0 : p.Settled ? 2 : 1;

        public override string ToString() => $"{Weapon} 向き {Facing} 角度 {Aim} 強さ {Power} 点 {Score}{(Settled ? "" : "（打ち切り）")}";
    }

    /// <summary>
    /// 撃ち方を選ぶ：候補ごとに、考え始めた時点のターン（<see cref="Battle"/> の複製）を本番と同じ命令と <see cref="Battle.Step"/> で進め、
    /// そのターンの結果（精算まで）のダメージ・取り除き・勝敗で点を付ける。命令の受付・退避の打ち切り・ショットガンの 1 Tick に 1 発・精算は本番の規則のまま。
    /// 候補はバズーカ・手榴弾の（向き × 角度 × 強さ）の格子を（試合シード × ターン × CPU）の系列で並べ替えた先頭から決まった数と、
    /// 届く相手へのショットガン・すぐ近くの相手へのダイナマイト。評価は回数で止めるので、Tick への分け方に依らず同じ手になる（055）。
    /// 考え始めた時点のターンと設定を複製して持つので、本番が進んでも評価の始めの状態は変わらない。
    /// 点 = 勝ち（大）／負け・引き分け（大きく負）＋ 相手（ダメージ ＋ 取り除けるなら加点）− 味方（同じ）× 重み。ダイナマイトは退避の間に反対へ歩くとして評価する。
    /// </summary>
    public sealed class ShotPlanner
    {
        /// <summary>このターンで勝ちが決まるときの加点（負けは同じだけ減点）。</summary>
        public const int WinScore = 100_000;

        /// <summary>このターンで引き分けが決まるときの減点。</summary>
        public const int DrawScore = -50_000;

        private readonly CpuSettings _settings;
        private readonly Battle _base;
        private readonly int _worm;
        private readonly int _team;
        private readonly List<(Weapon Weapon, int Facing, int Aim, int Power)> _candidates = new();
        private int _next;

        public ShotPlanner(Battle battle, CpuSettings settings, int matchSeed)
        {
            if (battle == null) { throw new ArgumentNullException(nameof(battle)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            _settings = settings.Copy();
            _base = battle.Clone();
            _worm = battle.ActiveWorm;
            _team = battle.ActiveTeam;
            BaseHash = battle.World.Hash();
            var rules = battle.Rules;
            var world = _base.World;
            var me = world.Worms[_worm];

            var grid = new List<(Weapon, int, int, int)>();
            foreach (var weapon in new[] { Weapon.Bazooka, Weapon.Grenade })
            {
                foreach (var facing in new[] { 1, -1 })
                {
                    for (var aim = rules.AimMin; aim <= rules.AimMax; aim += 5)
                    {
                        for (var power = 30; power <= 100; power += 10) { grid.Add((weapon, facing, aim, power)); }
                    }
                }
            }

            var random = RandomSeries.Derive(matchSeed, battle.Turn, RandomPurpose.Cpu);
            for (var i = grid.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (grid[i], grid[j]) = (grid[j], grid[i]);
            }

            for (var i = 0; i < Math.Min(_settings.Candidates, grid.Count); i++) { _candidates.Add(grid[i]); }

            foreach (var other in world.Worms)
            {
                if (other.Gone || other.Team == me.Team) { continue; }
                long dx = other.Px - me.Px, dy = other.Py - me.Py;
                var dist = IntMath.Sqrt((dx * dx) + (dy * dy));
                if (dist <= rules.ShotgunRange)
                {
                    var facing = dx >= 0 ? 1 : -1;
                    var deg = (int)(Trig.Atan2(dy, Math.Abs(dx), 0) * 360L / Trig.FullTurn);
                    if (deg > 180) { deg -= 360; }
                    if (deg >= rules.AimMin && deg <= rules.AimMax) { _candidates.Add((Weapon.Shotgun, facing, deg, 1)); }
                }

                if (dist <= 30) { _candidates.Add((Weapon.Dynamite, dx >= 0 ? 1 : -1, 0, 1)); }
            }

            Best = new ShotPlan(Weapon.Bazooka, me.Facing, IntMath.Clamp(Battle.DefaultAim, rules.AimMin, rules.AimMax), 50, int.MinValue);
        }

        /// <summary>考え始めた時点の世界のハッシュ（撃つ前に本番の世界が変わっていないかを確かめる）。</summary>
        public uint BaseHash { get; }

        public int Total => _candidates.Count;

        public int Evaluated => _next;

        public bool Done => _next >= _candidates.Count;

        /// <summary>今までに評価した中で最も良い撃ち方（<see cref="ShotPlan.IsBetterThan"/>、同じなら先に評価した方）。</summary>
        public ShotPlan Best { get; private set; }

        /// <summary>候補を最大 <paramref name="count"/> 個評価する。評価した数を返す。</summary>
        public int Run(int count)
        {
            var n = 0;
            while (n < count && !Done)
            {
                var (weapon, facing, aim, power) = _candidates[_next++];
                var plan = Simulate(weapon, facing, aim, power);
                if (plan is { } p && p.IsBetterThan(Best)) { Best = p; }
                n++;
            }

            return n;
        }

        /// <summary>撃ち方をターンの複製で試し、点を返す（命令が受け付けられなければ null）。</summary>
        public int? Evaluate(Weapon weapon, int facing, int aim, int power) => Simulate(weapon, facing, aim, power)?.Score;

        /// <summary>撃ち方をターンの複製で試す。評価がターンの結果まで届いたかも返す（命令が受け付けられなければ null）。</summary>
        public ShotPlan? Simulate(Weapon weapon, int facing, int aim, int power)
        {
            var sim = _base.Clone();
            var turn = sim.Turn;
            var before = new int[sim.World.Worms.Count];
            for (var i = 0; i < before.Length; i++) { before[i] = sim.World.Worms[i].Hp; }
            if (sim.Face(_worm, facing) != Rejection.None) { return null; }
            if (sim.Weapon != weapon && sim.Select(_worm, weapon) != Rejection.None) { return null; }
            if (sim.Aim != aim && sim.SetAim(_worm, aim) != Rejection.None) { return null; }
            if (sim.Fire(_worm, power) != Rejection.None) { return null; }

            // 1 Tick ＝ 命令 → Step（本番の CpuGunner と Flow と同じ順）。撃つ命令は Step の前に出したので、まず Step する
            var settled = false;
            for (var t = 0; t < _settings.SimTicks; t++)
            {
                sim.Step();
                if (sim.IsOver || sim.Turn != turn)
                {
                    settled = true;
                    break;
                }

                // 本番の CpuGunner と同じ命令：ショットガンの残りは 1 Tick に 1 発、ダイナマイトは退避の間に反対へ歩く
                var acting = false;
                if (sim.Phase == TurnPhase.Aiming && weapon == Weapon.Shotgun && sim.ShotsLeft > 0)
                {
                    sim.Fire(_worm, power);
                    acting = true;
                }
                else if (sim.Phase == TurnPhase.Retreat && weapon == Weapon.Dynamite)
                {
                    sim.Walk(_worm, -facing);
                    acting = true;
                }

                // 命令を出さず世界が静かなら、退避・落ち着き待ちの残りは何も変えないので、結果はここで決まる
                if (!acting && sim.Phase != TurnPhase.Aiming && sim.World.IsQuiet)
                {
                    settled = true;
                    break;
                }
            }

            return new ShotPlan(weapon, facing, aim, power, Score(sim, before, settled), settled);
        }

        private int Score(Battle sim, int[] before, bool settled)
        {
            long score = 0;
            foreach (var w in sim.World.Worms)
            {
                if (_base.World.Worms[w.Id].Gone || _base.IsEliminated(w.Id)) { continue; }
                var lost = w.Gone || w.Hp == 0;
                var value = (long)(before[w.Id] - (w.Gone ? 0 : w.Hp)) + (lost ? _settings.KillBonus : 0);
                score += w.Team == _team ? -value * _settings.AllyPercent / 100 : value;
            }

            if (settled && Verdict(sim) is { } winner)
            {
                score += winner == _team ? WinScore : winner < 0 ? DrawScore : -WinScore;
            }

            return (int)Math.Max(int.MinValue + 1, Math.Min(int.MaxValue, score));
        }

        /// <summary>このターンで決着するなら勝ったチーム（引き分けは −1）、続くなら null。精算（<see cref="Battle"/>）と同じ規則。</summary>
        private int? Verdict(Battle sim)
        {
            if (sim.IsOver) { return sim.Winner; }
            if (sim.Turn != _base.Turn) { return null; }
            var left = new int[Battle.Teams];
            var hp = new int[Battle.Teams];
            foreach (var w in sim.World.Worms)
            {
                if (w.Gone || w.Hp == 0 || sim.IsEliminated(w.Id)) { continue; }
                left[w.Team]++;
                hp[w.Team] += w.Hp;
            }

            if (left[0] == 0 || left[1] == 0) { return left[0] > 0 ? 0 : left[1] > 0 ? 1 : -1; }
            if (sim.Turn >= sim.Rules.MaxTurns) { return hp[0] > hp[1] ? 0 : hp[1] > hp[0] ? 1 : -1; }
            return null;
        }
    }

    /// <summary>
    /// CPU のチーム：自分のターンの構えで、世界が静かになってから <see cref="ShotPlanner"/> を回し、回し終えて考える間が過ぎたら、
    /// 人間と同じ命令（向き・武器・狙いを 1 度ずつ・撃つ）を <see cref="Battle"/> に出す。狙いと強さには設定のぶれを足す。
    /// 撃つ前に本番の世界が考え始めた時点から変わっていたら、1 回だけ考え直す。命令が拒否されたらターンを終える。
    /// 良い撃ち方（点 1 以上）が無ければ、いちばん近い相手へ歩いてからターンを終える。
    /// </summary>
    public sealed class CpuGunner
    {
        /// <summary>撃つ前に世界が変わっていたときに考え直す回数の上限。</summary>
        public const int MaxReplans = 1;

        private readonly int _team;
        private readonly CpuSettings _settings;
        private readonly int _seed;
        private ShotPlanner? _planner;
        private ShotPlan? _plan;
        private int _turn = -1;
        private int _ticks;
        private int _approach;
        private bool _decided;
        private bool _gaveUp;

        public CpuGunner(int team, CpuSettings settings, int matchSeed)
        {
            _team = team;
            _settings = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
            _seed = matchSeed;
        }

        /// <summary>今のターンの考えている途中（表示用）。</summary>
        public ShotPlanner? Planner => _planner;

        /// <summary>決めた撃ち方（表示・テスト用）。</summary>
        public ShotPlan? Plan => _plan;

        /// <summary>このターンに考え直した回数。</summary>
        public int Replans { get; private set; }

        /// <summary>
        /// 1 Tick 分の行動（<see cref="Battle.Step"/> の前に呼ぶ）。評価は 1 Tick に最大 <see cref="CpuSettings.EvalPerTick"/> 個で、
        /// さらに <paramref name="evalBudget"/> 個まで（遊ぶときに 1 フレームの評価の量を抑える）。評価した数を返す。
        /// </summary>
        public int Act(Battle battle, int evalBudget = int.MaxValue)
        {
            if (battle == null) { throw new ArgumentNullException(nameof(battle)); }
            if (battle.IsOver || battle.ActiveTeam != _team) { return 0; }
            var worm = battle.ActiveWorm;
            if (battle.Turn != _turn)
            {
                _turn = battle.Turn;
                _planner = null;
                _plan = null;
                _ticks = 0;
                _approach = 0;
                _decided = false;
                _gaveUp = false;
                Replans = 0;
            }

            if (_gaveUp) { return 0; }
            if (battle.Phase == TurnPhase.Retreat)
            {
                if (_plan is { Weapon: Weapon.Dynamite } p) { battle.Walk(worm, -p.Facing); }
                return 0;
            }

            if (battle.Phase != TurnPhase.Aiming) { return 0; }
            _ticks++;

            // 落ちている人物がいる間は考え始めない（評価の始めの状態を本番と揃える）
            if (_planner == null)
            {
                if (!battle.World.IsQuiet) { return 0; }
                _planner = new ShotPlanner(battle, _settings, _seed);
            }

            if (!_planner.Done) { return _planner.Run(Math.Min(_settings.EvalPerTick, Math.Max(0, evalBudget))); }

            if (!_decided)
            {
                if (_planner.BaseHash != battle.World.Hash() && Replans < MaxReplans)
                {
                    Replans++;
                    _planner = battle.World.IsQuiet ? new ShotPlanner(battle, _settings, _seed) : null;
                    return 0;
                }

                _decided = true;
                var best = _planner.Best;
                if (best.Score < 1)
                {
                    _approach = Math.Max(1, _settings.ApproachTicks);
                }
                else
                {
                    var random = RandomSeries.Derive(_seed, battle.Turn, RandomPurpose.Cpu + 1);
                    var aim = IntMath.Clamp(best.Aim + random.Range(-_settings.AimError, _settings.AimError), battle.Rules.AimMin, battle.Rules.AimMax);
                    var power = IntMath.Clamp(best.Power + random.Range(-_settings.PowerError, _settings.PowerError), 1, 100);
                    _plan = new ShotPlan(best.Weapon, best.Facing, aim, power, best.Score, best.Settled);
                }
            }

            if (_approach > 0)
            {
                battle.Walk(worm, NearestEnemyDir(battle, worm));
                if (--_approach == 0) { Command(battle, battle.Skip(worm)); }
                return 0;
            }

            if (_ticks < _settings.ThinkTicks) { return 0; }
            var plan = _plan!.Value;
            var me = battle.World.Worms[worm];
            if (me.Facing != plan.Facing)
            {
                Command(battle, battle.Face(worm, plan.Facing));
            }
            else if (battle.Weapon != plan.Weapon && battle.ShotsFired == 0)
            {
                Command(battle, battle.Select(worm, plan.Weapon));
            }
            else if (battle.Aim != plan.Aim)
            {
                Command(battle, battle.SetAim(worm, battle.Aim + Math.Sign(plan.Aim - battle.Aim)));
            }
            else
            {
                Command(battle, battle.Fire(worm, plan.Power));
            }

            return 0;
        }

        /// <summary>命令が拒否されたら、時間切れまで同じ命令を出し続けずにターンを終える。</summary>
        private void Command(Battle battle, Rejection r)
        {
            if (r == Rejection.None) { return; }
            _gaveUp = true;
            battle.Skip(battle.ActiveWorm);
        }

        /// <summary>いちばん近い（横の距離）相手の方向。</summary>
        internal static int NearestEnemyDir(Battle battle, int worm)
        {
            var me = battle.World.Worms[worm];
            var best = long.MaxValue;
            var dir = me.Facing;
            foreach (var w in battle.World.Worms)
            {
                if (w.Gone || w.Team == me.Team) { continue; }
                var d = Math.Abs((long)w.Px - me.Px);
                if (d < best)
                {
                    best = d;
                    dir = w.Px >= me.Px ? 1 : -1;
                }
            }

            return dir;
        }
    }
}
