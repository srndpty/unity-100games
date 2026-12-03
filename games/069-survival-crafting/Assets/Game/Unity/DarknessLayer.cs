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
    /// テクスチャと Mesh は実行時に作り、<see cref="OnDestroy"/> で破棄する。Tick と試合が変わったときだけ塗り直す。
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

        /// <summary>試合 <paramref name="run"/>（null なら闇なし）を塗る。同じ試合の同じ Tick なら塗り直さない。</summary>
        public void Paint(SurvivalRun? run, int serial)
        {
            Allocate();
            var tick = run?.Tick ?? -1;
            if (ReferenceEquals(run, _paintedRun) && tick == _paintedTick && serial == _paintedSerial) { return; }
            _paintedRun = run;
            _paintedTick = tick;
            _paintedSerial = serial;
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
                for (var y = 0; y < Height; y++)
                {
                    for (var x = 0; x < Width; x++)
                    {
                        var a = Alpha(phase, dusk, run.IsLit(PointOf(x, y)));
                        var c = Shade;
                        c.a = (byte)Mathf.RoundToInt(a * 255f);
                        _pixels[(y * Width) + x] = c;
                    }
                }
            }

            _texture!.SetPixels32(_pixels);
            _texture.Apply(false);
        }
    }
}
