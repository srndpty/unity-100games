using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>盤面およびアクチュエータが扱うアイテム種別。</summary>
    public enum ItemKind
    {
        None = 0,
        Raw = 1,
        Refined = 2,
        Part = 3,
        Core = 4,
        Unit = 5,
        Blue = 6,
        Amber = 7,
    }

    /// <summary>グリッド上の設備種別。</summary>
    public enum TileKind
    {
        Floor = 0,
        Wall = 1,
        Input = 2,
        Processor = 3,
        Combiner = 4,
        Output = 5,
    }

    /// <summary>命令列 DSL の命令種別。</summary>
    public enum OpCode
    {
        Up = 0,
        Down = 1,
        Left = 2,
        Right = 3,
        Grab = 4,
        Drop = 5,
        Wait = 6,
        Sync = 7,
    }

    /// <summary>シミュレーション失敗・停止の理由。</summary>
    public enum FailureKind
    {
        None = 0,
        ParseError = 1,
        OutOfBounds = 2,
        WallCollision = 3,
        CellConflict = 4,
        SwapConflict = 5,
        AlreadyHolding = 6,
        NothingToGrab = 7,
        NotHolding = 8,
        CellOccupied = 9,
        WrongOutput = 10,
        StepLimitExceeded = 11,
    }

    /// <summary>1 マスの設備定義。</summary>
    public readonly struct TileCell
    {
        private TileCell(
            TileKind kind,
            ItemKind supplyItem,
            ItemKind expectedItem,
            int requiredCount,
            ItemKind processInput,
            ItemKind processOutput,
            ItemKind combineA,
            ItemKind combineB,
            ItemKind combineOutput)
        {
            Kind = kind;
            SupplyItem = supplyItem;
            ExpectedItem = expectedItem;
            RequiredCount = requiredCount;
            ProcessInput = processInput;
            ProcessOutput = processOutput;
            CombineA = combineA;
            CombineB = combineB;
            CombineOutput = combineOutput;
        }

        public TileKind Kind { get; }
        public ItemKind SupplyItem { get; }
        public ItemKind ExpectedItem { get; }
        public int RequiredCount { get; }
        public ItemKind ProcessInput { get; }
        public ItemKind ProcessOutput { get; }
        public ItemKind CombineA { get; }
        public ItemKind CombineB { get; }
        public ItemKind CombineOutput { get; }

        public static TileCell Floor() => new(TileKind.Floor, ItemKind.None, ItemKind.None, 0, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None);

        public static TileCell Wall() => new(TileKind.Wall, ItemKind.None, ItemKind.None, 0, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None);

        public static TileCell Input(ItemKind supply) =>
            new(TileKind.Input, supply, ItemKind.None, 0, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None);

        public static TileCell Processor(ItemKind input, ItemKind output) =>
            new(TileKind.Processor, ItemKind.None, ItemKind.None, 0, input, output, ItemKind.None, ItemKind.None, ItemKind.None);

        public static TileCell Combiner(ItemKind a, ItemKind b, ItemKind output) =>
            new(TileKind.Combiner, ItemKind.None, ItemKind.None, 0, ItemKind.None, ItemKind.None, a, b, output);

        public static TileCell Output(ItemKind expected, int requiredCount) =>
            new(TileKind.Output, ItemKind.None, expected, requiredCount, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None, ItemKind.None);

        public bool TryCombine(ItemKind existing, ItemKind incoming, out ItemKind result)
        {
            if (Kind == TileKind.Combiner &&
                ((existing == CombineA && incoming == CombineB) || (existing == CombineB && incoming == CombineA)))
            {
                result = CombineOutput;
                return true;
            }

            result = ItemKind.None;
            return false;
        }

        public void MixHash(ref StateHash hash)
        {
            hash.Mix((int)Kind);
            hash.Mix((int)SupplyItem);
            hash.Mix((int)ExpectedItem);
            hash.Mix(RequiredCount);
            hash.Mix((int)ProcessInput);
            hash.Mix((int)ProcessOutput);
            hash.Mix((int)CombineA);
            hash.Mix((int)CombineB);
            hash.Mix((int)CombineOutput);
        }
    }

    /// <summary>アクチュエータの初期配置。</summary>
    public readonly struct ActuatorStart
    {
        public ActuatorStart(int id, string name, Vec2i pos)
        {
            Id = id;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Pos = pos;
        }

        public int Id { get; }
        public string Name { get; }
        public Vec2i Pos { get; }
    }

    /// <summary>1 問の不変仕様。</summary>
    public sealed class PuzzleSpec
    {
        private readonly TileCell[] _tiles;
        private readonly ActuatorStart[] _actuators;
        private readonly string[] _referenceSources;
        private readonly string[] _hints;
        private readonly Vec2i[] _outputPositions;
        private readonly ReadOnlyCollection<TileCell> _tilesView;
        private readonly ReadOnlyCollection<ActuatorStart> _actuatorsView;
        private readonly ReadOnlyCollection<string> _referenceSourcesView;
        private readonly ReadOnlyCollection<string> _hintsView;
        private readonly ReadOnlyCollection<Vec2i> _outputPositionsView;

        public PuzzleSpec(
            int index,
            string code,
            string title,
            string description,
            int width,
            int height,
            TileCell[] tiles,
            ActuatorStart[] actuators,
            int parCycles,
            int parOps,
            string[] referenceSources,
            string[] hints)
        {
            if (width <= 0 || height <= 0) { throw new ArgumentOutOfRangeException(nameof(width)); }
            if (tiles == null || tiles.Length != width * height) { throw new ArgumentException("タイル数が盤面サイズと一致しません。", nameof(tiles)); }
            if (actuators == null || actuators.Length == 0) { throw new ArgumentException("アクチュエータが 1 台以上必要です。", nameof(actuators)); }
            if (referenceSources == null || referenceSources.Length != actuators.Length) { throw new ArgumentException("参照解の数がアクチュエータ数と一致しません。", nameof(referenceSources)); }
            if (hints == null || hints.Length == 0) { throw new ArgumentException("ヒントが 1 件以上必要です。", nameof(hints)); }

            Index = index;
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Width = width;
            Height = height;
            _tiles = (TileCell[])tiles.Clone();
            _actuators = (ActuatorStart[])actuators.Clone();
            ParCycles = parCycles;
            ParOps = parOps;
            _referenceSources = (string[])referenceSources.Clone();
            _hints = (string[])hints.Clone();

            var outputs = new List<Vec2i>();
            int totalReq = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var cell = _tiles[(y * width) + x];
                    if (cell.Kind == TileKind.Output)
                    {
                        outputs.Add(new Vec2i(x, y));
                        totalReq += cell.RequiredCount;
                    }
                }
            }

            _outputPositions = outputs.ToArray();
            _tilesView = Array.AsReadOnly(_tiles);
            _actuatorsView = Array.AsReadOnly(_actuators);
            _referenceSourcesView = Array.AsReadOnly(_referenceSources);
            _hintsView = Array.AsReadOnly(_hints);
            _outputPositionsView = Array.AsReadOnly(_outputPositions);
            TotalRequiredDeliveries = totalReq;
        }

        public int Index { get; }
        public string Code { get; }
        public string Title { get; }
        public string Description { get; }
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<TileCell> Tiles => _tilesView;
        public IReadOnlyList<ActuatorStart> Actuators => _actuatorsView;
        public int ParCycles { get; }
        public int ParOps { get; }
        public IReadOnlyList<string> ReferenceSources => _referenceSourcesView;
        public IReadOnlyList<string> Hints => _hintsView;
        public IReadOnlyList<Vec2i> OutputPositions => _outputPositionsView;
        public int TotalRequiredDeliveries { get; }

        public bool InBounds(Vec2i pos) => pos.X >= 0 && pos.X < Width && pos.Y >= 0 && pos.Y < Height;

        public int CellIndex(Vec2i pos) => (pos.Y * Width) + pos.X;

        public TileCell TileAt(int x, int y) => _tiles[(y * Width) + x];

        public TileCell TileAt(Vec2i pos) => _tiles[(pos.Y * Width) + pos.X];

        public int OutputIndexAt(Vec2i pos)
        {
            for (int i = 0; i < _outputPositions.Length; i++)
            {
                if (_outputPositions[i] == pos) { return i; }
            }

            return -1;
        }

        public void MixHash(ref StateHash hash)
        {
            hash.Mix(Index);
            hash.Mix(Width);
            hash.Mix(Height);
            hash.Mix(ParCycles);
            hash.Mix(ParOps);
            for (int i = 0; i < _tiles.Length; i++)
            {
                _tiles[i].MixHash(ref hash);
            }

            hash.Mix(_actuators.Length);
            for (int i = 0; i < _actuators.Length; i++)
            {
                hash.Mix(_actuators[i].Id);
                hash.Mix(_actuators[i].Pos.X);
                hash.Mix(_actuators[i].Pos.Y);
            }
        }
    }
}
