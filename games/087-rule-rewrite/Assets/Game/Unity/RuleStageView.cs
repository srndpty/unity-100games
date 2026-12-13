#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using Resolution = Game.Core.Resolution;

namespace Game.Unity
{
    /// <summary>
    /// 盤の描画。物と文字は使い回す SpriteRenderer の置き場に描く。絵は語の名前で引く（「thing:BOT」「text:IS」）。
    /// 成り立っている文の文字は明るく、成り立たない文字は暗く描く。滑る演出は直前の盤からの補間だけで、規則は Core で確定済み。
    /// </summary>
    public sealed class RuleStageView : MonoBehaviour
    {
        /// <summary>盤を収める範囲（ワールド座標）。右側は HUD の規則の一覧に空ける。</summary>
        public static readonly Rect BoardArea = new(-13f, -6.1f, 18.6f, 11.9f);

        public const float MaxCellSize = 1.45f;
        public const int PoolSize = LevelBook.MaxWidth * LevelBook.MaxHeight;

        public static readonly Color InactiveText = new(0.42f, 0.42f, 0.48f, 1f);

        private const int FloorOrder = 0;

        [SerializeField] private Transform? _boardRoot;
        [SerializeField] private SpriteRenderer? _floor;
        [SerializeField] private SpriteRenderer[] _pieces = Array.Empty<SpriteRenderer>();
        [SerializeField] private string[] _spriteKeys = Array.Empty<string>();
        [SerializeField] private Sprite[] _sprites = Array.Empty<Sprite>();

        private readonly Dictionary<string, Sprite> _byKey = new();
        private readonly Dictionary<int, Piece> _previous = new();
        private int _shown;

        public Transform? BoardRoot => _boardRoot;
        public int ShownCount => _shown;
        public IReadOnlyList<SpriteRenderer> PieceRenderers => _pieces;

        public static string ThingKey(string noun) => "thing:" + noun;

        public static string TextKey(string word) => "text:" + word;

        /// <summary>語データの全ての語に絵があるかを確かめ、足りない語を返す（ビルド前の検証）。</summary>
        public IReadOnlyList<string> MissingSprites(WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            var keys = new HashSet<string>();
            for (int i = 0; i < _spriteKeys.Length && i < _sprites.Length; i++)
            {
                if (_sprites[i] != null) { keys.Add(_spriteKeys[i]); }
            }

            var missing = new List<string>();
            foreach (var key in RequiredKeys(words))
            {
                if (!keys.Contains(key)) { missing.Add(key); }
            }

            return missing;
        }

        /// <summary>
        /// Prefab の組み立ての誤り（ビルド前の検証）：盤の置き場・床がない、駒の置き場が足りない・空・重複している、
        /// 絵の鍵が重複している（後の絵が前の絵を上書きする）、鍵と絵の数が違う。
        /// </summary>
        public IReadOnlyList<string> StructureProblems()
        {
            var problems = new List<string>();
            if (_boardRoot == null) { problems.Add("盤の置き場（_boardRoot）がありません"); }
            if (_floor == null) { problems.Add("床（_floor）がありません"); }
            if (_pieces.Length < PoolSize) { problems.Add($"駒の置き場が {_pieces.Length} 個（{PoolSize} 個必要）"); }

            var seen = new HashSet<SpriteRenderer>();
            for (int i = 0; i < _pieces.Length; i++)
            {
                var piece = _pieces[i];
                if (piece == null) { problems.Add($"駒の置き場 {i} が空です"); }
                else if (piece == _floor || !seen.Add(piece)) { problems.Add($"駒の置き場 {i} が他と同じ Renderer（{piece.name}）です"); }
            }

            if (_spriteKeys.Length != _sprites.Length) { problems.Add($"絵の鍵が {_spriteKeys.Length} 個、絵が {_sprites.Length} 個で数が違います"); }
            var keys = new HashSet<string>();
            foreach (string key in _spriteKeys)
            {
                if (!keys.Add(key)) { problems.Add($"絵の鍵 {key} が重複しています"); }
            }

            return problems;
        }

        public static IEnumerable<string> RequiredKeys(WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            foreach (string noun in words.Nouns)
            {
                yield return ThingKey(noun);
                yield return TextKey(noun);
            }

            yield return TextKey(WordBook.IsName);
            foreach (var p in words.Properties) { yield return TextKey(p.Name); }
        }

