using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    public enum CellKind
    {
        Floor = 0,
        FullWall = 1,
        LowCover = 2,
    }

    public readonly struct MapCell : IEquatable<MapCell>
    {
        public MapCell(int column, int row)
        {
            Column = column;
            Row = row;
        }

        public int Column { get; }

        public int Row { get; }

        public Vec2i CenterXY => new((Column * Units.Tile) + (Units.Tile / 2), (Row * Units.Tile) + (Units.Tile / 2));

        public static bool operator ==(MapCell left, MapCell right) => left.Equals(right);

        public static bool operator !=(MapCell left, MapCell right) => !left.Equals(right);

        public bool Equals(MapCell other) => Column == other.Column && Row == other.Row;

        public override bool Equals(object? obj) => obj is MapCell other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Column, Row);
    }

    /// <summary>
    /// 16 × 16 マスの小アリーナ。フル壁（高さ 2.5m）と腰高カバー（高さ 1.1m）の 3D 遮蔽直方体を保持する。
    /// 水平移動には <see cref="ISolidGrid"/> を実装し、3D 射線・弾道には <see cref="ObstacleBoxes"/> を使う。
    /// </summary>
    public sealed class ArenaMap : ISolidGrid
    {
        public const int FullWallHeight = 640; // 2.50m

        public const int LowCoverHeight = 282; // 1.10m

        public const int EnemyCount = 3;

        private static readonly string[] _defaultLayout =
        {
            "################", // row 15 (North)
            "#..............#", // row 14
            "#..##..cc..##..#", // row 13
            "#..............#", // row 12
            "#....c....c....#", // row 11
            "#..#........#..#", // row 10
            "#..#..####..#..#", // row 9
            "#......cc......#", // row 8
            "#..c........c..#", // row 7
            "#..#..####..#..#", // row 6
            "#..#........#..#", // row 5
            "#....c....c....#", // row 4
            "#..............#", // row 3
            "#..##..cc..##..#", // row 2
            "#..............#", // row 1
            "################", // row 0 (South)
        };

        private readonly CellKind[] _cells;
        private readonly Box3i[] _obstacles;
        private readonly MapCell[] _enemySpawns;
        private readonly MapCell[][] _patrolRoutes;
        private readonly MapCell[] _walkableCells;

        private ArenaMap(
            int width,
            int height,
            CellKind[] cells,
            MapCell playerSpawn,
            int playerStartYaw,
            MapCell[] enemySpawns,
            MapCell[][] patrolRoutes)
        {
            Width = width;
            Height = height;
            _cells = cells;
            PlayerSpawn = playerSpawn;
            PlayerStartYaw = playerStartYaw;
            _enemySpawns = enemySpawns;
            _patrolRoutes = patrolRoutes;

            var obstacleList = new List<Box3i>();
            var walkableList = new List<MapCell>();
            for (var row = 0; row < height; row++)
            {
                for (var col = 0; col < width; col++)
                {
                    var kind = GetCell(col, row);
                    if (kind == CellKind.Floor)
                    {
                        walkableList.Add(new(col, row));
                    }
                    else
                    {
                        var h = kind == CellKind.FullWall ? FullWallHeight : LowCoverHeight;
                        var x0 = col * Units.Tile;
                        var y0 = row * Units.Tile;
                        obstacleList.Add(new(x0, y0, 0, x0 + Units.Tile, y0 + Units.Tile, h));
                    }
                }
            }

            _obstacles = obstacleList.ToArray();
            ObstacleBoxes = Array.AsReadOnly(_obstacles);
            _walkableCells = walkableList.ToArray();
            WalkableCells = Array.AsReadOnly(_walkableCells);
            EnemySpawns = Array.AsReadOnly(_enemySpawns);
            Fingerprint = ComputeFingerprint();
        }

        public int Width { get; }

        public int Height { get; }

        public MapCell PlayerSpawn { get; }

        public int PlayerStartYaw { get; }

        public IReadOnlyList<MapCell> EnemySpawns { get; }

        public IReadOnlyList<Box3i> ObstacleBoxes { get; }

        public IReadOnlyList<MapCell> WalkableCells { get; }

        public uint Fingerprint { get; }

        public static ArenaMap CreateDefault()
        {
            var height = _defaultLayout.Length;
            var width = _defaultLayout[0].Length;
            var cells = new CellKind[width * height];
            for (var i = 0; i < height; i++)
            {
                var row = height - 1 - i;
                var line = _defaultLayout[i];
                for (var col = 0; col < width; col++)
                {
                    cells[(row * width) + col] = line[col] switch
                    {
                        '#' => CellKind.FullWall,
                        'c' => CellKind.LowCover,
                        _ => CellKind.Floor,
                    };
                }
            }

            var playerSpawn = new MapCell(7, 1);
            var enemySpawns = new[]
            {
                new MapCell(2, 14),  // 左レーン
                new MapCell(8, 14),  // 中央レーン
                new MapCell(13, 14), // 右レーン
            };

            var patrolRoutes = new[]
            {
                new[] { new MapCell(2, 14), new MapCell(1, 10), new MapCell(4, 8), new MapCell(2, 12) },
                new[] { new MapCell(8, 14), new MapCell(6, 11), new MapCell(9, 11), new MapCell(7, 12) },
                new[] { new MapCell(13, 14), new MapCell(14, 10), new MapCell(11, 8), new MapCell(13, 12) },
            };

            var map = new ArenaMap(width, height, cells, playerSpawn, Trig.Up, enemySpawns, patrolRoutes);
            map.ValidateConnectivity();
            return map;
        }

        public bool InBounds(int column, int row) =>
            column >= 0 && column < Width && row >= 0 && row < Height;

        public CellKind GetCell(int column, int row)
        {
            if (!InBounds(column, row)) { return CellKind.FullWall; }
            return _cells[(row * Width) + column];
        }

        public int GetObstacleHeight(int column, int row) => GetCell(column, row) switch
        {
            CellKind.FullWall => FullWallHeight,
            CellKind.LowCover => LowCoverHeight,
            _ => 0,
        };

        public bool IsSolid(int column, int row) => GetCell(column, row) != CellKind.Floor;

        public static MapCell CellOf(Vec2i xy) => new(Units.FloorDiv(xy.X, Units.Tile), Units.FloorDiv(xy.Y, Units.Tile));

        public IReadOnlyList<MapCell> GetPatrolRoute(int enemyIndex) => Array.AsReadOnly(_patrolRoutes[enemyIndex]);

        public PathField BuildDistanceField(MapCell target) => PathField.Compute(this, target);

        private void ValidateConnectivity()
        {
            if (IsSolid(PlayerSpawn.Column, PlayerSpawn.Row))
            {
                throw new InvalidOperationException("プレイヤーの開始位置が遮蔽物に重なっています。");
            }

            var field = BuildDistanceField(PlayerSpawn);
            for (var i = 0; i < _enemySpawns.Length; i++)
            {
                var spawn = _enemySpawns[i];
                if (IsSolid(spawn.Column, spawn.Row) || !field.IsReachable(spawn))
                {
                    throw new InvalidOperationException($"敵 {i} の開始位置へ到達できません。");
                }

                var route = _patrolRoutes[i];
                for (var j = 0; j < route.Length; j++)
                {
                    if (IsSolid(route[j].Column, route[j].Row) || !field.IsReachable(route[j]))
                    {
                        throw new InvalidOperationException($"敵 {i} の巡回地点 {j} へ到達できません。");
                    }
                }
            }
        }

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(Width);
            hash.Mix(Height);
            for (var i = 0; i < _cells.Length; i++)
            {
                hash.Mix((int)_cells[i]);
            }

            hash.Mix(PlayerSpawn.Column);
            hash.Mix(PlayerSpawn.Row);
            hash.Mix(PlayerStartYaw);
            for (var i = 0; i < _enemySpawns.Length; i++)
            {
                hash.Mix(_enemySpawns[i].Column);
                hash.Mix(_enemySpawns[i].Row);
            }

            hash.Mix(_patrolRoutes.Length);
            for (var i = 0; i < _patrolRoutes.Length; i++)
            {
                var route = _patrolRoutes[i];
                hash.Mix(route.Length);
                for (var j = 0; j < route.Length; j++)
                {
                    hash.Mix(route[j].Column);
                    hash.Mix(route[j].Row);
                }
            }

            return hash.Value;
        }
    }

    /// <summary>4 近傍 BFS による格子距離場。敵 AI の移動・回り込み・遮蔽退避に使用する。</summary>
    public sealed class PathField
    {
        public const int Unreachable = int.MaxValue;

        private static readonly (int dc, int dr)[] _directions = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        private readonly int _width;
        private readonly int _height;
        private readonly int[] _distances;

        private PathField(int width, int height, int[] distances)
        {
            _width = width;
            _height = height;
            _distances = distances;
        }

        public static PathField Compute(ArenaMap map, MapCell target)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var width = map.Width;
            var height = map.Height;
            var dist = new int[width * height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = Unreachable; }

            if (!map.InBounds(target.Column, target.Row) || map.IsSolid(target.Column, target.Row))
            {
                return new(width, height, dist);
            }

            var queue = new Queue<MapCell>();
            dist[(target.Row * width) + target.Column] = 0;
            queue.Enqueue(target);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var nextDist = dist[(current.Row * width) + current.Column] + 1;
                for (var d = 0; d < _directions.Length; d++)
                {
                    var nc = current.Column + _directions[d].dc;
                    var nr = current.Row + _directions[d].dr;
                    if (!map.InBounds(nc, nr) || map.IsSolid(nc, nr)) { continue; }
                    var idx = (nr * width) + nc;
                    if (dist[idx] != Unreachable) { continue; }
                    dist[idx] = nextDist;
                    queue.Enqueue(new(nc, nr));
                }
            }

            return new(width, height, dist);
        }

        public int Distance(MapCell cell)
        {
            if (cell.Column < 0 || cell.Column >= _width || cell.Row < 0 || cell.Row >= _height) { return Unreachable; }
            return _distances[(cell.Row * _width) + cell.Column];
        }

        public bool IsReachable(MapCell cell) => Distance(cell) != Unreachable;

        /// <summary>現在セルから目的地へ近づく次の近傍セルを返す（到達不可または到着済みなら現在セル）。</summary>
        public MapCell NextStepFrom(MapCell from)
        {
            var bestDist = Distance(from);
            var best = from;
            if (bestDist == Unreachable || bestDist == 0) { return from; }

            for (var d = 0; d < _directions.Length; d++)
            {
                var candidate = new MapCell(from.Column + _directions[d].dc, from.Row + _directions[d].dr);
                var cd = Distance(candidate);
                if (cd < bestDist)
                {
                    bestDist = cd;
                    best = candidate;
                }
            }

            return best;
        }
    }
}
