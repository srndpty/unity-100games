using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>冒険のセーブとクリア記録は、保護・失敗・案内・許可を分け合わない。保存の結果は遊びの進み方を変えない。</summary>
    public sealed class SaveIndependenceTests
    {
        private static readonly string _adventure = SaveSteps.Adventure(seed: 7);
        private static readonly string _records = new Records(4, 1_000_000, 2).Encode();

        [Test]
        public void BothFail_AndEachRecoversAlone([Values] bool recordsFirst)
        {
            var save = new ProbeStore(_adventure) { ReadFailure = "冒険の失敗" };
            var records = new ProbeStore(_records) { ReadFailure = "記録の失敗" };
            var f = SaveSteps.NewFlow(save, records);
            SaveSteps.QuickClear(f);
            SaveSteps.Choose(f, SaveSteps.ToTitle);
            Assert.That(f.TitleNotice.Contains("冒険の失敗", StringComparison.Ordinal) && !f.TitleNotice.Contains("記録の失敗", StringComparison.Ordinal), Is.True, f.TitleNotice);
            Assert.That(f.RecordNotice.Contains("記録の失敗", StringComparison.Ordinal) && !f.RecordNotice.Contains("冒険の失敗", StringComparison.Ordinal), Is.True, f.RecordNotice);
            if (recordsFirst)
            {
                records.ReadFailure = null;
                SaveSteps.Choose(f, SaveSteps.Retry);
                Assert.That((f.RecordNotice, SaveSteps.Decode(records.Content).Clears), Is.EqualTo(("", 5)));
                Assert.That(f.TitleNotice.Contains("冒険の失敗", StringComparison.Ordinal), Is.True, "記録の成功で、冒険の案内を消さない");
                SaveSteps.StartNew(f);
                SaveSteps.OpenCenter(f);
                save.ReadFailure = null;
                SaveSteps.AskOverwrite(f);
                Assert.That((save.Content, save.WriteCalls), Is.EqualTo((_adventure, 0)));
                return;
            }

            save.ReadFailure = null;
            f.RefreshTitle();
            Assert.That((f.TitleNotice, f.HasSave, f.HasUnsavedRecords), Is.EqualTo(("", true, true)));
            SaveSteps.Choose(f, SaveSteps.Continue);
            SaveSteps.OpenCenter(f);
            SaveSteps.Choose(f, SaveSteps.SaveItem);
            Assert.That(f.Cues.Save, Is.EqualTo(1));
            Assert.That((records.Content, records.WriteCalls), Is.EqualTo((_records, 0)));
            Assert.That(f.RecordNotice.Contains("記録の失敗", StringComparison.Ordinal) && f.RecordNotice.Contains("クリアが 1 回", StringComparison.Ordinal), Is.True, "冒険の成功で、未保存と理由を消さない：" + f.RecordNotice);
        }

        [Test]
        public void PermissionForOneFileIsNotUsedForTheOther()
        {
            var (save, records) = (new ProbeStore(SaveSteps.BrokenSave), new ProbeStore(SaveSteps.BrokenRecords));
            var f = SaveSteps.AtCenter(save, records);
            SaveSteps.AskOverwrite(f);
            SaveSteps.Choose(f, SaveSteps.Overwrite);
            SaveSteps.Read(f);
            Assert.That((save.WriteCalls, records.Content, records.WriteCalls), Is.EqualTo((1, SaveSteps.BrokenRecords, 0)));
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.Boost(f.World!);
            SaveSteps.Finish(f);
            Assert.That(records.WriteCalls, Is.Zero, "冒険の上書きの許可で、記録を作り直さない");

            save.Content = SaveSteps.BrokenSave2;
            SaveSteps.Choose(f, SaveSteps.Remake);
            SaveSteps.Choose(f, SaveSteps.RemakeYes);
            Assert.That((records.WriteCalls, save.WriteCalls, save.Content), Is.EqualTo((1, 1, SaveSteps.BrokenSave2)));
        }

        /// <summary>タイトルは、冒険・記録の順に読む。先の方が例外でも、後の方を読んで項目をそろえる。</summary>
        [Test]
        public void TitleReadsBoth_EvenIfTheFirstThrows([Values(1, 2, 3)] int throwing)
        {
            var save = new ProbeStore(_adventure);
            var records = new ProbeStore(_records) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(save, records);
            records.ReadFailure = null;
            (save.ReadThrows, records.ReadThrows) = ((throwing & 1) != 0, (throwing & 2) != 0);
            if (throwing == 3)
            {
                Assert.That(Assert.Throws<AggregateException>(f.RefreshTitle)!.InnerExceptions, Is.EqualTo(new[] { save.LastInjected, records.LastInjected }));
            }
            else
            {
                Assert.That(Assert.Throws<NotSupportedException>(f.RefreshTitle), Is.SameAs(throwing == 1 ? save.LastInjected : records.LastInjected));
            }

            Assert.That((f.Screen, f.HasSave, SaveSteps.Has(f, SaveSteps.Continue)), Is.EqualTo((FlowScreen.Title, throwing == 2, throwing == 2)));
            Assert.That((f.TitleNotice.Length == 0, f.RecordNotice.Length == 0), Is.EqualTo((throwing == 2, throwing == 1)));
            Assert.That(f.Records.Clears, Is.EqualTo(throwing == 1 ? 4 : 0));
            (save.ReadThrows, records.ReadThrows) = (false, false);
            f.RefreshTitle();
            Assert.That((f.HasSave, f.TitleNotice, f.RecordNotice, f.Records.Clears), Is.EqualTo((true, "", "", 4)));
        }

        [Test]
        public void RecoveringTheRecords_DoesNotTouchTheWorldOrTheAdventure()
        {
            var (save, records) = (new ProbeStore(_adventure), new ProbeStore { WriteFailure = SaveSteps.Full });
            var f = SaveSteps.NewFlow(save, records);
            SaveSteps.QuickClear(f);
            var (hash, reads) = (f.World!.Hash(), save.ReadCalls);
            SaveSteps.Choose(f, SaveSteps.Retry);
            records.WriteFailure = null;
            SaveSteps.Choose(f, SaveSteps.Retry);
            Assert.That((f.World.Hash(), save.ReadCalls, save.WriteCalls, save.Content), Is.EqualTo((hash, reads, 0, _adventure)));
        }

        /// <summary>
        /// 成功・失敗・例外のどれでも、毎 Tick の画面・冒険・乱数・時計が同じ。タイトルから、途中の記録を含めてクリアまで。
        /// 実時間で進める入口（UpdateFrame）でも、例外のフレームの残りの Tick と遊んだ時間を失わない。
        /// </summary>
        [Test]
        public void TheGameAdvancesTheSame_WhateverTheStoresDo([Values] bool frames, [Values(1, 2, 3)] int seed)
        {
            var expected = Trace(frames, seed, new ProbeStore(), new ProbeStore(), out var none);
            Assert.That(none, Is.Zero);
            Assert.That(Trace(frames, seed, new ProbeStore { WriteFailure = SaveSteps.Full }, new ProbeStore { WriteFailure = SaveSteps.Full }, out none), Is.EqualTo(expected));
            Assert.That(none, Is.Zero);
            Assert.That(Trace(frames, seed, new ProbeStore { WriteThrows = true }, new ProbeStore { WriteThrows = true }, out var thrown), Is.EqualTo(expected));
            Assert.That(thrown, Is.GreaterThan(1), "冒険の記録とクリアの両方で例外が起きた");
        }

        private static List<uint> Trace(bool frames, int seed, ProbeStore save, ProbeStore records, out int thrown)
        {
            var f = SaveSteps.NewFlow(save, records, seed);
            var pilot = new Autopilot { SaveAtCenter = true };
            var trace = new List<uint>();
            thrown = 0;
            for (int i = 0; f.Screen != FlowScreen.Result; i++)
            {
                Assert.That(i, Is.LessThan(AutopilotTests.MaxTicks));
                pilot.Step(f);
                try
                {
                    if (frames) { f.UpdateFrame(2.0 / 60); }
                    else { f.StepTicks(1); }
                }
                catch (NotSupportedException)
                {
                    thrown++;
                }

                trace.Add(unchecked(((f.World?.Hash() ?? 0) * 31) + (uint)f.Screen + ((uint)f.TotalTicks * 1009)));
            }

            return trace;
        }

        [Test]
        public void SaveSoundPlaysOncePerSave()
        {
            var save = new ProbeStore();
            var f = SaveSteps.AtCenter(save);
            for (int i = 1; i <= 3; i++)
            {
                SaveSteps.Choose(f, SaveSteps.SaveItem);
                f.StepTicks(300);
                Assert.That((f.Cues.Save, f.Cues.Reject, save.WriteCalls), Is.EqualTo((i, 0, i)));
                SaveSteps.Read(f);
            }
        }
    }
}
