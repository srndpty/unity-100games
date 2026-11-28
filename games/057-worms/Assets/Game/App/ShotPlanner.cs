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

        /// <summary>1 つの撃ち方を評価するときに進める Tick の上限。</summary>
        public int SimTicks { get; set; } = 360;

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

    /// <summary>撃ち方（武器・向き・角度・強さ）と、その評価の点。</summary>
    public readonly struct ShotPlan
    {
        public ShotPlan(Weapon weapon, int facing, int aim, int power, int score)
        {
            Weapon = weapon;
            Facing = facing;
            Aim = aim;
            Power = power;
            Score = score;
        }

        public Weapon Weapon { get; }

        public int Facing { get; }

        public int Aim { get; }

        public int Power { get; }

        public int Score { get; }

        public override string ToString() => $"{Weapon} 向き {Facing} 角度 {Aim} 強さ {Power} 点 {Score}";
    }

    /// <summary>
    /// 撃ち方を選ぶ：候補ごとに世界の複製を本番と同じ <see cref="World.Step"/> で進め、結果のダメージと退場で点を付ける。
    /// 候補はバズーカ・手榴弾の（向き × 角度 × 強さ）の格子を（試合シード × ターン × CPU）の系列で並べ替えた先頭から決まった数と、
    /// 届く相手へのショットガン・すぐ近くの相手へのダイナマイト。評価は回数で止めるので、Tick への分け方に依らず同じ手になる（055）。
    /// 点 = 相手（ダメージ ＋ 取り除けるなら加点）− 味方（同じ）× 重み。ダイナマイトは退避の間に反対へ歩くとして評価する。
    /// </summary>
    public sealed class ShotPlanner
    {
        private readonly CpuSettings _settings;
        private readonly World _world;
        private readonly int _worm;
        private readonly int _retreatTicks;
        private readonly List<(Weapon Weapon, int Facing, int Aim, int Power)> _candidates = new();
        private int _next;

        public ShotPlanner(Battle battle, CpuSettings settings, int matchSeed)
        {
            if (battle == null) { throw new ArgumentNullException(nameof(battle)); }
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _world = battle.World;
            _worm = battle.ActiveWorm;
            _retreatTicks = battle.Rules.RetreatTicks;
            var rules = battle.Rules;
            var me = _world.Worms[_worm];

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

            for (var i = 0; i < Math.Min(settings.Candidates, grid.Count); i++) { _candidates.Add(grid[i]); }

            foreach (var other in _world.Worms)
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

            Best = new ShotPlan(Weapon.Bazooka, me.Facing, 30, 50, int.MinValue);
        }

        public int Total => _candidates.Count;

        public int Evaluated => _next;

        public bool Done => _next >= _candidates.Count;

        /// <summary>今までに評価した中で最も点の高い撃ち方（同点は先に評価した方）。</summary>
        public ShotPlan Best { get; private set; }

        /// <summary>候補を最大 <paramref name="count"/> 個評価する。評価した数を返す。</summary>
        public int Run(int count)
        {
            var n = 0;
            while (n < count && !Done)
            {
                var (weapon, facing, aim, power) = _candidates[_next++];
                var score = Evaluate(weapon, facing, aim, power);
                if (score > Best.Score) { Best = new ShotPlan(weapon, facing, aim, power, score); }
                n++;
            }

            return n;
        }

        /// <summary>撃ち方を世界の複製で試し、点を返す。</summary>
        public int Evaluate(Weapon weapon, int facing, int aim, int power)
        {
            var sim = _world.Clone();
            var before = new int[sim.Worms.Count];
            for (var i = 0; i < before.Length; i++) { before[i] = sim.Worms[i].Hp; }
            sim.Face(_worm, facing);
            sim.Fire(_worm, weapon, aim, power);
            if (weapon == Weapon.Shotgun) { sim.Fire(_worm, weapon, aim, power); }
            for (var t = 0; t < _settings.SimTicks; t++)
            {
                if (weapon == Weapon.Dynamite && t < _retreatTicks) { sim.Walk(_worm, -facing); }
                sim.Step();
                sim.ClearEvents();
                if (sim.Projectiles.Count == 0 && sim.IsQuiet) { break; }
            }

            var team = sim.Worms[_worm].Team;
            long score = 0;
            foreach (var w in sim.Worms)
            {
                if (_world.Worms[w.Id].Gone) { continue; }
                var lost = w.Gone || w.Hp == 0;
                var value = (long)(before[w.Id] - (w.Gone ? 0 : w.Hp)) + (lost ? _settings.KillBonus : 0);
                score += w.Team == team ? -value * _settings.AllyPercent / 100 : value;
            }

            return (int)Math.Max(int.MinValue + 1, Math.Min(int.MaxValue, score));
        }
    }

    /// <summary>
    /// CPU のチーム：自分のターンの構えで <see cref="ShotPlanner"/> を Tick ごとに回し、回し終えて考える間が過ぎたら、
    /// 人間と同じ命令（向き・武器・狙いを 1 度ずつ・撃つ）を <see cref="Battle"/> に出す。狙いと強さには設定のぶれを足す。
    /// 良い撃ち方（点 1 以上）が無ければ、いちばん近い相手へ歩いてからターンを終える。
    /// </summary>
    public sealed class CpuGunner
    {
        private readonly int _team;
        private readonly CpuSettings _settings;
        private readonly int _seed;
        private ShotPlanner? _planner;
        private ShotPlan? _plan;
        private int _turn = -1;
        private int _ticks;
        private int _approach;
        private bool _decided;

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

        public void Act(Battle battle)
        {
            if (battle == null) { throw new ArgumentNullException(nameof(battle)); }
            if (battle.IsOver || battle.ActiveTeam != _team) { return; }
            var worm = battle.ActiveWorm;
            if (battle.Turn != _turn)
            {
                _turn = battle.Turn;
                _planner = new ShotPlanner(battle, _settings, _seed);
                _plan = null;
                _ticks = 0;
                _approach = 0;
                _decided = false;
            }

            if (battle.Phase == TurnPhase.Retreat)
            {
                if (_plan is { Weapon: Weapon.Dynamite } p) { battle.Walk(worm, -p.Facing); }
                return;
            }

            if (battle.Phase != TurnPhase.Aiming) { return; }
            _ticks++;
            if (!_planner!.Done)
            {
                _planner.Run(_settings.EvalPerTick);
                return;
            }

            if (!_decided)
            {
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
                    _plan = new ShotPlan(best.Weapon, best.Facing, aim, power, best.Score);
                }
            }

            if (_approach > 0)
            {
                battle.Walk(worm, NearestEnemyDir(battle, worm));
                if (--_approach == 0) { battle.Skip(worm); }
                return;
            }

            if (_ticks < _settings.ThinkTicks) { return; }
            var plan = _plan!.Value;
            var me = battle.World.Worms[worm];
            if (me.Facing != plan.Facing)
            {
                battle.Face(worm, plan.Facing);
                return;
            }

            if (battle.Weapon != plan.Weapon && battle.ShotsFired == 0)
            {
                battle.Select(worm, plan.Weapon);
                return;
            }

            if (battle.Aim != plan.Aim)
            {
                battle.SetAim(worm, battle.Aim + Math.Sign(plan.Aim - battle.Aim));
                return;
            }

            battle.Fire(worm, plan.Power);
        }

        private static int NearestEnemyDir(Battle battle, int worm)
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
