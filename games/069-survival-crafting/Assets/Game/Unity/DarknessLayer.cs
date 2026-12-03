#nullable enable
using System;
using Game.Core;
using IntGeometry;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 闇のオーバーレイ。地図を 1 マス <see cref="Sub"/> × <see cref="Sub"/> に分けた小さなテクスチャの各画素の中心を Core の
    /// <see cref="SurvivalRun.IsLit"/> で判定し、<see cref="Alpha"/> の濃さで塗る（規則と描画で同じ関数、068）。双線形の補間で縁がなめらかになる。
    /// テクスチャと Mesh は実行時に作り、<see cref="OnDestroy"/> で破棄する。試合・Tick・命令による明かりの変化（Tick を進めない）のどれかが変わったときだけ塗り直す。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class DarknessLayer : MonoBehaviour
    {
        /// <summary>1 マスあたりの画素の数（1 辺）。</summary>
        public const int Sub = 8;

        public static readonly Color32 Shade = new(6, 8, 26, 0);

        private Texture2D? _texture;
        private Mesh? _mesh;
        private Color32[] _pixels = Array.Empty<Color32>();
        private SurvivalRun? _paintedRun;
        private long _paintedTick = -1;
        private int _paintedSerial = -1;
        private int _paintedLighting = -1;

        public MeshRenderer Renderer => GetComponent<MeshRenderer>();

        public int Width => TomoshibiLayout.FieldWidth * Sub;

        public int Height => TomoshibiLayout.FieldHeight * Sub;

        /// <summary>塗り直した回数（テストの照合）。</summary>
        public int Paints { get; private set; }

        /// <summary>
        /// 闇の濃さ（0〜1）。昼は 0、夕は明るくない所を時刻とともに 0.15 から 0.5 まで濃くし、夜は明るくない所を 0.82。明るい所は常に 0。
        /// </summary>
        public static float Alpha(DayPhase phase, float duskProgress, bool lit) => lit ? 0f : phase switch
        {
            DayPhase.Dusk => 0.15f + (0.35f * Mathf.Clamp01(duskProgress)),
            DayPhase.Night => 0.82f,
            _ => 0f,
        };

        /// <summary>画素 (<paramref name="x"/>, <paramref name="y"/>) の中心の Core の点。</summary>
        public static Vec2i PointOf(int x, int y) => new((x * Units.Tile / Sub) + (Units.Tile / Sub / 2), (y * Units.Tile / Sub) + (Units.Tile / Sub / 2));

        /// <summary>塗った画素の濃さ（テストの照合）。</summary>
        public float AlphaAt(int x, int y) => _pixels.Length == 0 ? 0f : _pixels[(y * Width) + x].a / 255f;

        private void Awake() => Allocate();

        private void OnDestroy()
        {
            if (_texture != null) { Destroy(_texture); }
            if (_mesh != null) { Destroy(_mesh); }
            _texture = null;
            _mesh = null;
        }

        private void Allocate()
        {
            if (_texture != null) { return; }
            _pixels = new Color32[Width * Height];
            _texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                name = "Darkness",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            _texture.SetPixels32(_pixels);
            _texture.Apply(false);

            float w = TomoshibiLayout.FieldWidth;
            float h = TomoshibiLayout.FieldHeight;
            _mesh = new Mesh { name = "Darkness_Quad" };
            _mesh.SetVertices(new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, h, 0f), new Vector3(w, h, 0f), new Vector3(w, 0f, 0f) });
            _mesh.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) });
            _mesh.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
            _mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0, false);
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            var block = new MaterialPropertyBlock();
            block.SetTexture("_MainTex", _texture);
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            Renderer.SetPropertyBlock(block);
        }

        /// <summary>試合 <paramref name="run"/>（null なら闇なし）を塗る。同じ試合・同じ Tick・同じ明かりの版（<see cref="SurvivalRun.LightingVersion"/>）なら塗り直さない。</summary>
        public void Paint(SurvivalRun? run, int serial)
        {
            Allocate();
            var tick = run?.Tick ?? -1;
            var lighting = run?.LightingVersion ?? -1;
            if (ReferenceEquals(run, _paintedRun) && tick == _paintedTick && serial == _paintedSerial && lighting == _paintedLighting) { return; }
            _paintedRun = run;
            _paintedTick = tick;
            _paintedSerial = serial;
            _paintedLighting = lighting;
            Paints++;
            var phase = run?.Phase ?? DayPhase.Day;
            if (run == null || phase == DayPhase.Day)
            {
                Array.Clear(_pixels, 0, _pixels.Length);
            }
            else
            {
                var rules = run.Rules;
                var dusk = (run.TimeOfDay - rules.DuskStart) / (float)Math.Max(1, rules.NightStart - rules.DuskStart);
                var dark = Shade;
                dark.a = (byte)Mathf.RoundToInt(Alpha(phase, dusk, false) * 255f);
                var lit = Shade;
                lit.a = (byte)Mathf.RoundToInt(Alpha(phase, dusk, true) * 255f);
                for (var i = 0; i < _pixels.Length; i++) { _pixels[i] = dark; }

                // 明かりの円の外接矩形の外は、どの明かりにも入らない。矩形の中だけ Core の IsLit で判定する（全画素を判定すると 1 フレームに 10 ms を超えた）
                var fires = run.FireCells;
                for (var i = 0; i < fires.Count; i++)
                {
                    var c = fires[i];
                    LightBox(run, SurvivalRun.CellCenter(rules.Map, c), rules.FireRadius(run.FireAt(c), run.FuelAt(c)), lit);
                }

                if (run.TorchFuel > 0) { LightBox(run, run.PlayerCenter, rules.TorchRadius, lit); }
            }

            _texture!.SetPixels32(_pixels);
            _texture.Apply(false);
        }

        /// <summary>中心 <paramref name="center"/>・半径 <paramref name="radius"/> の明かりの外接矩形の画素を、Core の判定で明るければ <paramref name="lit"/> で塗る。</summary>
        private void LightBox(SurvivalRun run, Vec2i center, int radius, Color32 lit)
        {
            if (radius <= 0) { return; }
            const int step = Units.Tile / Sub;
            var x0 = Math.Max(0, ((center.X - radius) / step) - 1);
            var x1 = Math.Min(Width - 1, ((center.X + radius) / step) + 1);
            var y0 = Math.Max(0, ((center.Y - radius) / step) - 1);
            var y1 = Math.Min(Height - 1, ((center.Y + radius) / step) + 1);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    if (run.IsLit(PointOf(x, y))) { _pixels[(y * Width) + x] = lit; }
                }
            }
        }
    }
}
