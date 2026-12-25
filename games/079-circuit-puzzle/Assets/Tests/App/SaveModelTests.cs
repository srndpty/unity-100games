using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 独立した参照モデル（SnapshotSave を使わない）と、固定シードの操作列の照合。ディスクの中身・今の進行・最後に見たセーブ・確かめている相手を別々に持ち、
    /// 操作ごとに、画面・ディスク・今の進行・守っているか・書いた回数を比べる。
    /// </summary>
    public sealed class SaveModelTests
    {
        private enum Seen { Missing, Own, Found, Unreadable, Broken, Vanished }

        private sealed class Model
        {
            public string? Disk;
            public bool ReadFails;
            public bool WriteFails;
            public Seen Seen;
            public ScreenId Screen = ScreenId.Title;
            public (bool Solved, string Draft) Work = (false, "");
            public (bool Solved, string Draft) Kept = (false, "");
            public bool Failure;
            public int Writes;
            public bool Waited;
            private readonly Dictionary<string, (bool, string)> _known = new(StringComparer.Ordinal);
            private ScreenId _return;
            private (Seen, string?) _asked;

            public Model(string? disk, bool readFails, IEnumerable<(bool, string)> others)
            {
                foreach (var x in others) { _known[SaveLab.Compose(x.Item1, x.Item2)] = x; }
                (Disk, ReadFails) = (disk, readFails);
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : _known.ContainsKey(disk) ? Seen.Own : Seen.Broken;
                if (Seen == Seen.Own) { Work = Kept = _known[disk!]; }
            }

            public bool Unsaved => Work != Kept;
            public bool Protected => Seen is not (Seen.Missing or Seen.Own);
            private bool CanAsk => Protected && Seen != Seen.Unreadable;

            private void Reread() => Seen =
                ReadFails ? Seen.Unreadable :
                Disk == null ? (Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished) :
                !_known.ContainsKey(Disk) ? Seen.Broken :
                Seen == Seen.Own ? Seen.Own : Seen.Found;

            private bool Write()
            {
                Writes++;
                Failure = true;
                if (WriteFails) { return false; }
                Disk = SaveLab.Compose(Work.Solved, Work.Draft);
                _known[Disk] = Work;
                Kept = Work;
                Seen = Seen.Own;
                Failure = false;
                return true;
            }

            private bool Save()
            {
                if (Seen != Seen.Own) { Reread(); }
                Failure = true;
                return !Protected && Write();
            }

            private void Take()
            {
                Work = Kept = _known[Disk!];
                Seen = Seen.Own;
                Failure = false;
            }

            private void Ask()
            {
                _asked = (Seen, Disk);
                _return = Screen;
                Waited = false;
                Screen = ScreenId.SaveConfirm;
            }

            public void Start() { if (Screen == ScreenId.Title && (!Protected || Unsaved)) { Screen = ScreenId.Select; } }
            public void Open() { if (Screen == ScreenId.Select) { Screen = SaveLab.Bench; } }
            public void Edit(string draft) { if (Screen == SaveLab.Bench) { Work = (Work.Solved, draft); } }
            public void Again() { if (Screen == ScreenId.Result) { Screen = SaveLab.Bench; } }
            public void ToTitle() { if (Screen is ScreenId.Select or ScreenId.Result) { Screen = ScreenId.Title; } }
            public void Close() { if (Screen == ScreenId.SaveConfirm) { Screen = _return; } }

            public void Solve()
            {
                if (Screen != SaveLab.Bench) { return; }
                Work = (true, SaveLab.Answer);
                Screen = ScreenId.Result;
                Save();
            }

            public void Back()
            {
                if (Screen == SaveLab.Bench || (Screen == ScreenId.Result && SaveLab.ResultBackSaves)) { if (Save()) { Screen = ScreenId.Select; } }
                else if (Screen == ScreenId.Result) { Screen = ScreenId.Select; }
            }

            public void Retry()
            {
                if (!Failure || Screen == ScreenId.SaveConfirm) { return; }
                if (!Save() && CanAsk) { Ask(); }
            }

            public void Recover(bool reset)
            {
                if (Screen != ScreenId.Title || !Protected) { return; }
                Reread();
                if (Seen == Seen.Found && !Unsaved) { Take(); }
                else if (Seen == Seen.Found || (reset && CanAsk)) { Ask(); }
            }

            public void Replace()
            {
                if (Screen != ScreenId.SaveConfirm || !Waited) { return; }
                Screen = _return;
                Reread();
                Failure = true;
                if ((Seen, Disk) == _asked) { Write(); }
            }

            public void UseFound()
            {
                if (Screen != ScreenId.SaveConfirm || !Waited || _asked.Item1 != Seen.Found) { return; }
                Screen = _return;
                Reread();
                if ((Seen, Disk) != _asked) { return; }
                Take();
                Screen = ScreenId.Title;
            }
        }

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 30)] int seed) => Run(seed, new Dictionary<string, int>(StringComparer.Ordinal));

        /// <summary>乱択が、確認の先の決定まで何度も届いている（届かないモデルの一致は証拠にならない）。</summary>
        [Test]
        public void TheRandomOperationsReachEveryDecision()
        {
            var hits = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var seed = 101; seed <= 140; seed++) { Run(seed, hits); }
            TestContext.Progress.WriteLine(string.Join("・", hits.Select(x => $"{x.Key} {x.Value}")));
            foreach (var op in new[] { "上書き", "使う", "やめる", "フォーカス喪失", "読み直し", "作り直し", "再試行", "一覧へ", "解く" })
            {
                Assert.That(hits.TryGetValue(op, out var n) ? n : 0, Is.GreaterThanOrEqualTo(10), op + "：" + string.Join("・", hits.Select(x => $"{x.Key} {x.Value}")));
            }
        }

        private static void Run(int seed, Dictionary<string, int> hits)
        {
            var others = new[] { (true, "# 別のセーブ A"), (false, "# 別のセーブ B"), (false, "") };
            var foreign = others.Select(x => (string?)SaveLab.Compose(x.Item1, x.Item2)).Concat(new[] { null, SaveLab.Broken, SaveLab.Broken2 }).ToArray();
            var model = new Model(foreign[seed % foreign.Length], seed % 4 == 0, others);
            var store = new ProbeStore(model.Disk) { ReadFailure = model.ReadFails ? SaveLab.Locked : null };
            var lab = new SaveLab(store);
            var random = new Random(seed);
            var log = new List<string>();
            for (var i = 0; i < 500; i++)
            {
                if (random.Next(25) == 0)
                {
                    // 終了して、起動し直すまでの間に外で変わる
                    var writes = model.Writes;
                    store.Content = random.Next(2) == 0 ? null : foreign[random.Next(foreign.Length)];
                    model = new Model(store.Content, model.ReadFails, others) { WriteFails = model.WriteFails, Writes = writes };
                    lab = new SaveLab(store);
                    log.Add("起動し直す");
                }

                var (screen, disk, work) = (model.Screen, model.Disk, model.Work);
                var op = Step(random, model, store, lab, foreign);
                log.Add(op);
                var trace = $"{i}: {string.Join(" → ", log.Skip(Math.Max(0, log.Count - 12)))}";
                Assert.That(lab.Screen, Is.EqualTo(model.Screen), trace);
                Assert.That(store.Content, Is.EqualTo(model.Disk), trace);
                Assert.That(lab.Current, Is.EqualTo(SaveLab.Compose(model.Work.Solved, model.Work.Draft)), trace);
                Assert.That((lab.Protected, lab.Failure, lab.Unsaved, lab.Found), Is.EqualTo((model.Protected, model.Failure, model.Unsaved, model.Seen == Seen.Found)), trace);
                Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Writes, 0)), trace);
                if (screen != model.Screen || disk != model.Disk || work != model.Work) { hits[op] = hits.TryGetValue(op, out var n) ? n + 1 : 1; }
            }
        }

        private static string Step(Random random, Model model, ProbeStore store, SaveLab lab, string?[] foreign)
        {
            // 確認の画面・保存できていないとき・守っているタイトルでは、その場面の操作を多めに選ぶ
            var pick = random.Next(24);
            if (random.Next(3) == 0)
            {
                if (model.Screen == ScreenId.SaveConfirm) { pick = 19 + random.Next(3); }
                else if (model.Failure) { pick = 14; }
                else if (model.Screen == ScreenId.Title && model.Protected) { pick = 16 + random.Next(3); }
            }

            switch (pick)
            {
                case 0:
                    model.ReadFails = !model.ReadFails;
                    store.ReadFailure = model.ReadFails ? SaveLab.Locked : null;
                    return "読めるかが変わる";
                case 1:
                    model.WriteFails = !model.WriteFails;
                    store.WriteFailure = model.WriteFails ? "容量不足" : null;
                    return "書けるかが変わる";
                case 2:
                case 3:
                    // 自分のセーブの中身は、外から変わらない（単一ライター）
                    if (model.Seen == Seen.Own) { return "外の変化なし"; }
                    store.Content = model.Disk = foreign[random.Next(foreign.Length)];
                    return "外で変わる";
                case 4:
                case 5: model.Start(); lab.Start(); return "始める";
                case 6:
                case 7: model.Open(); lab.Open(); return "開く";
                case 8:
                    var draft = "# 下書き " + random.Next(3);
                    model.Edit(draft);
                    lab.Edit(draft);
                    return "編集";
                case 9: model.Solve(); lab.Solve(); return "解く";
                case 10: model.Again(); lab.Again(); return "もう一度";
                case 11:
                case 12: model.Back(); lab.Back(); return "一覧へ";
                case 13: if (model.Screen != SaveLab.Bench) { model.ToTitle(); lab.ToTitle(); } return "タイトルへ";
                case 14:
                case 15: model.Retry(); lab.Retry(); return "再試行";
                case 16: model.Recover(reset: false); lab.Reload(); return "読み直し";
                case 17:
                case 18: model.Recover(reset: true); lab.Reset(); return "作り直し";
                case 19: model.Waited = true; lab.Wait(); return "待つ";
                case 20: model.Replace(); lab.Replace(); return "上書き";
                case 21: model.UseFound(); lab.UseFound(); return "使う";
                case 22: model.Close(); lab.Cancel(); return "やめる";
                default: model.Close(); lab.Flow.OnFocusLost(); return "フォーカス喪失";
            }
        }
    }
}
