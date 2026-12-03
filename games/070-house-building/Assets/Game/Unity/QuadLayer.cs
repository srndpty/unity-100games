#nullable enable
using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// タイル帳（<see cref="MadoriAtlas"/>）の四角形を 1 つの Mesh でまとめて描く層。容量ぶんの頂点を最初に用意し、使わない四角形は大きさ 0 にする
    /// （<c>SetVertices</c> に配列をそのまま渡す、027）。bounds は敷地の全体に 1 度だけ置く（040）。毎フレーム割り当てない。
    /// Sprites/Default のマテリアルを MeshRenderer で使うので、<c>_RendererColor</c> と <c>_Flip</c> を明示的に渡す（030）。
    /// 作った Mesh は <see cref="OnDestroy"/> で破棄する。編集時の初期表示は <see cref="BakeInto"/> で保存用の Mesh に写し、
    /// MeshFilter はその Mesh を指して保存される（実行時は <see cref="Awake"/> で自分の Mesh に差し替える、068）。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class QuadLayer : MonoBehaviour
    {
        [SerializeField] private int _capacity = 16;

        private Mesh? _mesh;
        private Vector3[] _vertices = Array.Empty<Vector3>();
        private Vector2[] _uvs = Array.Empty<Vector2>();
        private Color32[] _colors = Array.Empty<Color32>();
        private readonly Vector2[] _corners = new Vector2[4];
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

        /// <summary>今描いた四角形だけを <paramref name="target"/> に写し、MeshFilter をそれに向けて自分の Mesh を破棄する（編集時の初期表示を焼く）。</summary>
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
                new Vector3(MadoriLayout.FieldWidth / 2f, MadoriLayout.FieldHeight / 2f, 0f),
                new Vector3(MadoriLayout.FieldWidth + 4f, MadoriLayout.FieldHeight + 4f, 1f));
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
        /// 中心 <paramref name="center"/>・大きさ <paramref name="size"/> の四角形にタイル <paramref name="tile"/> を貼る。
        /// <paramref name="quarterTurns"/> は絵を時計回りに 90° ずつ回す数（家具の向き、Core の <see cref="Game.Core.Facing"/> と同じ）。
        /// 容量を超えたら例外（容量はマス数・辺の数から決めてあり、超えない）。
        /// </summary>
        public void Add(Vector2 center, Vector2 size, int tile, Color32 color, int quarterTurns = 0)
        {
            if (_count >= _capacity) { throw new InvalidOperationException($"{name} の容量 {_capacity} を超えました"); }
            var uv = MadoriAtlas.Uv(tile);
            var hx = size.x / 2f;
            var hy = size.y / 2f;
            var i = _count * 4;
            _vertices[i + 0] = new Vector3(center.x - hx, center.y - hy, 0f);
            _vertices[i + 1] = new Vector3(center.x - hx, center.y + hy, 0f);
            _vertices[i + 2] = new Vector3(center.x + hx, center.y + hy, 0f);
            _vertices[i + 3] = new Vector3(center.x + hx, center.y - hy, 0f);

            // 絵の角（左下・左上・右上・右下）。時計回りに r 回すと、画面の角 k には絵の角 (k − r) が来る
            _corners[0] = new Vector2(uv.xMin, uv.yMin);
            _corners[1] = new Vector2(uv.xMin, uv.yMax);
            _corners[2] = new Vector2(uv.xMax, uv.yMax);
            _corners[3] = new Vector2(uv.xMax, uv.yMin);
            var r = ((quarterTurns % 4) + 4) % 4;
            for (var k = 0; k < 4; k++)
            {
                _uvs[i + k] = _corners[(k + 4 - r) % 4];
                _colors[i + k] = color;
            }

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

        /// <summary>置いた四角形 <paramref name="q"/> の大きさ。</summary>
        public Vector2 SizeOf(int q) => _vertices[(q * 4) + 2] - _vertices[q * 4];

        /// <summary>置いた四角形 <paramref name="q"/> の色（テストの照合）。</summary>
        public Color32 ColorOf(int q) => _colors[q * 4];

        /// <summary>置いた四角形 <paramref name="q"/> の左下の頂点の UV（回転の照合）。</summary>
        public Vector2 UvOf(int q) => _uvs[q * 4];
    }

    /// <summary>
    /// タイル帳の割り付け：512 × 512 の絵を 64 px の 8 × 8 に分ける。素材生成・描画・HUD のアイコンが同じ番号を使う。
    /// 家具の絵は正面を下（南）に向けて描く。
    /// </summary>
    public static class MadoriAtlas
    {
        public const int Size = 512;
        public const int Tile = 64;
        public const int Columns = Size / Tile;

        public const int Solid = 0;
        public const int Frame = 1;
        public const int FirstFloor = 2;
        public const int Door = 5;
        public const int Window = 6;
        public const int Arrow = 7;
        public const int Cross = 8;
        public const int Entrance = 9;
        public const int Body = 10;
        public const int Wall = 11;
        public const int FirstFurniture = 12;
        public const int FurnitureCount = 20;
        public const int Count = FirstFurniture + FurnitureCount;

        /// <summary>床の種類の絵（None は無い）。</summary>
        public static int FloorTile(FloorKind kind) =>
            kind == FloorKind.None ? throw new System.ArgumentOutOfRangeException(nameof(kind)) : FirstFloor + (int)kind - 1;

        /// <summary>カタログの番号の家具の絵。</summary>
        public static int FurnitureTile(int kind) =>
            kind < 0 || kind >= FurnitureCount ? throw new System.ArgumentOutOfRangeException(nameof(kind)) : FirstFurniture + kind;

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
