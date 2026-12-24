using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 乱択の操作を、テスト側だけで書いた素朴なモデルと 1 手ごとに照合する。
    /// モデルは製品の状態を読まず、ファイルの中身と「見たもの」「今の店を最後に書いたセーブ」「消し残したセーブ」だけから次を決める。
    /// 店の状態（資金・在庫・台帳・乱数）は、保存が一度も失敗しない別の店を同じ操作で進めたときのハッシュと比べるので、
    /// 保存の成功・失敗・保留が営業の結果を変えないことも確かめる。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const string BrokenA = "kind=shop-064\nこわれたA\n";
        private const string BrokenB = "kind=shop-064\nこわれたB\n";
        private const int Days = 3;

        private static readonly ShopConfig _config = new() { Days = Days, CustomersMin = 2, CustomersMax = 3 };
        private static readonly Dictionary<int, (string[] Mornings, ulong[] Hashes)> _expected = new();

        /// <summary>外から置かれるもの。</summary>
        private static readonly object?[] _outside = { null, BrokenA, BrokenB, (901, 2), (902, 2) };

        private static int Index(int day, FlowScreen screen) => ((day - 1) * 3) + (screen == FlowScreen.Morning ? 0 : screen == FlowScreen.Business ? 1 : 2);

        private static void Open(ShopFlow flow)
        {
            FlowLab.Tap(flow, InputKey.Buy);
            FlowLab.Tap(flow, InputKey.Shelve);
            FlowLab.Tap(flow, InputKey.Confirm);
        }

        private static void Finish(ShopFlow flow)
        {
            for (var i = 0; flow.Screen == FlowScreen.Business; i++)
            {
                Assert.That(i, Is.LessThan(200));
                if (flow.Visit == Visit.Haggling) { FlowLab.Tap(flow, InputKey.Decline); }
                else { flow.StepTicks(1); }
            }
        }

        /// <summary>保存が失敗しない店の、朝ごとのセーブと、朝・開店直後・夜（最後は結果）のハッシュ。</summary>
        private static (string[] Mornings, ulong[] Hashes) Expected(int seed)
        {
            if (_expected.TryGetValue(seed, out var known)) { return known; }
            var store = new ProbeStore();
            var flow = FlowLab.NewFlow(store, seed, _config);
            FlowLab.Start(flow);
            var (mornings, hashes) = (new string[Days], new ulong[(Days * 3) + 1]);
            for (var day = 1; day <= Days; day++)
            {
                mornings[day - 1] = store.Content!;
                hashes[Index(day, FlowScreen.Morning)] = flow.Run!.StateHash();
                Open(flow);
                hashes[Index(day, FlowScreen.Business)] = flow.Run.StateHash();
                Finish(flow);
                hashes[Index(day, FlowScreen.Night)] = flow.Run.StateHash();
                FlowLab.Tap(flow, InputKey.Confirm);
            }

            hashes[Days * 3] = flow.Run!.StateHash();
            return _expected[seed] = (mornings, hashes);
        }

        private enum Seen
        {
            None,
            Mine,
            Other,
            Bad,
            Gone,
            Locked,
        }

        private sealed class Model
        {
            public object? Disk; // null・壊れた文字列・(シード, 日)
            public bool ReadLocked;
            public bool WriteLocked;
            public bool DeleteLocked;
            public Seen Seen;
            public object? SeenDisk;
            public (int Seed, int Day)? Own;
            public (int Seed, int Day)? Stale;
            public FlowScreen Screen;
            public FlowScreen Stage;
            public FlowScreen From;
            public ConfirmKind Kind;
            public (Seen, object?) Target;
            public int NextSeed = 7;
            public int Seed;
            public int Day;
            public bool Playing;
            public bool Unsaved;
            public int Writes;
            public int Deletes;
            public readonly SortedDictionary<string, int> Marks;

            public Model(SortedDictionary<string, int> marks) => Marks = marks;

            public bool Finished => Playing && Day > Days;

            public bool CanContinue => Stale == null && (Seen is Seen.Mine or Seen.Other);

            public int SavedDay => Playing ? Own?.Day ?? 0 : CanContinue ? (((int, int Day))SeenDisk!).Day : 0;

            public SaveStanding Standing => !Playing || Finished ? SaveStanding.None
                : !Unsaved ? (Stage == FlowScreen.Morning ? SaveStanding.Current : SaveStanding.DayInProgress)
                : Own != null ? SaveStanding.Behind
                : Seen is Seen.None or Seen.Mine ? SaveStanding.NeverSaved : SaveStanding.Held;

            public void Mark(string key)
            {
                Marks.TryGetValue(key, out var n);
                Marks[key] = n + 1;
            }

            public void Launch()
            {
                (Screen, Playing, Unsaved, Own, Stale, NextSeed) = (FlowScreen.Title, false, false, null, null, 7);
                Seen = Seen.Mine;
                Look();
            }

            private void Look()
            {
                SeenDisk = null;
                if (ReadLocked) { Seen = Seen.Locked; }
                else if (Disk == null) { Seen = Seen is Seen.Locked or Seen.Bad or Seen.Gone ? Seen.Gone : Seen.None; }
                else
                {
                    SeenDisk = Disk;
                    Seen = Disk is string ? Seen.Bad : Seen == Seen.Mine ? Seen.Mine : Seen.Other;
                }
            }

            /// <summary>消し残しを片付ける。まだ残っているかもしれなければ false。</summary>
            private bool Clean()
            {
                if (Stale == null) { return true; }
                Look();
                if (Seen == Seen.Locked) { return false; }
                if (Equals(Disk, Stale))
                {
                    Deletes++;
                    if (DeleteLocked)
                    {
                        Mark("消せない");
                        return false;
                    }

                    Mark("消した");
                    (Disk, Seen, SeenDisk) = (null, Seen.None, null);
                }
                else if (Disk is (int, int))
                {
                    Mark("別のセーブなので消さない");
                    Seen = Seen.Other;
                }

                Stale = null;
                return true;
            }

            public void ToTitle()
            {
                (Screen, Playing, Unsaved, Own) = (FlowScreen.Title, false, false, null);
                if (Clean()) { Look(); }
            }

            public void Start()
            {
                Clean();
                Look();
                var leftover = Stale != null && Seen == Seen.Mine && Equals(Disk, Stale);
                if (!leftover && (Seen is Seen.Mine or Seen.Other or Seen.Bad or Seen.Gone))
                {
                    Ask(ConfirmKind.StartNew);
                    return;
                }

                if (leftover) { Mark("消し残しを確かめずに置き換える"); }
                BeginNew(null);
                Save();
            }

            private void BeginNew((int, int)? own)
            {
                Begin(NextSeed, 1, own);
                NextSeed = unchecked((NextSeed * 1103515245) + 12345);
            }

            private void Begin(int seed, int day, (int, int)? own) =>
                (Seed, Day, Own, Playing, Unsaved, Screen, Stage) = (seed, day, own, true, false, FlowScreen.Morning, FlowScreen.Morning);

            public void Continue()
            {
                if (!Clean()) { return; }
                Look();
                if (!(Seen is Seen.Mine or Seen.Other)) { return; }
                var (seed, day) = ((int, int))Disk!;
                if (Seen == Seen.Other) { Mark("見つけたセーブを引き継ぐ"); }
                Seen = Seen.Mine;
                Begin(seed, day, (seed, day));
            }

            /// <summary>確かめない保存。書くのはいつも今朝の状態。</summary>
            private bool Save()
            {
                if (Seen is Seen.Other or Seen.Bad or Seen.Gone or Seen.Locked) { Clean(); }
                if (Seen != Seen.Mine) { Look(); }
                Unsaved = true;
                if (Seen is Seen.None or Seen.Mine) { return Put(Seed, Day); }
                Mark("保留");
                return false;
            }

            private bool Put(int seed, int day)
            {
                Writes++;
                if (WriteLocked)
                {
                    Mark("書けない");
                    return false;
                }

                (Disk, SeenDisk, Seen, Own, Stale, Unsaved) = ((seed, day), null, Seen.Mine, (seed, day), null, false);
                return true;
            }

            public void NextDay()
            {
                Day++;
                if (Day <= Days)
                {
                    Screen = Stage = FlowScreen.Morning;
                    Save();
                    return;
                }

                (Screen, Unsaved) = (FlowScreen.Result, false);
                if (Own == null) { Mark("保存できないまま終わる"); }
                Stale = Own ?? Stale;
                Own = null;
                Clean();
            }

            public void Retry()
            {
                if (Save()) { Mark(Stage == FlowScreen.Morning ? "朝に保存し直した" : "営業中に保存し直した"); }
                else if (Seen is Seen.Other or Seen.Bad or Seen.Gone) { Ask(ConfirmKind.SaveMorning); }
            }

            public void Leave()
            {
                if (Unsaved) { Ask(ConfirmKind.LeaveTitle); }
                else { ToTitle(); }
            }

            private void Ask(ConfirmKind kind)
            {
                Mark("確認 " + kind);
                (From, Screen, Kind, Target) = (Screen, FlowScreen.Confirm, kind, (Seen, SeenDisk));
            }

            private void Back()
            {
                if (From == FlowScreen.Title) { ToTitle(); }
                else { Screen = From; }
            }

            public void Answer(bool yes)
            {
                if (!yes)
                {
                    Back();
                    return;
                }

                if (Kind == ConfirmKind.LeaveTitle)
                {
                    ToTitle();
                    return;
                }

                Look();
                var same = Seen != Seen.Locked && Target.Item1 == Seen && Equals(Target.Item2, Disk);
                var start = Kind == ConfirmKind.StartNew;
                if (!same) { Mark("確認中に変わった"); }
                if (same && Put(start ? NextSeed : Seed, start ? 1 : Day))
                {
                    Mark("置き換えた " + Kind);
                    if (start) { BeginNew(Own); }
                    else { Screen = FlowScreen.Paused; }
                    return;
                }

                Back();
            }
        }

        [Test]
        public void MatchesTheModel() => Run(1, 1_000);

        [Test]
        [Explicit("全件の照合。手で流す")]
        public void MatchesTheModel_Full([Values(0, 1, 2, 3)] int part) => Run((part * 5_000) + 1, 5_000);

        private static void Run(int first, int seeds)
        {
            var marks = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (var seed = first; seed < first + seeds; seed++) { Play(seed, marks); }
            var text = $"{seeds} シード:";
            foreach (var pair in marks) { text += $" {pair.Key}={pair.Value}"; }
            TestContext.WriteLine(text);
            foreach (var key in new[]
            {
                "消した", "消せない", "別のセーブなので消さない", "消し残しを確かめずに置き換える", "見つけたセーブを引き継ぐ", "保留", "書けない",
                "保存できないまま終わる", "朝に保存し直した", "営業中に保存し直した", "確認 StartNew", "確認 SaveMorning", "確認 LeaveTitle",
                "確認中に変わった", "置き換えた StartNew", "置き換えた SaveMorning",
                "状態 Current", "状態 DayInProgress", "状態 Behind", "状態 NeverSaved", "状態 Held",
            })
            {
                Assert.That(marks.ContainsKey(key), Is.True, $"「{key}」が一度も起きていない：{text}");
            }
        }

        private static string? Text(object? disk) => disk is (int seed, int day) ? Expected(seed).Mornings[day - 1] : (string?)disk;

        private static void Play(int seed, SortedDictionary<string, int> marks)
        {
            // System.Random は Mono と .NET で系列が一致する保証がない
            var state = ((uint)seed * 2_654_435_761u) | 1u;
            int Next(int bound)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                return (int)((state >> 8) % (uint)bound);
            }

            var store = new ProbeStore();
            var m = new Model(marks);
            void Outside(int kind)
            {
                m.Disk = _outside[kind];
                store.Content = Text(m.Disk);
            }

            Outside(Next(5));
            m.ReadLocked = Next(3) == 0;
            store.ReadFailure = m.ReadLocked ? "読めません" : null;
            var flow = FlowLab.NewFlow(store, 7, _config);
            m.Launch();
            var log = new List<string>();
            for (var step = 0; step < 80; step++)
            {
                var op = Next(20);
                if (op == 0) { m.ReadLocked = !m.ReadLocked && Next(2) == 0; }
                else if (op == 1) { m.WriteLocked = !m.WriteLocked && Next(2) == 0; }
                else if (op == 2) { m.DeleteLocked = !m.DeleteLocked; }
                else if (op == 3 && Next(2) == 0) { Outside(Next(5)); }
                store.ReadFailure = m.ReadLocked ? "読めません" : null;
                store.WriteFailure = m.WriteLocked ? "書けません" : null;
                store.DeleteFailure = m.DeleteLocked ? "消せません" : null;
                if (op == 4 && Next(6) == 0)
                {
                    flow = FlowLab.NewFlow(store, 7, _config);
                    m.Launch();
                }
                else if (op > 3) { Act(flow, m, Next); }

                log.Add($"{step}: op={op} {m.Screen}（{m.Stage}） {m.Seen} {m.Day} 日目 読 {m.ReadLocked} 書 {m.WriteLocked} 消 {m.DeleteLocked}");
                void Same<T>(T actual, T expected, string what) =>
                    Assert.That(actual, Is.EqualTo(expected), $"seed={seed} {what}\n{string.Join("\n", log)}");
                Same(flow.Screen, m.Screen, "画面");
                Same(flow.Confirming, m.Screen == FlowScreen.Confirm ? m.Kind : ConfirmKind.None, "確認");
                Same(flow.CanContinue, m.CanContinue, "続きから");
                Same(flow.SavedDay, m.SavedDay, "戻れる日");
                Same(flow.Standing, m.Standing, "保存の状態");
                Same(flow.SaveFailed, m.Unsaved, "保存できていない印");
                Same(store.WriteCalls, m.Writes, "書いた回数");
                Same(store.DeleteCalls, m.Deletes, "消した回数");
                Same(store.Content, Text(m.Disk), "ファイル");
                Same(flow.Run != null, m.Playing, "店");
                m.Mark("状態 " + m.Standing);
                if (flow.Run is { } run)
                {
                    Same((run.Seed, run.Finished), (m.Seed, m.Finished), "店");
                    Same(run.StateHash(), Expected(m.Seed).Hashes[m.Finished ? Days * 3 : Index(m.Day, m.Stage)], "店の状態");
                }
            }
        }

        private static void Act(ShopFlow flow, Model m, Func<int, int> next)
        {
            switch (m.Screen)
            {
                case FlowScreen.Title:
                    var row = next(5) % 3;
                    FlowLab.Choose(flow, row);
                    if (row == 0) { m.Start(); }
                    else if (row == 1) { m.Continue(); }
                    else
                    {
                        FlowLab.Tap(flow, InputKey.Cancel);
                        m.ToTitle();
                    }

                    break;
                case FlowScreen.Confirm:
                    var answer = next(4);
                    if (answer == 0) { FlowLab.Tap(flow, InputKey.Cancel); }
                    else { FlowLab.Choose(flow, answer == 1 ? ShopFlow.ConfirmNo : ShopFlow.ConfirmYes); }
                    m.Answer(answer > 1);
                    break;
                case FlowScreen.Paused:
                    var items = m.Unsaved ? 3 : 2;
                    Assert.That(flow.PauseItems, Is.EqualTo(items));
                    var item = next(items);
                    FlowLab.Choose(flow, item);
                    if (item == 0) { m.Screen = m.Stage; }
                    else if (item == 1) { m.Leave(); }
                    else { m.Retry(); }
                    break;
                case FlowScreen.Result:
                    var again = next(2) == 0;
                    FlowLab.Choose(flow, again ? ShopFlow.ResultAgain : ShopFlow.ResultTitle);
                    if (again) { m.Start(); }
                    else { m.ToTitle(); }
                    break;
                default:
                    if (next(5) == 0)
                    {
                        FlowLab.Tap(flow, InputKey.Cancel);
                        m.Screen = FlowScreen.Paused;
                    }
                    else if (m.Screen == FlowScreen.Morning)
                    {
                        Open(flow);
                        m.Screen = m.Stage = FlowScreen.Business;
                    }
                    else if (m.Screen == FlowScreen.Business)
                    {
                        Finish(flow);
                        m.Screen = m.Stage = FlowScreen.Night;
                    }
                    else
                    {
                        FlowLab.Tap(flow, InputKey.Confirm);
                        m.NextDay();
                    }

                    break;
            }
        }
    }
}
