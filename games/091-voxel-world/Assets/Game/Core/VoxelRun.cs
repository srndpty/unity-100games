using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>1 Tick の入力。押下の印は「押している状態」と分けて運ぶ（088）。</summary>
    public readonly struct VoxelInput
    {
        public VoxelInput(
            int strafe, int forward,
            bool jumpHeld, bool jumpPressed,
            bool mineHeld, bool minePressed,
            bool placeHeld, bool placePressed,
            int select, int yawDelta, int pitchDelta, bool respawnPressed)
        {
            Strafe = strafe;
            Forward = forward;
            JumpHeld = jumpHeld;
            JumpPressed = jumpPressed;
            MineHeld = mineHeld;
            MinePressed = minePressed;
            PlaceHeld = placeHeld;
            PlacePressed = placePressed;
            Select = select;
            YawDelta = yawDelta;
            PitchDelta = pitchDelta;
            RespawnPressed = respawnPressed;
        }

        /// <summary>左右の移動（-1 左、0 なし、1 右）。</summary>
        public int Strafe { get; }

        /// <summary>前後の移動（-1 後ろ、0 なし、1 前）。</summary>
        public int Forward { get; }

        public bool JumpHeld { get; }

        public bool JumpPressed { get; }

        public bool MineHeld { get; }

        public bool MinePressed { get; }

        public bool PlaceHeld { get; }

        public bool PlacePressed { get; }

        /// <summary>選ぶブロック（0 なし、1〜6 は <see cref="BlockKind"/> の値）。</summary>
        public int Select { get; }

        /// <summary>視点の回転（角度単位。<see cref="Trig.FullTurn"/> が 1 周）。右回りが正。</summary>
        public int YawDelta { get; }

        /// <summary>視点の上下（上を向くのが正）。</summary>
        public int PitchDelta { get; }

        public bool RespawnPressed { get; }

        public static VoxelInput None => new(0, 0, false, false, false, false, false, false, 0, 0, 0, false);
    }

    /// <summary>採掘・設置を断った理由。画面の案内はこれから作る。</summary>
    public enum EditRefusal
    {
        None = 0,
        NoTarget,
        Bedrock,
        OutsideWorld,
        OccupiedByPlayer,
        OccupiedByBlock,

        /// <summary>スポーンへ戻れる安全な場所がない（全ての列が天井まで埋まっている）。</summary>
        NoSafeSpawn,
    }

    /// <summary>1 Tick の間に起きたこと（音と案内用）。</summary>
    public enum RunEventKind
    {
        Mined = 0,
        Placed = 1,
        Refused = 2,
        GoalAchieved = 3,
        Respawned = 4,
        Landed = 5,
    }

    public readonly struct RunEvent
    {
        public RunEvent(RunEventKind kind, BlockKind block, EditRefusal refusal, int x, int y, int z)
        {
            Kind = kind;
            Block = block;
            Refusal = refusal;
            X = x;
            Y = y;
            Z = z;
        }

        public RunEventKind Kind { get; }

        public BlockKind Block { get; }

        public EditRefusal Refusal { get; }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }
    }

    /// <summary>目標チェックリストの達成状況。</summary>
    public readonly struct GoalState
    {
        public GoalState(bool minedAllKinds, bool placedEnough, bool placedAcrossChunk)
        {
            MinedAllKinds = minedAllKinds;
            PlacedEnough = placedEnough;
            PlacedAcrossChunk = placedAcrossChunk;
        }

        /// <summary>6 種すべてを採掘した。</summary>
        public bool MinedAllKinds { get; }

        /// <summary>規定の個数を設置した。</summary>
        public bool PlacedEnough { get; }

        /// <summary>チャンク境界に接する位置に設置した。</summary>
        public bool PlacedAcrossChunk { get; }

        public bool All => MinedAllKinds && PlacedEnough && PlacedAcrossChunk;
    }

    /// <summary>
    /// 1 世界の進行。地形生成・自機・採掘/設置・目標・編集差分（保存用）を持つ。
    /// 順序は 視点 → 選択 → リスポーン → 採掘/設置 → 移動 → 目標判定。
    /// </summary>
    public sealed class VoxelRun
    {
        private readonly VoxelConfig _config;
        private readonly VoxelWorld _world;
        private readonly VoxelWorld _generated;
        private readonly PlayerBody _player;
        private readonly Dictionary<int, BlockKind> _edits = new();
        private readonly List<ChunkCoord> _dirtyChunks = new();
        private readonly List<RunEvent> _events = new();
        private readonly bool[] _minedKinds = new bool[BlockTiles.KindCount + 1];
        private int _coyoteTicks;
        private int _jumpBufferTicks;
        private int _mineCooldown;
        private int _placeCooldown;
        private bool _wasGrounded;

        public VoxelRun(VoxelConfig config, int seed)
            : this(config, seed, TerrainGenerator.Generate(seed))
        {
            if (!TerrainGenerator.TryFindSafeSpawn(_world, out var x, out var y, out var z))
            {
                throw new InvalidOperationException("生成した世界にスポーンできる場所がありません。");
            }

            _player.Teleport(x, y, z);
        }

        private VoxelRun(VoxelConfig config, int seed, VoxelWorld world)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();
            _config = config.Copy();
            Seed = seed;
            _world = world;
            _generated = TerrainGenerator.Generate(seed);
            _player = new PlayerBody(0, 0, 0);
            Selected = BlockKind.Grass;
        }

        public int Seed { get; }

        public long Tick { get; private set; }

        /// <summary>
        /// 視点の向き（角度単位）。0 は +Z、右回り（+X の側）に増える。描画する Unity と同じ左手系
        /// （前 +Z・右 +X・上 +Y）にして、視線・移動・照準とカメラが同じ向きになるようにする。
        /// </summary>
        public int Yaw { get; private set; }

        /// <summary>視点の上下（角度単位）。上を向くのが正、±90° 未満。</summary>
        public int Pitch { get; private set; }

        public BlockKind Selected { get; private set; }

        public int MinedCount { get; private set; }

        public int PlacedCount { get; private set; }

        /// <summary>目標を達成した Tick。未達成は -1。</summary>
        public long GoalTick { get; private set; } = -1;

        /// <summary>設定の複製（書き換えても進行には効かない）。</summary>
        public VoxelConfig Config => _config.Copy();

        /// <summary>自機の位置（足元の中心、単位座標）。</summary>
        public void PlayerPosition(out int x, out int y, out int z)
        {
            x = _player.X;
            y = _player.Y;
            z = _player.Z;
        }

        public bool PlayerGrounded => _player.Grounded;

        public BlockKind BlockAt(int x, int y, int z) => _world.Get(x, y, z);

        /// <summary>描画が読むための世界。書き換えは Step の採掘・設置だけが行う。</summary>
        public VoxelWorld World => _world;

        public uint WorldHash() => _world.Hash();

        /// <summary>生成時の地形からの編集差分（添字 → ブロック）。保存に使う読み取り専用の写し。</summary>
        public IReadOnlyDictionary<int, BlockKind> Edits => new Dictionary<int, BlockKind>(_edits);

        public bool HasMined(BlockKind kind) =>
            BlockTiles.IsPlaceable(kind) && _minedKinds[(int)kind];

        public GoalState Goal => new(MinedAllKinds(), PlacedCount >= _config.PlaceGoalCount, _placedAcrossChunk);

        private bool _placedAcrossChunk;

        /// <summary>直前の Tick の出来事。次の Step で消える。</summary>
        public IReadOnlyList<RunEvent> Events => _events;

        /// <summary>メッシュを作り直すべきチャンクを取り出す（取り出すと空になる）。</summary>
        public List<ChunkCoord> TakeDirtyChunks()
        {
            var taken = new List<ChunkCoord>(_dirtyChunks);
            _dirtyChunks.Clear();
            return taken;
        }

        /// <summary>全チャンクを汚れたことにする（開始・読み込み直後の描画用）。</summary>
        public void MarkAllChunksDirty()
        {
            for (var cy = 0; cy < VoxelWorld.ChunksY; cy++)
            {
                for (var cz = 0; cz < VoxelWorld.ChunksZ; cz++)
                {
                    for (var cx = 0; cx < VoxelWorld.ChunksX; cx++)
                    {
                        var chunk = new ChunkCoord(cx, cy, cz);
                        if (!_dirtyChunks.Contains(chunk)) { _dirtyChunks.Add(chunk); }
                    }
                }
            }
        }

        /// <summary>照準の先のブロック（採掘・設置の対象）。</summary>
        public bool TryTarget(out RayHit hit)
        {
            LookDirection(out var dx, out var dy, out var dz);
            return VoxelRaycast.Cast(
                _world, _player.X, _player.EyeY, _player.Z, dx, dy, dz, _config.ReachUnits, out hit);
        }

        /// <summary>視線の向き（Q14）。</summary>
        public void LookDirection(out int x, out int y, out int z)
        {
            var cosPitch = Trig.Cos(Pitch);
            x = (Trig.Sin(Yaw) * cosPitch) / Trig.One;
            y = Trig.Sin(Pitch);
            z = (Trig.Cos(Yaw) * cosPitch) / Trig.One;
        }

        public void Step(VoxelInput input)
        {
            _events.Clear();
            Yaw = Trig.Normalize(Yaw + input.YawDelta);
            var pitchLimit = (Trig.FullTurn / 4) - 64;
            Pitch = Clamp(Pitch + input.PitchDelta, -pitchLimit, pitchLimit);
            if (input.Select >= 1 && input.Select <= BlockTiles.KindCount)
            {
                Selected = (BlockKind)input.Select;
            }

            if (input.RespawnPressed)
            {
                Respawn();
            }

            _mineCooldown = Math.Max(0, _mineCooldown - 1);
            _placeCooldown = Math.Max(0, _placeCooldown - 1);
            if (input.MinePressed || (input.MineHeld && _mineCooldown == 0))
            {
                Mine();
                _mineCooldown = _config.EditRepeatTicks;
            }

            if (input.PlacePressed || (input.PlaceHeld && _placeCooldown == 0))
            {
                Place();
                _placeCooldown = _config.EditRepeatTicks;
            }

            MovePlayer(input);
            if (GoalTick < 0 && Goal.All)
            {
                GoalTick = Tick;
                _events.Add(new RunEvent(RunEventKind.GoalAchieved, BlockKind.Air, EditRefusal.None, 0, 0, 0));
            }

            Tick++;
        }

        /// <summary>以後の動きを決める状態のハッシュ（設定・世界・自機・目標を含む）。</summary>
        public uint StateHash()
        {
            var hash = TileMotion.StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Seed);
            hash.Mix(Tick);
            hash.Mix(_world.Hash());
            hash.Mix(_player.X);
            hash.Mix(_player.Y);
            hash.Mix(_player.Z);
            hash.Mix(_player.VelocityX);
            hash.Mix(_player.VelocityY);
            hash.Mix(_player.VelocityZ);
            hash.Mix(_player.Grounded);
            hash.Mix(Yaw);
            hash.Mix(Pitch);
            hash.Mix((int)Selected);
            hash.Mix(MinedCount);
            hash.Mix(PlacedCount);
            hash.Mix(GoalTick);
            hash.Mix(_placedAcrossChunk);
            hash.Mix(_coyoteTicks);
            hash.Mix(_jumpBufferTicks);
            hash.Mix(_mineCooldown);
            hash.Mix(_placeCooldown);
            hash.Mix(_wasGrounded);
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                hash.Mix(_minedKinds[kind]);
            }

            return hash.Value;
        }

        public VoxelRun Clone()
        {
            var copy = new VoxelRun(_config, Seed, _world.Clone());
            copy.RestoreFrom(this);
            return copy;
        }

        /// <summary>保存した状態から復元する（App の読み込み用）。検証は呼び出し側で済ませる。</summary>
        public static VoxelRun Restore(
            VoxelConfig config, int seed, IReadOnlyDictionary<int, BlockKind> edits,
            int playerX, int playerY, int playerZ, int yaw, int pitch, BlockKind selected,
            int minedCount, int placedCount, bool placedAcrossChunk, bool[] minedKinds, long tick, long goalTick)
        {
            if (edits == null) { throw new ArgumentNullException(nameof(edits)); }
            if (minedKinds == null) { throw new ArgumentNullException(nameof(minedKinds)); }
            if (!BlockTiles.IsPlaceable(selected))
            {
                throw new ArgumentOutOfRangeException(nameof(selected), selected, "選べるブロックではありません。");
            }

            if (minedCount < 0 || placedCount < 0 || tick < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minedCount), "個数と Tick は負にできません。");
            }

            foreach (var pair in edits)
            {
                if (pair.Key < 0 || pair.Key >= VoxelWorld.BlockCount)
                {
                    throw new ArgumentOutOfRangeException(nameof(edits), $"編集の添字 {pair.Key} が範囲外です。");
                }
            }

            var world = TerrainGenerator.Generate(seed);
            var run = new VoxelRun(config, seed, world);
            var dirty = new List<ChunkCoord>();
            foreach (var pair in edits)
            {
                VoxelWorld.CoordinatesOf(pair.Key, out var x, out var y, out var z);
                if (world.Set(x, y, z, pair.Value, dirty))
                {
                    run._edits[pair.Key] = pair.Value;
                }
            }

            run._player.Teleport(playerX, playerY, playerZ);
            run.Yaw = Trig.Normalize(yaw);
            var pitchLimit = (Trig.FullTurn / 4) - 64;
            run.Pitch = Clamp(pitch, -pitchLimit, pitchLimit);
            run.Selected = selected;
            run.MinedCount = minedCount;
            run.PlacedCount = placedCount;
            run._placedAcrossChunk = placedAcrossChunk;
            Array.Copy(minedKinds, run._minedKinds, Math.Min(minedKinds.Length, run._minedKinds.Length));
            run.Tick = tick;
            run.GoalTick = goalTick;
            run.MarkAllChunksDirty();
            return run;
        }

        /// <summary>
        /// 保存から戻した進行が、遊んで作れる状態かを確かめる（なければ null）。
        /// 自機が世界の中に収まって固体と重ならないこと、目標の記録が互いに矛盾しないことを見る。
        /// </summary>
        public string? Inconsistency()
        {
            if (!_player.InsideWorld()) { return "自機の体が世界の外にはみ出しています。"; }
            if (_player.OverlapsSolid(_world)) { return "自機がブロックと重なっています。"; }
            var minedKinds = 0;
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                if (_minedKinds[kind]) { minedKinds++; }
            }

            if (minedKinds > MinedCount) { return "掘った種類が掘った数より多くなっています。"; }
            if (_placedAcrossChunk && PlacedCount == 0) { return "置いていないのにチャンク境界へ置いたことになっています。"; }
            if ((GoalTick >= 0) != Goal.All) { return "目標を達成した Tick と目標の状態が合いません。"; }
            if (GoalTick >= Tick) { return "目標を達成した Tick が今の Tick より後です。"; }
            return null;
        }

        private void RestoreFrom(VoxelRun other)
        {
            _player.CopyFrom(other._player);
            _wasGrounded = other._wasGrounded;
            Yaw = other.Yaw;
            Pitch = other.Pitch;
            Selected = other.Selected;
            MinedCount = other.MinedCount;
            PlacedCount = other.PlacedCount;
            GoalTick = other.GoalTick;
            Tick = other.Tick;
            _placedAcrossChunk = other._placedAcrossChunk;
            _coyoteTicks = other._coyoteTicks;
            _jumpBufferTicks = other._jumpBufferTicks;
            _mineCooldown = other._mineCooldown;
            _placeCooldown = other._placeCooldown;
            Array.Copy(other._minedKinds, _minedKinds, _minedKinds.Length);
            foreach (var pair in other._edits)
            {
                _edits[pair.Key] = pair.Value;
            }
        }

        private bool MinedAllKinds()
        {
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                if (!_minedKinds[kind]) { return false; }
            }

            return true;
        }

        private void Mine()
        {
            if (!TryTarget(out var hit))
            {
                Refuse(EditRefusal.NoTarget, 0, 0, 0);
                return;
            }

            if (hit.Y == 0)
            {
                Refuse(EditRefusal.Bedrock, hit.X, hit.Y, hit.Z);
                return;
            }

            var kind = _world.Get(hit.X, hit.Y, hit.Z);
            ApplyEdit(hit.X, hit.Y, hit.Z, BlockKind.Air);
            _minedKinds[(int)kind] = true;
            MinedCount++;
            _events.Add(new RunEvent(RunEventKind.Mined, kind, EditRefusal.None, hit.X, hit.Y, hit.Z));
        }

        /// <summary>
        /// 今の状態で置く操作が受け付けられるか（<see cref="Step"/> は向きを変えた後、移動の前に同じ判定で置く）。
        /// 拒否なら理由と、対象のセル（照準がなければ 0）を返す。
        /// </summary>
        public EditRefusal PlaceRefusal(out int x, out int y, out int z)
        {
            if (!TryTarget(out var hit))
            {
                x = y = z = 0;
                return EditRefusal.NoTarget;
            }

            hit.Adjacent(out x, out y, out z);
            if (!VoxelWorld.Contains(x, y, z)) { return EditRefusal.OutsideWorld; }
            if (_world.IsSolid(x, y, z)) { return EditRefusal.OccupiedByBlock; }
            return _player.OverlapsBlock(x, y, z) ? EditRefusal.OccupiedByPlayer : EditRefusal.None;
        }

        private void Place()
        {
            var refusal = PlaceRefusal(out var x, out var y, out var z);
            if (refusal != EditRefusal.None)
            {
                Refuse(refusal, x, y, z);
                return;
            }

            ApplyEdit(x, y, z, Selected);
            PlacedCount++;
            if (x % VoxelWorld.ChunkSize == 0 || x % VoxelWorld.ChunkSize == VoxelWorld.ChunkSize - 1 ||
                y % VoxelWorld.ChunkSize == 0 || y % VoxelWorld.ChunkSize == VoxelWorld.ChunkSize - 1 ||
                z % VoxelWorld.ChunkSize == 0 || z % VoxelWorld.ChunkSize == VoxelWorld.ChunkSize - 1)
            {
                _placedAcrossChunk = true;
            }

            _events.Add(new RunEvent(RunEventKind.Placed, Selected, EditRefusal.None, x, y, z));
        }

        private void ApplyEdit(int x, int y, int z, BlockKind kind)
        {
            if (!_world.Set(x, y, z, kind, _dirtyChunks)) { return; }
            var index = VoxelWorld.IndexOf(x, y, z);
            // 生成時の地形と比べて、戻ったら差分から消す。
            var generated = _generated.Get(x, y, z);
            if (generated == kind)
            {
                _edits.Remove(index);
            }
            else
            {
                _edits[index] = kind;
            }
        }

        /// <summary>
        /// 安全な場所へ戻す。移動の猶予（コヨーテ・ジャンプの先行入力・直前の接地）も消し、
        /// 戻る前の空中の状態を持ち越さない。安全な場所が無ければ理由付きで断り、動かさない。
        /// </summary>
        private void Respawn()
        {
            if (!TerrainGenerator.TryFindSafeSpawn(_world, out var x, out var y, out var z))
            {
                Refuse(EditRefusal.NoSafeSpawn, 0, 0, 0);
                return;
            }

            _player.Teleport(x, y, z);
            _coyoteTicks = 0;
            _jumpBufferTicks = 0;
            _wasGrounded = false;
            _events.Add(new RunEvent(RunEventKind.Respawned, BlockKind.Air, EditRefusal.None, 0, 0, 0));
        }

        private void Refuse(EditRefusal refusal, int x, int y, int z) =>
            _events.Add(new RunEvent(RunEventKind.Refused, BlockKind.Air, refusal, x, y, z));

        private void MovePlayer(VoxelInput input)
        {
            // 望む水平速度（視点の向きに合わせる）。斜めは速くならないよう縮める。
            var forwardX = Trig.Sin(Yaw);
            var forwardZ = Trig.Cos(Yaw);
            var rightX = Trig.Cos(Yaw);
            var rightZ = -Trig.Sin(Yaw);
            var wishX = (rightX * input.Strafe) + (forwardX * input.Forward);
            var wishZ = (rightZ * input.Strafe) + (forwardZ * input.Forward);
            if (input.Strafe != 0 && input.Forward != 0)
            {
                wishX = (wishX * 181) / 256;
                wishZ = (wishZ * 181) / 256;
            }

            var desiredX = (wishX * _config.WalkSpeed) / Trig.One;
            var desiredZ = (wishZ * _config.WalkSpeed) / Trig.One;
            var grounded = _player.Grounded;
            var accel = grounded
                ? (input.Strafe == 0 && input.Forward == 0 ? _config.GroundDecel : _config.GroundAccel)
                : (input.Strafe == 0 && input.Forward == 0 ? _config.AirDecel : _config.AirAccel);
            _player.VelocityX = Approach(_player.VelocityX, desiredX, accel);
            _player.VelocityZ = Approach(_player.VelocityZ, desiredZ, accel);

            if (grounded)
            {
                _coyoteTicks = _config.CoyoteTicks;
            }
            else if (_coyoteTicks > 0)
            {
                _coyoteTicks--;
            }

            if (input.JumpPressed)
            {
                _jumpBufferTicks = _config.JumpBufferTicks;
            }
            else if (_jumpBufferTicks > 0)
            {
                _jumpBufferTicks--;
            }

            // 押した Tick は先行入力の長さに依らず跳べる（先行入力 0 でジャンプ自体を無くさない）。
            var jumpRequested = input.JumpPressed || _jumpBufferTicks > 0;
            if (jumpRequested && (grounded || _coyoteTicks > 0))
            {
                _player.VelocityY = _config.JumpSpeed;
                _jumpBufferTicks = 0;
                _coyoteTicks = 0;
            }
            else
            {
                if (!input.JumpHeld && _player.VelocityY > _config.JumpCutSpeed)
                {
                    _player.VelocityY = _config.JumpCutSpeed;
                }

                _player.VelocityY = Math.Max(-_config.MaxFallSpeed, _player.VelocityY - _config.Gravity);
            }

            var fallSpeed = _player.VelocityY;
            _player.Move(_world);
            if (!_wasGrounded && _player.Grounded && fallSpeed < -_config.JumpSpeed)
            {
                _events.Add(new RunEvent(RunEventKind.Landed, BlockKind.Air, EditRefusal.None, 0, 0, 0));
            }

            _wasGrounded = _player.Grounded;
        }

        private static int Approach(int value, int target, int step)
        {
            if (value < target) { return Math.Min(target, value + step); }
            if (value > target) { return Math.Max(target, value - step); }
            return value;
        }

        private static int Clamp(int value, int min, int max) =>
            value < min ? min : value > max ? max : value;
    }
}
