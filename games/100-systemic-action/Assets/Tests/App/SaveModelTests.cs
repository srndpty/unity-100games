using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 素朴な参照モデルとの照合。モデルはクリアの履歴を足場の名前で並べて持ち、毎回 1 つずつ数えて、使った足場の集まりを作る。
    /// 製品の合算（ShrineRecord.Merge）と TallySave は使わない。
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
                "橋", "板", "同じ解法", "新しい解法", "上限で新しい解法", "再試行", "読み直し", "つくりなおす", "やめる", "タイトルへ", "再プレイ",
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
            model.Put(random.Next(4) switch { 0 => "無い", 1 => "破損", _ => "正常" }, count, RandomRoutes(random, count));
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
                var (clears, routes) = model.Total();
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo((clears, routes.Count)), message);
                Assert.That(flow.IsProtected, Is.EqualTo(model.Protected), message);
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

        private static string Operate(Random random, ShrineFlow flow, ProbeStore store, Model model, HashSet<string> seen)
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
                    model.Put(random.Next(3) switch { 0 => "無い", 1 => "破損", _ => "正常" }, clears, RandomRoutes(random, clears));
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
                        model.Put("正常", 4, RandomRoutes(random, 4));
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
                    var name = random.Next(3) == 0 ? "板" : "橋";
                    var (count, used) = model.Total();
                    seen.Add(name);
                    seen.Add(used.Contains(name) ? "同じ解法" : "新しい解法");
                    if (flow.Screen == FlowScreen.Result) { seen.Add("再プレイ"); }
                    if (!used.Contains(name) && used.Count > 0 && count == Max) { seen.Add("上限で新しい解法"); }
                    var route = name == "板" ? CrossingRoute.FloatingPlank : CrossingRoute.Bridge;
                    if (SaveSteps.Clear(flow, route) != null) { seen.Add("書く例外"); }
                    Assert.That(flow.Route, Is.EqualTo(route), "今回の経路");
                    model.Unsaved.Add(name);
                    model.Save(false);
                    return name;
            }
        }

        private static string[] RandomRoutes(Random random, int clears) => random.Next(clears >= 2 ? 3 : 2) switch
        {
            0 => new[] { "橋" },
            1 => new[] { "板" },
            _ => new[] { "橋", "板" },
        };

        /// <summary>仕様をそのまま書いたもの。読めた分と、書けたと確かめていないクリアの並び。</summary>
        private sealed class Model
        {
            public string? File;
            public bool ReadFails;
            public bool WriteFails;
            public bool Throws;
            public int Writes;
            public string Known = "";
            public readonly List<string> Unsaved = new();
            private int _fileClears;
            private HashSet<string> _fileRoutes = new();
            private int _clears;
            private HashSet<string> _routes = new();

            public bool Protected => Known is "失敗" or "破損" or "消失";

            public (int Clears, HashSet<string> Routes) Total()
            {
                var clears = _clears;
                var routes = new HashSet<string>(_routes);
                foreach (var route in Unsaved)
                {
                    if (clears < Max) { clears++; }
                    routes.Add(route);
                }

                return (clears, routes);
            }

            public void Put(string state, int clears, IEnumerable<string> routes)
            {
                (_fileClears, _fileRoutes) = (clears, new HashSet<string>(routes));
                File = state switch { "無い" => null, "破損" => SaveSteps.Broken, _ => Written(_fileClears, _fileRoutes) };
            }

            private static string Written(int clears, HashSet<string> routes) => SaveSteps.Saved(
                clears, routes.Count == 2 ? 3 : routes.Contains("橋") ? 1 : routes.Contains("板") ? 2 : 0);

            public void Load()
            {
                if (ReadFails) { Known = "失敗"; }
                else if (File == null) { Known = Protected ? "消失" : "無い"; }
                else if (File == SaveSteps.Broken) { Known = "破損"; }
                else { (Known, _clears, _routes) = ("正常", _fileClears, new HashSet<string>(_fileRoutes)); }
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
                (_clears, _routes) = Total();
                Put("正常", _clears, _routes);
                Known = "正常";
                Unsaved.Clear();
            }
        }
    }
}
