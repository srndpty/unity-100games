#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 盤（床の 1 枚絵）・マスの物（柱・木箱・アイテム）・炎・爆弾・人物の Stage（Prefab）。Core の状態をその Tick のまま写すだけで、自分では状態を持たない。
    /// マスごとの部品はマスの番号順に並べ、位置は <see cref="StageLayout"/> と <see cref="Mismatch"/> で照合する。
    /// アイテムは床のマスにしか出ず、柱・木箱と同じマスに重ならないので、1 つの部品（物）で描き分ける（Prefab を小さく保つ）。
    /// </summary>
    public sealed class HanabiStage : MonoBehaviour
    {
        public const int FloorOrder = 0;
        public const int BlockOrder = 10;
        public const int BombOrder = 15;
        public const int FireOrder = 20;
        public const int FighterOrder = 25;

        /// <summary>倒れた人物を点滅させてから消すまでの Tick。</summary>
        public const int DownBlinkTicks = 45;

        [SerializeField] private SpriteRenderer? _board;
        [SerializeField] private SpriteRenderer[] _blocks = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _fires = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _bombs = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _fighters = Array.Empty<SpriteRenderer>();
        [SerializeField] private Sprite? _pillar;
        [SerializeField] private Sprite? _crate;
        [SerializeField] private Sprite? _itemFire;
        [SerializeField] private Sprite? _itemBomb;
        [SerializeField] private Sprite? _flameCross;
        [SerializeField] private Sprite? _flameH;
        [SerializeField] private Sprite? _flameV;

        public SpriteRenderer Board => _board!;

        /// <summary>マスの物（柱・木箱・アイテム）。</summary>
        public IReadOnlyList<SpriteRenderer> Blocks => _blocks;

        public IReadOnlyList<SpriteRenderer> Fires => _fires;

        /// <summary>床の 1 枚絵の中心（盤の中心のマス）。</summary>
        public static Vector3 BoardCenter => StageLayout.World((StageLayout.Width - 1) / 2, (StageLayout.Height - 1) / 2);

        public IReadOnlyList<SpriteRenderer> BombSlots => _bombs;

        public IReadOnlyList<SpriteRenderer> FighterRenderers => _fighters;

        /// <summary>試合を写す。試合が無い（タイトル）ときは、柱だけの盤と 4 隅の人物を描く。</summary>
        public void Show(BombFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var match = flow.Match;
            if (match == null)
            {
                ShowEmpty();
                return;
            }

            var arena = match.Arena;
            var tick = match.Tick;
            for (var cell = 0; cell < StageLayout.CellCount; cell++)
            {
                var c = cell % StageLayout.Width;
                var r = cell / StageLayout.Width;
                var tile = arena.TileAt(cell);
                var item = arena.VisibleItem(cell);
                var block = _blocks[cell];
                block.enabled = tile != Tile.Floor || item != Item.None;
                block.sprite = tile == Tile.Hard ? _pillar : tile == Tile.Soft ? _crate : item == Item.Fire ? _itemFire : _itemBomb;
                block.transform.localScale = Vector3.one;
                block.color = Color.white;
                if (tile == Tile.Soft && arena.IsBreaking(cell))
                {
                    // 燃えて崩れる木箱：残りの炎に合わせて小さく、赤く
                    var left = Mathf.Clamp01(arena.Fire(cell) / (float)match.Config.FireTicks);
                    block.transform.localScale = Vector3.one * (0.55f + (0.45f * left));
                    block.color = new Color(1f, 0.45f + (0.4f * left), 0.3f, 1f);
                }


                var fire = _fires[cell];
                fire.enabled = arena.IsBurning(cell);
                if (fire.enabled)
                {
                    var horizontal = Burning(arena, c - 1, r) || Burning(arena, c + 1, r);
                    var vertical = Burning(arena, c, r - 1) || Burning(arena, c, r + 1);
                    fire.sprite = horizontal && !vertical ? _flameH : vertical && !horizontal ? _flameV : _flameCross;
                    var flicker = (tick + cell) % 6 < 3 ? 1f : 0.86f;
                    fire.color = new Color(1f, flicker, flicker, 1f);
                }
            }

            for (var i = 0; i < _bombs.Length; i++)
            {
                var slot = _bombs[i];
                slot.enabled = i < match.Bombs.Count;
                if (!slot.enabled) { continue; }
                var bomb = match.Bombs[i];
                slot.transform.localPosition = StageLayout.WorldOfCell(bomb.Cell);

                // 導火線が短いほど速く脈打つ
                var period = bomb.Fuse > 60 ? 30 : 10;
                var phase = (tick % period) / (float)period;
                slot.transform.localScale = Vector3.one * (0.92f + (0.1f * Mathf.Abs((phase * 2f) - 1f)));
            }

            for (var seat = 0; seat < Match.Seats; seat++)
            {
                var f = match.Fighters[seat];
                var r = _fighters[seat];
                var since = tick - f.DownTick;
                r.enabled = f.Present && (f.Alive || (since < DownBlinkTicks && since % 6 < 3));
                if (!r.enabled) { continue; }

                // 歩いた距離で小さく弾ませる
                var bob = f.Alive && f.Moved && (f.Walked / 64) % 2 == 1 ? 0.06f : 0f;
                r.transform.localPosition = StageLayout.WorldOfBody(f.Body.X, f.Body.Y) + new Vector3(0f, bob, 0f);
                r.flipX = f.Facing == Dir.Left;
                r.color = f.Alive ? Color.white : new Color(1f, 0.5f, 0.5f, 0.8f);
            }
        }

        private void ShowEmpty()
        {
            for (var cell = 0; cell < StageLayout.CellCount; cell++)
            {
                var c = cell % StageLayout.Width;
                var r = cell / StageLayout.Width;
                _blocks[cell].enabled = Arena.IsStandardPillar(StageLayout.Width, StageLayout.Height, c, r);
                _blocks[cell].sprite = _pillar;
                _blocks[cell].transform.localScale = Vector3.one;
                _blocks[cell].color = Color.white;
                _fires[cell].enabled = false;
            }

            foreach (var b in _bombs) { b.enabled = false; }
            for (var seat = 0; seat < Match.Seats; seat++)
            {
                var r = _fighters[seat];
                r.enabled = true;
                r.flipX = false;
                r.color = Color.white;
                r.transform.localPosition = StageLayout.World(Arena.SpawnColumn(StageLayout.Width, seat), Arena.SpawnRow(StageLayout.Height, seat));
            }
        }

        private static bool Burning(Arena arena, int column, int row) => arena.InBounds(column, row) && arena.IsBurning(arena.Index(column, row));

        /// <summary>Prefab が期待する構成と合わなければ理由を返す。</summary>
        public string? Mismatch()
        {
            if (_board == null || _board.sprite == null) { return "床の 1 枚絵がない"; }
            if ((_board.transform.localPosition - BoardCenter).sqrMagnitude > 1e-6f || _board.sortingOrder != FloorOrder) { return "床の位置か描画順が違う"; }
            if (_pillar == null || _crate == null || _itemFire == null || _itemBomb == null || _flameCross == null || _flameH == null || _flameV == null)
            {
                return "スプライトが足りない";
            }

            var n = StageLayout.CellCount;
            if (_blocks.Length != n || _fires.Length != n)
            {
                return $"マスの部品の数が違う（物 {_blocks.Length}・炎 {_fires.Length}、{n}）";
            }

            if (_bombs.Length != StageLayout.BombSlots) { return $"爆弾の枠が {_bombs.Length}（{StageLayout.BombSlots}）"; }
            if (_fighters.Length != Match.Seats) { return $"人物が {_fighters.Length}（{Match.Seats}）"; }
            for (var cell = 0; cell < n; cell++)
            {
                var at = StageLayout.WorldOfCell(cell);
                var parts = new[] { (_blocks[cell], BlockOrder), (_fires[cell], FireOrder) };
                foreach (var (part, order) in parts)
                {
                    if (part == null) { return $"マス {cell} の部品がない"; }
                    if ((part.transform.localPosition - at).sqrMagnitude > 1e-6f) { return $"マス {cell} の {part.name} の位置が {part.transform.localPosition}（{at}）"; }
                    if (part.sortingOrder != order) { return $"マス {cell} の {part.name} の描画順が {part.sortingOrder}（{order}）"; }
                }
            }

            foreach (var b in _bombs)
            {
                if (b == null || b.sortingOrder != BombOrder) { return "爆弾の枠の部品か描画順が違う"; }
            }

            foreach (var f in _fighters)
            {
                if (f == null || f.sortingOrder != FighterOrder || f.sprite == null) { return "人物の部品・描画順・スプライトが違う"; }
            }

            return null;
        }
    }
}
