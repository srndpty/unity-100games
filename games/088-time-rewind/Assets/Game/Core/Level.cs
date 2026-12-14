using System;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>地図の 1 マスの種類。</summary>
    public enum TileKind : byte
    {
        Empty,
        Solid,

        /// <summary>トゲ。マスの下半分に触れると倒れる。</summary>
        Spike,

        /// <summary>ゴールの扉。全ての緑のスイッチが押されていれば、重なるとクリア。</summary>
        Goal,

        /// <summary>崩れる床（時限物）。乗ってから一定 Tick で消える。</summary>
        Crumble,

        /// <summary>時限扉（時限物）。時限スイッチで一定 Tick だけ開く。</summary>
        Door,

        /// <summary>時限スイッチ（時限物）。マスの下 1/4 に重なると時限扉を開く。</summary>
        TimedSwitch,

        /// <summary>緑のスイッチ（時間免疫物）。マスの下 1/4 に重なると押され、巻き戻しても押されたまま。</summary>
        GreenSwitch,
    }

    public enum MoverKind
    {
        /// <summary>巡回する敵（時限物）。世界の時刻で位置が決まる。</summary>
        Walker,

        /// <summary>緑の動く足場（時間免疫物）。免疫の時刻で位置が決まる。上からだけ乗れる。</summary>
        Platform,
    }

    /// <summary>
    /// 決まった区間を往復する物。位置は時計の値だけで決まる（状態を持たない）。
    /// 時刻 t の位置は、<c>(t + Phase) mod Period</c> を三角波にした割合で始点と終点の間を補間した整数。
    /// </summary>
    public sealed class Mover
    {
        public const int WalkerWidth = 14 * Units.Pixel;
        public const int WalkerHeight = 12 * Units.Pixel;
        public const int PlatformHeight = 4 * Units.Pixel;

        public Mover(MoverKind kind, char letter, Box start, Box end, int period, int phase)
        {
            Kind = kind;
            Letter = letter;
            Start = start;
            End = end;
            Period = period;
            Phase = phase;
        }

        public MoverKind Kind { get; }
        public char Letter { get; }

        /// <summary>割合 0 の位置。</summary>
        public Box Start { get; }

        /// <summary>割合 1（半周期）の位置。</summary>
        public Box End { get; }

        /// <summary>1 往復の Tick 数（偶数）。</summary>
        public int Period { get; }

        /// <summary>時刻 0 での周期の中の位置。</summary>
        public int Phase { get; }

        public Box At(long time)
        {
            var phase = (int)(((time + Phase) % Period + Period) % Period);
            var half = Period / 2;
            var f = phase <= half ? phase : Period - phase;
            var x = Start.X + (int)((long)(End.X - Start.X) * f / half);
            var y = Start.Y + (int)((long)(End.Y - Start.Y) * f / half);
            return Start.At(x, y);
        }
    }

    /// <summary>1 問。地図は行 0 が最下段。左右の外は壁、下の外は落下。</summary>
    public sealed class Level
    {
        private readonly TileKind[] _tiles;
        private readonly int[] _index;

        internal Level(int index, string name, string hint, int width, int height, TileKind[] tiles, Box start, Mover[] walkers, Mover[] platforms)
        {
            Index = index;
            Name = name;
            Hint = hint;
            Width = width;
            Height = height;
            _tiles = tiles;
            StartBox = start;
            Walkers = Array.AsReadOnly(walkers);
            Platforms = Array.AsReadOnly(platforms);

            // 崩れる床と緑のスイッチは、読む順（下の行から、左から）に番号を振って状態の配列の添字にする。
            _index = new int[tiles.Length];
            int crumbles = 0, greens = 0;
            for (var i = 0; i < tiles.Length; i++)
            {
                _index[i] = tiles[i] switch
                {
                    TileKind.Crumble => crumbles++,
                    TileKind.GreenSwitch => greens++,
                    _ => -1,
                };
            }

            CrumbleCount = crumbles;
            GreenCount = greens;
            Fingerprint = ComputeFingerprint();
        }

        /// <summary>
        /// 動きを決める内容（大きさ・全てのマス・開始の箱・敵と足場の経路と周期）の指紋。名前と案内は含まない。
        /// ログが同じ問題のものかを確かめ、状態のハッシュにも混ぜる。
        /// </summary>
        public uint Fingerprint { get; }

        /// <summary>0 から数えた問題の番号。</summary>
        public int Index { get; }
        public string Name { get; }
        public string Hint { get; }
        public int Width { get; }
        public int Height { get; }

        /// <summary>自機の始めの箱。</summary>
        public Box StartBox { get; }

        public ReadOnlyCollection<Mover> Walkers { get; }
        public ReadOnlyCollection<Mover> Platforms { get; }

        public int CrumbleCount { get; }
        public int GreenCount { get; }

        public bool InRange(int column, int row) => column >= 0 && column < Width && row >= 0 && row < Height;

        /// <summary>マスの種類。範囲外は空き（左右の外の壁は <see cref="Terrain"/> が決める）。</summary>
        public TileKind TileAt(int column, int row) => InRange(column, row) ? _tiles[(row * Width) + column] : TileKind.Empty;

        /// <summary>崩れる床・緑のスイッチの番号。それ以外は -1。</summary>
        public int IndexAt(int column, int row) => InRange(column, row) ? _index[(row * Width) + column] : -1;

        public static Box TileBox(int column, int row) => new(column * Units.Tile, row * Units.Tile, Units.Tile, Units.Tile);

        /// <summary>トゲの当たり（マスの下半分）。</summary>
        public static Box SpikeBox(int column, int row) => new(column * Units.Tile, row * Units.Tile, Units.Tile, Units.Tile / 2);

        /// <summary>スイッチの当たり（マスの下 1/4）。</summary>
        public static Box PlateBox(int column, int row) => new(column * Units.Tile, row * Units.Tile, Units.Tile, Units.Tile / 4);

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(Width);
            hash.Mix(Height);
            foreach (var tile in _tiles) { hash.Mix((int)tile); }
            Mix(ref hash, StartBox);
            foreach (var mover in Walkers) { Mix(ref hash, mover); }
            hash.Mix(-1);
            foreach (var mover in Platforms) { Mix(ref hash, mover); }
            return hash.Value;
        }

        private static void Mix(ref StateHash hash, Mover mover)
        {
            hash.Mix((int)mover.Kind);
            hash.Mix(mover.Letter);
            Mix(ref hash, mover.Start);
            Mix(ref hash, mover.End);
            hash.Mix(mover.Period);
            hash.Mix(mover.Phase);
        }

        private static void Mix(ref StateHash hash, Box box)
        {
            hash.Mix(box.X);
            hash.Mix(box.Y);
            hash.Mix(box.Width);
            hash.Mix(box.Height);
        }
    }
}
