using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>試合の始めの配置（テストの場面づくり用。既定は遊ぶ試合）。</summary>
    public sealed class MatchSetup
    {
        public HeroKind BlueHero = HeroKind.Blade;
        public HeroKind RedHero = HeroKind.Mage;

        /// <summary>英雄を置くか（false ならミニオンと建物だけ）。</summary>
        public bool Heroes = true;

        /// <summary>ミニオンの波を出すか。</summary>
        public bool Waves = true;

        /// <summary>英雄の最初の位置（null なら泉）。</summary>
        public Vec2i?[] HeroAt = new Vec2i?[2];

        public int[] HeroLevel = { 1, 1 };

        /// <summary>英雄の最初の体力（0 なら満タン）。</summary>
        public int[] HeroHp = { 0, 0 };

        /// <summary>英雄の最初のゴールド（負なら規則の値）。</summary>
        public int[] HeroGold = { -1, -1 };

        /// <summary>始めから置くミニオン（置いた順に番号を振る）。</summary>
        public List<(Team Team, MinionKind Kind, Vec2i Position)> Minions = new();

        /// <summary>建物の最初の体力（0 なら壊れた状態で始める）。</summary>
        public List<(Team Team, ActorKind Kind, int Hp)> StructureHp = new();

        public HeroKind HeroOf(Team t) => t == Team.Blue ? BlueHero : RedHero;
    }

    /// <summary>
    /// 1 レーンの対戦の状態。20 Tick/秒の固定刻みで、整数だけで進む（Mono と .NET で同じ結果）。
    /// 1 Tick の順：復活 → 状態異常の期限 → 毎秒の処理（ゴールド・泉）→ 波 → 判断（塔の標的・ミニオンの FSM・英雄の命令。Tick の始めの位置で決める）
    /// → 移動と押し合い → 弾 → 通常攻撃の適用 → 死亡の確定と報酬 → 勝敗。
    /// 英雄への命令（<see cref="Issue"/>）は Tick の間に受け付け、スキルはその場で使う（命令の後にも死亡を確定する）。
    /// </summary>
    public sealed partial class Match
    {
        public const int Teams = 2;

        private readonly List<Actor> _actors = new();
        private readonly Dictionary<int, Actor> _byId = new();
        private readonly List<Projectile> _projectiles = new();
        private readonly List<GameEvent> _events = new();
        private readonly Actor?[] _heroes = new Actor?[Teams];
        private readonly Actor[] _bases = new Actor[Teams];
        private readonly Actor[] _inner = new Actor[Teams];
        private readonly Actor[] _outer = new Actor[Teams];
        private readonly List<(Actor Attacker, Actor Target, int Amount)> _attacks = new();
        private readonly List<Actor> _hits = new();
        private Vec2i[] _dest = new Vec2i[64];
        private Vec2i[] _push = new Vec2i[64];
        private int[] _speed = new int[64];
        private bool[] _moving = new bool[64];
        private int _nextId = 1;
        private long _eventSerial;
        private int _waves;
        private readonly bool _wavesEnabled;

        public Match(GameRules rules, int seed, MatchSetup? setup = null)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            setup ??= new MatchSetup();
            Seed = seed;
            _wavesEnabled = setup.Waves;
            Actors = _actors.AsReadOnly();
            Projectiles = _projectiles.AsReadOnly();
            Events = _events.AsReadOnly();

            // 建物と英雄は青 → 赤の組で番号を振る（同点を番号で決めても点対称になる）。
            foreach (var kind in new[] { ActorKind.Base, ActorKind.InnerTower, ActorKind.OuterTower })
            {
                foreach (Team t in new[] { Team.Blue, Team.Red })
                {
                    var pos = kind == ActorKind.Base ? Lane.BasePosition(t) : kind == ActorKind.InnerTower ? Lane.InnerTowerPosition(t) : Lane.OuterTowerPosition(t);
                    var a = Add(new Actor(_nextId++, t, kind, pos, Rules.Radius(kind), Rules.MaxHp(kind)));
                    (kind == ActorKind.Base ? _bases : kind == ActorKind.InnerTower ? _inner : _outer)[(int)t] = a;
                }
            }

            foreach (var (team, kind, hp) in setup.StructureHp)
            {
                var a = Structure(team, kind);
                if (hp < 0 || hp > a.MaxHp) { throw new ArgumentOutOfRangeException(nameof(setup), hp, "建物の体力が範囲の外"); }
                a.Hp = hp;
                a.Down = hp == 0;
            }

            if (setup.Heroes)
            {
                foreach (Team t in new[] { Team.Blue, Team.Red })
                {
                    var kind = setup.HeroOf(t);
                    var h = new Actor(_nextId++, t, ActorKind.Hero, setup.HeroAt[(int)t] ?? Lane.HeroSpawn(t), Rules.Radius(kind), Rules.MaxHp(kind))
                    {
                        HeroKind = kind,
                        Purse = new Purse(setup.HeroGold[(int)t] >= 0 ? setup.HeroGold[(int)t] : Rules.StartGold),
                    };
                    var level = setup.HeroLevel[(int)t];
                    if (level < 1 || level > Rules.MaxLevel) { throw new ArgumentOutOfRangeException(nameof(setup), level, "レベルが範囲の外"); }
                    h.Level = level;
                    h.Xp = Rules.LevelXp(level);
                    h.MaxHp = HeroMaxHp(h);
                    var hp = setup.HeroHp[(int)t];
                    if (hp < 0 || hp > h.MaxHp) { throw new ArgumentOutOfRangeException(nameof(setup), hp, "英雄の体力が範囲の外"); }
                    h.Hp = hp == 0 ? h.MaxHp : hp;
                    _heroes[(int)t] = Add(h);
                }
            }

            foreach (var (team, kind, pos) in setup.Minions) { SpawnMinion(team, kind, pos, 0); }
        }

        private Match(Match o)
        {
            Rules = o.Rules;
            Seed = o.Seed;
            _wavesEnabled = o._wavesEnabled;
            Tick = o.Tick;
            Status = o.Status;
            Winner = o.Winner;
            EndReason = o.EndReason;
            _nextId = o._nextId;
            _eventSerial = o._eventSerial;
            _waves = o._waves;
            foreach (var a in o._actors) { Add(a.Clone()); }
            foreach (var p in o._projectiles) { _projectiles.Add(p.Clone()); }
            _events.AddRange(o._events);
            for (var t = 0; t < Teams; t++)
            {
                _bases[t] = _byId[o._bases[t].Id];
                _inner[t] = _byId[o._inner[t].Id];
                _outer[t] = _byId[o._outer[t].Id];
                _heroes[t] = o._heroes[t] == null ? null : _byId[o._heroes[t]!.Id];
            }

            Actors = _actors.AsReadOnly();
            Projectiles = _projectiles.AsReadOnly();
            Events = _events.AsReadOnly();
        }

        public GameRules Rules { get; }

        public int Seed { get; }

        public int Tick { get; private set; }

        public MatchStatus Status { get; private set; }

        /// <summary>勝った陣営（引き分け・試合中は null）。</summary>
        public Team? Winner { get; private set; }

        public EndReason EndReason { get; private set; }

        /// <summary>英雄・ミニオン・建物（番号の小さい順）。倒れたミニオンは取り除かれ、英雄と建物は残る。</summary>
        public IReadOnlyList<Actor> Actors { get; }

        public IReadOnlyList<Projectile> Projectiles { get; }

        /// <summary>直前の <see cref="Step"/>（とその後の命令）の出来事。</summary>
        public IReadOnlyList<GameEvent> Events { get; }

        /// <summary>出した波の数。</summary>
        public int Waves => _waves;

        public Match Clone() => new(this);

        public Actor? Hero(Team t) => _heroes[(int)t];

        public Actor Base(Team t) => _bases[(int)t];

        public Actor Structure(Team t, ActorKind kind) => kind switch
        {
            ActorKind.Base => _bases[(int)t],
            ActorKind.InnerTower => _inner[(int)t],
            ActorKind.OuterTower => _outer[(int)t],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "建物ではない"),
        };

        public Actor? Find(int id) => _byId.TryGetValue(id, out var a) ? a : null;

        /// <summary>無敵の建物か：内塔は同じ陣営の外塔が、基地は内塔が残る間は無敵。</summary>
        public bool Invulnerable(Actor a)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            return a.Kind switch
            {
                ActorKind.InnerTower => _outer[(int)a.Team].Alive,
                ActorKind.Base => _inner[(int)a.Team].Alive,
                _ => false,
            };
        }

        /// <summary><paramref name="team"/> から攻撃できる相手か（生きている敵で、無敵の建物でない）。</summary>
        public bool Targetable(Actor a, Team team)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            return a.Alive && !a.Down && a.Team != team && !Invulnerable(a);
        }

        /// <summary>体の縁どうしの距離が <paramref name="range"/> 以下か。</summary>
        public static bool InReach(Actor a, Actor b, int range)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            if (b == null) { throw new ArgumentNullException(nameof(b)); }
            return Lane.Within(a.Position, b.Position, (long)range + a.Radius + b.Radius);
        }

        public bool InFountain(Actor hero)
        {
            if (hero == null) { throw new ArgumentNullException(nameof(hero)); }
            return Lane.Within(hero.Position, Lane.FountainCenter(hero.Team), Rules.FountainRadius);
        }

        public int HeroMaxHp(Actor h) =>
            Rules.MaxHp(h.HeroKind) + (Rules.HpPerLevel(h.HeroKind) * (h.Level - 1)) + (Rules.UpgradeHealth * h.Tier(UpgradeKind.Health));

        public int HeroDamage(Actor h) =>
            Rules.Damage(h.HeroKind) + (Rules.DamagePerLevel(h.HeroKind) * (h.Level - 1)) + (Rules.UpgradeAttack * h.Tier(UpgradeKind.Attack));

        /// <summary>今の 1 Tick の速さ（強化と減速を含む。最低 1）。</summary>
        public int SpeedOf(Actor a)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            var baseSpeed = a.IsHero ? Rules.Speed(a.HeroKind) + (Rules.UpgradeSpeed * a.Tier(UpgradeKind.Speed)) : a.IsMinion ? Rules.Speed(a.MinionKind) : 0;
            var slowed = (long)baseSpeed * (100 - a.ActiveSlow(Tick)) / 100;
            return baseSpeed == 0 ? 0 : (int)Math.Max(1, slowed);
        }

        public int AttackRange(Actor a)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            return a.IsHero ? Rules.Range(a.HeroKind) : a.IsMinion ? Rules.Range(a.MinionKind) : a.IsTower ? Rules.Range(a.Kind) : 0;
        }

        /// <summary>次の Tick を進める。決着の後は出来事を消すだけ。</summary>
        public void Step()
        {
            _events.Clear();
            if (Status != MatchStatus.Running) { return; }
            Tick++;
            RespawnHeroes();
            ExpireStatuses();
            if (Tick % Lane.TicksPerSecond == 0)
            {
                PassiveGold();
                Fountain();
            }

            if (_wavesEnabled && Tick >= Rules.FirstWaveTick && (Tick - Rules.FirstWaveTick) % Rules.WaveInterval == 0) { SpawnWave(); }
            Decide();
            MoveAll();
            AdvanceProjectiles();
            foreach (var (attacker, target, amount) in _attacks) { Deal(attacker, target, amount, false); }
            ResolveDeaths();
            CheckEnd();
        }

        /// <summary>英雄への命令。受け付けたら <see cref="Rejection.None"/>、拒否は状態を変えない。</summary>
        public Rejection Issue(Team team, Command c)
        {
            if (Status != MatchStatus.Running) { return Rejection.NotRunning; }
            var h = _heroes[(int)team];
            if (h == null) { return Rejection.NoHero; }
            if (!h.Alive) { return Rejection.Dead; }
            Rejection r;
            switch (c.Kind)
            {
                case CommandKind.Move:
                case CommandKind.AttackMove:
                    if (!Lane.Inside(c.Point)) { return Rejection.OutsideMap; }
                    h.Order = c.Kind == CommandKind.Move ? OrderKind.Move : OrderKind.AttackMove;
                    h.OrderPoint = Lane.Clamp(c.Point, h.Radius);
                    h.OrderTarget = -1;
                    return Rejection.None;
                case CommandKind.Attack:
                    var t = Find(c.Target);
                    if (t == null || !t.Alive || t.Down || t.Team == team) { return Rejection.InvalidTarget; }
                    if (Invulnerable(t)) { return Rejection.Invulnerable; }
                    h.Order = OrderKind.Attack;
                    h.OrderTarget = t.Id;
                    return Rejection.None;
                case CommandKind.Stop:
                    h.Order = OrderKind.None;
                    h.OrderTarget = -1;
                    return Rejection.None;
                case CommandKind.Cast:
                    r = Cast(h, c.Slot, c.Point);
                    break;
                case CommandKind.Buy:
                    r = Buy(h, c.Upgrade);
                    break;
                default:
                    return Rejection.InvalidTarget;
            }

            if (r == Rejection.None)
            {
                ResolveDeaths();
                CheckEnd();
            }

            return r;
        }

        private Rejection Buy(Actor h, UpgradeKind kind)
        {
            if (!Enum.IsDefined(typeof(UpgradeKind), kind)) { return Rejection.InvalidSlot; }
            if (!InFountain(h)) { return Rejection.NotInFountain; }
            var tier = h.Tier(kind);
            if (tier >= Rules.UpgradeTiers) { return Rejection.MaxTier; }
            if (!h.Purse!.TrySpend(Rules.UpgradePrice(tier))) { return Rejection.NotEnoughGold; }
            h.SetTier(kind, tier + 1);
            RefreshMaxHp(h);
            _events.Add(new GameEvent(GameEventKind.Upgraded, h.Team, h.Id, tier + 1, (int)kind));
            return Rejection.None;
        }

        /// <summary>レベル・強化で最大体力が変わったら、増えた分だけ今の体力も増やす。</summary>
        private void RefreshMaxHp(Actor h)
        {
            var max = HeroMaxHp(h);
            var delta = max - h.MaxHp;
            h.MaxHp = max;
            if (h.Alive) { h.Hp = Math.Min(max, h.Hp + Math.Max(0, delta)); }
        }

        private Actor Add(Actor a)
        {
            _actors.Add(a);
            _byId.Add(a.Id, a);
            return a;
        }

        private Actor SpawnMinion(Team team, MinionKind kind, Vec2i position, int growthPercent)
        {
            var hp = (int)Math.Min(int.MaxValue, (long)Rules.MaxHp(kind) * (100 + growthPercent) / 100);
            var a = Add(new Actor(_nextId++, team, kind == MinionKind.Melee ? ActorKind.MeleeMinion : ActorKind.RangedMinion, position, Rules.Radius(kind), hp));
            a.MinionDamage = (int)Math.Min(int.MaxValue, (long)Rules.Damage(kind) * (100 + growthPercent) / 100);
            a.Anchor = position;
            a.AttackReady = Tick;
            return a;
        }

        private void SpawnWave()
        {
            var growth = _waves / Rules.WaveGrowthEvery * Rules.WaveGrowthPercent;
            _waves++;
            foreach (var kind in new[] { MinionKind.Melee, MinionKind.Ranged })
            {
                var n = kind == MinionKind.Melee ? Rules.WaveMelee : Rules.WaveRanged;
                for (var i = 0; i < n; i++)
                {
                    foreach (Team t in new[] { Team.Blue, Team.Red })
                    {
                        if (_bases[(int)t].Alive) { SpawnMinion(t, kind, Lane.WaveSlot(t, kind, i), growth + (Rules.TowerBonusPercent * TowersDestroyedBy(t))); }
                    }
                }
            }

            _events.Add(new GameEvent(GameEventKind.WaveSpawned, Team.Blue, amount: _waves));
        }

        /// <summary><paramref name="team"/> が壊した敵の塔の数。</summary>
        public int TowersDestroyedBy(Team team)
        {
            var enemy = (int)Lane.Other(team);
            return (_inner[enemy].Down ? 1 : 0) + (_outer[enemy].Down ? 1 : 0);
        }

        private void RespawnHeroes()
        {
            foreach (var h in _heroes)
            {
                if (h == null || !h.Down || Tick < h.RespawnTick) { continue; }
                h.Down = false;
                h.Hp = h.MaxHp;
                h.Position = Lane.HeroSpawn(h.Team);
                h.PreviousPosition = h.Position;
                h.Order = OrderKind.None;
                h.OrderTarget = -1;
                h.Target = -1;
                h.LastHitBy = -1;
                h.AttackReady = Tick;
                h.AggressionTick = -1;
                ClearStatuses(h);
                _events.Add(new GameEvent(GameEventKind.Respawned, h.Team, h.Id));
            }
        }

        private static void ClearStatuses(Actor a)
        {
            a.Shield = 0;
            a.ShieldUntil = 0;
            a.StunUntil = 0;
            a.SlowPercent = 0;
            a.SlowUntil = 0;
        }

        private void ExpireStatuses()
        {
            foreach (var a in _actors)
            {
                if (a.ShieldUntil != 0 && a.ShieldUntil <= Tick)
                {
                    a.Shield = 0;
                    a.ShieldUntil = 0;
                }

                if (a.StunUntil != 0 && a.StunUntil <= Tick) { a.StunUntil = 0; }
                if (a.SlowUntil != 0 && a.SlowUntil <= Tick)
                {
                    a.SlowPercent = 0;
                    a.SlowUntil = 0;
                }
            }
        }

        private void PassiveGold()
        {
            if (Rules.PassiveGold <= 0) { return; }
            foreach (var h in _heroes)
            {
                if (h != null) { Reward(h, Rules.PassiveGold, GoldReason.Passive); }
            }
        }

        private void Fountain()
        {
            foreach (var h in _heroes)
            {
                if (h == null || !h.Alive) { continue; }
                if (InFountain(h))
                {
                    var amount = (int)((long)h.MaxHp * Rules.FountainHealPercent / 100);
                    if (amount > 0 && h.Hp < h.MaxHp) { Heal(h, amount); }
                }

                var enemy = Lane.Other(h.Team);
                if (Rules.FountainDamage > 0 && _bases[(int)enemy].Alive && Lane.Within(h.Position, Lane.FountainCenter(enemy), Rules.FountainRadius))
                {
                    Deal(_bases[(int)enemy], h, Rules.FountainDamage, true);
                }
            }
        }

        /// <summary>出来事に番号を振ってゴールドを渡す（同じ番号は帳簿が受け取らない）。</summary>
        private void Reward(Actor hero, int amount, GoldReason reason)
        {
            if (amount <= 0) { return; }
            var id = ++_eventSerial;
            _events.Add(hero.Purse!.Earn(amount, id)
                ? new GameEvent(GameEventKind.GoldEarned, hero.Team, hero.Id, (int)reason, amount)
                : new GameEvent(GameEventKind.GoldDuplicate, hero.Team, hero.Id, (int)reason, amount));
        }

        /// <summary>
        /// ダメージ。倒れかけ（体力 0 以下）の相手と無敵の建物には効かない。英雄には防御（固定ダメージは除く）と盾が効く。
        /// 英雄が敵の英雄に与えたら、塔とミニオンの優先度のために印を付ける。
        /// </summary>
        private int Deal(Actor source, Actor target, int amount, bool trueDamage, bool marks = true)
        {
            if (!target.Alive || target.Down) { return 0; }
            if (target.IsStructure && Invulnerable(target))
            {
                _events.Add(new GameEvent(GameEventKind.Blocked, source.Team, source.Id, target.Id));
                return 0;
            }

            var dmg = amount;
            if (!trueDamage && target.IsHero) { dmg = (int)Math.Max(1, (long)amount * 100 / (100 + Rules.Armor(target.HeroKind))); }
            var shield = target.ActiveShield(Tick);
            if (shield > 0)
            {
                var take = Math.Min(shield, dmg);
                target.Shield = shield - take;
                dmg -= take;
            }

            var before = target.Hp;
            target.Hp = Math.Max(0, target.Hp - dmg);
            target.LastHitBy = source.Id;
            if (marks && source.IsHero && source.Alive && !source.Down && target.IsHero && source.Team != target.Team)
            {
                source.AggressionTick = Tick;
                source.AggressionVictimPosition = target.Position;
                source.AggressionVictimRadius = target.Radius;
            }

            // 出来事の量は実際に減った体力（残りを超えた分と盾が受けた分は含まない）。
            var lost = before - target.Hp;
            _events.Add(new GameEvent(GameEventKind.Damaged, source.Team, source.Id, target.Id, lost));
            return lost;
        }

        private void Heal(Actor target, int amount)
        {
            if (!target.Alive || target.Down) { return; }
            var before = target.Hp;
            target.Hp = (int)Math.Min(target.MaxHp, (long)target.Hp + amount);
            if (target.Hp != before) { _events.Add(new GameEvent(GameEventKind.Healed, target.Team, target.Id, amount: target.Hp - before)); }
        }

        /// <summary>
        /// 死亡の確定：体力 0 以下で未確定の物を 1 回だけ倒し、報酬（ゴールド・経験値）を配る。何度呼んでも 2 回目は何もしない。
        /// 倒れたミニオンはここで取り除く。
        /// </summary>
        private void ResolveDeaths()
        {
            var removed = false;
            for (var i = 0; i < _actors.Count; i++)
            {
                var a = _actors[i];
                if (a.Hp > 0 || a.Down) { continue; }
                a.Down = true;
                a.Hp = 0;
                var killer = Find(a.LastHitBy);
                _events.Add(new GameEvent(GameEventKind.Died, a.Team, a.Id, killer?.Id ?? -1));
                var heroKiller = killer != null && killer.IsHero && killer.Team != a.Team ? killer : null;
                switch (a.Kind)
                {
                    case ActorKind.MeleeMinion:
                    case ActorKind.RangedMinion:
                        removed = true;
                        if (heroKiller != null)
                        {
                            heroKiller.LastHits++;
                            Reward(heroKiller, Rules.Gold(a.MinionKind), GoldReason.MinionKill);
                        }

                        GiveXp(a, Rules.Xp(a.MinionKind));
                        break;
                    case ActorKind.Hero:
                        a.Deaths++;
                        a.RespawnTick = Tick + Rules.RespawnBaseTicks + (Rules.RespawnPerLevelTicks * a.Level);
                        a.Order = OrderKind.None;
                        a.OrderTarget = -1;
                        a.Target = -1;
                        ClearStatuses(a);
                        if (heroKiller != null)
                        {
                            heroKiller.Kills++;
                            Reward(heroKiller, Rules.HeroBounty, GoldReason.HeroKill);
                        }

                        GiveXp(a, Rules.HeroXpBase + (Rules.HeroXpPerLevel * a.Level));
                        break;
                    case ActorKind.OuterTower:
                    case ActorKind.InnerTower:
                        var winner = _heroes[(int)Lane.Other(a.Team)];
                        if (winner != null) { Reward(winner, Rules.TowerGold, GoldReason.Tower); }
                        break;
                }
            }

            if (removed)
            {
                _actors.RemoveAll(a => a.IsMinion && a.Down);
                foreach (var id in new List<int>(_byId.Keys))
                {
                    var a = _byId[id];
                    if (a.IsMinion && a.Down) { _byId.Remove(id); }
                }
            }
        }

        private void GiveXp(Actor dead, int amount)
        {
            if (amount <= 0) { return; }
            foreach (var h in _heroes)
            {
                if (h == null || h.Team == dead.Team || !h.Alive || h.Down) { continue; }
                if (!Lane.Within(h.Position, dead.Position, Rules.XpRange)) { continue; }
                h.Xp = (int)Math.Min(int.MaxValue, (long)h.Xp + amount);
                while (h.Level < Rules.MaxLevel && h.Xp >= Rules.LevelXp(h.Level + 1))
                {
                    h.Level++;
                    RefreshMaxHp(h);
                    _events.Add(new GameEvent(GameEventKind.LevelUp, h.Team, h.Id, amount: h.Level));
                }
            }
        }

        private void CheckEnd()
        {
            if (Status != MatchStatus.Running) { return; }
            var blueDown = _bases[0].Down;
            var redDown = _bases[1].Down;
            if (blueDown || redDown)
            {
                Finish(blueDown && redDown ? null : blueDown ? Team.Red : Team.Blue, EndReason.BaseDestroyed);
                return;
            }

            if (Tick < Rules.TimeLimitTicks) { return; }

            // 制限時間：壊した塔の数 → 基地の残り体力の割合 → 引き分け。
            var blueTowers = TowersDestroyedBy(Team.Blue);
            var redTowers = TowersDestroyedBy(Team.Red);
            if (blueTowers != redTowers)
            {
                Finish(blueTowers > redTowers ? Team.Blue : Team.Red, EndReason.TimeUp);
                return;
            }

            var blueRatio = (long)_bases[0].Hp * _bases[1].MaxHp;
            var redRatio = (long)_bases[1].Hp * _bases[0].MaxHp;
            Finish(blueRatio == redRatio ? null : blueRatio > redRatio ? Team.Blue : Team.Red, EndReason.TimeUp);
        }

        private void Finish(Team? winner, EndReason reason)
        {
            Status = MatchStatus.Finished;
            Winner = winner;
            EndReason = reason;
            _projectiles.Clear();
            _events.Add(new GameEvent(GameEventKind.GameOver, winner ?? Team.Blue, amount: winner == null ? -1 : (int)winner.Value));
        }

        /// <summary>以後の進み方を決める状態の全てのハッシュ（規則の指紋を含む）。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix((int)Status);
            h.Mix(Winner == null ? -1 : (int)Winner.Value);
            h.Mix((int)EndReason);
            h.Mix(_nextId);
            h.Mix(_eventSerial);
            h.Mix(_waves);
            h.Mix(_wavesEnabled);
            h.Mix(_actors.Count);
            foreach (var a in _actors) { a.MixInto(ref h); }
            h.Mix(_projectiles.Count);
            foreach (var p in _projectiles) { p.MixInto(ref h); }
            return h.Value;
        }
    }
}
