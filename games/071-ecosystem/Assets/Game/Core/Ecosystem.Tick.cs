using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    public sealed partial class Ecosystem
    {
        private readonly List<int> _sprouts = new();
        private readonly List<Vec2i> _choices = new();
        private readonly List<Creature> _prey = new();

        /// <summary>
        /// 1 Tick 進める。終わった試合では何もせず false。
        /// 1. 予定の介入を積んだ順に当てる 2. 草の再生と芽吹き 3. 草食（番号の順） 4. 肉食（番号の順） 5. 後始末（倒れた個体を除き、生まれた個体を加える） 6. 統計と勝敗。
        /// </summary>
        public bool Step()
        {
            if (IsFinished) { return false; }
            var t = Tick + 1;
            _lateRefusals.Clear();
            ApplyPending(t);
            GrowGrass(t);
            ActAll(Animal.Herbivore, t);
            ActAll(Animal.Carnivore, t);
            Settle();
            Tick = t;
            RecountGrass();
            Log.Add(SampleNow());
            RecordExtinctions();
            Judge();
            return true;
        }

        // ---- 1. 介入 ----

        private void ApplyPending(long t)
        {
            if (_pending.Count == 0) { return; }
            var queue = _pending.ToArray();
            var tickets = _pendingTickets.ToArray();
            _pending.Clear();
            _pendingTickets.Clear();
            for (var i = 0; i < queue.Length; i++)
            {
                // 積んだ後に状況が変わったら、当てる時点で拒否する（理由は画面に出す）
                var iv = queue[i];
                var r = CheckCore(iv, false);
                _resolutions[tickets[i] - 1] = r;
                if (r != Refusal.None)
                {
                    _lateRefusals.Add(new LateRefusal(iv, r));
                    Tally.LateRefusals++;
                    continue;
                }

                _usesLeft[(int)iv.Kind]--;
                Apply(iv, t);
            }
        }

        private void Apply(Intervention iv, long t)
        {
            var a = iv.Area;
            switch (iv.Kind)
            {
                case InterventionKind.ReleaseHerbivore:
                case InterventionKind.ReleaseCarnivore:
                    {
                        // 放った個体は成熟した大人として、この Tick から行動する
                        var c = Spawn(iv.Target, new Vec2i(a.MinX, a.MinY), t, null);
                        _creatures.Add(c);
                        Tally.ReleasedBy[(int)iv.Target]++;
                        break;
                    }

                case InterventionKind.Cull:
                    foreach (var c in _creatures)
                    {
                        if (c.Gone || c.Animal != iv.Target || !a.Contains(c.Position)) { continue; }
                        Remove(c);
                        Tally.CulledBy[(int)iv.Target]++;
                    }

                    _creatures.RemoveAll(c => c.Gone);
                    break;

                case InterventionKind.Plant:
                    ForMeadows(a, i =>
                    {
                        _burn[i] = 0;
                        if (_grass[i] < _config.PlantAmount) { _grass[i] = _config.PlantAmount; }
                    });
                    Tally.Planted++;
                    break;

                default:
                    ForMeadows(a, i =>
                    {
                        _grass[i] = 0;
                        _burn[i] = _config.BurnTicks;
                    });
                    Tally.Burned++;
                    break;
            }
        }

        private void ForMeadows(Area a, Action<int> act)
        {
            for (var y = a.MinY; y <= a.MaxY; y++)
            {
                for (var x = a.MinX; x <= a.MaxX; x++)
                {
                    var i = Map.IndexOf(new Vec2i(x, y));
                    if (Map.GroundAt(i) == Ground.Meadow) { act(i); }
                }
            }
        }

        // ---- 2. 植物 ----

        /// <summary>
        /// 草が 1 以上のマスは再生（上限で飽和）、0 のマスは、この段の前に隣に草があったときだけ確率で芽吹く。
        /// 芽吹きは先に全て決めてから当てるので、マスを調べる順に依らない。焼けたマスは残りの Tick の間どちらも起きない。
        /// </summary>
        private void GrowGrass(long t)
        {
            var rate = _config.RegrowRates[Setup.RegrowLevel];
            _sprouts.Clear();
            for (var i = 0; i < _grass.Length; i++)
            {
                if (Map.GroundAt(i) != Ground.Meadow || _burn[i] > 0 || _grass[i] > 0) { continue; }
                if (!HasGrassNeighbor(i)) { continue; }
                if (Rng.For(Setup.Seed, t, i, Purpose.Sprout).Next(1000) < _config.SproutPermille) { _sprouts.Add(i); }
            }

            for (var i = 0; i < _grass.Length; i++)
            {
                if (Map.GroundAt(i) != Ground.Meadow) { continue; }
                if (_burn[i] > 0)
                {
                    _burn[i]--;
                    continue;
                }

                if (_grass[i] > 0)
                {
                    var add = rate + (Map.IsWaterside(i) ? _config.WaterBonus : 0);
                    _grass[i] = Math.Min(_config.GrassMax, _grass[i] + add);
                }
            }

            foreach (var i in _sprouts)
            {
                _grass[i] = _config.SproutAmount;
                Tally.Sprouts++;
            }
        }

        private bool HasGrassNeighbor(int i)
        {
            var p = Map.PointOf(i);
            for (var k = 0; k < 4; k++)
            {
                var q = p + EcoMap.Dir(k);
                if (Map.IsMeadow(q) && _grass[Map.IndexOf(q)] > 0) { return true; }
            }

            return false;
        }

        // ---- 3・4. 動物 ----

        private void ActAll(Animal animal, long t)
        {
            // 番号の順。生まれた個体は別の列にいて、この Tick には行動しない
            var count = _creatures.Count;
            for (var n = 0; n < count; n++)
            {
                var c = _creatures[n];
                if (c.Gone || c.Animal != animal) { continue; }
                Act(c, t);
            }
        }

        private void Act(Creature c, long t)
        {
            var rules = _config.RulesOf(c.Animal);
            c.Age++;
            c.Energy -= rules.Metabolism;
            if (c.Cooldown > 0) { c.Cooldown--; }
            if (c.Energy <= 0)
            {
                Remove(c);
                Tally.StarvedBy[(int)c.Animal]++;
                return;
            }

            if (c.Age >= c.Lifespan)
            {
                Remove(c);
                Tally.OldAgeBy[(int)c.Animal]++;
                return;
            }

            if (c.Animal == Animal.Herbivore)
            {
                Graze(c, rules, t);
            }
            else
            {
                Hunt(c, rules, t);
            }

            Breed(c, rules, t);
        }

        /// <summary>
        /// 草食：同じマスか上下左右に肉食がいれば確率で逃げる（食べずに、肉食との距離の 2 乗の和が一番大きい空いた隣へ）。
        /// 逃げなければ今のマスの草を食べ、草が残っていれば留まり、少なければ草の多い隣へ（同点は乱数）、隣も少なければ歩き回る。
        /// </summary>
        private void Graze(Creature c, AnimalRules rules, long t)
        {
            if (TryFlee(c, t)) { return; }
            var i = Map.IndexOf(c.Position);
            // 根が残る：食べても草は 1 残り、そこから再生する（草が 0 になるのは焼いたときだけ）
            var take = Math.Min(Math.Max(0, _grass[i] - 1), _config.HerbivoreBite);
            _grass[i] -= take;
            c.Energy = Math.Min(rules.EnergyMax, c.Energy + take);
            if (_grass[i] >= _config.HerbivoreStayGrass) { return; }

            _choices.Clear();
            var best = -1;
            for (var k = 0; k < 4; k++)
            {
                var q = c.Position + EcoMap.Dir(k);
                if (!Map.IsMeadow(q) || _herbAt[Map.IndexOf(q)] != null) { continue; }
                var g = _grass[Map.IndexOf(q)];
                if (g > best)
                {
                    best = g;
                    _choices.Clear();
                }

                if (g == best) { _choices.Add(q); }
            }

            if (_choices.Count == 0) { return; }
            if (best <= _grass[i])
            {
                // 隣にも草が少ない：空いている隣の全てから選んで歩き回る
                _choices.Clear();
                for (var k = 0; k < 4; k++)
                {
                    var q = c.Position + EcoMap.Dir(k);
                    if (Map.IsMeadow(q) && _herbAt[Map.IndexOf(q)] == null) { _choices.Add(q); }
                }
            }

            MoveTo(c, _choices[Rng.For(Setup.Seed, t, c.Id, Purpose.Move).Next(_choices.Count)]);
        }

        private bool TryFlee(Creature c, long t)
        {
            _prey.Clear();
            AddPredator(c.Position);
            for (var k = 0; k < 4; k++) { AddPredator(c.Position + EcoMap.Dir(k)); }
            if (_prey.Count == 0) { return false; }
            var rng = Rng.For(Setup.Seed, t, c.Id, Purpose.Flee);
            if (rng.Next(1000) >= _config.FleePermille) { return false; }

            _choices.Clear();
            var best = long.MinValue;
            for (var k = 0; k < 4; k++)
            {
                var q = c.Position + EcoMap.Dir(k);
                if (!Map.IsMeadow(q) || _herbAt[Map.IndexOf(q)] != null) { continue; }
                long d = 0;
                foreach (var p in _prey) { d += Vec2i.DistanceSquared(q, p.Position); }
                if (d > best)
                {
                    best = d;
                    _choices.Clear();
                }

                if (d == best) { _choices.Add(q); }
            }

            if (_choices.Count == 0) { return false; }
            MoveTo(c, _choices[rng.Next(_choices.Count)]);
            return true;
        }

        private void AddPredator(Vec2i p)
        {
            if (!Map.Contains(p)) { return; }
            var h = _carnAt[Map.IndexOf(p)];
            if (h != null) { _prey.Add(h); }
        }

        /// <summary>
        /// 肉食：同じマスか上下左右に草食がいれば 1 頭を選んで襲う（成否は乱数）。襲った Tick は動かない。
        /// いなければ、気づく距離の中で一番近い草食へ 1 マス近づく（近づく向きが複数なら乱数）。誰もいなければ歩き回る。
        /// </summary>
        private void Hunt(Creature c, AnimalRules rules, long t)
        {
            _prey.Clear();
            AddPrey(c.Position);
            for (var k = 0; k < 4; k++) { AddPrey(c.Position + EcoMap.Dir(k)); }
            if (_prey.Count > 0)
            {
                var rng = Rng.For(Setup.Seed, t, c.Id, Purpose.Hunt);
                var prey = _prey[rng.Next(_prey.Count)];
                if (rng.Next(1000) < _config.HuntPermille)
                {
                    Remove(prey);
                    c.Energy = Math.Min(rules.EnergyMax, c.Energy + _config.PreyEnergy);
                    Tally.Predations++;
                }
                else
                {
                    Tally.Misses++;
                }

                return;
            }

            var target = NearestHerbivore(c.Position);
            _choices.Clear();
            for (var k = 0; k < 4; k++)
            {
                var q = c.Position + EcoMap.Dir(k);
                if (!Map.IsMeadow(q) || _carnAt[Map.IndexOf(q)] != null) { continue; }
                if (target is Vec2i goal && Manhattan(q, goal) >= Manhattan(c.Position, goal)) { continue; }
                _choices.Add(q);
            }

            // 獲物へ近づく空いた隣がない（岩・水・同じ種に阻まれた）なら、空いた隣へ歩いて回り込む（止まり続けない）
            if (_choices.Count == 0 && target != null)
            {
                for (var k = 0; k < 4; k++)
                {
                    var q = c.Position + EcoMap.Dir(k);
                    if (Map.IsMeadow(q) && _carnAt[Map.IndexOf(q)] == null) { _choices.Add(q); }
                }
            }

            if (_choices.Count == 0) { return; }
            MoveTo(c, _choices[Rng.For(Setup.Seed, t, c.Id, Purpose.Move).Next(_choices.Count)]);
        }

        private void AddPrey(Vec2i p)
        {
            if (!Map.Contains(p)) { return; }
            var h = _herbAt[Map.IndexOf(p)];
            if (h != null) { _prey.Add(h); }
        }

        /// <summary>気づく距離（チェビシェフ）の中で一番近い（マンハッタン距離）草食の位置。同じ距離なら上の行・左の列から先に見つけたもの。</summary>
        private Vec2i? NearestHerbivore(Vec2i from)
        {
            var r = _config.SenseRadius;
            Vec2i? found = null;
            var bestDistance = int.MaxValue;
            for (var y = from.Y - r; y <= from.Y + r; y++)
            {
                for (var x = from.X - r; x <= from.X + r; x++)
                {
                    var p = new Vec2i(x, y);
                    if (!Map.Contains(p) || _herbAt[Map.IndexOf(p)] == null) { continue; }
                    var d = Manhattan(p, from);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        found = p;
                    }
                }
            }

            return found;
        }

        private static int Manhattan(Vec2i a, Vec2i b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        /// <summary>
        /// 繁殖：エネルギー・年齢・待ちの条件を満たした Tick に確率で、同じ種のいない隣のマスへ子を生む（空きがなければ生まない）。
        /// 子には親のエネルギーの半分を渡す。草（獲物）が足りなければエネルギーが届かず増えない。
        /// </summary>
        private void Breed(Creature c, AnimalRules rules, long t)
        {
            if (c.Energy < rules.BreedEnergy || c.Age < rules.MatureTicks || c.Cooldown > 0) { return; }
            if (NextId > MaxId) { return; }
            var rng = Rng.For(Setup.Seed, t, c.Id, Purpose.Breed);
            if (rng.Next(1000) >= rules.BreedPermille) { return; }
            var at = c.Animal == Animal.Herbivore ? _herbAt : _carnAt;
            _choices.Clear();
            for (var k = 0; k < 4; k++)
            {
                var q = c.Position + EcoMap.Dir(k);
                if (Map.IsMeadow(q) && at[Map.IndexOf(q)] == null) { _choices.Add(q); }
            }

            if (_choices.Count == 0) { return; }
            var place = _choices[rng.Next(_choices.Count)];
            var gift = c.Energy / 2;
            c.Energy -= gift;
            c.Cooldown = rules.BreedCooldown;
            _newborns.Add(Spawn(c.Animal, place, t, gift));
            Tally.BirthsBy[(int)c.Animal]++;
        }

        /// <summary>新しい番号の個体を作ってマスを占める。寿命と（放った個体の）エネルギーはその番号の系列から決める。</summary>
        private Creature Spawn(Animal animal, Vec2i at, long t, int? energy)
        {
            var rules = _config.RulesOf(animal);
            var id = (int)NextId++;
            var rng = Rng.For(Setup.Seed, t, id, Purpose.Birth);
            var lifespan = rng.Range(rules.Lifespan - rules.LifespanJitter, rules.Lifespan + rules.LifespanJitter);
            var e = energy ?? rng.Range(rules.InitialEnergyMin, rules.InitialEnergyMax);
            var age = energy.HasValue ? 0 : Math.Min(rules.MatureTicks, lifespan - 1);
            var c = new Creature(id, animal, at, e, age, lifespan);
            Occupy(c);
            return c;
        }

        private void MoveTo(Creature c, Vec2i to)
        {
            Vacate(c);
            c.Position = to;
            Occupy(c);
        }

        private void Remove(Creature c)
        {
            Vacate(c);
            c.Gone = true;
        }

        // ---- 5. 後始末 ----

        private void Settle()
        {
            _creatures.RemoveAll(c => c.Gone);
            foreach (var b in _newborns)
            {
                // 生まれた Tick に食べられた子は加えない
                if (!b.Gone) { _creatures.Add(b); }
            }

            _newborns.Clear();
        }

        // ---- 6. 勝敗 ----

        private void Judge()
        {
            if (!Setup.Sandbox && (HerbivoreCount == 0 || CarnivoreCount == 0 || GrassCells == 0))
            {
                Finish(Outcome.Lost);
                return;
            }

            if (Tick >= EndTick) { Finish(Outcome.Won); }
        }

        private void Finish(Outcome outcome)
        {
            Outcome = outcome;
            FinishedAt = Tick;
            _pending.Clear();
        }
    }
}
