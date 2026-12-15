using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;

namespace Game.Core.Tests
{
    /// <summary>テスト用の小さな譜面集と、入力の列を作る補助。</summary>
    internal static class Lab
    {
        public const string MimicText =
            "game mimic\ntitle 手本\nbars 6\ntempo 0 120\ntempo 3 150\nnote 2 速くなる\n" +
            "cue 1 x...x...x.x.....\nhit 2 x...x...x.x.....\n" +
            "cue 3 x.......x.......\nhit 4 x.......x.......\nend\n";

        public const string HoldText =
            "game hold\ntitle 溜め\nbars 5\ntempo 0 100\n" +
            "cue 0 ............x...\nhit 1 x.......r...x...\n" +
            "cue 1 ........x.......\nhit 2 ....r...........\n" +
            "cue 2 ............x...\nhit 3 x...........r...\nend\n";

        public const string SideText =
            "game side\ntitle 左右\nbars 4\ntempo 0 120\n" +
            "cue 0 ............L...\ncue 1 R...L...R.......\nhit 1 L...R...L...R...\nend\n";

        public const string PoseText =
            "game pose\ntitle 型\nbars 4\ntempo 0 96\n" +
            "cue 1 ^...v...<...>...\nhit 2 ^...v...<...>...\nend\n";

        public const string OffbeatText =
            "game offbeat\ntitle 裏\nbars 6\ntempo 0 100\ntempo 3 150\nrest 2 1\nnote 1 次は音が消える\nnote 2 速くなる\n" +
            "hit 1 ..x...x...x...x.\nhit 2 ..x...x...x...x.\nhit 3 ..x...x.........\nhit 4 ..x...x...x...x.\nend\n";

        public static string BookText => MimicText + HoldText + SideText + PoseText + OffbeatText;

        public static ChartBook Book => ChartBook.Parse(BookText).Require();

        public static Chart Chart(GameKind kind) => Book.Find(kind)!;

        public static Chart Parse(string text) => ChartBook.Parse(text).Require().Charts[0];

        public static readonly GameKey[] AllKeys = { GameKey.Space, GameKey.F, GameKey.J, GameKey.Up, GameKey.Down, GameKey.Left, GameKey.Right };

        public static GameKey KeyOf(TargetKind kind) => kind switch
        {
            TargetKind.Tap or TargetKind.Release => GameKey.Space,
            TargetKind.Left => GameKey.F,
            TargetKind.Right => GameKey.J,
            TargetKind.Up => GameKey.Up,
            TargetKind.Down => GameKey.Down,
            TargetKind.PoseLeft => GameKey.Left,
            _ => GameKey.Right,
        };

        /// <summary>全ての対象をちょうど（ずれ <paramref name="shift"/>）で取る入力の列。hold は離すも含む。</summary>
        public static List<Press> Perfect(Chart chart, long shift = 0) =>
            chart.Targets.Select(t => new Press(KeyOf(t.Kind), t.Kind != TargetKind.Release, t.Sample + shift)).ToList();

        public static Performance Play(Chart chart, IEnumerable<Press> inputs, RhythmRules? rules = null, IBeatListener? listener = null)
        {
            var performance = new Performance(chart, rules ?? new RhythmRules());
            if (listener != null) { performance.Subscribe(listener); }
            foreach (var input in inputs.OrderBy(p => p.Sample)) { performance.Input(input.Key, input.Down, input.Sample); }
            performance.AdvanceTo(chart.Length);
            return performance;
        }

        public readonly struct Press
        {
            public Press(GameKey key, bool down, long sample)
            {
                Key = key;
                Down = down;
                Sample = sample;
            }

            public GameKey Key { get; }
            public bool Down { get; }
            public long Sample { get; }
        }

        /// <summary>配られたイベントと判定を文字列で記録する購読者。</summary>
        public sealed class Recorder : IBeatListener
        {
            public List<string> Log { get; } = new();

            public void OnBeat(in TimelineEvent e) => Log.Add(e.ToString());

            public void OnJudged(in Judgement judgement) =>
                Log.Add($"J{judgement.Target}:{judgement.Grade}:{judgement.Delta}:{judgement.Early}");
        }
    }
}