        public Sprite? SpriteOf(Glyph glyph, WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            if (_byKey.Count == 0)
            {
                for (int i = 0; i < _spriteKeys.Length && i < _sprites.Length; i++) { _byKey[_spriteKeys[i]] = _sprites[i]; }
            }

            string key = glyph.IsText ? TextKey(words.NameOf(glyph.Word)) : ThingKey(words.NounName(glyph.Noun));
            return _byKey.TryGetValue(key, out var sprite) ? sprite : null;
        }

        public static float CellSize(Board board)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            return Mathf.Min(BoardArea.width / board.Width, BoardArea.height / board.Height, MaxCellSize);
        }

        /// <summary>盤のマスの中心（盤の置き場の局所座標、1 マス = 1）。</summary>
        public static Vector3 CellLocal(Board board, float x, float y)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            return new Vector3(x - ((board.Width - 1) / 2f), ((board.Height - 1) / 2f) - y, 0f);
        }

        public Vector3 CellWorld(Board board, int x, int y) =>
            _boardRoot != null ? _boardRoot.TransformPoint(CellLocal(board, x, y)) : Vector3.zero;

        /// <summary>
        /// 盤を描く。<paramref name="previous"/> があれば、そこから今の盤へ <paramref name="progress"/>（0〜1）だけ滑らせる。
        /// 前の盤にだけある物（沈んだ・溶けた）は元の位置で薄れて消える。
        /// </summary>
        public void Show(Board board, Board? previous, float progress, RuleSet rules, Resolution resolution, WordBook words)
        {
            if (board == null || rules == null || resolution == null || words == null) { throw new ArgumentNullException(nameof(board)); }
            if (_boardRoot == null || _floor == null) { throw new InvalidOperationException("Stage の盤の置き場か床がありません（ビルド前の検証で拒否する組み立て）。"); }

            float size = CellSize(board);
            _boardRoot.localPosition = new Vector3(BoardArea.center.x, BoardArea.center.y, 0f);
            _boardRoot.localScale = new Vector3(size, size, 1f);
            _floor.size = new Vector2(board.Width, board.Height);
            _floor.transform.localPosition = Vector3.zero;
            _floor.sortingOrder = FloorOrder;

            _previous.Clear();
            bool sliding = previous != null && progress < 1f;
            if (sliding)
            {
                foreach (var p in previous!.Pieces) { _previous[p.Id] = p; }
            }

            float t = Smooth(progress);
            int n = 0;
            foreach (var piece in board.Pieces)
            {
                if (n >= _pieces.Length) { break; }
                var from = sliding && _previous.TryGetValue(piece.Id, out var old) ? old : piece;
                _previous.Remove(piece.Id);
                var position = Vector3.Lerp(CellLocal(board, from.X, from.Y), CellLocal(board, piece.X, piece.Y), t);
                Draw(_pieces[n++], piece.Glyph, position, Tint(piece, rules), Order(piece.Glyph, resolution), words);
            }

            // 前の盤にだけある物は、滑る間に薄れて消える。
            foreach (var gone in _previous.Values)
            {
                if (n >= _pieces.Length) { break; }
                var color = Tint(gone, rules);
                color.a = 1f - t;
                Draw(_pieces[n++], gone.Glyph, CellLocal(board, gone.X, gone.Y), color, Order(gone.Glyph, resolution), words);
            }

            _shown = n;
            for (int i = n; i < _pieces.Length; i++)
            {
                if (_pieces[i] != null) { _pieces[i].enabled = false; }
            }
        }

        private void Draw(SpriteRenderer target, Glyph glyph, Vector3 position, Color color, int order, WordBook words)
        {
            target.enabled = true;
            target.sprite = SpriteOf(glyph, words);
            target.color = color;
            target.sortingOrder = order;
            target.transform.localPosition = position;
            target.transform.localScale = Vector3.one;
        }

        private static Color Tint(Piece piece, RuleSet rules) =>
            piece.Glyph.IsText && !rules.IsActive(piece.Id) ? InactiveText : Color.white;

        /// <summary>描く順：床 → 沈む・熱い物 → その他 → 押せる物 → 文字 → 操作する物。</summary>
        public static int Order(Glyph glyph, Resolution resolution)
        {
            if (resolution == null) { throw new ArgumentNullException(nameof(resolution)); }
            if (glyph.IsText) { return 40; }
            var traits = resolution.TraitsOf(glyph);
            if ((traits & Trait.Controlled) != 0) { return 50; }
            if ((traits & Trait.Push) != 0) { return 30; }
            if ((traits & (Trait.Sink | Trait.Hot)) != 0) { return 10; }
            return 20;
        }

        private static float Smooth(float p)
        {
            p = Mathf.Clamp01(p);
            return p * p * (3f - (2f * p));
        }
    }
}
