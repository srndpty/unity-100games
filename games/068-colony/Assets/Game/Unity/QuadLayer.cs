#nullable enable
using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// タイル帳（<see cref="HidamariAtlas"/>）の四角形を 1 つの Mesh でまとめて描く層。容量ぶんの頂点を最初に用意し、使わない四角形は大きさ 0 にする
    /// （<c>SetVertices</c> に配列をそのまま渡す、027）。bounds は地図の全体に 1 度だけ置く（040）。毎フレーム割り当てない。
    /// Sprites/Default のマテリアルを MeshRenderer で使うので、<c>_RendererColor</c> と <c>_Flip</c> を明示的に渡す（030）。
    /// 作った Mesh は <see cref="OnDestroy"/> で破棄する。編集時の初期表示は <see cref="BakeInto"/> で保存用の Mesh に写し、
    /// MeshFilter はその Mesh を指して保存される（実行時は <see cref="Awake"/> で自分の Mesh に差し替える）。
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

        private void OnDestroy() => ReleaseMesh();

        private void ReleaseMesh()
        {
            if (_mesh == null) { return; }
            if (Application.isPlaying) { Destroy(_mesh); }
            else { DestroyImmediate(_mesh); }
            _mesh = null;
        }

        /// <summary>
        /// 今描いた四角形だけを <paramref name="target"/> に写し、MeshFilter をそれに向けて自分の Mesh を破棄する（編集時の初期表示を焼く）。
        /// </summary>
        public void BakeInto(Mesh target)
        {
            if (target == null) { throw new ArgumentNullException(nameof(target)); }
            if (_mesh == null) { throw new InvalidOperationException($"{name} はまだ描いていません"); }
            var n = _used * 4;
            var vertices = new Vector3[n];
            var uvs = new Vector2[n];
            var colors = new Color32[n];
            Array.Copy(_vertices, vertices, n);
            Array.Copy(_uvs, uvs, n);
            Array.Copy(_colors, colors, n);
            var triangles = new int[_used * 6];
            Array.Copy(_mesh.triangles, triangles, triangles.Length);
            target.Clear();
            target.SetVertices(vertices);
            target.SetUVs(0, uvs);
            target.SetColors(colors);
            target.SetTriangles(triangles, 0, false);
            target.bounds = _mesh.bounds;
            GetComponent<MeshFilter>().sharedMesh = target;
            ReleaseMesh();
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
                new Vector3(HidamariLayout.FieldWidth / 2f, HidamariLayout.FieldHeight / 2f, 0f),
                new Vector3(HidamariLayout.FieldWidth + 2f, HidamariLayout.FieldHeight + 2f, 1f));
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

        /// <summary>中心 <paramref name="center"/>・大きさ <paramref name="size"/> の四角形にタイル <paramref name="tile"/> を貼る。容量を超えたら例外（容量はマス数から決めてあり、超えない）。</summary>
        public void Add(Vector2 center, Vector2 size, int tile, Color32 color)
        {
            if (_count >= _capacity) { throw new InvalidOperationException($"{name} の容量 {_capacity} を超えました"); }
            var uv = HidamariAtlas.Uv(tile);
            var hx = size.x / 2f;
            var hy = size.y / 2f;
            var i = _count * 4;
            _vertices[i + 0] = new Vector3(center.x - hx, center.y - hy, 0f);
            _vertices[i + 1] = new Vector3(center.x - hx, center.y + hy, 0f);
            _vertices[i + 2] = new Vector3(center.x + hx, center.y + hy, 0f);
            _vertices[i + 3] = new Vector3(center.x + hx, center.y - hy, 0f);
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
    }

    /// <summary>
    /// タイル帳の割り付け：512 × 512 の絵を 64 px の 8 × 8 に分ける。素材生成と描画が同じ番号を使う。
    /// </summary>
    public static class HidamariAtlas
    {
        public const int Size = 512;
        public const int Tile = 64;
        public const int Columns = Size / Tile;

        public const int Solid = 0;
        public const int Frame = 1;
        public const int Dot = 2;
        public const int Tree = 3;
        public const int ChopMark = 4;
        public const int Colonist = 5;
        public const int Sleep = 6;
        public const int Ring = 7;
        public const int FirstItem = 8;
        public const int Sprout = 12;
        public const int Growing = 13;
        public const int Ripe = 14;
        public const int Alert = 15;
        public const int FirstStructure = 16;
        public const int Blueprint = 26;
        public const int Glow = 27;

        public static int ItemTile(ItemKind kind) => FirstItem + (int)kind;

        public static int StructureTile(StructureKind kind) =>
            kind == StructureKind.None ? throw new ArgumentOutOfRangeException(nameof(kind)) : FirstStructure + (int)kind - 1;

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
