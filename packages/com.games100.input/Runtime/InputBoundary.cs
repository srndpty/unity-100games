using System;

namespace Games100.Input
{
    /// <summary>Flow ごとに持つ入力版と発生時刻の下限。初期版は 0 で、すべての有限時刻を許す。</summary>
    public sealed class InputBoundary
    {
        private int _version;
        private double _since = double.MinValue;

        /// <summary>入力を受信したとき、または画面を描いたときに保存する版。</summary>
        public int Version => _version;

        /// <summary>入力の意味が変わるときに版を進める。古い時刻でも下限は戻さない。</summary>
        public void Change(double time)
        {
            RequireFinite(time, nameof(time));
            _version = checked(_version + 1);
            _since = Math.Max(_since, time);
        }

        /// <summary>フォーカス復帰などで、版を維持したまま下限を引き上げる。</summary>
        public void Restore(double time)
        {
            RequireFinite(time, nameof(time));
            _since = Math.Max(_since, time);
        }

        /// <summary>受信版と明示された発生時刻を照合する。解放にも適用するかは呼び出し側が決める。</summary>
        public bool Accept(int receivedVersion, double eventTime) =>
            receivedVersion == _version && double.IsFinite(eventTime) && eventTime >= _since;

        /// <summary>発生時刻を省略した入力に使う時刻を返す。時計と下限は更新しない。</summary>
        public double Untimed(double clock)
        {
            RequireFinite(clock, nameof(clock));
            return Math.Max(clock, _since);
        }

        private static void RequireFinite(double time, string parameter)
        {
            if (!double.IsFinite(time)) { throw new ArgumentOutOfRangeException(parameter); }
        }
    }
}
