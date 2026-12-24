using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 素朴な参照モデルとの照合。モデルはクリアしたタイムを全て並べて持ち、毎回 1 つずつ数える。
    /// 製品の合算（GripRecord.Merge）と TallySave は使わない。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const int Max = 1000000;

        [Test]
        public void RandomOperationsMatchTheModel()
        {
            var seen = new HashSet<string>();
            for (var seed = 1; seed <= 400; seed++) { Run(seed, 40, seen); }
            foreach (var needed in new[]
            {
                "クリア", "同じタイム", "上限で更新", "再試行", "読み直し", "つくりなおす", "やめる", "タイトルへ", "再プレイ",
                "合算して復旧", "まとめて保存", "書き直さない復旧", "消失", "破損", "書く例外",
            })
            {
                Assert.That(seen, Has.Member(needed), "この組は一度も起きなかった");
            }
        }

        /// <summary>時間をかけた照合。名前を指定したときだけ動く。</summary>
        [Test]
        [Explicit]
        public void ManyRandomOperationsMatchTheModel()
        {
            for (var seed = 1000; seed < 11000; seed++) { Run(seed, 60, new HashSet<string>()); }
        }

        private static void Run(int seed, int steps, HashSet<string> seen)
        {
            var random = new Random(seed);
            var store = new ProbeStore();
            var model = new Model();
            var count = random.Next(3) == 0 ? Max - random.Next(4) : random.Next(1, 9);
            model.File = random.Next(4) switch { 0 => null, 1 => SaveSteps.Broken, _ => SaveSteps.Saved(3000, count) };
            model.FileBest = 3000;
            model.FileClears = count;
            store.Memory.Content = model.File;
            model.ReadFails = random.Next(3) == 0;
            store.Memory.ReadFailure = model.ReadFails ? "ロック中" : null;
            var flow = SaveSteps.NewFlow(store);
            model.Load();
            var log = new List<string>();
            for (var step = 0; step < steps; step++)
            {
                var operation = Operate(random, flow, store, model, seen);
                log.Add(operation);
                var message = $"シード {seed}：{string.Join("→", log)}";
                var (best, clears) = model.Total();
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo((best, clears)), message);
                Assert.That(flow.HasUnsaved, Is.EqualTo(model.Unsaved.Count > 0), message);
                Assert.That(store.Content, Is.EqualTo(model.File), message);
                Assert.That(store.WriteCalls, Is.EqualTo(model.Writes), message);
                Assert.That(store.DeleteCalls, Is.Zero, message);
                if (flow.Screen is FlowScreen.Title or FlowScreen.Result)
                {
                    Assert.That(flow.CurrentItems.Contains(SaveSteps.Retry), Is.EqualTo(model.Unsaved.Count > 0), message);
                    Assert.That(flow.CurrentItems.Contains(SaveSteps.Remake), Is.EqualTo(model.Known is "破損" or "消失"), message);
                    Assert.That(
                        flow.CurrentItems.Contains(SaveSteps.Reread),
                        Is.EqualTo(model.Known == "失敗" && model.Unsaved.Count == 0), message);
                }
            }
        }

        private static string Operate(Random random, GripFlow flow, ProbeStore store, Model model, HashSet<string> seen)
        {
            switch (random.Next(12))
            {
                case 0:
                    model.ReadFails = !model.ReadFails;
                    store.Memory.ReadFailure = model.ReadFails ? "ロック中" : null;
                    return "読み込み " + !model.ReadFails;
                case 1:
                    model.WriteFails = !model.WriteFails;
                    store.Memory.WriteFailure = model.WriteFails ? "書き込み不可" : null;
                    return "書き込み " + !model.WriteFails;
                case 2:
                    model.Throws = !model.Throws;
                    store.WriteThrows = model.Throws;
                    return "例外 " + model.Throws;
                case 3 when model.Known is not ("正常" or "無い"):
                    var clears = random.Next(1, 9);
                    var best = random.Next(3) * 500 + 2500;
                    model.File = random.Next(3) switch { 0 => null, 1 => SaveSteps.Broken, _ => SaveSteps.Saved(best, clears) };
                    (model.FileBest, model.FileClears) = (best, clears);
                    store.Memory.Content = model.File;
                    return "外で変わる";
                case 4:
                case 5 when flow.CurrentItems.Contains(SaveSteps.Retry):
                    if (!flow.CurrentItems.Contains(SaveSteps.Retry)) { return "なし"; }
                    seen.Add("再試行");
                    var protectedBefore = model.Protected;
                    var many = model.Unsaved.Count > 1;
                    SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry));
                    model.Save(false);
                    if (model.Unsaved.Count == 0)
                    {
                        if (protectedBefore) { seen.Add("合算して復旧"); }
                        if (many) { seen.Add("まとめて保存"); }
                    }

                    return "再試行";
                case 6 when flow.CurrentItems.Contains(SaveSteps.Reread):
                    seen.Add("読み直し");
                    SaveSteps.Choose(flow, SaveSteps.Reread);
                    model.LoadIfProtected();
                    return "読み直し";
                case 7 when flow.CurrentItems.Contains(SaveSteps.Remake):
                    seen.Add(model.Known);
                    SaveSteps.Choose(flow, SaveSteps.Remake);
                    if (random.Next(3) == 0)
                    {
                        seen.Add("やめる");
                        SaveSteps.Choose(flow, SaveSteps.Cancel);
                        return "やめる";
                    }

                    seen.Add("つくりなおす");
                    if (random.Next(3) == 0)
                    {
                        model.File = SaveSteps.Saved(2500, 4);
                        (model.FileBest, model.FileClears) = (2500, 4);
                        store.Memory.Content = model.File;
                    }

                    SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.RemakeYes));
                    model.LoadIfProtected();
                    if (model.Known == "正常" && model.Unsaved.Count == 0) { seen.Add("書き直さない復旧"); }
                    else if (model.Known != "失敗" || model.Unsaved.Count > 0) { model.Save(true); }
                    return "つくりなおす";
                case 8 when flow.Screen == FlowScreen.Result:
                    seen.Add("タイトルへ");
                    SaveSteps.Choose(flow, SaveSteps.ToTitle);
                    return "タイトルへ";
                default:
                    var time = 2000 + (random.Next(8) * 500);
                    var (old, total) = model.Total();
                    seen.Add("クリア");
                    if (flow.Screen == FlowScreen.Result) { seen.Add("再プレイ"); }
                    if (time == old) { seen.Add("同じタイム"); }
                    if (time < old && total == Max) { seen.Add("上限で更新"); }
                    if (SaveSteps.Clear(flow, time) != null) { seen.Add("書く例外"); }
                    model.Unsaved.Add(time);
                    model.Save(false);
                    return $"クリア {time}";
            }
        }

        /// <summary>仕様をそのまま書いたもの。読めた分と、書けたと確かめていないタイムの並び。</summary>
        private sealed class Model
        {
            public string? File;
            public int FileBest;
            public int FileClears;
            public bool ReadFails;
            public bool WriteFails;
            public bool Throws;
            public int Writes;
            public string Known = "";
            public readonly List<int> Unsaved = new();
            private int _best;
            private int _clears;

            public bool Protected => Known is "失敗" or "破損" or "消失";

            public (long Best, int Clears) Total()
            {
                var (best, clears) = (_best, _clears);
                foreach (var time in Unsaved)
                {
                    if (clears < Max) { clears++; }
                    if (best == 0 || time < best) { best = time; }
                }

                return (best, clears);
            }

            public void Load()
            {
                if (ReadFails) { Known = "失敗"; }
                else if (File == null) { Known = Protected ? "消失" : "無い"; }
                else if (File == SaveSteps.Broken) { Known = "破損"; }
                else { (Known, _best, _clears) = ("正常", FileBest, FileClears); }
            }

            public void LoadIfProtected()
            {
                if (Protected) { Load(); }
            }

            public void Save(bool confirmed)
            {
                LoadIfProtected();
                if (Known == "失敗" || (Protected && !confirmed)) { return; }
                Writes++;
                if (WriteFails || Throws) { return; }
                var (best, clears) = Total();
                (_best, _clears) = ((int)best, clears);
                (FileBest, FileClears) = (_best, _clears);
                File = SaveSteps.Saved(_best, _clears);
                Known = "正常";
                Unsaved.Clear();
            }
        }
    }
}
