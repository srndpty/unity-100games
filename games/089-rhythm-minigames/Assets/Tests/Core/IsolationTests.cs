using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：異なるゲームの入力処理が干渉しない。</summary>
    public sealed class IsolationTests
    {
        private static IEnumerable<GameKind> Kinds => Lab.Book.Charts.Select(c => c.Kind);

        [Test]
        public void 各ゲームが受け付けるキーは表のとおり()
        {
            var expected = new Dictionary<GameKind, GameKey[]>
            {
                [GameKind.Mimic] = new[] { GameKey.Space },
                [GameKind.Hold] = new[] { GameKey.Space },
                [GameKind.Side] = new[] { GameKey.F, GameKey.J },
                [GameKind.Pose] = new[] { GameKey.Up, GameKey.Down, GameKey.Left, GameKey.Right },
                [GameKind.Offbeat] = new[] { GameKey.Space },
            };
            foreach (var chart in Lab.Book.Charts)
            {
                var game = Minigame.Create(chart);
                var used = Lab.AllKeys.Where(k => game.Map(k, true) != null).ToArray();
                Assert.That(used, Is.EqualTo(expected[chart.Kind]), chart.Kind.ToString());
                var releases = Lab.AllKeys.Where(k => game.Map(k, false) != null).ToArray();
                Assert.That(releases, Is.EqualTo(chart.Kind == GameKind.Hold ? new[] { GameKey.Space } : Array.Empty<GameKey>()));
            }
        }

        [TestCaseSource(nameof(Kinds))]
        public void ほかのゲームの操作キーを混ぜても_判定も空打ちもハッシュも変わらない(GameKind kind)
        {
            var chart = Lab.Chart(kind);
            var inputs = Lab.Perfect(chart, Clock.Ms(30));
            inputs.RemoveAt(0);
            var clean = Lab.Play(chart, inputs);

            var game = Minigame.Create(chart);
            var foreign = Lab.AllKeys.SelectMany(k => new[] { (k, true), (k, false) }).Where(p => game.Map(p.k, p.Item2) == null).ToList();
            Assert.That(foreign, Is.Not.Empty);

            var random = new Random((int)kind + 11);
            var noisy = new List<Lab.Press>(inputs);
            for (var i = 0; i < 300; i++)
            {
                var (key, down) = foreign[random.Next(foreign.Count)];
                noisy.Add(new Lab.Press(key, down, random.Next((int)chart.Length)));
            }

            // 他のキーは位置も進めない（受け付けた入力だけが演奏を進める）。
            var performance = new Performance(chart, new RhythmRules());
            foreach (var input in noisy.OrderBy(p => p.Sample))
            {
                var result = performance.Input(input.Key, input.Down, input.Sample);
                var mine = game.Map(input.Key, input.Down) != null;
                Assert.That(result == InputResult.Foreign, Is.EqualTo(!mine), $"{input.Key} {input.Down}");
            }

            performance.AdvanceTo(chart.Length);
            Assert.That(performance.Hash(), Is.EqualTo(clean.Hash()));
            Assert.That(performance.Score.Strays, Is.EqualTo(clean.Score.Strays));
        }

        [Test]
        public void ゲームを渡り歩いても_同じ入力の演奏は同じ結果になる()
        {
            var book = Lab.Book;
            var first = new Dictionary<GameKind, uint>();
            foreach (var chart in book.Charts) { first[chart.Kind] = Lab.Play(chart, Lab.Perfect(chart, Clock.Ms(-50))).Hash(); }

            // A → B → A：前のゲームの演奏が残っていても、後の演奏の結果に影響しない。
            var order = new[] { GameKind.Hold, GameKind.Side, GameKind.Hold, GameKind.Offbeat, GameKind.Mimic, GameKind.Pose, GameKind.Hold };
            var live = new List<Performance>();
            foreach (var kind in order)
            {
                var chart = book.Find(kind)!;
                var performance = Lab.Play(chart, Lab.Perfect(chart, Clock.Ms(-50)));
                live.Add(performance);
                Assert.That(performance.Hash(), Is.EqualTo(first[kind]), kind.ToString());
            }

            Assert.That(live.Select(p => p.Hash()).Distinct().Count(), Is.EqualTo(5));
        }

        [Test]
        public void 前の演奏の購読者には次の演奏のイベントが届かない()
        {
            var mimic = Lab.Chart(GameKind.Mimic);
            var old = new Lab.Recorder();
            Lab.Play(mimic, Lab.Perfect(mimic), listener: old);
            var count = old.Log.Count;
            Assert.That(count, Is.EqualTo(mimic.Events.Count + mimic.Targets.Count));

            var side = Lab.Chart(GameKind.Side);
            var next = new Lab.Recorder();
            Lab.Play(side, Lab.Perfect(side), listener: next);
            Assert.That(old.Log.Count, Is.EqualTo(count));
            Assert.That(next.Log.Count, Is.EqualTo(side.Events.Count + side.Targets.Count));
        }

        [Test]
        public void 購読をやめた者には届かず_配っている間は購読を変えられない()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var performance = new Performance(chart, new RhythmRules());
            var recorder = new Lab.Recorder();
            performance.Subscribe(recorder);
            performance.Subscribe(recorder);
            performance.AdvanceTo(0);
            Assert.That(recorder.Log.Count, Is.EqualTo(3), "二重に購読しても 1 回");
            performance.Unsubscribe(recorder);
            performance.AdvanceTo(chart.Length);
            Assert.That(recorder.Log.Count, Is.EqualTo(3));

            var other = new Performance(chart, new RhythmRules());
            other.Subscribe(new Meddler(other));
            Assert.Throws<InvalidOperationException>(() => other.AdvanceTo(0));
        }

        private sealed class Meddler : IBeatListener
        {
            private readonly Performance _performance;

            public Meddler(Performance performance) => _performance = performance;

            public void OnBeat(in TimelineEvent e) => _performance.Subscribe(new Lab.Recorder());

            public void OnJudged(in Judgement judgement)
            {
            }
        }
    }
}
