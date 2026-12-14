#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>絵の種類。Stage の絵の表は、この順に並ぶ。</summary>
    public enum Art
    {
        Backdrop,
        Solid,
        Spike,
        Crumble,
        CrumbleArmed,
        DoorClosed,
        DoorOpen,
        TimedSwitch,
        TimedSwitchOn,
        GreenSwitch,
        GreenSwitchOn,
        GoalClosed,
        GoalOpen,
        Player,
        PlayerFallen,
        Walker,
        Platform,
    }

    /// <summary>
    /// 問題の描画。1 マス = 1 ワールド単位で、Core の行 0（一番下）を y = 0 に置く。絵の基準点は全て左下。
    /// その Tick の時限の状態と免疫の状態をそのまま描き、補間しない。巻き戻している間は、時限物にだけ色を掛ける（緑の物は色を保つ）。
    /// </summary>
    public sealed class RewindStageView : MonoBehaviour
    {
        /// <summary>問題を収める範囲（ワールド座標、縦 15 の 16:9）。上の帯（84 px）と下の帯（96 px）は HUD に空ける。</summary>
        public static readonly Rect BoardArea = new(-13.2f, -6.05f, 26.4f, 12.2f);

        public const float MaxScale = 1.25f;
        public const int TilePool = LevelBook.MaxWidth * LevelBook.MaxHeight;

        /// <summary>動く物の置き場の数（敵は E・F、足場は P・Q の 2 つずつ）。</summary>
        public const int MoverPool = 2;

        public const int BackdropOrder = 0;
        public const int TileOrder = 10;
        public const int PlatformOrder = 20;
        public const int WalkerOrder = 30;
        public const int PlayerOrder = 40;

        [SerializeField] private Transform? _boardRoot;
        [SerializeField] private SpriteRenderer? _backdrop;
        [SerializeField] private SpriteRenderer[] _tiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _platforms = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _walkers = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _player;
        [SerializeField] private Sprite[] _sprites = Array.Empty<Sprite>();

        public Transform? BoardRoot => _boardRoot;
        public SpriteRenderer? PlayerRenderer => _player;
        public IReadOnlyList<SpriteRenderer> Tiles => _tiles;
        public IReadOnlyList<SpriteRenderer> Platforms => _platforms;
        public IReadOnlyList<SpriteRenderer> Walkers => _walkers;

        /// <summary>最後に描いた時に巻き戻しの色を掛けたか。</summary>
        public bool ShownRewinding { get; private set; }

        /// <summary>最後に描いた問題の幅（マス）。</summary>
        public int ShownWidth { get; private set; }

        public static int ArtCount => Enum.GetValues(typeof(Art)).Length;

        public Sprite? SpriteOf(Art art) => (int)art < _sprites.Length ? _sprites[(int)art] : null;

        /// <summary>マス（列・行）を描く置き場。</summary>
        public SpriteRenderer TileRenderer(Level level, int column, int row)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            return _tiles[(row * level.Width) + column];
        }

        /// <summary>
        /// Prefab の組み立ての誤り（ビルド前の検証）：置き場・背景・自機がない、置き場が足りない・空・重複している、絵が足りない。
        /// </summary>
        public IReadOnlyList<string> StructureProblems()
        {
            var problems = new List<string>();
            if (_boardRoot == null) { problems.Add("盤の置き場（_boardRoot）がありません"); }
            if (_backdrop == null) { problems.Add("背景（_backdrop）がありません"); }
            if (_player == null) { problems.Add("自機（_player）がありません"); }
            Pool("マス", _tiles, TilePool, problems);
            Pool("足場", _platforms, MoverPool, problems);
            Pool("敵", _walkers, MoverPool, problems);

            var all = new HashSet<SpriteRenderer>();
            foreach (var r in _tiles) { if (r != null && !all.Add(r)) { problems.Add($"{r.name} が 2 つの置き場にあります"); } }
            foreach (var r in _platforms) { if (r != null && !all.Add(r)) { problems.Add($"{r.name} が 2 つの置き場にあります"); } }
            foreach (var r in _walkers) { if (r != null && !all.Add(r)) { problems.Add($"{r.name} が 2 つの置き場にあります"); } }
            if (_player != null && !all.Add(_player)) { problems.Add("自機が他の置き場と同じ Renderer です"); }
            if (_backdrop != null && !all.Add(_backdrop)) { problems.Add("背景が他の置き場と同じ Renderer です"); }

            if (_sprites.Length != ArtCount) { problems.Add($"絵が {_sprites.Length} 枚（{ArtCount} 枚必要）"); }
            for (var i = 0; i < _sprites.Length; i++)
            {
                if (_sprites[i] == null) { problems.Add($"絵 {(Art)i} がありません"); }
            }

            return problems;
        }

        private static void Pool(string name, SpriteRenderer[] pool, int size, List<string> problems)
        {
            if (pool.Length < size) { problems.Add($"{name}の置き場が {pool.Length} 個（{size} 個必要）"); }
            for (var i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null) { problems.Add($"{name}の置き場 {i} が空です"); }
            }
        }

        /// <summary>問題の大きさに合わせた拡大率（範囲に収まり、大きくなりすぎない）。</summary>
        public static float ScaleFor(Level level)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            return Mathf.Min(BoardArea.width / level.Width, BoardArea.height / level.Height, MaxScale);
        }

        /// <summary>Core の箱の左下（ワールドではなく盤の局所座標、1 マス = 1）。</summary>
        public static Vector3 Local(Box box) => new(box.X / (float)Units.Tile, box.Y / (float)Units.Tile, 0f);

        /// <summary>今の状態を描く。</summary>
        public void Show(Level level, TimedState state, ImmuneState immune, bool rewinding)
        {
            if (level == null || state == null || immune == null) { throw new ArgumentNullException(nameof(level)); }
            if (_boardRoot == null || _backdrop == null || _player == null) { throw new InvalidOperationException("Stage の置き場が足りません（ビルド前の検証で拒否する組み立て）。"); }
            if (level.Walkers.Count > _walkers.Length || level.Platforms.Count > _platforms.Length) { throw new InvalidOperationException("動く物の置き場が足りません。"); }

            var scale = ScaleFor(level);
            _boardRoot.localScale = new Vector3(scale, scale, 1f);
            _boardRoot.localPosition = new Vector3(BoardArea.center.x - (level.Width * scale / 2f), BoardArea.center.y - (level.Height * scale / 2f), 0f);
            _backdrop.sprite = SpriteOf(Art.Backdrop);
            _backdrop.drawMode = SpriteDrawMode.Tiled;
            _backdrop.size = new Vector2(level.Width, level.Height);
            _backdrop.transform.localPosition = Vector3.zero;
            _backdrop.sortingOrder = BackdropOrder;

            var tint = rewinding ? RewindPalette.RewindTint : Color.white;
            ShownRewinding = rewinding;
            ShownWidth = level.Width;
            var n = 0;
            for (var row = 0; row < level.Height; row++)
            {
                for (var column = 0; column < level.Width; column++)
                {
                    var r = _tiles[n++];
                    var (art, immuneArt) = TileArt(level, state, immune, column, row);
                    if (art == null)
                    {
                        r.enabled = false;
                        continue;
                    }

                    Place(r, art.Value, new Vector3(column, row, 0f), immuneArt ? Color.white : tint, TileOrder);
                }
            }

            for (; n < _tiles.Length; n++) { _tiles[n].enabled = false; }

            for (var i = 0; i < _platforms.Length; i++)
            {
                var r = _platforms[i];
                if (i >= level.Platforms.Count)
                {
                    r.enabled = false;
                    continue;
                }

                var box = level.Platforms[i].At(immune.ImmuneTick);
                Place(r, Art.Platform, Local(box), Color.white, PlatformOrder);
                r.drawMode = SpriteDrawMode.Tiled;
                r.size = new Vector2(box.Width / (float)Units.Tile, box.Height / (float)Units.Tile);
            }

            for (var i = 0; i < _walkers.Length; i++)
            {
                var r = _walkers[i];
                if (i >= level.Walkers.Count)
                {
                    r.enabled = false;
                    continue;
                }

                var walker = level.Walkers[i];
                var box = walker.At(state.WorldTick);
                Place(r, Art.Walker, Local(box), tint, WalkerOrder);
                Flip(r, box.X < walker.At(state.WorldTick - 1).X);
            }

            var player = state.Player;
            Place(_player, state.Fallen ? Art.PlayerFallen : Art.Player, Local(player.Body), tint, PlayerOrder);
            Flip(_player, player.Facing < 0);
        }

        /// <summary>左右を反転する。基準点が左下なので、反転した絵が同じ箱に重なるよう幅だけ右へずらす。</summary>
        private static void Flip(SpriteRenderer r, bool flip)
        {
            r.flipX = flip;
            if (!flip || r.sprite == null) { return; }
            r.transform.localPosition += new Vector3(r.sprite.bounds.size.x, 0f, 0f);
        }

        /// <summary>マスの絵と、それが時間免疫の物か（巻き戻しの色を掛けない）。空・消えた床は null。</summary>
        public static (Art? Art, bool Immune) TileArt(Level level, TimedState state, ImmuneState immune, int column, int row)
        {
            if (level == null || state == null || immune == null) { throw new ArgumentNullException(nameof(level)); }
            switch (level.TileAt(column, row))
            {
                case TileKind.Solid: return (Art.Solid, false);
                case TileKind.Spike: return (Art.Spike, false);
                case TileKind.Crumble:
                    var c = state.CrumbleAt(level.IndexAt(column, row));
                    return c == TimedState.Gone ? (null, false) : (c == TimedState.Intact ? Art.Crumble : Art.CrumbleArmed, false);
                case TileKind.Door: return (state.DoorOpen ? Art.DoorOpen : Art.DoorClosed, false);
                case TileKind.TimedSwitch: return (state.DoorOpen ? Art.TimedSwitchOn : Art.TimedSwitch, false);
                case TileKind.GreenSwitch: return (immune.IsPressed(level.IndexAt(column, row)) ? Art.GreenSwitchOn : Art.GreenSwitch, true);
                case TileKind.Goal: return (immune.AllPressed ? Art.GoalOpen : Art.GoalClosed, true);
                default: return (null, false);
            }
        }

        private void Place(SpriteRenderer r, Art art, Vector3 position, Color color, int order)
        {
            r.enabled = true;
            r.sprite = SpriteOf(art);
            r.drawMode = SpriteDrawMode.Simple;
            r.color = color;
            r.sortingOrder = order;
            r.transform.localPosition = position;
            r.flipX = false;
        }
    }
}
