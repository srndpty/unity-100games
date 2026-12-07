using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 Tick のプレイヤーの入力。<see cref="X"/>・<see cref="Y"/> は -1・0・1。<see cref="Run"/> は押している間、
    /// <see cref="Fire"/>・<see cref="Interact"/>・<see cref="Reload"/>・<see cref="Heal"/> はその Tick に押したか（押下の縁は App が作る）。
    /// </summary>
    public readonly struct PlayerInput : IEquatable<PlayerInput>
    {
        public PlayerInput(int x, int y, bool run = false, bool fire = false, bool interact = false, bool reload = false, bool heal = false)
        {
            if (x < -1 || x > 1) { throw new ArgumentOutOfRangeException(nameof(x), x, "-1・0・1 のどれかにしてください。"); }
            if (y < -1 || y > 1) { throw new ArgumentOutOfRangeException(nameof(y), y, "-1・0・1 のどれかにしてください。"); }
            X = x;
            Y = y;
            Run = run;
            Fire = fire;
            Interact = interact;
            Reload = reload;
            Heal = heal;
        }

        public int X { get; }

        public int Y { get; }

        public bool Run { get; }

        public bool Fire { get; }

        public bool Interact { get; }

        public bool Reload { get; }

        public bool Heal { get; }

        public static PlayerInput None => default;

        public static PlayerInput Move(int x, int y, bool run = false) => new(x, y, run);

        public static bool operator ==(PlayerInput left, PlayerInput right) => left.Equals(right);

        public static bool operator !=(PlayerInput left, PlayerInput right) => !left.Equals(right);

        public bool Equals(PlayerInput other) =>
            X == other.X && Y == other.Y && Run == other.Run && Fire == other.Fire && Interact == other.Interact && Reload == other.Reload && Heal == other.Heal;

        public override bool Equals(object? obj) => obj is PlayerInput other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Run, Fire, Interact, Reload, Heal);

        public override string ToString() => $"({X},{Y}){(Run ? " 走" : string.Empty)}{(Fire ? " 撃" : string.Empty)}{(Interact ? " 扉" : string.Empty)}{(Reload ? " 装" : string.Empty)}{(Heal ? " 回" : string.Empty)}";
    }

    /// <summary>
    /// プレイヤーの体と持ち物。規則（いつ撃てる・拾える）は試合（<see cref="MansionRun"/>）が決め、ここは状態と移動だけを持つ。
    /// </summary>
    internal sealed class Player
    {
        private readonly HorrorConfig _config;
        private readonly int[] _keys;
        private int _stepCounter;

        public Player(HorrorConfig config, Cell start)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            Body = BoxAt(start.Center);
            Motion = Motion.Still(Body);
            Facing = Trig.Up;
            Health = config.MaxHealth;
            Magazine = config.StartMagazine;
            Reserve = config.StartReserve;
            Herbs = config.StartHerbs;
            _keys = new int[Enum.GetValues(typeof(KeyKind)).Length];
        }

        private Player(Player source)
        {
            _config = source._config;
            _keys = (int[])source._keys.Clone();
            _stepCounter = source._stepCounter;
            Body = source.Body;
            Motion = source.Motion;
            Facing = source.Facing;
            Running = source.Running;
            KnockLeft = source.KnockLeft;
            Knock = source.Knock;
            FireCooldown = source.FireCooldown;
            ReloadLeft = source.ReloadLeft;
            Magazine = source.Magazine;
            Reserve = source.Reserve;
            Health = source.Health;
            Invulnerable = source.Invulnerable;
            Herbs = source.Herbs;
        }

        public Box Body { get; private set; }

        public Vec2i Center => new(Body.CenterX, Body.Y + (Body.Height / 2));

        public Cell Cell => Cell.Of(Center);

        /// <summary>直前の Tick の移動の経路（横 → 縦）。</summary>
        public Motion Motion { get; private set; }

        /// <summary>向き（<see cref="Trig"/> の角度）。歩くと歩いた向き、撃つと狙った向き。</summary>
        public int Facing { get; set; }

        public bool Running { get; private set; }

        /// <summary>ノックバックの残り Tick 数（0 なら操作で動ける）。</summary>
        public int KnockLeft { get; set; }

        /// <summary>ノックバックの 1 Tick の移動量。</summary>
        public Vec2i Knock { get; set; }

        public int FireCooldown { get; set; }

        /// <summary>装填の残り Tick 数（装填していなければ 0）。</summary>
        public int ReloadLeft { get; set; }

        public int Magazine { get; set; }

        public int Reserve { get; set; }

        public int Health { get; set; }

        /// <summary>被弾を受けない残り Tick 数。</summary>
        public int Invulnerable { get; set; }

        public int Herbs { get; set; }

        public int KeysOf(KeyKind kind) => _keys[(int)kind];

        public void AddKey(KeyKind kind) => _keys[(int)kind]++;

        public void UseKey(KeyKind kind) => _keys[(int)kind]--;

        public Player Clone() => new(this);

        /// <summary>1 Tick 歩く（壁・開いていない扉で止まる）。足音が出たら返す。</summary>
        public Sound? Move(ISolidGrid grid, int x, int y, bool run)
        {
            Running = run && (x != 0 || y != 0);
            var speed = Running ? _config.RunSpeed : _config.WalkSpeed;
            if (x != 0 && y != 0) { speed = HorrorConfig.DiagonalOf(speed); }

            var start = Body;
            var body = Body;
            BodyMotion.MoveX(grid, ref body, x * speed);
            var corner = body;
            BodyMotion.MoveY(grid, ref body, y * speed);
            Body = body;
            Motion = new Motion(start, corner, body);
            if (x != 0 || y != 0) { Facing = Trig.Atan2(y, x, Facing); }

            if (body == start)
            {
                _stepCounter = 0;
                return null;
            }

            var emit = _stepCounter == 0;
            _stepCounter = (_stepCounter + 1) % _config.StepTicks;
            if (!emit) { return null; }
            return Running ? new Sound(SoundKind.Run, Cell, _config.RunNoise) : new Sound(SoundKind.Walk, Cell, _config.WalkNoise);
        }

        /// <summary>ノックバックで 1 Tick 押し出される（壁・開いていない扉で止まる。足音は出さず、向きも変えない）。</summary>
        public void Push(ISolidGrid grid)
        {
            Running = false;
            _stepCounter = 0;
            var start = Body;
            var body = Body;
            BodyMotion.MoveX(grid, ref body, Knock.X);
            var corner = body;
            BodyMotion.MoveY(grid, ref body, Knock.Y);
            Body = body;
            Motion = new Motion(start, corner, body);
            KnockLeft--;
        }

        /// <summary>テスト・撮影用：体の中心をマスの中心に置く。</summary>
        public void Place(Cell cell)
        {
            Body = BoxAt(cell.Center);
            Motion = Motion.Still(Body);
            _stepCounter = 0;
            KnockLeft = 0;
            Knock = Vec2i.Zero;
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Body.X);
            hash.Mix(Body.Y);
            hash.Mix(Motion.Start.X);
            hash.Mix(Motion.Start.Y);
            hash.Mix(Motion.Corner.X);
            hash.Mix(Motion.Corner.Y);
            hash.Mix(_stepCounter);
            hash.Mix(Facing);
            hash.Mix(Running);
            hash.Mix(KnockLeft);
            hash.Mix(Knock.X);
            hash.Mix(Knock.Y);
            hash.Mix(FireCooldown);
            hash.Mix(ReloadLeft);
            hash.Mix(Magazine);
            hash.Mix(Reserve);
            hash.Mix(Health);
            hash.Mix(Invulnerable);
            hash.Mix(Herbs);
            foreach (var key in _keys) { hash.Mix(key); }
        }

        private Box BoxAt(Vec2i center) => new(center.X - (_config.BodySize / 2), center.Y - (_config.BodySize / 2), _config.BodySize, _config.BodySize);
    }
}
