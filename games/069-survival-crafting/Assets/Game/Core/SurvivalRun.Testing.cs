using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>テストから場面を直接作る口（InternalsVisibleTo で Core・App・PlayMode のテストにだけ見える）。保存則は保つ。</summary>
    public sealed partial class SurvivalRun
    {
        /// <summary>品目を所持品に加える（生まれた数にも数える）。入らなければ例外。</summary>
        internal void Give(ItemKind item, int count)
        {
            Commit(new Transaction().Add(item, count));
            Ledger.Produce(item, count);
        }

        /// <summary>プレイヤーの中心を点に置き、向きを決める（採集は止める）。固体に重なるなら例外。</summary>
        internal void PlaceCenter(Vec2i center, Facing facing)
        {
            var size = Rules.PlayerSize;
            var box = new Box(center.X - (size / 2), center.Y - (size / 2), size, size);
            if (SolidQuery.Overlaps(this, box)) { throw new InvalidOperationException($"固体に重なる位置 {center}"); }
            StopGather();
            _player = box;
            Facing = facing;
        }

        /// <summary>マス (x, y) の中心に立たせる。</summary>
        internal void Stand(int x, int y, Facing facing) => PlaceCenter(CellCenter(Rules.Map, Rules.Map.Cell(x, y)), facing);

        internal void SetTick(long tick) => Tick = tick;

        internal void SetBody(int health, int hunger)
        {
            Health = health;
            Hunger = hunger;
        }

        /// <summary>マスに火を置く（もうあれば燃料だけ替える）。</summary>
        internal void SetFire(int cell, FireKind kind, int fuel)
        {
            if (_fire[cell] == FireKind.None) { _fireCells.Add(cell); }
            _fire[cell] = kind;
            _fuel[cell] = fuel;
            LightingVersion++;
        }

        internal void SetTorch(int fuel)
        {
            TorchFuel = fuel;
            LightingVersion++;
        }
    }
}
