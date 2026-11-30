using System;
using System.Linq;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    /// <summary>完了判定「再ロードで畑の状態が一致」。</summary>
    public sealed class SaveTests
    {
        private static string Body(string text) => text.Substring(0, text.IndexOf("checksum=", StringComparison.Ordinal));

        /// <summary>本文の 1 行を置き換えて署名し直す（チェックサムは合うが中身が違うセーブ）。</summary>
        private static string Resigned(string text, string key, string replacement)
        {
            var lines = Body(text).Split('\n').ToList();
            var i = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
            Assert.That(i, Is.GreaterThanOrEqualTo(0), key);
            lines[i] = key + "=" + replacement;
            return SaveLines.Sign(string.Join("\n", lines));
        }

        private static string Value(string text, string key) =>
            Body(text).Split('\n').First(l => l.StartsWith(key + "=", StringComparison.Ordinal)).Substring(key.Length + 1);

        private static FarmState Day4()
        {
            var s = Lab.New(5);
            Script.Play(s, 42, stopAtDay: 4);
            Assert.That(s.Day, Is.EqualTo(4));
            return s;
        }

        [Test]
        public void EveryMorning_RoundTripsWithTheSameHash_AndContinuesTheSame()
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                var original = Lab.New(seed);
                Script.Play(original, seed + 100, s =>
                {
                    var text = FarmSaveCodec.Encode(s);
                    Assert.That(FarmSaveCodec.TryDecode(s.Rules, text, out var loaded, out var error), Is.True, error?.ToString());
                    Assert.That(loaded!.Hash(), Is.EqualTo(s.Hash()), $"seed {seed} day {s.Day}");
                    Assert.That(FarmSaveCodec.Encode(loaded), Is.EqualTo(text));

                    // 読み込んだ状態から同じ操作列の残りを続けても、元と同じ結末になる
                    var replay = s.Clone();
                    var cont = loaded;
                    for (int i = 0; i < 30; i++)
                    {
                        replay.Step(i % 5 == 0 ? (int)Dir.Right : Farmer.NoDir);
                        cont.Step(i % 5 == 0 ? (int)Dir.Right : Farmer.NoDir);
                    }

                    Assert.That(cont.Hash(), Is.EqualTo(replay.Hash()));
                });
            }
        }

        [Test]
        public void MidDay_WhileWalking_RoundTrips()
        {
            var s = Day4();
            s.Step((int)Dir.Down);
            for (int i = 0; i < 20 && s.Farmer.StepLeft == 0; i++) { s.Step((int)Dir.Down); }
            Assert.That(s.Farmer.StepLeft, Is.GreaterThan(0), "歩いている途中");
            var text = FarmSaveCodec.Encode(s);
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, text, out var loaded, out var error), Is.True, error?.ToString());
            Assert.That(loaded!.Hash(), Is.EqualTo(s.Hash()));
        }

        [Test]
        public void QueuedUse_RoundTrips_AndIsUsedAfterLoading()
        {
            var s = Lab.New(3);
            Lab.GoFace(s, 9, 8, Dir.Up);
            Lab.Select(s, Tool.Hoe);
            s.Step((int)Dir.Up);
            s.Step(Farmer.NoDir, new[] { FarmCommand.Use });
            Assert.That(s.Farmer.UseQueued, Is.True);
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, FarmSaveCodec.Encode(s), out var loaded, out var error), Is.True, error?.ToString());
            Assert.That(loaded!.Farmer.UseQueued, Is.True);
            Assert.That(loaded.Hash(), Is.EqualTo(s.Hash()));
            Lab.Settle(s);
            Lab.Settle(loaded);
            Assert.That(loaded.PlotAt(9, 6).Tilled, Is.True);
            Assert.That(loaded.Hash(), Is.EqualTo(s.Hash()));
        }

        [Test]
        public void FinishedGame_IsNotSaved()
        {
            var s = Lab.New(1);
            Script.Play(s, 1);
            Assert.Throws<InvalidOperationException>(() => FarmSaveCodec.Encode(s));
        }

        [Test]
        public void EveryTruncation_IsRejected()
        {
            var text = FarmSaveCodec.Encode(Day4());
            for (int n = 0; n < text.Length; n++)
            {
                Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, text.Substring(0, n), out var r, out var error), Is.False, $"{n} 文字で切った");
                Assert.That(r, Is.Null);
                Assert.That(error, Is.Not.Null);
            }
        }

        [Test]
        public void EveryOneCharChange_IsRejected()
        {
            var text = FarmSaveCodec.Encode(Day4());
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') { continue; }
                var c = text[i] == '1' ? '2' : '1';
                var bad = text.Substring(0, i) + c + text.Substring(i + 1);
                Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, bad, out _, out _), Is.False, $"{i} 文字目を変えた");
            }
        }

        [Test]
        public void OtherRules_AreRejectedByFingerprint()
        {
            var text = FarmSaveCodec.Encode(Day4());
            var other = FarmRules.Create(new FarmConfig { GoalMoney = 1600 });
            Assert.That(FarmSaveCodec.TryDecode(other, text, out _, out var error), Is.False);
            Assert.That(error!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));
        }

        [TestCase("day", "0")]
        [TestCase("day", "8")]
        [TestCase("money", "-1")]
        [TestCase("money", "1000000000")]
        [TestCase("energy", "101")]
        [TestCase("tool", "3")]
        [TestCase("seedChoice", "5")]
        [TestCase("tick", "-1")]
        [TestCase("seeds", "0,0,0,0")]
        [TestCase("seeds", "0,0,0,0,1000")]
        [TestCase("bin", "-1,0,0,0,0")]
        [TestCase("farmer", "0,0,0,0,0,0,-1,0,0,0")]
        [TestCase("farmer", "2,5,2,5,4,0,-1,0,0,0")]
        [TestCase("farmer", "2,5,2,5,0,3,-1,0,0,0")]
        [TestCase("farmer", "2,5,4,5,0,0,-1,0,0,0")]
        [TestCase("farmer", "2,5,2,5,0,0,-1,0,2,0")]
        [TestCase("farmer", "2,5,2,5,0,0,-1,0,0,1")]
        [TestCase("farmer", "2,5,2,5,0,0,-1,0,0,2")]
        [TestCase("farmer", "2,5,2,5,0,0,-1,0,0")]
        [TestCase("plot.8.2", "0,0,0,0,0,0")]
        [TestCase("plot.8.2", "0,1,-1,0,0,0")]
        [TestCase("plot.8.2", "1,0,-1,1,0,0")]
        [TestCase("plot.8.2", "1,0,0,4,0,3")]
        [TestCase("plot.8.2", "1,0,0,1,0,0")]
        [TestCase("plot.8.2", "1,0,0,1,0,4")]
        [TestCase("plot.8.2", "1,0,0,2,1,3")]
        [TestCase("plot.8.2", "1,0,3,5,3,3")]
        [TestCase("plot.8.2", "1,0,5,0,0,0")]
        [TestCase("plot.8.2", "2,0,-1,0,0,0")]
        [TestCase("plot.8.2", "1,0,-1,0,0")]
        public void InconsistentValues_AreRejectedWithReason(string key, string value)
        {
            var text = FarmSaveCodec.Encode(Day4());
            var bad = Resigned(text, key, value);
            Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, bad, out var r, out var error), Is.False, $"{key}={value}");
            Assert.That(r, Is.Null);
            Assert.That(error!.Message, Is.Not.Empty);
        }

        [Test]
        public void FutureLedger_IsRejected()
        {
            var s = Day4();
            var text = FarmSaveCodec.Encode(s);
            var sales = Value(text, "sales").Split(',');
            sales[s.Day - 1] = "10"; // 今日の夜はまだ来ていない
            Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, Resigned(text, "sales", string.Join(",", sales)), out _, out _), Is.False);
            var cost = Value(text, "seedCost").Split(',');
            cost[s.Day] = "10";
            Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, Resigned(text, "seedCost", string.Join(",", cost)), out _, out _), Is.False);
        }

        [Test]
        public void ExtraOrMissingKeys_AreRejected()
        {
            var text = FarmSaveCodec.Encode(Day4());
            var extra = SaveLines.Sign(Body(text) + "extra=1\n");
            Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, extra, out _, out var e1), Is.False);
            Assert.That(e1!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
            var lines = Body(text).Split('\n').Where(l => !l.StartsWith("plot.9.3=", StringComparison.Ordinal));
            var missing = SaveLines.Sign(string.Join("\n", lines));
            Assert.That(FarmSaveCodec.TryDecode(FarmRules.Default, missing, out _, out _), Is.False);
        }
    }
}
