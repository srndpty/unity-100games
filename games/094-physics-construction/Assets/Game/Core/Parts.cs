using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>部品 8 種。</summary>
    public enum Part
    {
        Empty = 0,
        Core = 1,
        Wood = 2,
        Iron = 3,
        Wheel = 4,
        Spring = 5,
        Balloon = 6,
        Weight = 7,
        Propeller = 8,
    }

    public static class Parts
    {
        public const int KindCount = 8;

        public static string Name(Part part) => part switch
        {
            Part.Core => "コア",
            Part.Wood => "木材",
            Part.Iron => "鉄材",
            Part.Wheel => "車輪",
            Part.Spring => "バネ",
            Part.Balloon => "風船",
            Part.Weight => "おもり",
            Part.Propeller => "プロペラ",
            _ => "なし",
        };

        /// <summary>予算コスト。</summary>
        public static int Cost(Part part) => part switch
        {
            Part.Core => 0,
            Part.Wood => 1,
            Part.Iron => 2,
            Part.Wheel => 3,
            Part.Spring => 2,
            Part.Balloon => 3,
            Part.Weight => 2,
            Part.Propeller => 4,
            _ => 0,
        };

        /// <summary>質量（相対値）。</summary>
        public static int Mass(Part part) => part switch
        {
            Part.Core => 4,
            Part.Wood => 1,
            Part.Iron => 3,
            Part.Wheel => 2,
            Part.Spring => 1,
            Part.Balloon => 1,
            Part.Weight => 6,
            Part.Propeller => 2,
            _ => 1,
        };
    }

    /// <summary>規則の数値。</summary>
    [Serializable]
    public sealed class ContraptionConfig
    {
        public int ChallengeCount = 3;
        public int TimeLimitTicks = 3600;

        /// <summary>重力加速度（固定小数点/秒²。4096 = 1m）。</summary>
        public int Gravity = 40140;

        /// <summary>車輪モーターの加速度（固定小数点/秒²）。</summary>
        public int MotorAccel = 160000;

        /// <summary>風船 1 個の浮力加速度（自分の質量あたり）。</summary>
        public int BalloonLift = 90000;

        /// <summary>プロペラ 1 個の推力加速度（自分の質量あたり）。</summary>
        public int PropellerThrust = 120000;

        public ContraptionConfig Copy() => (ContraptionConfig)MemberwiseClone();

        public void Validate()
        {
            // 課題の地形・予算・見本は 3 つ分だけ作ってある。
            Check(ChallengeCount == Challenges.Count, nameof(ChallengeCount));
            Check(TimeLimitTicks is >= 600 and <= 36000, nameof(TimeLimitTicks));
            Check(Gravity is >= 4096 and <= 200000, nameof(Gravity));
            Check(MotorAccel is >= 0 and <= 200000, nameof(MotorAccel));
            Check(BalloonLift is >= 0 and <= 400000, nameof(BalloonLift));
            Check(PropellerThrust is >= 0 and <= 400000, nameof(PropellerThrust));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(ChallengeCount);
            hash.Mix(TimeLimitTicks);
            hash.Mix(Gravity);
            hash.Mix(MotorAccel);
            hash.Mix(BalloonLift);
            hash.Mix(PropellerThrust);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    /// <summary>
    /// 編集グリッド上の機械。隣り合う部品同士が接続グラフの辺になる。
    /// コアに接続されていない部品を検出できる。
    /// </summary>
    public sealed class Machine
    {
        public const int Width = 16;
        public const int Height = 12;

        private readonly Part[] _cells = new Part[Width * Height];

        public Part At(int x, int y) =>
            x < 0 || y < 0 || x >= Width || y >= Height ? Part.Empty : _cells[x + (Width * y)];

        public bool HasCore => CorePosition().X >= 0;

        public (int X, int Y) CorePosition()
        {
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (_cells[x + (Width * y)] == Part.Core)
                    {
                        return (x, y);
                    }
                }
            }

            return (-1, -1);
        }

        public int TotalCost()
        {
            var total = 0;
            foreach (var part in _cells)
            {
                total += Parts.Cost(part);
            }

            return total;
        }

        public int PartCount()
        {
            var count = 0;
            foreach (var part in _cells)
            {
                if (part != Part.Empty)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>部品を置く。コアは 1 つだけ（置くと前のコアは消える）。</summary>
        public bool Place(int x, int y, Part part)
        {
            // 保存（FromBytes）が受け付ける部品だけを置ける。enum は定義外の値も取れる。
            if (x < 0 || y < 0 || x >= Width || y >= Height ||
                (int)part < 1 || (int)part > Parts.KindCount)
            {
                return false;
            }

            if (part == Part.Core)
            {
                var (coreX, coreY) = CorePosition();
                if (coreX >= 0)
                {
                    _cells[coreX + (Width * coreY)] = Part.Empty;
                }
            }

            _cells[x + (Width * y)] = part;
            return true;
        }

        public bool Erase(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height ||
                _cells[x + (Width * y)] == Part.Empty)
            {
                return false;
            }

            _cells[x + (Width * y)] = Part.Empty;
            return true;
        }

        /// <summary>接続グラフの辺（右と上の隣接だけを数える）。</summary>
        public List<((int X, int Y) A, (int X, int Y) B)> Edges()
        {
            var edges = new List<((int, int), (int, int))>();
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (At(x, y) == Part.Empty)
                    {
                        continue;
                    }

                    if (At(x + 1, y) != Part.Empty)
                    {
                        edges.Add(((x, y), (x + 1, y)));
                    }

                    if (At(x, y + 1) != Part.Empty)
                    {
                        edges.Add(((x, y), (x, y + 1)));
                    }
                }
            }

            return edges;
        }

        /// <summary>コアから接続をたどれる部品の集合。</summary>
        public HashSet<(int X, int Y)> ConnectedToCore()
        {
            var connected = new HashSet<(int, int)>();
            var core = CorePosition();
            if (core.X < 0)
            {
                return connected;
            }

            var queue = new Queue<(int X, int Y)>();
            connected.Add(core);
            queue.Enqueue(core);
            var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
            while (queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                foreach (var (dx, dy) in dirs)
                {
                    var next = (x + dx, y + dy);
                    if (At(next.Item1, next.Item2) != Part.Empty && connected.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return connected;
        }

        /// <summary>コアに接続されていない部品（実行するとただ落ちる）。</summary>
        public List<(int X, int Y)> Unconnected()
        {
            var connected = ConnectedToCore();
            var result = new List<(int, int)>();
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (At(x, y) != Part.Empty && !connected.Contains((x, y)))
                    {
                        result.Add((x, y));
                    }
                }
            }

            return result;
        }

        public Machine Clone()
        {
            var clone = new Machine();
            Array.Copy(_cells, clone._cells, _cells.Length);
            return clone;
        }

        public byte[] ToBytes()
        {
            var bytes = new byte[_cells.Length];
            for (var i = 0; i < _cells.Length; i++)
            {
                bytes[i] = (byte)_cells[i];
            }

            return bytes;
        }

        public static Machine FromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length != Width * Height)
            {
                throw new ArgumentException("機械の大きさが合いません。", nameof(bytes));
            }

            var machine = new Machine();
            var cores = 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] > Parts.KindCount)
                {
                    throw new ArgumentException("知らない部品です。", nameof(bytes));
                }

                machine._cells[i] = (Part)bytes[i];
                if (machine._cells[i] == Part.Core)
                {
                    cores++;
                }
            }

            if (cores > 1)
            {
                throw new ArgumentException("コアが多すぎます。", nameof(bytes));
            }

            return machine;
        }
    }
}
