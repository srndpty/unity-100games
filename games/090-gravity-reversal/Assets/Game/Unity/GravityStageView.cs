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
        Wall,
        Lock,
        Spike,
        Goal,
        Player,
        PlayerFallen,
    }

    /// <summary>
    /// 部屋の描画。1 マス = 1 盤の単位で、Core の行 0（一番下）を盤の y = 0 に置き、部屋の中心をワールドの原点に置く
    /// （カメラは原点を中心に回るので、回っても部屋は画面の中央に留まる）。マスの絵の基準点は左下、自機の基準点は中心。
    /// 自機は箱の中心に置き、重力の向きだけ回す（頭が重力と反対を向く）。その Tick の状態をそのまま描き、補間しない。
    /// </summary>
    public sealed class GravityStageView : MonoBehaviour
    {
        /// <summary>部屋を収める正方形の一辺（ワールド座標）。縦 15 の画面で、上の帯（84 px）と下の帯（96 px）に掛からない。</summary>
        public const float BoardSide = 12.2f;

        public const int TilePool = RoomBook.MaxSize * RoomBook.MaxSize;

        public const int BackdropOrder = 0;
        public const int TileOrder = 10;
        public const int PlayerOrder = 40;

        [SerializeField] private Transform? _boardRoot;
        [SerializeField] private SpriteRenderer? _backdrop;
        [SerializeField] private SpriteRenderer[] _tiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _player;
        [SerializeField] private Sprite[] _sprites = Array.Empty<Sprite>();

        public Transform? BoardRoot => _boardRoot;
        public SpriteRenderer? PlayerRenderer => _player;
        public IReadOnlyList<SpriteRenderer> Tiles => _tiles;

        /// <summary>最後に描いた部屋の番号（0 から。描いていなければ -1）。</summary>
        public int ShownRoom { get; private set; } = -1;

        public static int ArtCount => Enum.GetValues(typeof(Art)).Length;

        public Sprite? SpriteOf(Art art) => (int)art < _sprites.Length ? _sprites[(int)art] : null;

        /// <summary>マス（列・行）を描く置き場。</summary>
        public SpriteRenderer TileRenderer(Room room, int column, int row)
        {
            if (room == null) { throw new ArgumentNullException(nameof(room)); }
            return _tiles[(row * room.Size) + column];
        }

        /// <summary>Prefab の組み立ての誤り（ビルド前の検証）：置き場・背景・自機がない、置き場が足りない・空・重複している、絵が足りない。</summary>
        public IReadOnlyList<string> StructureProblems()
        {
            var problems = new List<string>();
            if (_boardRoot == null) { problems.Add("盤の置き場（_boardRoot）がありません"); }
            if (_backdrop == null) { problems.Add("背景（_backdrop）がありません"); }
            if (_player == null) { problems.Add("自機（_player）がありません"); }
            if (_tiles.Length < TilePool) { problems.Add($"マスの置き場が {_tiles.Length} 個（{TilePool} 個必要）"); }
            var all = new HashSet<SpriteRenderer>();
            for (var i = 0; i < _tiles.Length; i++)
            {
                if (_tiles[i] == null) { problems.Add($"マスの置き場 {i} が空です"); }
                else if (!all.Add(_tiles[i])) { problems.Add($"{_tiles[i].name} が 2 つの置き場にあります"); }
            }

            if (_player != null && !all.Add(_player)) { problems.Add("自機が他の置き場と同じ Renderer です"); }
            if (_backdrop != null && !all.Add(_backdrop)) { problems.Add("背景が他の置き場と同じ Renderer です"); }
            if (_sprites.Length != ArtCount) { problems.Add($"絵が {_sprites.Length} 枚（{ArtCount} 枚必要）"); }
            for (var i = 0; i < _sprites.Length; i++)
            {
                if (_sprites[i] == null) { problems.Add($"絵 {(Art)i} がありません"); }
            }

            return problems;
        }

        /// <summary>部屋の大きさに合わせた拡大率（一辺 <see cref="BoardSide"/> の正方形に収める）。</summary>
        public static float ScaleFor(Room room)
        {
            if (room == null) { throw new ArgumentNullException(nameof(room)); }
            return BoardSide / room.Size;
        }

        /// <summary>Core の座標（1 マス = 256）を盤の局所座標（1 マス = 1）にする。</summary>
        public static Vector3 Local(int x, int y) => new(x / (float)Units.Tile, y / (float)Units.Tile, 0f);

        /// <summary>盤の局所座標をワールド座標にする（部屋の中心が原点）。</summary>
        public static Vector3 World(Room room, Vector3 local)
        {
            if (room == null) { throw new ArgumentNullException(nameof(room)); }
            var scale = ScaleFor(room);
            return (local - new Vector3(room.Size / 2f, room.Size / 2f, 0f)) * scale;
        }

        /// <summary>自機の絵の回転（度）。頭が重力と反対を向く。カメラの回転と同じ表を使う。</summary>
        public static float PlayerDegrees(Gravity gravity) => GravityFrame.CameraDegrees(gravity);

        /// <summary>今の状態を描く。</summary>
        public void Show(Room room, Player player, bool fallen)
        {
            if (room == null || player == null) { throw new ArgumentNullException(nameof(room)); }
            if (_boardRoot == null || _backdrop == null || _player == null) { throw new InvalidOperationException("Stage の置き場が足りません（ビルド前の検証で拒否する組み立て）。"); }
            if (room.Size * room.Size > _tiles.Length) { throw new InvalidOperationException("マスの置き場が足りません。"); }

            var scale = ScaleFor(room);
            _boardRoot.localScale = new Vector3(scale, scale, 1f);
            _boardRoot.localPosition = new Vector3(-room.Size * scale / 2f, -room.Size * scale / 2f, 0f);
            _boardRoot.localRotation = Quaternion.identity;
            _backdrop.sprite = SpriteOf(Art.Backdrop);
            _backdrop.drawMode = SpriteDrawMode.Tiled;
            _backdrop.size = new Vector2(room.Size, room.Size);
            _backdrop.transform.localPosition = Vector3.zero;
            _backdrop.sortingOrder = BackdropOrder;
            ShownRoom = room.Index;

            var n = 0;
            for (var row = 0; row < room.Size; row++)
            {
                for (var column = 0; column < room.Size; column++)
                {
                    var r = _tiles[n++];
                    var art = TileArt(room.TileAt(column, row));
                    if (art == null)
                    {
                        r.enabled = false;
                        continue;
                    }

                    r.enabled = true;
                    r.sprite = SpriteOf(art.Value);
                    r.sortingOrder = TileOrder;
                    r.transform.localPosition = new Vector3(column, row, 0f);
                }
            }

            for (; n < _tiles.Length; n++) { _tiles[n].enabled = false; }

            var body = player.Body;
            _player.enabled = true;
            _player.sprite = SpriteOf(fallen ? Art.PlayerFallen : Art.Player);
            _player.sortingOrder = PlayerOrder;
            _player.transform.localPosition = Local(body.X + (body.Width / 2), body.Y + (body.Height / 2));
            _player.transform.localRotation = Quaternion.Euler(0f, 0f, PlayerDegrees(player.Gravity));
            _player.flipX = player.Facing < 0;
        }

        /// <summary>マスの絵。空・始めは null。</summary>
        public static Art? TileArt(TileKind kind) => kind switch
        {
            TileKind.Wall => Art.Wall,
            TileKind.Lock => Art.Lock,
            TileKind.Spike => Art.Spike,
            TileKind.Goal => Art.Goal,
            _ => null,
        };
    }
}
