using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    public sealed class AutomationProgressTests
    {
        private static AutomationRules DefaultRules => AutomationConfig.CreateDefault().ToRules();

        [Test]
        public void ConfigValidationRejectsOutOfRangeValues()
        {
            Assert.That(AutomationConfig.CreateDefault().Validate(), Is.Null);

            var badCycles = new AutomationConfig { MaxCycles = 5 };
            Assert.That(badCycles.Validate(), Is.Not.Null);

            var badInst = new AutomationConfig { MaxInstructionsPerBot = 0 };
            Assert.That(badInst.Validate(), Is.Not.Null);

            var badLen = new AutomationConfig { MaxSourceLength = 32 };
            Assert.That(badLen.Validate(), Is.Not.Null);
        }

        [Test]
        public void RoundTripsDraftAndVerifiedBestSolutions()
        {
            var rules = DefaultRules;
            var progress = new AutomationProgress();
            var p01 = PuzzleCatalog.Get(0);
            var parsed = new[] { ProgramParser.Parse(0, p01.ReferenceSources[0], rules) };
            var trace = Simulator.Run(p01, parsed, rules);

            progress.Entries[0].SetDraft(0, "# draft \\ test\nWAIT\n");
            progress.Entries[0].RecordClear(p01.ReferenceSources, trace.Cycles, trace.TotalOps, trace.Stars);

            var raw = progress.Serialize(rules);
            Assert.That(AutomationProgress.TryDeserialize(raw, rules, out var loaded, out var error), Is.True, error?.Message);
            Assert.That(loaded.ClearedCount, Is.EqualTo(1));
            Assert.That(loaded.IsUnlocked(0), Is.True);
            Assert.That(loaded.IsUnlocked(1), Is.True);
            Assert.That(loaded.IsUnlocked(2), Is.False);
            Assert.That(loaded.Entries[0].DraftSources[0], Is.EqualTo("# draft \\ test\nWAIT\n"));
            Assert.That(loaded.Entries[0].BestCycles, Is.EqualTo(trace.Cycles));
            Assert.That(loaded.Entries[0].BestOps, Is.EqualTo(trace.TotalOps));
            Assert.That(loaded.Entries[0].BestStars, Is.EqualTo(3));
        }

        [Test]
        public void RejectsCorruptedChecksumAndTamperedScore()
        {
            var rules = DefaultRules;
            var progress = new AutomationProgress();
            var p01 = PuzzleCatalog.Get(0);
            var parsed = new[] { ProgramParser.Parse(0, p01.ReferenceSources[0], rules) };
            var trace = Simulator.Run(p01, parsed, rules);
            progress.Entries[0].RecordClear(p01.ReferenceSources, trace.Cycles, trace.TotalOps, trace.Stars);

            var raw = progress.Serialize(rules);

            // チェックサム破損
            var corrupted = raw.Replace("p0_stars=3", "p0_stars=2");
            Assert.That(AutomationProgress.TryDeserialize(corrupted, rules, out _, out var err1), Is.False);
            Assert.That(err1!.Kind, Is.EqualTo(SaveErrorKind.Checksum));

            // 改ざんされたスコアを再署名しても、最良解再検証で拒否される
            var lines = raw.Split('\n');
            var body = "";
            for (int i = 0; i < lines.Length - 2; i++)
            {
                var line = lines[i];
                if (line.StartsWith("p0_cycles=", StringComparison.Ordinal))
                {
                    line = "p0_cycles=1";
                }

                body += line + "\n";
            }

            var reSigned = SaveLines.Sign(body);
            Assert.That(AutomationProgress.TryDeserialize(reSigned, rules, out _, out var err2), Is.False);
            Assert.That(err2!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
        }

        [Test]
        public void RejectsDifferentRulesFingerprint()
        {
            var rules1 = new AutomationRules(120, 64, 2048);
            var rules2 = new AutomationRules(100, 64, 2048);
            var raw = new AutomationProgress().Serialize(rules1);

            Assert.That(AutomationProgress.TryDeserialize(raw, rules2, out _, out var error), Is.False);
            Assert.That(error!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));
        }

        [Test]
        public void RoundTripsLoneSurrogatesThroughFileSaveStore()
        {
            var rules = DefaultRules;
            var progress = new AutomationProgress();
            const string draftWithSurrogates = "# \uD800 lone high\n# \uDC00 lone low\nWAIT";
            progress.Entries[0].SetDraft(0, draftWithSurrogates);

            string tempPath = Path.Combine(Path.GetTempPath(), $"g080-surrogate-{Guid.NewGuid():N}.txt");
            try
            {
                var store = new FileSaveStore(tempPath);
                var raw = progress.Serialize(rules);
                Assert.That(store.TryWrite(raw, out var writeErr), Is.True, writeErr);
                Assert.That(store.TryRead(out var diskRaw, out var readErr), Is.EqualTo(SaveReadStatus.Loaded), readErr);
                Assert.That(AutomationProgress.TryDeserialize(diskRaw, rules, out var loaded, out var err), Is.True, err?.Message);
                Assert.That(loaded.Entries[0].DraftSources[0], Is.EqualTo(draftWithSurrogates));
            }
            finally
            {
                if (File.Exists(tempPath)) { File.Delete(tempPath); }
            }
        }
    }
}
