#nullable enable
using System;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>HUD のアイコン：タイル帳のテクスチャから 1 タイルずつ切り出したスプライト。作った側（<see cref="TomoshibiGame"/>）が破棄する。</summary>
    public sealed class TomoshibiIcons : IDisposable
    {
        private readonly Sprite?[] _sprites = new Sprite?[TomoshibiAtlas.Count];
        private readonly Texture2D _atlas;

        public TomoshibiIcons(Texture2D atlas)
        {
            _atlas = atlas != null ? atlas : throw new ArgumentNullException(nameof(atlas));
        }

        /// <summary>タイル <paramref name="tile"/> のスプライト（初めて使うときに作る）。</summary>
        public Sprite Get(int tile)
        {
            if (tile < 0 || tile >= _sprites.Length) { throw new ArgumentOutOfRangeException(nameof(tile)); }
            var s = _sprites[tile];
            if (s != null) { return s; }
            var o = TomoshibiAtlas.Origin(tile);
            s = Sprite.Create(_atlas, new Rect(o.x, o.y, TomoshibiAtlas.Tile, TomoshibiAtlas.Tile), new Vector2(0.5f, 0.5f), TomoshibiAtlas.Tile);
            s.name = "Icon_" + tile;
            _sprites[tile] = s;
            return s;
        }

        public void Dispose()
        {
            for (var i = 0; i < _sprites.Length; i++)
            {
                if (_sprites[i] != null) { UnityEngine.Object.Destroy(_sprites[i]); }
                _sprites[i] = null;
            }
        }
    }
}
