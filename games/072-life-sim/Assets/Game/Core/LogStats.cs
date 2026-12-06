using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 行動根拠ログから数える、空回り（ライブロック）の指標。行動のない Tick が続くことだけを見る検査では、
    /// 中断して選び直すことを毎 Tick 繰り返す住人を見逃すので、ログの終えた記録の並びで数える。
    /// </summary>
    public readonly struct LogStats
    {
        private LogStats(int starts, int completed, int interrupted, int longestStreak, int sameRestarts)
        {
            Starts = starts;
            Completed = completed;
            Interrupted = interrupted;
            LongestInterruptStreak = longestStreak;
            SameRestarts = sameRestarts;
        }

        /// <summary>選んだ記録の数。</summary>
        public int Starts { get; }

        /// <summary>最後まで終えた記録の数。</summary>
        public int Completed { get; }

        /// <summary>割り込み（飢餓・睡眠 0・出勤・指示への切り替え・出勤に遅れた）で終えた記録の数。</summary>
        public int Interrupted { get; }

        /// <summary>同じ理由の割り込みが、他の終わり方を挟まずに続いた最長の回数。</summary>
        public int LongestInterruptStreak { get; }

        /// <summary>割り込みで終えた直後に、同じ行動・同じ家具を選び直した回数（中断した意味がない選び直し）。</summary>
        public int SameRestarts { get; }

        /// <summary>同じ理由の割り込みの連続がこれを超えたら空回り（既定値のシード 1〜40 では最大 1）。</summary>
        public const int StreakLimit = 3;

        /// <summary>中断の直後の同じ行動の選び直しがこれを超えたら空回り（既定値では 0）。</summary>
        public const int SameRestartLimit = 2;

        /// <summary>選んだ行動のうち割り込みで終えた割合（%）がこれを超えたら空回り（既定値では最大 25%）。</summary>
        public const int InterruptPercentLimit = 50;

        /// <summary>空回りしている：同じ理由の割り込みが続く・中断した行動をすぐ選び直す・選んだ行動の多くを中断する。</summary>
        public bool Churning =>
            LongestInterruptStreak > StreakLimit || SameRestarts > SameRestartLimit || (long)Interrupted * 100 > (long)Starts * InterruptPercentLimit;

        public static bool IsInterrupt(ReasonKind reason) =>
            reason is ReasonKind.StarvingInterrupt or ReasonKind.ExhaustedInterrupt or ReasonKind.WorkInterrupt or ReasonKind.Superseded or ReasonKind.TooLate;

        public static LogStats Of(IReadOnlyList<LogEntry> log)
        {
            if (log == null) { throw new ArgumentNullException(nameof(log)); }
            int starts = 0, completed = 0, interrupted = 0, longest = 0, streak = 0, same = 0;
            var lastReason = ReasonKind.None;
            LogEntry? lastInterrupt = null;
            foreach (var e in log)
            {
                if (!e.IsEnd)
                {
                    starts++;
                    if (lastInterrupt != null && lastInterrupt.Action == e.Action && lastInterrupt.Furniture == e.Furniture) { same++; }
                    lastInterrupt = null;
                    continue;
                }

                if (e.Reason == ReasonKind.Completed) { completed++; }
                if (!IsInterrupt(e.Reason))
                {
                    streak = 0;
                    lastReason = ReasonKind.None;
                    lastInterrupt = null;
                    continue;
                }

                interrupted++;
                streak = e.Reason == lastReason ? streak + 1 : 1;
                lastReason = e.Reason;
                longest = Math.Max(longest, streak);
                lastInterrupt = e;
            }

            return new LogStats(starts, completed, interrupted, longest, same);
        }

        public override string ToString() => $"選んだ {Starts}・終えた {Completed}・割り込み {Interrupted}・同じ理由の割り込みの連続 {LongestInterruptStreak}・同じ行動の選び直し {SameRestarts}";
    }
}
