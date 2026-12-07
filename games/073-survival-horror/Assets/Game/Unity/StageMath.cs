using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// Core の整数の平面（1 マス = 256 単位、x は右・y は上）と 3D の世界（1 マス = 1、x は右・z は奥・y は高さ）の対応。
    /// 描画とシーン生成・Prefab の照合は全てここを通す。
    /// </summary>
    public static class StageMath
    {
        /// <summary>壁の高さ（マス）。</summary>
        public const float WallHeight = 1.4f;

        /// <summary>Core の点を床の上の点にする。</summary>
        public static Vector3 World(Vec2i point, float height = 0f) => new(point.X / (float)Units.Tile, height, point.Y / (float)Units.Tile);

        /// <summary>マスの中心。</summary>
        public static Vector3 World(Cell cell, float height = 0f) => World(cell.Center, height);

        /// <summary>Core の角度（1 周 65536、0 が右・反時計回り）を、y 軸まわりの回転（+z が 0 度・時計回り）にする。</summary>
        public static Quaternion Facing(int angle) => Quaternion.Euler(0f, 90f - (Trig.Normalize(angle) * 360f / Trig.FullTurn), 0f);

        /// <summary>扉の板の向き：左右が壁なら x の向き（横の壁にある扉）、そうでなければ z の向き。</summary>
        public static bool DoorAlongX(MansionMap map, Cell cell)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            return map.IsWall(cell.Column - 1, cell.Row) || map.IsWall(cell.Column + 1, cell.Row);
        }

        /// <summary>壁のマスの番号（地図の番号の昇順）。Stage の照合に使う。</summary>
        public static int[] WallCells(MansionMap map)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var cells = new List<int>();
            for (var i = 0; i < map.Count; i++)
            {
                var cell = map.CellAt(i);
                if (map[cell] == TileKind.Wall) { cells.Add(i); }
            }

            return cells.ToArray();
        }

        /// <summary>
        /// 壁の Mesh：壁のマスの上面と、壁でないマス（地図の外を除く）に面した側面だけを作る。
        /// 地図の外へ向いた面は見えないので作らない。
        /// </summary>
        public static Mesh WallMesh(MansionMap map)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (var row = 0; row < map.Height; row++)
            {
                for (var column = 0; column < map.Width; column++)
                {
                    if (!map.IsWall(column, row)) { continue; }
                    float x0 = column, x1 = column + 1, z0 = row, z1 = row + 1, h = WallHeight;
                    Quad(vertices, normals, triangles, new Vector3(x0, h, z0), new Vector3(x0, h, z1), new Vector3(x1, h, z1), new Vector3(x1, h, z0), Vector3.up);
                    if (Open(map, column, row - 1)) { Quad(vertices, normals, triangles, new Vector3(x0, 0, z0), new Vector3(x0, h, z0), new Vector3(x1, h, z0), new Vector3(x1, 0, z0), Vector3.back); }
                    if (Open(map, column, row + 1)) { Quad(vertices, normals, triangles, new Vector3(x1, 0, z1), new Vector3(x1, h, z1), new Vector3(x0, h, z1), new Vector3(x0, 0, z1), Vector3.forward); }
                    if (Open(map, column - 1, row)) { Quad(vertices, normals, triangles, new Vector3(x0, 0, z1), new Vector3(x0, h, z1), new Vector3(x0, h, z0), new Vector3(x0, 0, z0), Vector3.left); }
                    if (Open(map, column + 1, row)) { Quad(vertices, normals, triangles, new Vector3(x1, 0, z0), new Vector3(x1, h, z0), new Vector3(x1, h, z1), new Vector3(x1, 0, z1), Vector3.right); }
                }
            }

            var mesh = new Mesh { name = "YoiyamiWalls" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>壁の Mesh の頂点の数（照合用）。</summary>
        public static int WallVertexCount(MansionMap map)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var quads = 0;
            for (var row = 0; row < map.Height; row++)
            {
                for (var column = 0; column < map.Width; column++)
                {
                    if (!map.IsWall(column, row)) { continue; }
                    quads++;
                    if (Open(map, column, row - 1)) { quads++; }
                    if (Open(map, column, row + 1)) { quads++; }
                    if (Open(map, column - 1, row)) { quads++; }
                    if (Open(map, column + 1, row)) { quads++; }
                }
            }

            return quads * 4;
        }

        /// <summary>
        /// 光の扇・周りの円の多角形を書く。中心と、各光線の届く点を順に結ぶ扇形の三角形。
        /// 届く距離は Core の視界の判定と同じ関数（<see cref="PlayerView.LightReach"/>・<see cref="PlayerView.AmbientReach"/>）から受け取る。
        /// </summary>
        public static void FanPolygon(Vector3 center, int[] angles, int[] reach, int count, bool closed, List<Vector3> vertices, List<int> triangles)
        {
            if (angles == null) { throw new ArgumentNullException(nameof(angles)); }
            if (reach == null) { throw new ArgumentNullException(nameof(reach)); }
            if (vertices == null) { throw new ArgumentNullException(nameof(vertices)); }
            if (triangles == null) { throw new ArgumentNullException(nameof(triangles)); }
            vertices.Clear();
            triangles.Clear();
            vertices.Add(center);
            for (var i = 0; i < count; i++)
            {
                var angle = angles[i];
                var length = reach[i] / (float)Units.Tile;
                var radians = Trig.Normalize(angle) * (Mathf.PI * 2f / Trig.FullTurn);
                vertices.Add(center + new Vector3(Mathf.Cos(radians) * length, 0f, Mathf.Sin(radians) * length));
            }

            var segments = closed ? count : count - 1;
            for (var i = 0; i < segments; i++)
            {
                // 上から見て表になるよう、角度が増える向き（反時計回り）の 2 点を逆順に結ぶ。
                triangles.Add(0);
                triangles.Add(1 + ((i + 1) % count));
                triangles.Add(1 + i);
            }
        }

        private static bool Open(MansionMap map, int column, int row) => map.Contains(column, row) && !map.IsWall(column, row);

        private static void Quad(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            var start = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            for (var i = 0; i < 4; i++) { normals.Add(normal); }
            triangles.Add(start);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
            triangles.Add(start);
            triangles.Add(start + 2);
            triangles.Add(start + 3);
        }
    }
}
