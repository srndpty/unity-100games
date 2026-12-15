#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// カメラの回転。重力の向きの表（<see cref="GravityFrame.CameraDegrees"/>）で、重力がいつも画面の下になるよう回す。
    /// 切り替えた後の <see cref="GravityConfig.TurnTicks"/> の間は、前の向きから近い回り方で回る（半回転は反時計回り）。
    /// 角度は Core の Tick（切り替えてからの Tick）だけで決まり、撮影すると同じ絵になる。
    /// </summary>
    public static class GravityCamera
    {
        /// <summary>カメラの z の回転（度）。</summary>
        public static float Degrees(Gravity previous, Gravity current, int sinceTurn, int turnTicks)
        {
            float to = GravityFrame.CameraDegrees(current);
            if (turnTicks <= 0 || sinceTurn >= turnTicks || previous == current) { return to; }
            var quarters = ((((int)current - (int)previous) % GravityFrame.Count) + GravityFrame.Count) % GravityFrame.Count;
            var delta = quarters == 3 ? -90f : quarters * 90f;
            var t = Mathf.Clamp01(sinceTurn / (float)turnTicks);
            var smooth = t * t * (3f - (2f * t));
            return GravityFrame.CameraDegrees(previous) + (delta * smooth);
        }

        public static float Degrees(Player player, int turnTicks) =>
            player == null ? 0f : Degrees(player.PreviousGravity, player.Gravity, player.SinceTurn, turnTicks);
    }
}
