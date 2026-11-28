using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 人物の移動。進む向きと直交するずれがあるとき、重なっている 2 本の通路のうち
    /// 進む先のマスが空いていて、ずれが角の補助以下のもの（近い方を優先）へ、まず速さの分だけ寄せる。
    /// 残った速さで進む向きに動かし、固体の手前で止める（tile-motion の <see cref="BodyMotion"/>）。
    /// </summary>
    public static class FighterMotion
    {
        public static void Move(ISolidGrid grid, ref Box body, Dir dir, int speed, int assist)
        {
            if (dir == Dir.None || speed <= 0) { return; }
            var horizontal = Dirs.IsHorizontal(dir);
            var step = Dirs.Dx(dir) + Dirs.Dy(dir);

            // 直交する軸の位置（横に進むなら y）
            var across = horizontal ? body.Y : body.X;
            var lane = Units.FloorDiv(across, Units.Tile);
            var offset = across - (lane * Units.Tile);
            if (offset != 0)
            {
                // 下（左）の通路までは offset、上（右）の通路までは Tile − offset
                var along = horizontal ? Units.FloorDiv(body.X + (Units.Tile / 2), Units.Tile) : Units.FloorDiv(body.Y + (Units.Tile / 2), Units.Tile);
                var nearLow = offset <= Units.Tile - offset;
                var shift = 0;
                for (var pass = 0; pass < 2 && shift == 0; pass++)
                {
                    var low = nearLow == (pass == 0);
                    var distance = low ? offset : Units.Tile - offset;
                    var target = low ? lane : lane + 1;
                    if (distance > assist) { continue; }
                    var solid = horizontal ? grid.IsSolid(along + step, target) : grid.IsSolid(target, along + step);
                    if (!solid) { shift = low ? -Math.Min(speed, distance) : Math.Min(speed, distance); }
                }

                if (shift != 0)
                {
                    if (horizontal) { BodyMotion.MoveY(grid, ref body, shift); }
                    else { BodyMotion.MoveX(grid, ref body, shift); }
                    speed -= Math.Abs(shift);
                }
            }

            if (speed <= 0) { return; }
            if (horizontal) { BodyMotion.MoveX(grid, ref body, step * speed); }
            else { BodyMotion.MoveY(grid, ref body, step * speed); }
        }
    }
}
