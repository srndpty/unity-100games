#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;
using Terrain = Game.Core.Terrain;

namespace Game.Unity
{
    /// <summary>
    /// 空・地形・水・人物・弾・照準・強さのゲージ・爆発の閃光の Stage（Prefab）。Core の状態をその Tick のまま写すだけ。
    /// 地形はマスクと同じ大きさのテクスチャ（1 ピクセル = 1 単位）に、版が変わったときだけ変わった範囲を書き直す（草の縁の分だけ下へ広げる）。
    /// テクスチャとスプライトは実行時に作るので、この Stage が持ち主として破棄する。
    /// </summary>
    public sealed class MoleStage : MonoBehaviour
    {
        public const int SkyOrder = 0;
        public const int TerrainOrder = 10;
        public const int ProjectileOrder = 20;
        public const int WormOrder = 25;
        public const int BlastOrder = 30;
        public const int WaterOrder = 35;
        public const int UiOrder = 40;

        /// <summary>草の厚さ（ピクセル）。上の空のピクセルがこの距離以内なら草の色。</summary>
        public const int GrassDepth = 3;

        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32[] Dirt = { new(120, 82, 52, 255), new(108, 72, 45, 255), new(132, 92, 58, 255) };
        private static readonly Color32[] Grass = { new(96, 160, 72, 255), new(82, 142, 60, 255) };

        [SerializeField] private SpriteRenderer? _sky;
        [SerializeField] private SpriteRenderer? _terrain;
        [SerializeField] private SpriteRenderer? _water;
        [SerializeField] private SpriteRenderer[] _worms = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _projectiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _blasts = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _crosshair;
        [SerializeField] private SpriteRenderer? _powerBar;
        [SerializeField] private SpriteRenderer? _marker;
        [SerializeField] private Sprite[] _moles = Array.Empty<Sprite>();
        [SerializeField] private Sprite? _shell;
        [SerializeField] private Sprite? _grenade;
        [SerializeField] private Sprite? _dynamite;

        private Texture2D? _texture;
        private Sprite? _terrainSprite;
        private World? _drawn;
        private int _revision;

        public Texture2D? TerrainTexture => _texture;

        public IReadOnlyList<SpriteRenderer> WormRenderers => _worms;

        public IReadOnlyList<SpriteRenderer> ProjectileRenderers => _projectiles;

        public IReadOnlyList<SpriteRenderer> BlastRenderers => _blasts;

        public SpriteRenderer Crosshair => _crosshair!;

        public SpriteRenderer PowerBar => _powerBar!;

        /// <summary>地形を書き直した回数（全体・部分）。部分の書き直しのテスト用。</summary>
        public int Repaints { get; private set; }

        /// <summary>最後に書き直した範囲。</summary>
        public PixelRect LastRepaint { get; private set; }

        private void OnDestroy()
        {
            if (_terrainSprite != null) { Destroy(_terrainSprite); }
            if (_texture != null) { Destroy(_texture); }
            _terrainSprite = null;
            _texture = null;
        }

        /// <summary>世界と画面の流れを写す。<paramref name="world"/> は試合の世界か、タイトルの飾りの世界。</summary>
        public void Show(World world, BattleFlow flow)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            PaintTerrain(world);
            var battle = flow.Battle;
            var tick = flow.FlowTicks;
            var inMatch = battle != null && battle.World == world;

            for (var i = 0; i < _worms.Length; i++)
            {
                var r = _worms[i];
                r.enabled = inMatch && i < world.Worms.Count && !world.Worms[i].Gone;
                if (!r.enabled) { continue; }
                var w = world.Worms[i];
                r.sprite = _moles[Math.Min(w.Team, _moles.Length - 1)];
                r.transform.localPosition = FieldLayout.World(w.X, w.Y);
                r.flipX = w.Facing < 0;
                r.color = w.Hp == 0 ? new Color(0.55f, 0.55f, 0.55f, 1f) : Color.white;
            }

            for (var i = 0; i < _projectiles.Length; i++)
            {
                var r = _projectiles[i];
                r.enabled = inMatch && i < world.Projectiles.Count;
                if (!r.enabled) { continue; }
                var p = world.Projectiles[i];
                r.sprite = p.Kind == Weapon.Bazooka ? _shell : p.Kind == Weapon.Grenade ? _grenade : _dynamite;
                r.transform.localPosition = FieldLayout.World(p.X, p.Y);
                var angle = p.Kind == Weapon.Bazooka && (p.Vx != 0 || p.Vy != 0) ? Mathf.Atan2(p.Vy, p.Vx) * Mathf.Rad2Deg : 0f;
                r.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            }

            var blasts = flow.RecentBlasts;
            for (var i = 0; i < _blasts.Length; i++)
            {
                var r = _blasts[i];
                var index = blasts.Count - 1 - i;
                r.enabled = inMatch && index >= 0;
                if (!r.enabled) { continue; }
                var b = blasts[index];
                var age = Mathf.Clamp01((tick - b.Tick) / (float)BattleFlow.BlastTicks);
                r.transform.localPosition = new Vector3(b.X + 0.5f, b.Y + 0.5f, 0f);
                r.transform.localScale = Vector3.one * (b.Radius * 2f * (0.7f + (0.5f * age)) / 64f);
                r.color = new Color(1f, 0.9f - (0.4f * age), 0.5f - (0.4f * age), 1f - age);
            }

            ShowAim(world, flow);
        }

