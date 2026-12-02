#nullable enable
using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// タイル帳（<see cref="KuroganeAtlas"/>）の四角形を 1 つの Mesh でまとめて描く層。容量ぶんの頂点を最初に用意し、使わない四角形は大きさ 0 にする
    /// （<c>SetVertices</c> に配列をそのまま渡す、027）。bounds は地図の全体に 1 度だけ置く（040）。毎フレーム割り当てない。
    /// Sprites/Default のマテリアルを MeshRenderer で使うので、<c>_RendererColor</c> と <c>_Flip</c> を明示的に渡す（030）。
    /// 作った Mesh は <see cref="OnDestroy"/> で破棄する。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class QuadLayer : MonoBehaviour
    {
        [SerializeField] private int _capacity = 16;

        private Mesh? _mesh;
        private Vector3[] _vertices = Array.Empty<Vector3>();
        private Vector2[] _uvs = Array.Empty<Vector2>();
        private Color32[] _colors = Array.Empty<Color32>();
        private int _count;
        private int _used;

        /// <summary>描ける四角形の数。</summary>
        public int Capacity => _capacity;

        /// <summary>この描画で置いた四角形の数（テストの照合）。</summary>
        public int Count => _used;

        public MeshRenderer Renderer => GetComponent<MeshRenderer>();

        public Mesh? Mesh => _mesh;

        private void Awake() => Allocate();

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
                _mesh = null;
            }
        }

        private void Allocate()
        {
            if (_mesh != null) { return; }
            var n = _capacity * 4;
            _vertices = new Vector3[n];
            _uvs = new Vector2[n];
            _colors = new Color32[n];
            var triangles = new int[_capacity * 6];
            for (var q = 0; q < _capacity; q++)
            {
                triangles[(q * 6) + 0] = (q * 4) + 0;
                triangles[(q * 6) + 1] = (q * 4) + 1;
                triangles[(q * 6) + 2] = (q * 4) + 2;
                triangles[(q * 6) + 3] = (q * 4) + 0;
                triangles[(q * 6) + 4] = (q * 4) + 2;
                triangles[(q * 6) + 5] = (q * 4) + 3;
            }

            _mesh = new Mesh { name = name + "_Quads" };
            _mesh.MarkDynamic();
            _mesh.SetVertices(_vertices);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(triangles, 0, false);
            _mesh.bounds = new Bounds(
                new Vector3(KuroganeLayout.FieldWidth / 2f, KuroganeLayout.FieldHeight / 2f, 0f),
                new Vector3(KuroganeLayout.FieldWidth + 2f, KuroganeLayout.FieldHeight + 2f, 1f));
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            var block = new MaterialPropertyBlock();
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            Renderer.SetPropertyBlock(block);
        }

        /// <summary>描き始める（前の四角形は <see cref="End"/> で消える）。</summary>
        public void Begin()
        {
            Allocate();
            _count = 0;
        }

        /// <summary>
        /// 中心 <paramref name="center"/>・大きさ <paramref name="size"/> の四角形にタイル <paramref name="tile"/> を貼る。タイルは上向きで描いてあり、
        /// <paramref name="dir"/> の向きへ右回りに回す。容量を超えたら例外（容量は地図のマス数から決めてあり、超えない）。
        /// </summary>
        public void Add(Vector2 center, Vector2 size, int tile, Dir dir, Color32 color)
        {
            if (_count >= _capacity) { throw new InvalidOperationException($"{name} の容量 {_capacity} を超えました"); }
            var uv = KuroganeAtlas.Uv(tile);
            var hx = size.x / 2f;
            var hy = size.y / 2f;

            // 左下・左上・右上・右下（上向き）を右回りに 90° × dir 回す
            var i = _count * 4;
            Corner(i + 0, center, -hx, -hy, dir);
            Corner(i + 1, center, -hx, hy, dir);
            Corner(i + 2, center, hx, hy, dir);
            Corner(i + 3, center, hx, -hy, dir);
            _uvs[i + 0] = new Vector2(uv.xMin, uv.yMin);
            _uvs[i + 1] = new Vector2(uv.xMin, uv.yMax);
            _uvs[i + 2] = new Vector2(uv.xMax, uv.yMax);
            _uvs[i + 3] = new Vector2(uv.xMax, uv.yMin);
            _colors[i] = color;
            _colors[i + 1] = color;
            _colors[i + 2] = color;
            _colors[i + 3] = color;
            _count++;
        }

        /// <summary>置いた四角形を Mesh に書く。前の描画より少なければ残りを大きさ 0 にする。</summary>
        public void End()
        {
            for (var i = _count * 4; i < _used * 4; i++) { _vertices[i] = Vector3.zero; }
            _used = _count;
            _mesh!.SetVertices(_vertices);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetColors(_colors);
        }

        /// <summary>置いた四角形 <paramref name="q"/> の中心（テストの照合）。</summary>
        public Vector3 CenterOf(int q) => (_vertices[q * 4] + _vertices[(q * 4) + 2]) / 2f;

        /// <summary>置いた四角形 <paramref name="q"/> の色（テストの照合）。</summary>
        public Color32 ColorOf(int q) => _colors[q * 4];

        private void Corner(int index, Vector2 c, float x, float y, Dir dir)
        {
            var (rx, ry) = dir switch
            {
                Dir.Right => (y, -x),
                Dir.Down => (-x, -y),
                Dir.Left => (-y, x),
                _ => (x, y),
            };
            _vertices[index] = new Vector3(c.x + rx, c.y + ry, 0f);
        }
    }

    /// <summary>
    /// タイル帳の割り付け：512 × 512 の絵を 64 px の 8 × 8 に分ける。建物の絵は上向き（出口が上）。素材生成と描画が同じ番号を使う。
    /// </summary>
    public static class KuroganeAtlas
    {
        public const int Size = 512;
        public const int Tile = 64;
        public const int Columns = Size / Tile;

        public const int Belt = 0;
        public const int Splitter = 1;
        public const int Miner = 2;
        public const int Smelter = 3;
        public const int Assembler = 4;
        public const int Solid = 5;
        public const int Dot = 6;
        public const int Frame = 7;
        public const int FirstItem = 8;

        public static int BuildingTile(BuildingKind kind) => kind switch
        {
            BuildingKind.Belt => Belt,
            BuildingKind.Splitter => Splitter,
            BuildingKind.Miner => Miner,
            BuildingKind.Smelter => Smelter,
            BuildingKind.Assembler => Assembler,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        public static int ItemTile(ItemKind kind) => FirstItem + (int)kind;

        /// <summary>タイルの左下の画素（絵の座標、y は下から）。</summary>
        public static Vector2Int Origin(int tile) => new((tile % Columns) * Tile, Size - (((tile / Columns) + 1) * Tile));

        /// <summary>タイルの UV（端の 1 画素を除いて隣のタイルがにじまないようにする）。</summary>
        public static Rect Uv(int tile)
        {
            var o = Origin(tile);
            const float inset = 1f;
            return Rect.MinMaxRect((o.x + inset) / Size, (o.y + inset) / Size, (o.x + Tile - inset) / Size, (o.y + Tile - inset) / Size);
        }
    }
}
