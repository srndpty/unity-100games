using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.Core
{
    /// <summary>ログの検算の結果。</summary>
    public sealed class AuditReport
    {
        internal AuditReport(string? error, int entries, int forwards, int rewinds, int rewindMatches, int immuneMatches)
        {
            Error = error;
            Entries = entries;
            Forwards = forwards;
            Rewinds = rewinds;
            RewindMatches = rewindMatches;
            ImmuneMatches = immuneMatches;
        }

        /// <summary>最初に見つけた不一致（なければ null）。</summary>
        public string? Error { get; }

        public bool Ok => Error == null;

        public int Entries { get; }
        public int Forwards { get; }
        public int Rewinds { get; }

        /// <summary>巻き戻した後の時限のハッシュが、同じ世界の時刻に記録したハッシュと一致した数。</summary>
        public int RewindMatches { get; }

        /// <summary>免疫のハッシュが、免疫物だけを進めた値と一致した数。</summary>
        public int ImmuneMatches { get; }

        public override string ToString() => Ok
            ? string.Format(CultureInfo.InvariantCulture, "OK 行 {0}・進む {1}・巻き戻し {2}・巻き戻しの一致 {3}・免疫の一致 {4}", Entries, Forwards, Rewinds, RewindMatches, ImmuneMatches)
            : "NG " + Error;
    }

    /// <summary>
    /// ログだけを入力に、状態の整合性を検算する。
    /// <list type="number">
    /// <item>再実行：始めの状態からログの操作をやり直すと、全ての行が一致する。</item>
    /// <item>巻き戻しの一致：巻き戻した後の時限のハッシュが、今の時間の流れで同じ世界の時刻に記録したハッシュと一致する。</item>
    /// <item>免疫の独立：免疫のハッシュが、免疫物だけを（ログの押下の出来事とともに）進めた値と一致する。</item>
    /// </list>
    /// 2 と 3 は <see cref="RewindRun"/> を使わない独立の計算で、1 は記録した操作の再現性を確かめる。
    /// </summary>
    public static class LogAudit
    {
        public static AuditReport Check(Level level, RewindConfig config, TimeLog log)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (log == null) { throw new ArgumentNullException(nameof(log)); }

            int forwards = 0, rewinds = 0, rewindMatches = 0, immuneMatches = 0;
            AuditReport Fail(int index, string message) =>
                new($"{index.ToString(CultureInfo.InvariantCulture)} 行目: {message}", log.Count, forwards, rewinds, rewindMatches, immuneMatches);

            if (log.Schema != TimeLog.CurrentSchema) { return Fail(0, $"ログの形式の版が {log.Schema} です（{TimeLog.CurrentSchema} が必要）。"); }
            if (log.LevelFingerprint != level.Fingerprint) { return Fail(0, "違う問題のログです（問題の指紋が一致しません）。"); }
            if (log.ConfigFingerprint != config.Fingerprint()) { return Fail(0, "違う設定のログです（設定の指紋が一致しません）。"); }
            if (log.Overflowed) { return Fail(log.Count, "ログが上限であふれています。"); }
            if (log.Count == 0 || log[0].Kind != TickKind.Restart) { return Fail(0, "最初の行が始めの状態ではありません。"); }

            // 1. 再実行
            var replayLog = new TimeLog(log.Limit);
            var run = new RewindRun(level, config, replayLog);
            for (var i = 1; i < log.Count; i++)
            {
                var entry = log[i];
                switch (entry.Kind)
                {
                    case TickKind.Forward:
                        run.Tick(entry.Input, false);
                        break;
                    case TickKind.Rewind:
                        run.Tick(PlayerInput.None, true);
                        break;
                    case TickKind.Wait:
                    case TickKind.Ignored:
                        run.Tick(PlayerInput.None, false);
                        break;
                    case TickKind.Restart:
                        run.Restart();
                        break;
                    default:
                        return Fail(i, "未知の種類です。");
                }
            }

            for (var i = 0; i < log.Count; i++)
            {
                if (i >= replayLog.Count || !Same(log[i], replayLog[i]))
                {
                    var actual = i < replayLog.Count ? replayLog[i].ToString() : "なし";
                    return Fail(i, $"再実行と一致しません（記録 {log[i]}・再実行 {actual}）。");
                }
            }

            // 2・3. 巻き戻しの一致と免疫の独立
            var timeline = new Dictionary<long, uint>();
            var immune = new ImmuneState(level);
            var speed = config.RewindSpeed;
            for (var i = 0; i < log.Count; i++)
            {
                var entry = log[i];
                var previous = i > 0 ? log[i - 1] : entry;
                switch (entry.Kind)
                {
                    case TickKind.Restart:
                        timeline.Clear();
                        immune = new ImmuneState(level);
                        if (entry.WorldTick != 0) { return Fail(i, "やり直しの後の世界の時刻が 0 ではありません。"); }
                        timeline[0] = entry.TimedHash;
                        break;
                    case TickKind.Forward:
                        forwards++;
                        if (entry.WorldTick != previous.WorldTick + 1) { return Fail(i, "進む Tick で世界の時刻が 1 進んでいません。"); }
                        immune.ImmuneTick++;
                        for (var bit = 0; bit < 31; bit++)
                        {
                            if ((entry.PressedMask & (1 << bit)) == 0) { continue; }
                            if (bit >= immune.GreenCount || !immune.Press(bit)) { return Fail(i, "押せない緑のスイッチが押されています。"); }
                        }

                        timeline[entry.WorldTick] = entry.TimedHash;
                        break;
                    case TickKind.Rewind:
                        rewinds++;
                        if (entry.PressedMask != 0) { return Fail(i, "巻き戻しの Tick に緑のスイッチが押されています。"); }
                        var back = previous.WorldTick - entry.WorldTick;
                        if (back < 0 || back > speed) { return Fail(i, "巻き戻しで戻った Tick 数が範囲外です。"); }
                        if (!timeline.TryGetValue(entry.WorldTick, out var recorded) || recorded != entry.TimedHash)
                        {
                            return Fail(i, "巻き戻した後の時限の状態が、同じ時刻の記録と一致しません。");
                        }

                        rewindMatches++;
                        immune.ImmuneTick++;
                        break;
                    default:
                        if (entry.WorldTick != previous.WorldTick || entry.TimedHash != previous.TimedHash || entry.PressedMask != 0)
                        {
                            return Fail(i, "止まっている Tick で時限の状態が変わっています。");
                        }

                        break;
                }

                if (immune.ImmuneTick != entry.ImmuneTick || immune.Hash() != entry.ImmuneHash)
                {
                    return Fail(i, "免疫の状態が、免疫物だけを進めた値と一致しません。");
                }

                immuneMatches++;
            }

            return new AuditReport(null, log.Count, forwards, rewinds, rewindMatches, immuneMatches);
        }

        private static bool Same(LogEntry a, LogEntry b) =>
            a.Kind == b.Kind && a.Input == b.Input && a.WorldTick == b.WorldTick && a.ImmuneTick == b.ImmuneTick &&
            a.TimedHash == b.TimedHash && a.ImmuneHash == b.ImmuneHash && a.PressedMask == b.PressedMask;
    }
}