        /// <summary>今の人物の印・照準（構えのとき）・強さのゲージ（溜めているとき）。</summary>
        private void ShowAim(World world, BattleFlow flow)
        {
            var battle = flow.Battle;
            var active = battle != null && battle.World == world && !battle.IsOver ? world.Worms[battle.ActiveWorm] : null;
            _marker!.enabled = active != null && !active.Gone;
            _crosshair!.enabled = active != null && battle!.Phase == TurnPhase.Aiming && !active.Gone;
            _powerBar!.enabled = _crosshair.enabled && flow.IsCharging;
            if (active == null) { return; }
            var at = FieldLayout.World(active.X, active.Y);
            var bob = (battle!.Tick / 8) % 2 == 0 ? 0f : 2f;
            _marker.transform.localPosition = at + new Vector3(0f, 18f + bob, 0f);
            var angle = World.Angle(active.Facing, battle.Aim);
            var dir = new Vector3(Trig.Cos(angle) / (float)Trig.One, Trig.Sin(angle) / (float)Trig.One, 0f);
            _crosshair.transform.localPosition = at + (dir * 30f);
            if (_powerBar.enabled)
            {
                var length = 6f + (flow.ChargePower * 0.4f);
                _powerBar.transform.localPosition = at + (dir * (8f + (length / 2f)));
                _powerBar.transform.localRotation = Quaternion.Euler(0f, 0f, angle * 360f / Trig.FullTurn);
                _powerBar.transform.localScale = new Vector3(length, 3f, 1f);
                var t = flow.ChargePower / 100f;
                _powerBar.color = new Color(1f, 1f - (0.8f * t), 0.2f, 1f);
            }
        }

        /// <summary>地形のテクスチャを書き直す：別の世界なら全体、同じ世界で版が進んだら変わった範囲（草の分だけ下へ広げる）。</summary>
        private void PaintTerrain(World world)
        {
            if (_texture == null)
            {
                _texture = new Texture2D(Terrain.Width, Terrain.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _terrainSprite = Sprite.Create(_texture, new UnityEngine.Rect(0, 0, Terrain.Width, Terrain.Height), Vector2.zero, 1f, 0, SpriteMeshType.FullRect);
                _terrainSprite.name = "TerrainMask";
                _terrain!.sprite = _terrainSprite;
            }

            var terrain = world.Terrain;
            PixelRect rect;
            if (world != _drawn)
            {
                rect = new PixelRect(0, 0, Terrain.Width - 1, Terrain.Height - 1);
            }
            else if (terrain.Revision != _revision)
            {
                var changed = terrain.ChangedSince(_revision);
                rect = new PixelRect(changed.MinX, Math.Max(0, changed.MinY - GrassDepth), changed.MaxX, changed.MaxY);
            }
            else
            {
                return;
            }

            _drawn = world;
            _revision = terrain.Revision;

            // 盤の外だけの爆発（上方で破裂した手榴弾など）は変わった範囲が空になる。版は進めて、テクスチャは書き換えない
            rect = new PixelRect(Math.Max(0, rect.MinX), Math.Max(0, rect.MinY), Math.Min(Terrain.Width - 1, rect.MaxX), Math.Min(Terrain.Height - 1, rect.MaxY));
            var w = rect.MaxX - rect.MinX + 1;
            var h = rect.MaxY - rect.MinY + 1;
            if (w <= 0 || h <= 0) { return; }
            var block = new Color32[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++) { block[(y * w) + x] = PixelColor(terrain, rect.MinX + x, rect.MinY + y); }
            }

            _texture.SetPixels32(rect.MinX, rect.MinY, w, h, block);
            _texture.Apply(false);
            Repaints++;
            LastRepaint = rect;
        }

        /// <summary>1 ピクセルの色：空は透明、固体は上の空まで <see cref="GrassDepth"/> 以内なら草、そうでなければ土（座標から決まるまだら）。</summary>
        public static Color32 PixelColor(Terrain terrain, int x, int y)
        {
            if (!terrain.IsSolid(x, y)) { return Clear; }
            for (var d = 1; d <= GrassDepth; d++)
            {
                if (!terrain.IsSolid(x, y + d)) { return Grass[(x / 3) % Grass.Length]; }
            }

            var n = unchecked((uint)((x * 73856093) ^ (y * 19349663)));
            n ^= n >> 13;
            return Dirt[(int)(n % (uint)Dirt.Length)];
        }

        /// <summary>Prefab が期待する構成と合わなければ理由を返す。</summary>
        public string? Mismatch()
        {
            if (_sky == null || _terrain == null || _water == null || _crosshair == null || _powerBar == null || _marker == null) { return "部品が足りない"; }
            if (_moles.Length < 2 || _shell == null || _grenade == null || _dynamite == null) { return "スプライトが足りない"; }
            if (_worms.Length != FieldLayout.WormSlots) { return $"人物の枠が {_worms.Length}（{FieldLayout.WormSlots}）"; }
            if (_projectiles.Length != FieldLayout.ProjectileSlots) { return $"弾の枠が {_projectiles.Length}（{FieldLayout.ProjectileSlots}）"; }
            if (_blasts.Length != FieldLayout.ProjectileSlots) { return $"閃光の枠が {_blasts.Length}"; }
            if (_sky.sortingOrder != SkyOrder || _terrain.sortingOrder != TerrainOrder || _water.sortingOrder != WaterOrder) { return "空・地形・水の描画順が違う"; }
            if (_terrain.transform.localPosition.sqrMagnitude > 1e-6f) { return "地形が原点にない"; }
            foreach (var r in _worms)
            {
                if (r == null || r.sortingOrder != WormOrder) { return "人物の枠の部品か描画順が違う"; }
            }

            foreach (var r in _projectiles)
            {
                if (r == null || r.sortingOrder != ProjectileOrder) { return "弾の枠の部品か描画順が違う"; }
            }

            foreach (var r in _blasts)
            {
                if (r == null || r.sortingOrder != BlastOrder) { return "閃光の枠の部品か描画順が違う"; }
            }

            return null;
        }
    }
}
