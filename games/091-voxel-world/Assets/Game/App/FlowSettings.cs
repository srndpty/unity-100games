using System;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>遊んで決める画面の値（Tick 単位、60 Tick = 1 秒）。Unity の設定アセットから写す。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;
        public const int MaxTicks = TickRate * 5;
        public const int MaxSensitivity = Trig.FullTurn / 36;

        /// <summary>メニューで方向キーを押し続けたとき、2 回目が出るまでの Tick。</summary>
        public int RepeatDelayTicks { get; set; } = 14;

        /// <summary>3 回目以降の間隔の Tick。</summary>
        public int RepeatIntervalTicks { get; set; } = 7;

        /// <summary>目標を達成してから結果の画面に移るまでの Tick。</summary>
        public int GoalDelayTicks { get; set; } = 60;

        /// <summary>マウス 1 ピクセルあたりの視点の回転（角度単位。<see cref="Trig.FullTurn"/> が 1 周）。</summary>
        public int MouseSensitivity { get; set; } = 32;

        /// <summary>マウスの上下を逆にする。</summary>
        public bool InvertY { get; set; }

        /// <summary>範囲外の値を理由付きで返す（null なら正しい）。</summary>
        public string? Validate()
        {
            if (RepeatDelayTicks < 1 || RepeatDelayTicks > MaxTicks) { return $"RepeatDelayTicks は 1〜{MaxTicks} です（{RepeatDelayTicks}）。"; }
            if (RepeatIntervalTicks < 1 || RepeatIntervalTicks > MaxTicks) { return $"RepeatIntervalTicks は 1〜{MaxTicks} です（{RepeatIntervalTicks}）。"; }
            if (GoalDelayTicks < 0 || GoalDelayTicks > MaxTicks) { return $"GoalDelayTicks は 0〜{MaxTicks} です（{GoalDelayTicks}）。"; }
            if (MouseSensitivity < 1 || MouseSensitivity > MaxSensitivity) { return $"MouseSensitivity は 1〜{MaxSensitivity} です（{MouseSensitivity}）。"; }
            return null;
        }

        public FlowSettings Validated()
        {
            var error = Validate();
            if (error != null) { throw new ArgumentException(error); }
            return this;
        }

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();
    }
}
