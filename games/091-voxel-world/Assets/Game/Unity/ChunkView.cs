using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// チャンク 1 つ分の描画。Core の <see cref="ChunkMesher"/> が出した可視面だけを Unity の Mesh に写す。
    /// 当たり判定は持たない（Core の AABB 対ボクセルが正）。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ChunkView : MonoBehaviour
    {
        [SerializeField] private int chunkX;
        [SerializeField] private int chunkY;
        [SerializeField] private int chunkZ;

        private Mesh mesh;

        public ChunkCoord Coord => new(chunkX, chunkY, chunkZ);

        /// <summary>今描いている面の数（テストと記録用）。</summary>
        internal int FaceCount => mesh ? mesh.triangles.Length / 6 : 0;

        internal void Configure(ChunkCoord coord, Material material)
        {
            chunkX = coord.X;
            chunkY = coord.Y;
            chunkZ = coord.Z;
            GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>
        /// 世界の現在値からこのチャンクを作り直す。編集で汚れたチャンクだけ呼ぶ。
        /// </summary>
        internal void Rebuild(VoxelWorld world)
        {
            if (!mesh)
            {
                mesh = new Mesh { name = $"Chunk {chunkX},{chunkY},{chunkZ}" };
                if (!Application.isPlaying)
                {
                    // エディタのプレビューは保存しない（シーンを開くたびにタイトルと同じ世界で作り直す）。
                    mesh.hideFlags = HideFlags.DontSave;
                }

                GetComponent<MeshFilter>().sharedMesh = mesh;
            }

            Fill(mesh, world, Coord);
        }

        /// <summary>Core の可視面をそのまま Mesh に写す。</summary>
        private static void Fill(Mesh target, VoxelWorld world, ChunkCoord coord)
        {
            var data = ChunkMesher.Build(world, coord);
            var unit = (float)VoxelConfig.UnitsPerBlock;
            var positions = new Vector3[data.VertexCount];
            var normals = new Vector3[data.VertexCount];
            var uvs = new Vector2[data.VertexCount];
            var colors = new Color[data.VertexCount];
            for (var i = 0; i < data.VertexCount; i++)
            {
                positions[i] = new Vector3(
                    data.Positions[i * 3] / unit,
                    data.Positions[(i * 3) + 1] / unit,
                    data.Positions[(i * 3) + 2] / unit);
                normals[i] = new Vector3(
                    data.Normals[i * 3],
                    data.Normals[(i * 3) + 1],
                    data.Normals[(i * 3) + 2]);
                uvs[i] = new Vector2(data.Uvs[i * 2] / 256f, data.Uvs[(i * 2) + 1] / 256f);
                var shade = data.Shades[i] / 255f;
                colors[i] = new Color(shade, shade, shade);
            }

            var indices = new int[data.Indices.Count];
            for (var i = 0; i < indices.Length; i++)
            {
                indices[i] = data.Indices[i];
            }

            target.Clear();
            target.vertices = positions;
            target.normals = normals;
            target.uv = uvs;
            target.colors = colors;
            target.triangles = indices;
            var size = VoxelWorld.ChunkSize;
            target.bounds = new Bounds(
                new Vector3((coord.X + 0.5f) * size, (coord.Y + 0.5f) * size, (coord.Z + 0.5f) * size),
                new Vector3(size, size, size));
        }

        private void OnDestroy()
        {
            if (mesh)
            {
                if (Application.isPlaying)
                {
                    Destroy(mesh);
                }
                else
                {
                    DestroyImmediate(mesh);
                }
            }
        }
    }
}
