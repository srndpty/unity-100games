using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 簡単な参照モデルと固定シードの操作列の照合。モデルは「ディスクの中身」「今の家」「最後に見たセーブの状態」を別々に持ち、
    /// 許していない上書きと、確かめていない破棄が起きないことを、操作ごとに確かめる。
    /// </summary>
    public sealed class SaveModelTests
    {
        /// <summary>モデルが覚える、最後に見たセーブ。Own は確かめずに上書きしてよいもの、Found は読めるが今の家と関わりのないもの。</summary>
        private enum Seen
        {
            Missing,
            Own,
            Found,
            Unreadable,
            Broken,
            Vanished,
        }

        private sealed class Model
        {
            public string? Disk;
            public bool ReadFails;
            public bool WriteFails;
            public Seen Seen;
            public string? Current;
            public string Kept = "";
            public FlowScreen Screen = FlowScreen.Title;
            public bool Leave;
            public string? Asked;

            public Model(string? disk, bool readFails)
            {
                Disk = disk;
                ReadFails = readFails;
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            private static bool IsBroken(string disk) => disk == SaveSteps.Broken || disk == SaveSteps.Broken2;

            public bool CanContinue => Seen is Seen.Own or Seen.Found;

            public void Reread() => Seen =
                ReadFails ? Seen.Unreadable :
                Disk == null ? (Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished) :
                IsBroken(Disk) ? Seen.Broken :
                Seen == Seen.Own ? Seen.Own : Seen.Found;

            public void ToTitle()
            {
                Current = null;
                Reread();
                Screen = FlowScreen.Title;
            }

            public void Begin(string content)
            {
                Current = Kept = content;
                Screen = FlowScreen.Editing;
            }

            public void Save(bool leave)
            {
                if (Seen != Seen.Own) { Reread(); }
                if (Seen == Seen.Unreadable) { return; }
                if (Seen is Seen.Own or Seen.Missing) { Write(leave); }
                else
                {
                    (Leave, Asked, Screen) = (leave, Disk, FlowScreen.OverwriteConfirm);
                }
            }

            public void ConfirmOverwrite()
            {
                var before = Seen;
                Reread();
                Screen = FlowScreen.Paused;
                if (Seen == before && Disk == Asked) { Write(Leave); }
            }

            private void Write(bool leave)
            {
                if (WriteFails) { return; }
                Disk = Kept = Current!;
                Seen = Seen.Own;
                if (leave) { ToTitle(); }
            }
        }

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 24)] int seed)
        {
            var a = SaveSteps.HouseA();
            var other = HouseSaveCodec.Encode(new Builder(HouseRules.Default, 2));
            var starts = new[] { null, a, SaveSteps.Broken };
            var model = new Model(starts[seed % 3], seed % 4 == 0);
            var store = new MemorySaveStore { Content = model.Disk, ReadFailure = model.ReadFails ? SaveSteps.Locked : null };
            var flow = SaveSteps.NewFlow(store);
            var random = new SeededRandom(seed);
            var log = new List<string>();
            var (overwrites, discards, saves) = (0, 0, 0);
            for (var i = 0; i < 600; i++)
            {
                var op = Step(random, model, store, flow, a, other);
                log.Add(op);
                var trace = $"{i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That(flow.Screen, Is.EqualTo(model.Screen), trace);
                Assert.That(store.Content, Is.EqualTo(model.Disk), trace);
                Assert.That(flow.Builder == null ? null : HouseSaveCodec.Encode(flow.Builder), Is.EqualTo(model.Current), trace);
                if (model.Screen == FlowScreen.Title) { Assert.That(flow.CanContinue, Is.EqualTo(model.CanContinue), trace); }
                Assert.That(flow.FoundSave, Is.EqualTo(model.Seen == Seen.Found), trace);
                Assert.That(flow.HasUnsaved, Is.EqualTo(model.Current != null && model.Current != model.Kept), trace);
                if (op == "上書きする") { overwrites++; }
                if (op == "捨てる") { discards++; }
                if (op.StartsWith("保存", StringComparison.Ordinal)) { saves++; }
            }

            Assert.That(overwrites > 0 && discards > 0 && saves > 20, Is.True, $"上書き {overwrites}・破棄 {discards}・保存 {saves}");
        }

        private static string Step(SeededRandom random, Model model, MemorySaveStore store, BuildFlow flow, string a, string other)
        {
            // 外の変化。自分のセーブの中身は、外から変わらない（単一ライター）
            var outside = random.Next(12);
            if (outside == 0)
            {
                model.ReadFails = !model.ReadFails;
                store.ReadFailure = model.ReadFails ? SaveSteps.Locked : null;
                return model.ReadFails ? "読めなくなる" : "読めるようになる";
            }

            if (outside == 1)
            {
                model.WriteFails = !model.WriteFails;
                store.WriteFailure = model.WriteFails ? "容量が足りません" : null;
                return model.WriteFails ? "書けなくなる" : "書けるようになる";
            }

            // 確認の間の入れ替わりは、画面にいる時間が短いので多めに起こす
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.OverwriteConfirm)) && model.Seen != Seen.Own)
            {
                var next = new[] { null, a, other, SaveSteps.Broken, SaveSteps.Broken2 }[random.Next(5)];
                store.Content = model.Disk = next;
                return next == null ? "消える" : next == a ? "A が現れる" : next == other ? "B が現れる" : next == SaveSteps.Broken ? "壊れる" : "別に壊れる";
            }

            switch (model.Screen)
            {
                case FlowScreen.Title:
                    switch (random.Next(3))
                    {
                        case 0:
                            var brief = random.Next(3);
                            SaveSteps.StartNew(flow, brief);
                            model.Begin(HouseSaveCodec.Encode(new Builder(HouseRules.Default, brief)));
                            return "はじめる";
                        case 1:
                            SaveSteps.Pick(flow, BuildFlow.TitleContinue);
                            if (model.Seen != Seen.Own) { model.Reread(); }
                            if (model.CanContinue)
                            {
                                model.Begin(model.Disk!);
                                model.Seen = Seen.Own;
                            }

                            return "続きから";
                        default:
                            SaveSteps.Pick(flow, BuildFlow.TitleHowTo);
                            SaveSteps.Key(flow, InputKey.Back);
                            model.ToTitle();
                            return "遊び方";
                    }

                case FlowScreen.Editing:
                    if (random.Next(3) > 0)
                    {
                        var cell = new Vec2i(random.Next(Lot.Width), random.Next(Lot.Height));
                        FlowTests.Gesture(flow, Command.PaintFloor(cell, cell, FloorKind.Tatami));
                        model.Current = HouseSaveCodec.Encode(flow.Builder!);
                        return "床を張る";
                    }

                    SaveSteps.Key(flow, InputKey.Back);
                    model.Screen = FlowScreen.Paused;
                    return "一時停止";
                case FlowScreen.Paused:
                    switch (random.Next(5))
                    {
                        case 0:
                            SaveSteps.Pause(flow, BuildFlow.PauseTitle);
                            if (model.Current == model.Kept) { model.ToTitle(); }
                            else { model.Screen = FlowScreen.DiscardConfirm; }
                            return "タイトルへ";
                        case 1:
                            SaveSteps.Key(flow, InputKey.Back);
                            model.Screen = FlowScreen.Editing;
                            return "再開";
                        case 2:
                            SaveSteps.Pause(flow, BuildFlow.PauseSaveAndTitle);
                            model.Save(leave: true);
                            return "保存してタイトルへ";
                        default:
                            SaveSteps.Pause(flow, BuildFlow.PauseSave);
                            model.Save(leave: false);
                            return "保存する";
                    }

                default:
                    var overwrite = model.Screen == FlowScreen.OverwriteConfirm;
                    if (random.Next(2) == 0)
                    {
                        if (random.Next(2) == 0) { SaveSteps.No(flow); }
                        else { SaveSteps.Key(flow, InputKey.Back); }
                        model.Screen = FlowScreen.Paused;
                        return "やめる";
                    }

                    SaveSteps.Yes(flow);
                    if (overwrite) { model.ConfirmOverwrite(); }
                    else { model.ToTitle(); }
                    return overwrite ? "上書きする" : "捨てる";
            }
        }
    }
}
