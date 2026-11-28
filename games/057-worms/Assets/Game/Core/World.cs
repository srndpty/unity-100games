using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>退場の理由。</summary>
    public enum ExitReason
    {
        None = 0,
        Drowned,
        OutOfBounds,
    }

    /// <summary>人物。位置は円の中心（1 ピクセル = 256 単位）。書き換えは <see cref="World"/> だけが行う。</summary>
    public sealed class Worm
    {
        internal Worm(int id, int team, int hp, int x, int y)
        {
            Id = id;
            Team = team;
            Hp = hp;
            X = x;
            Y = y;
            Grounded = true;
            Facing = team == 0 ? 1 : -1;
        }

        public int Id { get; }

        public int Team { get; }

        public int Hp { get; internal set; }

        public int X { get; internal set; }

        public int Y { get; internal set; }

        public int Vx { get; internal set; }

        public int Vy { get; internal set; }

        public bool Grounded { get; internal set; }

        /// <summary>向き（右 +1・左 −1）。</summary>
        public int Facing { get; internal set; }

        /// <summary>水か盤の外へ出て、物理から外れた（1 回だけ立つ）。</summary>
        public bool Gone { get; internal set; }

        public ExitReason ExitReason { get; internal set; }

        public int Px => X >> 8;

        public int Py => Y >> 8;

        internal int WalkDir { get; set; }

        internal int WalkAccum { get; set; }

        internal Worm Clone() => (Worm)MemberwiseClone();
    }

    /// <summary>飛んでいる・置かれた弾（バズーカ・手榴弾・ダイナマイト）。</summary>
    public sealed class Projectile
    {
        internal Projectile(int id, Weapon kind, int owner, int x, int y, int vx, int vy, int fuse)
        {
            Id = id;
            Kind = kind;
            Owner = owner;
            X = x;
            Y = y;
            Vx = vx;
            Vy = vy;
            Fuse = fuse;
        }

        public int Id { get; }

        public Weapon Kind { get; }

        public int Owner { get; }

        public int X { get; internal set; }

        public int Y { get; internal set; }

        public int Vx { get; internal set; }

        public int Vy { get; internal set; }

        /// <summary>導火線の残り Tick（バズーカは −1）。</summary>
        public int Fuse { get; internal set; }

        /// <summary>地形の上で止まっている。</summary>
        public bool Resting { get; internal set; }

        /// <summary>撃った人物の円から一度出た（それまでは撃った人物に当たらない）。</summary>
        public bool Armed { get; internal set; }

        public int Px => X >> 8;

        public int Py => Y >> 8;

        internal Projectile Clone() => (Projectile)MemberwiseClone();
    }

    public enum WorldEventKind
    {
        Fired = 0,
        Exploded,
        Damaged,
        Landed,
        Exited,
        Bounced,
        Sunk,
        Missed,
    }

    /// <summary>1 Tick の出来事。<see cref="World.Step"/> と <see cref="World.Fire"/> で積み、<see cref="World.ClearEvents"/> で消す。</summary>
    public readonly struct WorldEvent
    {
        public WorldEvent(WorldEventKind kind, int worm = -1, int x = 0, int y = 0, int amount = 0, int radius = 0, Weapon weapon = Weapon.Bazooka, ExitReason reason = ExitReason.None)
        {
            Kind = kind;
            Worm = worm;
            X = x;
            Y = y;
            Amount = amount;
            Radius = radius;
            Weapon = weapon;
            Reason = reason;
        }

        public WorldEventKind Kind { get; }

        public int Worm { get; }

        /// <summary>位置（ピクセル）。</summary>
        public int X { get; }

        public int Y { get; }

        /// <summary>ダメージ・削ったピクセルの数。</summary>
        public int Amount { get; }

        public int Radius { get; }

        public Weapon Weapon { get; }

        public ExitReason Reason { get; }

        public override string ToString() => $"{Kind}(worm {Worm}, ({X},{Y}), {Amount}, r {Radius}, {Weapon}, {Reason})";
    }

    /// <summary>地形の手書き（テスト・撮影の決まった場面）。矩形を埋める・円を削るを順に当てる。</summary>
    public sealed class TerrainSketch
    {
        private readonly List<(bool Solid, int A, int B, int C, int D)> _ops = new();

        /// <summary>x0〜x1・y0〜y1（両端を含む）を固体にする。</summary>
        public TerrainSketch Fill(int x0, int y0, int x1, int y1)
        {
            _ops.Add((true, x0, y0, x1, y1));
            return this;
        }

        /// <summary>中心 (cx, cy)・半径 r の円を空にする。</summary>
        public TerrainSketch Hole(int cx, int cy, int r)
        {
            _ops.Add((false, cx, cy, r, 0));
            return this;
        }

        internal Terrain Build()
        {
            var t = new Terrain();
            foreach (var (solid, a, b, c, d) in _ops)
            {
                if (solid)
                {
                    for (var y = b; y <= d; y++) { t.SetRow(y, a, c, true); }
                    continue;
                }

                for (var dy = -c; dy <= c; dy++)
                {
                    var half = (int)IntMath.Sqrt(((long)c * c) - ((long)dy * dy));
                    t.SetRow(b + dy, a - half, a + half, false);
                }
            }

            return t;
        }
    }

    /// <summary>
    /// 物理の世界：地形マスク・人物・弾を 1 Tick 進め、爆発・ダメージ・吹き飛ばし・着地・退場の出来事を出す。ターンを知らない
    /// （誰が動いてよいか・いつ撃ってよいかは <see cref="Battle"/> が決める）。
    /// 動く物は 1 Tick の移動を 1 ピクセルずつの歩みに分け、円が地形マスクに重なる手前で止める（薄い壁をすり抜けない）。
    /// 当たり判定は地形マスク 1 つだけを見るので、削った直後から当たり判定も変わる。
    /// </summary>
    public sealed class World
    {
        private readonly List<Worm> _worms;
        private readonly List<Projectile> _projectiles;
        private readonly List<WorldEvent> _events = new();
        private int _nextProjectileId = 1;

        private World(BattleRules rules, Terrain terrain, List<Worm> worms)
        {
            Rules = rules;
            Terrain = terrain;
            _worms = worms;
            _projectiles = new List<Projectile>();
            Worms = _worms.AsReadOnly();
            Projectiles = _projectiles.AsReadOnly();
            Events = _events.AsReadOnly();
        }

        private World(World source)
        {
            Rules = source.Rules;
            Terrain = source.Terrain.Clone();
            _worms = new List<Worm>(source._worms.Count);
            foreach (var w in source._worms) { _worms.Add(w.Clone()); }
            _projectiles = new List<Projectile>(source._projectiles.Count);
            foreach (var p in source._projectiles) { _projectiles.Add(p.Clone()); }
            _nextProjectileId = source._nextProjectileId;
            Wind = source.Wind;
            Worms = _worms.AsReadOnly();
            Projectiles = _projectiles.AsReadOnly();
            Events = _events.AsReadOnly();
        }

        public BattleRules Rules { get; }

        public Terrain Terrain { get; }

        public ReadOnlyCollection<Worm> Worms { get; }

        public ReadOnlyCollection<Projectile> Projectiles { get; }

        /// <summary>積んだ出来事（<see cref="ClearEvents"/> まで残る）。</summary>
        public ReadOnlyCollection<WorldEvent> Events { get; }

        /// <summary>風の段（−MaxWind〜+MaxWind）。バズーカの弾だけが受ける。</summary>
        public int Wind { get; private set; }

        /// <summary>弾が無く、物理に残る人物が全て接地して止まっている。</summary>
        public bool IsQuiet
        {
            get
            {
                if (_projectiles.Count > 0) { return false; }
                foreach (var w in _worms)
                {
                    if (!w.Gone && !w.Grounded) { return false; }
                }

                return true;
            }
        }

        /// <summary>シードから地形を作り、チームごとに人物を左右に分けて地面の上に置く。</summary>
        public static World Generate(BattleRules rules, int seed)
        {
            var terrain = TerrainGen.Generate(rules, RandomSeries.Derive(seed, 0, RandomPurpose.Terrain));
            var spawn = RandomSeries.Derive(seed, 0, RandomPurpose.Spawn);
            var worms = new List<Worm>();
            for (var i = 0; i < rules.TeamSize; i++)
            {
                for (var team = 0; team < 2; team++)
                {
                    // チーム 0 は左半分、1 は右半分に、等しい間隔 ± ぶれで並べる（座席の順：チーム 0 の 1 人目、チーム 1 の 1 人目、…）
                    var slot = Terrain.Width / 2 / (rules.TeamSize + 1);
                    var x = (slot * (i + 1)) + spawn.Range(-slot / 3, slot / 3);
                    if (team == 1) { x = Terrain.Width - 1 - x; }
                    worms.Add(PlaceOnGround(rules, terrain, worms.Count, team, x));
                }
            }

            return new World(rules, terrain, worms);
        }

        /// <summary>手書きの地形と、置く位置（ピクセル、人物の中心）から作る（テスト・撮影）。地面の上に置くなら <see cref="PlaceAbove"/> を使う。</summary>
        public static World FromSketch(BattleRules rules, TerrainSketch sketch, IReadOnlyList<(int Team, int X, int Y)> worms)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (sketch == null) { throw new ArgumentNullException(nameof(sketch)); }
            if (worms == null) { throw new ArgumentNullException(nameof(worms)); }
            var terrain = sketch.Build();
            var list = new List<Worm>();
            foreach (var (team, x, y) in worms)
            {
                if (team < 0 || team > 1) { throw new ArgumentOutOfRangeException(nameof(worms), "チームは 0 か 1 です。"); }
                if (terrain.CircleOverlaps(x, y, rules.WormRadius)) { throw new ArgumentException($"({x},{y}) は地形に埋まります。", nameof(worms)); }
                var w = new Worm(list.Count, team, rules.MaxHp, (x * 256) + 128, (y * 256) + 128) { Grounded = terrain.CircleOverlaps(x, y - 1, rules.WormRadius) };
                list.Add(w);
            }

            return new World(rules, terrain, list);
        }

        /// <summary>地形の列 x の地表の上に人物の中心を置く y（ピクセル）。</summary>
        public static int PlaceAbove(BattleRules rules, TerrainSketch sketch, int x)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (sketch == null) { throw new ArgumentNullException(nameof(sketch)); }
            var t = sketch.Build();
            return GroundY(rules, t, x);
        }

        private static int GroundY(BattleRules rules, Terrain terrain, int x)
        {
            var y = Math.Max(terrain.SurfaceY(x), rules.WaterLevel) + rules.WormRadius + 1;
            while (y < Terrain.Height && terrain.CircleOverlaps(x, y, rules.WormRadius)) { y++; }
            while (y > 0 && !terrain.CircleOverlaps(x, y - 1, rules.WormRadius)) { y--; }
            return y;
        }

        private static Worm PlaceOnGround(BattleRules rules, Terrain terrain, int id, int team, int x)
        {
            var y = GroundY(rules, terrain, x);
            return new Worm(id, team, rules.MaxHp, (x * 256) + 128, (y * 256) + 128);
        }

        public World Clone() => new(this);

        public void ClearEvents() => _events.Clear();

        public void SetWind(int wind) => Wind = IntMath.Clamp(wind, -Rules.MaxWind, Rules.MaxWind);

        /// <summary>次の <see cref="Step"/> でこの人物を歩かせる（接地しているときだけ効く）。</summary>
        public void Walk(int wormId, int dir)
        {
            var w = _worms[wormId];
            if (w.Gone || dir == 0) { return; }
            w.WalkDir = Math.Sign(dir);
            w.Facing = w.WalkDir;
        }

        /// <summary>向きだけを変える。</summary>
        public void Face(int wormId, int dir)
        {
            if (dir != 0 && !_worms[wormId].Gone) { _worms[wormId].Facing = Math.Sign(dir); }
        }

        /// <summary>接地していれば向いている方へ跳ぶ。跳んだら true。</summary>
        public bool Jump(int wormId)
        {
            var w = _worms[wormId];
            if (w.Gone || !w.Grounded) { return false; }
            w.Vx = w.Facing * Rules.JumpSpeedX;
            w.Vy = Rules.JumpSpeedY;
            w.Grounded = false;
            return true;
        }

        /// <summary>
        /// 撃つ。<paramref name="aimDeg"/> は水平が 0・上が正の度（向いている方へ）、<paramref name="power"/> は 1〜100（ショットガン・ダイナマイトは見ない）。
        /// ショットガンはこの場で光線を飛ばして爆発させ、ほかは弾を出す。
        /// </summary>
        public void Fire(int wormId, Weapon weapon, int aimDeg, int power)
        {
            var w = _worms[wormId];
            if (w.Gone) { return; }
            aimDeg = IntMath.Clamp(aimDeg, Rules.AimMin, Rules.AimMax);
            power = IntMath.Clamp(power, 1, 100);
            var angle = Angle(w.Facing, aimDeg);
            var cos = Trig.Cos(angle);
            var sin = Trig.Sin(angle);
            _events.Add(new WorldEvent(WorldEventKind.Fired, w.Id, w.Px, w.Py, power, weapon: weapon));
            if (weapon == Weapon.Shotgun)
            {
                Shoot(w, cos, sin);
                return;
            }

            if (weapon == Weapon.Dynamite)
            {
                _projectiles.Add(new Projectile(_nextProjectileId++, weapon, w.Id, w.X, w.Y, 0, 0, Rules.DynamiteFuseTicks) { Armed = true });
                return;
            }

            var speed = (long)Rules.MaxShotSpeed * power / 100;
            var vx = (int)(speed * cos / Trig.One);
            var vy = (int)(speed * sin / Trig.One);
            var offset = Rules.WormRadius + Rules.ProjectileRadius + 2;
            var sx = w.Px + (int)((long)offset * cos / Trig.One);
            var sy = w.Py + (int)((long)offset * sin / Trig.One);
            var fuse = weapon == Weapon.Grenade ? Rules.GrenadeFuseTicks : -1;

            // 人物の中心から発射位置までも 1 ピクセルずつ地形を調べる（薄い壁に接して撃っても向こうへ抜けない）
            var walk = new PixelWalk(w.Px, w.Py, sx, sy);
            var blockedAt = (X: 0, Y: 0, Hit: false);
            while (walk.Next(out var px, out var py))
            {
                if (Terrain.CircleOverlaps(px, py, Rules.ProjectileRadius))
                {
                    blockedAt = (px, py, true);
                    break;
                }
            }

            if (blockedAt.Hit)
            {
                // 壁に向けて撃った：バズーカは最初に触れた点で破裂、手榴弾は手元に落とす
                if (weapon == Weapon.Bazooka)
                {
                    Explode(blockedAt.X, blockedAt.Y, weapon);
                    return;
                }

                sx = w.Px;
                sy = w.Py;
                vx = 0;
                vy = 0;
            }

            _projectiles.Add(new Projectile(_nextProjectileId++, weapon, w.Id, (sx * 256) + 128, (sy * 256) + 128, vx, vy, fuse));
        }

        /// <summary>向きと狙いの度から、Trig の角度（1 周 65536）。</summary>
        public static int Angle(int facing, int aimDeg)
        {
            var deg = facing >= 0 ? aimDeg : 180 - aimDeg;
            return Trig.Normalize((int)((long)deg * Trig.FullTurn / 360));
        }

        /// <summary>1 Tick 進める：人物 → 弾 → 退場の順。</summary>
        public void Step()
        {
            foreach (var w in _worms)
            {
                if (!w.Gone) { StepWorm(w); }
            }

            for (var i = 0; i < _projectiles.Count; i++)
            {
                var p = _projectiles[i];
                if (StepProjectile(p))
                {
                    _projectiles.RemoveAt(i);
                    i--;
                }
            }

            foreach (var w in _worms)
            {
                if (w.Gone) { continue; }
                var reason = w.Py < Rules.WaterLevel ? ExitReason.Drowned
                    : w.Px < -Rules.WormRadius || w.Px >= Terrain.Width + Rules.WormRadius ? ExitReason.OutOfBounds
                    : ExitReason.None;
                if (reason == ExitReason.None) { continue; }
                w.Gone = true;
                w.ExitReason = reason;
                w.Grounded = true;
                w.Vx = 0;
                w.Vy = 0;
                _events.Add(new WorldEvent(WorldEventKind.Exited, w.Id, w.Px, w.Py, reason: reason));
            }
        }

        /// <summary>ターン管理が取り除いた人物（体力 0）を物理から外す。退場の出来事は出さない（水・盤の外の退場は <see cref="Step"/> が 1 回だけ出す）。</summary>
        public void Retire(int wormId)
        {
            var w = _worms[wormId];
            w.Gone = true;
            w.Grounded = true;
            w.Vx = 0;
            w.Vy = 0;
            w.WalkDir = 0;
        }

        /// <summary>
        /// 落ち着き待ちの上限：弾を消し、全員の速度を 0 にする。接地は実際の地面で決め直す（宙にいる人物は接地にせず、次の Tick から落ち始める。宙で跳べない）。
        /// 落ちた先の落下ダメージは次のターンの出来事で、今の人物が受ければ構えを打ち切る（ほかのダメージと同じ）。
        /// </summary>
        public void ForceSettle()
        {
            _projectiles.Clear();
            foreach (var w in _worms)
            {
                w.Vx = 0;
                w.Vy = 0;
                w.Grounded = w.Gone || Supported(w.Px, w.Py, R);
                w.WalkDir = 0;
                w.WalkAccum = 0;
            }
        }

        /// <summary>
        /// 着地の落下ダメージ：下向きの速さ <paramref name="fallSpeed"/> が安全な速さを超えた分に比例し、端数は切り捨て
        /// （超えた分 × 1 段あたりのダメージ ÷ 256。既定では超えた 64 単位ごとに 1）。安全な速さちょうどまでは 0。
        /// </summary>
        public static int FallDamage(BattleRules rules, int fallSpeed)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return fallSpeed > rules.FallSafeSpeed ? (int)((long)(fallSpeed - rules.FallSafeSpeed) * rules.FallDamagePerStep / 256) : 0;
        }

        private int R => Rules.WormRadius;

        private bool Supported(int px, int py, int r) => Terrain.CircleOverlaps(px, py - 1, r);

        private void StepWorm(Worm w)
        {
            if (w.Grounded)
            {
                if (w.WalkDir != 0)
                {
                    w.WalkAccum += Rules.WalkSpeed;
                    while (w.WalkAccum >= 256 && w.Grounded)
                    {
                        w.WalkAccum -= 256;
                        if (!WalkOne(w))
                        {
                            w.WalkAccum = 0;
                            break;
                        }
                    }
                }
                else
                {
                    w.WalkAccum = 0;
                }

                w.WalkDir = 0;
                if (!Supported(w.Px, w.Py, R))
                {
                    w.Grounded = false;
                    w.Vx = 0;
                    w.Vy = 0;
                }

                return;
            }

            w.WalkDir = 0;
            w.Vy = Clamp(w.Vy - Rules.Gravity);
            w.Vx = Clamp(w.Vx);
            var x1 = w.X + w.Vx;
            var y1 = w.Y + w.Vy;
            var walk = new PixelWalk(w.Px, w.Py, x1 >> 8, y1 >> 8);
            int lastX = w.Px, lastY = w.Py;
            var blocked = false;
            while (walk.Next(out var px, out var py))
            {
                if (Terrain.CircleOverlaps(px, py, R))
                {
                    blocked = true;
                    break;
                }

                lastX = px;
                lastY = py;
            }

            if (!blocked)
            {
                w.X = x1;
                w.Y = y1;
                return;
            }

            w.X = (lastX * 256) + 128;
            w.Y = (lastY * 256) + 128;
            if (w.Vy <= 0 && Supported(lastX, lastY, R))
            {
                var fall = -w.Vy;
                var damage = FallDamage(Rules, fall);
                w.Vx = 0;
                w.Vy = 0;
                w.Grounded = true;
                _events.Add(new WorldEvent(WorldEventKind.Landed, w.Id, lastX, lastY, damage));
                if (damage > 0) { Hurt(w, damage); }
                return;
            }

            // 壁か天井：ぶつかった向きの速さを捨てる
            var sx = Math.Sign(w.Vx);
            var sy = Math.Sign(w.Vy);
            var side = sx != 0 && Terrain.CircleOverlaps(lastX + sx, lastY, R);
            var top = sy > 0 && Terrain.CircleOverlaps(lastX, lastY + 1, R);
            if (side || !top) { w.Vx = 0; }
            if (top) { w.Vy = 0; }
        }

        /// <summary>1 ピクセル歩く。段は <see cref="BattleRules.ClimbStep"/> まで登り、下りは同じ高さまで地面に沿う。歩けなければ false。</summary>
        private bool WalkOne(Worm w)
        {
            var px = w.Px;
            var py = w.Py;
            var dir = w.WalkDir;
            for (var c = 0; c <= Rules.ClimbStep; c++)
            {
                if (Terrain.CircleOverlaps(px + dir, py + c, R)) { continue; }
                px += dir;
                py += c;
                for (var d = 0; d < Rules.ClimbStep && !Supported(px, py, R); d++) { py--; }
                w.X = (px * 256) + 128;
                w.Y = (py * 256) + 128;
                return true;
            }

            return false;
        }

        /// <summary>弾を 1 Tick 進める。消えたら true。</summary>
        private bool StepProjectile(Projectile p)
        {
            var rp = Rules.ProjectileRadius;
            if (p.Fuse > 0 && --p.Fuse == 0)
            {
                Explode(p.Px, p.Py, p.Kind);
                return true;
            }

            if (p.Resting)
            {
                if (Supported(p.Px, p.Py, rp)) { return false; }
                p.Resting = false;
            }

            p.Vy = Clamp(p.Vy - Rules.Gravity);
            if (p.Kind == Weapon.Bazooka) { p.Vx = Clamp(p.Vx + (Wind * Rules.WindAccel)); }
            else { p.Vx = Clamp(p.Vx); }
            var x1 = p.X + p.Vx;
            var y1 = p.Y + p.Vy;
            var walk = new PixelWalk(p.Px, p.Py, x1 >> 8, y1 >> 8);
            int lastX = p.Px, lastY = p.Py;
            while (walk.Next(out var px, out var py))
            {
                if (!p.Armed && Distance2(px, py, _worms[p.Owner]) > Square(rp + R)) { p.Armed = true; }
                var hitWorm = p.Kind == Weapon.Bazooka && WormAt(px, py, rp + R, p.Armed ? -1 : p.Owner) >= 0;
                if (hitWorm)
                {
                    Explode(px, py, p.Kind);
                    return true;
                }

                if (Terrain.CircleOverlaps(px, py, rp))
                {
                    p.X = (lastX * 256) + 128;
                    p.Y = (lastY * 256) + 128;
                    if (p.Kind == Weapon.Bazooka)
                    {
                        Explode(lastX, lastY, p.Kind);
                        return true;
                    }

                    if (p.Kind == Weapon.Dynamite)
                    {
                        p.Vx = 0;
                        p.Vy = 0;
                        p.Resting = Supported(lastX, lastY, rp);
                        return false;
                    }

                    Bounce(p, lastX, lastY);
                    return false;
                }

                lastX = px;
                lastY = py;
                if (OutOrSunk(p, px, py)) { return true; }
            }

            p.X = x1;
            p.Y = y1;
            return OutOrSunk(p, p.Px, p.Py);
        }

        private bool OutOrSunk(Projectile p, int px, int py)
        {
            if (py < Rules.WaterLevel)
            {
                _events.Add(new WorldEvent(WorldEventKind.Sunk, p.Owner, px, py, weapon: p.Kind));
                return true;
            }

            if (px < -16 || px >= Terrain.Width + 16)
            {
                _events.Add(new WorldEvent(WorldEventKind.Sunk, p.Owner, px, py, weapon: p.Kind));
                return true;
            }

            return false;
        }

        /// <summary>手榴弾の跳ね返り：周りの固体のピクセルから外向きの法線を見積もり、速度を反射して反発係数を掛ける。遅ければ止まる。</summary>
        private void Bounce(Projectile p, int px, int py)
        {
            long nx = 0, ny = 0;
            for (var dy = -3; dy <= 3; dy++)
            {
                for (var dx = -3; dx <= 3; dx++)
                {
                    if (Terrain.IsSolid(px + dx, py + dy))
                    {
                        nx -= dx;
                        ny -= dy;
                    }
                }
            }

            long vx = p.Vx, vy = p.Vy;
            var nn = (nx * nx) + (ny * ny);
            if (nn == 0)
            {
                vx = -vx;
                vy = -vy;
            }
            else
            {
                var dot = (vx * nx) + (vy * ny);
                if (dot < 0)
                {
                    vx -= 2 * dot * nx / nn;
                    vy -= 2 * dot * ny / nn;
                }
            }

            vx = vx * Rules.GrenadeRestitution / 256;
            vy = vy * Rules.GrenadeRestitution / 256;
            p.Vx = (int)vx;
            p.Vy = (int)vy;
            _events.Add(new WorldEvent(WorldEventKind.Bounced, p.Owner, px, py, weapon: p.Kind));
            if ((vx * vx) + (vy * vy) < Square(Rules.Gravity * 4) && Supported(px, py, Rules.ProjectileRadius))
            {
                p.Vx = 0;
                p.Vy = 0;
                p.Resting = true;
            }
        }

        /// <summary>ショットガン：撃った人物の円の外から 1 ピクセルずつ光線を進め、最初の地形か人物で小さく爆発する。</summary>
        private void Shoot(Worm w, int cos, int sin)
        {
            var ex = w.Px + (int)((long)Rules.ShotgunRange * cos / Trig.One);
            var ey = w.Py + (int)((long)Rules.ShotgunRange * sin / Trig.One);
            var walk = new PixelWalk(w.Px, w.Py, ex, ey);
            while (walk.Next(out var px, out var py))
            {
                if (px < 0 || px >= Terrain.Width || py < 0 || py >= Terrain.Height) { break; }
                if (Distance2(px, py, w) <= Square(R)) { continue; }
                if (Terrain.IsSolid(px, py) || WormAt(px, py, R, w.Id) >= 0)
                {
                    Explode(px, py, Weapon.Shotgun);
                    return;
                }
            }

            _events.Add(new WorldEvent(WorldEventKind.Missed, w.Id, w.Px, w.Py, weapon: Weapon.Shotgun));
        }

        /// <summary>
        /// 爆発：地形を円で削り、円の中の人物に距離で減るダメージと外向きの吹き飛ばしを与える。止まっている弾も吹き飛ばす（弾の破裂のほか、テスト・撮影の場面づくりにも使う）。
        /// ダメージ = 最大 × (R − d) ÷ R（d は中心から人物の円の縁まで、切り捨て）。
        /// </summary>
        public void Explode(int cx, int cy, Weapon weapon)
        {
            var (radius, max) = Rules.Blast(weapon);
            var removed = Terrain.Carve(cx, cy, radius);
            _events.Add(new WorldEvent(WorldEventKind.Exploded, -1, cx, cy, removed, radius, weapon));
            foreach (var w in _worms)
            {
                if (w.Gone) { continue; }
                var dx = (long)w.Px - cx;
                var dy = (long)w.Py - cy;
                var dist = (int)IntMath.Sqrt((dx * dx) + (dy * dy));
                var d = Math.Max(0, dist - R);
                if (d >= radius) { continue; }
                var damage = (int)((long)max * (radius - d) / radius);
                if (damage > 0)
                {
                    _events.Add(new WorldEvent(WorldEventKind.Damaged, w.Id, w.Px, w.Py, damage, radius, weapon));
                    Hurt(w, damage);
                }

                var (kx, ky) = Knock(dx, dy, dist, (int)((long)Rules.KnockSpeed * (radius - d) / radius));
                w.Vx = Clamp(w.Vx + kx);
                w.Vy = Clamp(w.Vy + ky);
                w.Grounded = false;
            }

            foreach (var p in _projectiles)
            {
                if (p.Kind == Weapon.Bazooka) { continue; }
                var dx = (long)p.Px - cx;
                var dy = (long)p.Py - cy;
                var dist = (int)IntMath.Sqrt((dx * dx) + (dy * dy));
                if (dist >= radius) { continue; }
                var (kx, ky) = Knock(dx, dy, dist, (int)((long)Rules.KnockSpeed * (radius - dist) / radius));
                p.Vx = Clamp(p.Vx + kx);
                p.Vy = Clamp(p.Vy + ky);
                p.Resting = false;
            }
        }

        /// <summary>中心から外向き（真上なら上）に、長さ speed の速度。上へ 1/3 の持ち上げを足す。</summary>
        private static (int X, int Y) Knock(long dx, long dy, int dist, int speed)
        {
            if (dist == 0) { return (0, speed); }
            return ((int)(dx * speed / dist), (int)(dy * speed / dist) + (speed / 3));
        }

        private static void Hurt(Worm w, int damage) => w.Hp = Math.Max(0, w.Hp - damage);

        /// <summary>点 (px, py) から距離 reach 以内の、物理に残る人物（<paramref name="except"/> を除く、番号の小さい方）。無ければ −1。</summary>
        private int WormAt(int px, int py, int reach, int except)
        {
            foreach (var w in _worms)
            {
                if (w.Gone || w.Id == except) { continue; }
                if (Distance2(px, py, w) <= Square(reach)) { return w.Id; }
            }

            return -1;
        }

        private static long Distance2(int px, int py, Worm w)
        {
            long dx = px - w.Px, dy = py - w.Py;
            return (dx * dx) + (dy * dy);
        }

        private static long Square(int v) => (long)v * v;

        private int Clamp(int v) => IntMath.Clamp(v, -Rules.MaxSpeed, Rules.MaxSpeed);

        /// <summary>世界の状態のハッシュ（規則・地形・人物・弾・風）。</summary>
        public void MixInto(ref StateHash h)
        {
            Rules.MixInto(ref h);
            Terrain.MixInto(ref h);
            h.Mix(Wind);
            h.Mix(_nextProjectileId);
            foreach (var w in _worms)
            {
                h.Mix(w.Id);
                h.Mix(w.Team);
                h.Mix(w.Hp);
                h.Mix(w.X);
                h.Mix(w.Y);
                h.Mix(w.Vx);
                h.Mix(w.Vy);
                h.Mix(w.Grounded);
                h.Mix(w.Facing);
                h.Mix(w.Gone);
                h.Mix((int)w.ExitReason);
                h.Mix(w.WalkAccum);
                h.Mix(w.WalkDir);
            }

            h.Mix(_projectiles.Count);
            foreach (var p in _projectiles)
            {
                h.Mix(p.Id);
                h.Mix((int)p.Kind);
                h.Mix(p.Owner);
                h.Mix(p.X);
                h.Mix(p.Y);
                h.Mix(p.Vx);
                h.Mix(p.Vy);
                h.Mix(p.Fuse);
                h.Mix(p.Resting);
                h.Mix(p.Armed);
            }
        }

        public uint Hash()
        {
            var h = StateHash.Start();
            MixInto(ref h);
            return h.Value;
        }

        /// <summary>ピクセルの直線を 1 マスずつ歩く（ブレゼンハム。始点は含めない）。</summary>
        private struct PixelWalk
        {
            private int _x;
            private int _y;
            private readonly int _x1;
            private readonly int _y1;
            private readonly int _dx;
            private readonly int _dy;
            private readonly int _sx;
            private readonly int _sy;
            private int _err;

            public PixelWalk(int x0, int y0, int x1, int y1)
            {
                _x = x0;
                _y = y0;
                _x1 = x1;
                _y1 = y1;
                _dx = Math.Abs(x1 - x0);
                _dy = -Math.Abs(y1 - y0);
                _sx = x0 < x1 ? 1 : -1;
                _sy = y0 < y1 ? 1 : -1;
                _err = _dx + _dy;
            }

            public bool Next(out int x, out int y)
            {
                if (_x == _x1 && _y == _y1)
                {
                    x = _x;
                    y = _y;
                    return false;
                }

                var e2 = 2 * _err;
                if (e2 >= _dy)
                {
                    _err += _dy;
                    _x += _sx;
                }

                if (e2 <= _dx)
                {
                    _err += _dx;
                    _y += _sy;
                }

                x = _x;
                y = _y;
                return true;
            }
        }
    }

    /// <summary>乱数の用途（試合シードから系列を分ける）。</summary>
    public static class RandomPurpose
    {
        public const int Terrain = 1;
        public const int Spawn = 2;
        public const int Wind = 3;
        public const int Cpu = 4;
    }
}
