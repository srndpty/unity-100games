using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>生成・消費の記録。総量保存のテストはこの記録と照合する。</summary>
    public sealed class ReactionLedger
    {
        private readonly long[] _created = new long[6];
        private readonly long[] _consumed = new long[6];

        public long Created(Material material) => _created[(int)material];

        public long Consumed(Material material) => _consumed[(int)material];

        internal void Record(Material before, Material after)
        {
            if (before == after)
            {
                return;
            }

            if (before != Material.Air)
            {
                _consumed[(int)before]++;
            }

            if (after != Material.Air)
            {
                _created[(int)after]++;
            }
        }

        internal ReactionLedger Clone()
        {
            var clone = new ReactionLedger();
            Array.Copy(_created, clone._created, 6);
            Array.Copy(_consumed, clone._consumed, 6);
            return clone;
        }
    }

    /// <summary>
    /// セルオートマトンの世界。座標は x 右・y 上（Unity と同じ向き）で、y=0 が底。
    /// 更新順の制御が中心課題：
    /// - 1 Tick に各セルは最大 1 回だけ更新する（更新済み印）。
    /// - 走査は下の行から上へ、横方向は Tick ごとに左右を交互にして偏りを消す。
    /// - 乱択は (シード, Tick, x, y, 用途) のハッシュから引くので走査順に依らない。
    /// </summary>
    public sealed class SandWorld
    {
        public const int Width = 256;
        public const int Height = 144;
        public const int CellCount = Width * Height;

        private readonly byte[] _cells = new byte[CellCount];
        private readonly short[] _life = new short[CellCount];
        private readonly int[] _stamp = new int[CellCount];
        private int _stampTick;

        public SandWorld(SandConfig config, int seed)
        {
            config.Validate();
            _config = config.Copy();
            Seed = seed;
            Ledger = new ReactionLedger();
        }

        private readonly SandConfig _config;

        /// <summary>検証済みの設定の複製。内部は <c>_config</c> を読み、外から書き換えられない。</summary>
        public SandConfig Config => _config.Copy();

        public int Seed { get; }

        public long Tick { get; private set; }

        public ReactionLedger Ledger { get; private set; }

        /// <summary>編集（ブラシ）で変わったセル数。反応の生成・消費とは分けて数える。</summary>
        public long EditedCells { get; private set; }

        /// <summary>燃え移って火になった木の累計。</summary>
        public long BurnedWood { get; private set; }

        public static bool Contains(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

        public Material At(int x, int y) =>
            Contains(x, y) ? (Material)_cells[Index(x, y)] : Material.Stone;

        public int LifeAt(int x, int y) => Contains(x, y) ? _life[Index(x, y)] : 0;

        public int CountOf(Material material)
        {
            var count = 0;
            foreach (var cell in _cells)
            {
                if (cell == (byte)material)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>砂が積み上がった最大の高さ（列ごとの砂の最上段＋1）。</summary>
        /// <summary>
        /// 砂山の高さ。各列で床（y = 0）から空気をはさまずに続く部分のうち、
        /// 止まっている（真下にも斜め下にも落ちられない）一番上の砂の y + 1。
        /// 落下中の砂・途切れずに流れ落ちる砂の柱は数えない。
        /// </summary>
        public int SandPileHeight()
        {
            var best = 0;
            for (var x = 0; x < Width; x++)
            {
                for (var y = 0; y < Height; y++)
                {
                    var cell = _cells[Index(x, y)];
                    if (cell == (byte)Material.Air)
                    {
                        break;
                    }

                    if (cell == (byte)Material.Sand && y + 1 > best && SandRests(x, y))
                    {
                        best = y + 1;
                    }
                }
            }

            return best;
        }

        /// <summary>ブラシで円形に塗る。変わったセル数を返す。範囲外は無視する。</summary>
        public int Paint(int centerX, int centerY, int radius, Material material)
        {
            if (radius < 0 || radius > 32)
            {
                throw new ArgumentOutOfRangeException(nameof(radius));
            }

            var changed = 0;
            for (var y = centerY - radius; y <= centerY + radius; y++)
            {
                for (var x = centerX - radius; x <= centerX + radius; x++)
                {
                    var dx = x - centerX;
                    var dy = y - centerY;
                    if (!Contains(x, y) || (dx * dx) + (dy * dy) > radius * radius)
                    {
                        continue;
                    }

                    var index = Index(x, y);
                    if (_cells[index] == (byte)material)
                    {
                        continue;
                    }

                    _cells[index] = (byte)material;
                    _life[index] = material == Material.Fire ? (short)FireLife(x, y) : (short)0;
                    changed++;
                }
            }

            EditedCells += changed;
            return changed;
        }

        /// <summary>生成時の初期配置（編集として数えない）。</summary>
        internal void SetGenerated(int x, int y, Material material)
        {
            var index = Index(x, y);
            _cells[index] = (byte)material;
            _life[index] = material == Material.Fire ? (short)FireLife(x, y) : (short)0;
        }

        public void Step()
        {
            Tick++;
            _stampTick++;
            var leftToRight = (Tick & 1) == 0;
            for (var y = 0; y < Height; y++)
            {
                if (leftToRight)
                {
                    for (var x = 0; x < Width; x++)
                    {
                        UpdateCell(x, y);
                    }
                }
                else
                {
                    for (var x = Width - 1; x >= 0; x--)
                    {
                        UpdateCell(x, y);
                    }
                }
            }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Seed);
            hash.Mix(Tick);
            hash.Mix(BurnedWood);
            for (var i = 0; i < CellCount; i++)
            {
                hash.Mix(_cells[i] | (_life[i] << 8));
            }

            return hash.Value;
        }

        public SandWorld Clone()
        {
            var clone = new SandWorld(_config, Seed)
            {
                Tick = Tick,
                EditedCells = EditedCells,
                BurnedWood = BurnedWood,
                Ledger = Ledger.Clone(),
                _stampTick = _stampTick,
            };
            Array.Copy(_cells, clone._cells, CellCount);
            Array.Copy(_life, clone._life, CellCount);
            Array.Copy(_stamp, clone._stamp, CellCount);
            return clone;
        }

        /// <summary>保存からの復元。検証は呼び出し側（App の符号化）で行う。</summary>
        public static SandWorld Restore(
            SandConfig config, int seed, long tick, byte[] cells, short[] life,
            long editedCells, long burnedWood)
        {
            if (cells.Length != CellCount || life.Length != CellCount)
            {
                throw new ArgumentException("セルの数が合いません。");
            }

            var world = new SandWorld(config, seed)
            {
                Tick = tick,
                EditedCells = editedCells,
                BurnedWood = burnedWood,
            };
            Array.Copy(cells, world._cells, CellCount);
            Array.Copy(life, world._life, CellCount);
            return world;
        }

        public byte[] CopyCells() => (byte[])_cells.Clone();

        public short[] CopyLife() => (short[])_life.Clone();

        private static int Index(int x, int y) => x + (Width * y);

        private int FireLife(int x, int y)
        {
            var span = _config.FireLifeMax - _config.FireLifeMin + 1;
            return _config.FireLifeMin + (int)(Hash01(x, y, 7) % (uint)span);
        }

        /// <summary>(シード, Tick, x, y, 用途) のハッシュ。走査順に依らない乱択。</summary>
        private uint Hash01(int x, int y, int salt)
        {
            unchecked
            {
                var h = (uint)Seed * 2654435761u;
                h ^= (uint)Tick * 2246822519u;
                h ^= (uint)x * 3266489917u;
                h ^= (uint)y * 668265263u;
                h ^= (uint)salt * 374761393u;
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return h;
            }
        }

        private bool Chance(int x, int y, int salt, int permille) =>
            permille >= 1000 || Hash01(x, y, salt) % 1000 < (uint)permille;

        private void UpdateCell(int x, int y)
        {
            var index = Index(x, y);
            if (_stamp[index] == _stampTick)
            {
                return;
            }

            _stamp[index] = _stampTick;
            var material = (Material)_cells[index];
            switch (material)
            {
                case Material.Sand:
                    UpdateSand(x, y);
                    break;
                case Material.Water:
                    UpdateWater(x, y);
                    break;
                case Material.Fire:
                    UpdateFire(x, y);
                    break;
            }
        }

        private void UpdateSand(int x, int y)
        {
            if (TryFall(x, y, 0))
            {
                return;
            }

            var first = Chance(x, y, 1, 500) ? 1 : -1;
            if (!TryFall(x, y, first))
            {
                TryFall(x, y, -first);
            }
        }

        /// <summary>砂の移動規則（<see cref="TryFall"/>）で、どこにも落ちられないか。</summary>
        private bool SandRests(int x, int y) =>
            !CanFallInto(x, y - 1) && !CanFallInto(x - 1, y - 1) && !CanFallInto(x + 1, y - 1);

        private bool CanFallInto(int x, int y)
        {
            if (!Contains(x, y))
            {
                return false;
            }

            var target = At(x, y);
            return !Materials.IsSolid(target) && target != Material.Sand;
        }

        private bool TryFall(int x, int y, int dx)
        {
            var nx = x + dx;
            var ny = y - 1;
            if (!CanFallInto(nx, ny))
            {
                return false;
            }

            // 空気・水・火より重いので入れ替わる（砂が沈む）。
            Swap(x, y, nx, ny);
            return true;
        }

        private void UpdateWater(int x, int y)
        {
            if (TryFlowDown(x, y, 0))
            {
                return;
            }

            var first = Chance(x, y, 2, 500) ? 1 : -1;
            if (TryFlowDown(x, y, first) || TryFlowDown(x, y, -first))
            {
                return;
            }

            // 横へ分散する。WaterDispersion は最大の距離で、壁に当たったら手前の空きまで進む。
            // 途中で落ちられる場所があればそこで止まる。
            var dir = Chance(x, y, 3, 500) ? 1 : -1;
            var destination = x;
            for (var step = 1; step <= _config.WaterDispersion; step++)
            {
                var nx = x + (dir * step);
                if (!Contains(nx, y) || At(nx, y) != Material.Air)
                {
                    break;
                }

                destination = nx;
                if (Contains(nx, y - 1) && At(nx, y - 1) == Material.Air)
                {
                    break;
                }
            }

            if (destination != x)
            {
                Swap(x, y, destination, y);
            }
        }

        private bool TryFlowDown(int x, int y, int dx)
        {
            var nx = x + dx;
            var ny = y - 1;
            if (!Contains(nx, ny))
            {
                return false;
            }

            var target = At(nx, ny);
            if (target != Material.Air && target != Material.Fire)
            {
                return false;
            }

            Swap(x, y, nx, ny);
            return true;
        }

        private void UpdateFire(int x, int y)
        {
            var index = Index(x, y);
            if (TryReact(x, y))
            {
                // 火と水では火が消える。燃え移ったときは元の火も寿命を使い、その Tick は動かない。
                if (At(x, y) == Material.Fire)
                {
                    BurnDown(index, x, y);
                }

                return;
            }

            if (BurnDown(index, x, y))
            {
                return;
            }

            if (_life[index] > _config.FireLifeMax)
            {
                // 木が燃えている火はその場にとどまる（立ち上るのは自由な火だけ）。
                return;
            }

            // 上へ立ち上る。横へ揺れる。
            var first = Chance(x, y, 6, 500) ? 1 : -1;
            if (TryRise(x, y, 0) || TryRise(x, y, first) || TryRise(x, y, -first))
            {
                return;
            }

            var side = x + first;
            if (Contains(side, y) && At(side, y) == Material.Air && Chance(x, y, 8, 300))
            {
                Swap(x, y, side, y);
            }
        }

        /// <summary>寿命を 1 減らし、尽きたら空気にする。尽きたら true。</summary>
        private bool BurnDown(int index, int x, int y)
        {
            _life[index]--;
            if (_life[index] > 0)
            {
                return false;
            }

            SetCell(x, y, Material.Air, 0);
            return true;
        }

        /// <summary>隣との反応を 1 つだけ起こす。隣の走査順はハッシュで回して偏りを消す。</summary>
        private bool TryReact(int x, int y)
        {
            var start = (int)(Hash01(x, y, 4) % 4);
            for (var i = 0; i < 4; i++)
            {
                var dir = (start + i) % 4;
                var nx = x + (dir == 0 ? 1 : dir == 1 ? -1 : 0);
                var ny = y + (dir == 2 ? 1 : dir == 3 ? -1 : 0);
                if (!Contains(nx, ny))
                {
                    continue;
                }

                var neighbor = At(nx, ny);
                if (!ReactionTable.TryFind(Material.Fire, neighbor, out var reaction, out _))
                {
                    continue;
                }

                if (!Chance(x, y, 5 + dir, reaction.ChancePermille))
                {
                    continue;
                }

                ApplyReaction(x, y, nx, ny, reaction);
                return true;
            }

            return false;
        }

        private bool TryRise(int x, int y, int dx)
        {
            var nx = x + dx;
            var ny = y + 1;
            if (!Contains(nx, ny) || At(nx, ny) != Material.Air)
            {
                return false;
            }

            Swap(x, y, nx, ny);
            return true;
        }

        private void ApplyReaction(int x, int y, int nx, int ny, Reaction reaction)
        {
            // 反応表は A=火 の行だけを持つ。火のセルが A、隣が B。
            var neighborBefore = At(nx, ny);
            SetCell(x, y, reaction.AfterA, reaction.AfterA == Material.Fire ? _life[Index(x, y)] : (short)0);
            var life = reaction.AfterB == Material.Fire ? (short)_config.WoodBurnLife : (short)0;
            SetCell(nx, ny, reaction.AfterB, life);
            if (neighborBefore == Material.Wood && reaction.AfterB == Material.Fire)
            {
                BurnedWood++;
            }

            _stamp[Index(nx, ny)] = _stampTick;
        }

        private void SetCell(int x, int y, Material material, short life)
        {
            var index = Index(x, y);
            Ledger.Record((Material)_cells[index], material);
            _cells[index] = (byte)material;
            _life[index] = life;
        }

        private void Swap(int x, int y, int nx, int ny)
        {
            var a = Index(x, y);
            var b = Index(nx, ny);
            (_cells[a], _cells[b]) = (_cells[b], _cells[a]);
            (_life[a], _life[b]) = (_life[b], _life[a]);
            _stamp[a] = _stampTick;
            _stamp[b] = _stampTick;
        }
    }
}
