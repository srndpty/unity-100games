using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 乱択の操作を、テスト側だけで書いた素朴なモデルと 1 手ごとに照合する。
    /// モデルは製品の状態を読まず、ファイルの中身と「見たもの」「今の農場を最後に書いたセーブ」「消し残したセーブ」だけから次を決める。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const string BrokenA = "kind=farm-061\nこわれたA\n";
        private const string BrokenB = "kind=farm-061\nこわれたB\n";

        private static readonly string _outsideA = OverwriteRegressionTests.ProgressedSave(901);
        private static readonly string _outsideB = OverwriteRegressionTests.ProgressedSave(902);

        private enum Seen
        {
            None,
            Mine,
            Other,
            Bad,
            Gone,
            Locked,
        }

        /// <summary>1 回の保存。同じ物どうしだけが同じ中身。</summary>
        private sealed class Save
        {
            public readonly int Seed;
            public readonly int Day;
            public readonly string? Content;

            public Save(int seed, int day, string? content = null) => (Seed, Day, Content) = (seed, day, content);
        }

        /// <summary>外から置かれるもの。</summary>
        private static readonly object?[] _outside = { null, BrokenA, BrokenB, new Save(901, 3, _outsideA), new Save(902, 3, _outsideB) };

        private sealed class Model
        {
            public object? Disk; // null・壊れた文字列・Save
            public bool ReadLocked;
            public bool WriteLocked;
            public bool DeleteLocked;
            public Seen Seen;
            public object? SeenDisk;
            public Save? Own;
            public Save? Stale;
            public FlowScreen Screen;
            public FlowScreen From;
            public ConfirmKind Kind;
            public (Seen, object?) Target;
            public int Cursor;
            public int NextSeed = 7;
            public int Seed;
            public int Day;
            public bool Playing;
            public bool Unsaved;
            public int Writes;
            public int Deletes;
            public readonly SortedDictionary<string, int> Marks;

            public Model(SortedDictionary<string, int> marks) => Marks = marks;

            private bool Readable => Seen is Seen.Mine or Seen.Other;

            public bool CanContinue => Stale == null && Readable;

            public void Mark(string key)
            {
                Marks.TryGetValue(key, out var n);
                Marks[key] = n + 1;
            }

            public void Launch()
            {
                (Screen, Playing, Unsaved, Own, Stale, Cursor) = (FlowScreen.Title, false, false, null, null, 0);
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
                else if (Disk is Save)
                {
                    Mark("別のセーブなので消さない");
                    Seen = Seen.Other;
                }

                Stale = null;
                return true;
            }

            public void ToTitle()
            {
                (Screen, Playing, Unsaved, Own, Cursor) = (FlowScreen.Title, false, false, null, 0);
                if (Clean()) { Look(); }
            }

            public void Start()
            {
                Clean();
                Look();
                var leftover = Stale != null && Seen == Seen.Mine && Equals(Disk, Stale);
                if (!leftover && Seen is Seen.Mine or Seen.Other or Seen.Bad or Seen.Gone)
                {
                    Ask(ConfirmKind.StartNew);
                    return;
                }

                if (leftover) { Mark("消し残しを確かめずに置き換える"); }
                BeginNew(null);
                AutoSave();
            }

            private void BeginNew(Save? own)
            {
                Begin(NextSeed, 1, own);
                NextSeed = unchecked((NextSeed * 1103515245) + 12345);
            }

            private void Begin(int seed, int day, Save? own) =>
                (Seed, Day, Own, Playing, Unsaved, Screen) = (seed, day, own, true, false, FlowScreen.Farm);

            public void Continue()
            {
                if (!Clean()) { return; }
                Look();
                if (!Readable) { return; }
                var s = (Save)Disk!;
                if (Seen == Seen.Other) { Mark("見つけたセーブを引き継ぐ"); }
                Seen = Seen.Mine;
                Begin(s.Seed, s.Day, s);
            }

            /// <summary>確かめない保存。</summary>
            private bool AutoSave()
            {
                if (Seen is Seen.Other or Seen.Bad or Seen.Gone or Seen.Locked) { Clean(); }
                if (Seen != Seen.Mine) { Look(); }
                Unsaved = true;
                if (!(Seen is Seen.None or Seen.Mine))
                {
                    Mark("保留");
                    return false;
                }

                return Put(Seed, Day);
            }

            private bool Put(int seed, int day)
            {
                Writes++;
                if (WriteLocked)
                {
                    Mark("書けない");
                    return false;
                }

                var s = new Save(seed, day);
                (Disk, SeenDisk, Seen, Own, Stale, Unsaved) = (s, null, Seen.Mine, s, null, false);
                return true;
            }

            public void Sleep()
            {
                Screen = FlowScreen.Night;
                if (Day < 7)
                {
                    Day++;
                    AutoSave();
                    return;
                }

                Unsaved = false;
                if (Own == null) { Mark("保存できないまま終わる"); }
                Stale = Own ?? Stale;
                Own = null;
                Clean();
                Day = 8;
            }

            public void SaveTitle()
            {
                if (AutoSave()) { ToTitle(); }
                else if (Seen is Seen.Other or Seen.Bad or Seen.Gone) { Ask(ConfirmKind.SaveTitle); }
            }

            public void Ask(ConfirmKind kind)
            {
                Mark("確認 " + kind);
                (From, Screen, Kind, Target, Cursor) = (Screen, FlowScreen.Confirm, kind, (Seen, SeenDisk), 0);
            }

            private void Back()
            {
                if (From == FlowScreen.Title) { ToTitle(); }
                else { (Screen, Cursor) = (From, Kind == ConfirmKind.LeaveTitle ? 2 : Kind == ConfirmKind.SaveTitle ? 1 : 0); }
            }

            public void Answer(bool yes)
            {
                if (!yes) { Back(); }
                else if (Kind == ConfirmKind.LeaveTitle) { ToTitle(); }
                else
                {
                    Look();
                    var same = Seen != Seen.Locked && Target.Item1 == Seen && Equals(Target.Item2, Disk);
                    var start = Kind == ConfirmKind.StartNew;
                    if (!same) { Mark("確認中に変わった"); }
                    if (same && Put(start ? NextSeed : Seed, start ? 1 : Day))
                    {
                        Mark("置き換えた");
                        if (start) { BeginNew(Own); }
                        else { ToTitle(); }
                        return;
                    }

                    if (!start) { Unsaved = true; }
                    Back();
                }
            }
        }

        [Test]
        public void MatchesTheModel() => Run(1_000);

        [Test]
        [Explicit("全件の照合。手で流す")]
        public void MatchesTheModel_Full() => Run(20_000);

        private static void Run(int seeds)
        {
            var marks = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (var seed = 1; seed <= seeds; seed++) { Play(seed, marks); }
            var text = $"{seeds} シード:";
            foreach (var pair in marks) { text += $" {pair.Key}={pair.Value}"; }
            TestContext.WriteLine(text);
            foreach (var key in new[]
            {
                "消した", "消せない", "別のセーブなので消さない", "消し残しを確かめずに置き換える", "見つけたセーブを引き継ぐ", "保留", "書けない",
                "保存できないまま終わる", "確認 StartNew", "確認 SaveTitle", "確認 LeaveTitle", "確認中に変わった", "置き換えた",
            })
            {
                Assert.That(marks.ContainsKey(key), Is.True, $"「{key}」が一度も起きていない：{text}");
            }
        }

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
                store.Content = m.Disk is Save save ? save.Content : (string?)m.Disk;
            }

            Outside(Next(5));
            m.ReadLocked = Next(3) == 0;
            store.ReadFailure = m.ReadLocked ? "読めません" : null;
            var flow = AppLab.NewFlow(store: store);
            m.Launch();
            var log = new List<string>();
            for (var step = 0; step < 60; step++)
            {
                var op = Next(16);
                if (op == 0) { m.ReadLocked = !m.ReadLocked && Next(2) == 0; }
                else if (op == 1) { m.WriteLocked = !m.WriteLocked && Next(2) == 0; }
                else if (op == 2) { m.DeleteLocked = !m.DeleteLocked; }
                else if (op == 3 && Next(2) == 0) { Outside(Next(5)); }
                store.ReadFailure = m.ReadLocked ? "読めません" : null;
                store.WriteFailure = m.WriteLocked ? "書けません" : null;
                store.DeleteFailure = m.DeleteLocked ? "消せません" : null;
                if (op == 4 && Next(6) == 0)
                {
                    flow = AppLab.NewFlow(store: store);
                    m.NextSeed = 7;
                    m.Launch();
                }
                else if (op > 3) { Act(flow, m, Next); }

                log.Add($"{step}: op={op} {m.Screen} {m.Seen} {m.Day} 日目 読 {m.ReadLocked} 書 {m.WriteLocked} 消 {m.DeleteLocked}");
                void Same<T>(T actual, T expected, string what) =>
                    Assert.That(actual, Is.EqualTo(expected), $"seed={seed} {what}\n{string.Join("\n", log)}");
                Same(flow.Screen, m.Screen, "画面");
                Same(flow.CanContinue, m.CanContinue, "続きから");
                Same(flow.SaveProblem.Length > 0, m.Unsaved, "保存できていない印");
                Same(flow.State == null ? 0 : flow.State.Seed, m.Playing ? m.Seed : 0, "農場");
                Same(flow.State == null ? 0 : flow.State.Finished ? 8 : flow.State.Day, m.Playing ? m.Day : 0, "日");
                Same(store.WriteCalls, m.Writes, "書いた回数");
                Same(store.DeleteCalls, m.Deletes, "消した回数");
                if (!(m.Disk is Save disk))
                {
                    Same(store.Content, (string?)m.Disk, "ファイル");
                    continue;
                }

                Assert.That(FarmSaveCodec.TryDecode(flow.Rules, store.Content, out var s, out var error), Is.True, error?.ToString());
                Same((s!.Seed, s.Day), (disk.Seed, disk.Day), "ファイル");
                if (disk.Content != null) { Same(store.Content, disk.Content, "外のセーブ"); }
            }
        }

        private static void Choose(FarmFlow flow, int item)
        {
            for (var i = 0; flow.MenuCursor != item; i++)
            {
                Assert.That(i, Is.LessThan(8), "項目がない");
                AppLab.Tap(flow, InputButton.Down);
            }

            AppLab.Tap(flow, InputButton.Confirm);
        }

        private static void Act(FarmFlow flow, Model m, Func<int, int> next)
        {
            switch (m.Screen)
            {
                case FlowScreen.Title:
                    var row = next(5) % 3;
                    Choose(flow, row);
                    if (row == 0) { m.Start(); }
                    else if (row == 1) { m.Continue(); }
                    else
                    {
                        AppLab.Tap(flow, InputButton.Cancel);
                        m.ToTitle();
                    }

                    break;
                case FlowScreen.Confirm:
                    var answer = next(4);
                    if (answer == 0) { AppLab.Tap(flow, InputButton.Cancel); }
                    else { Choose(flow, answer == 1 ? FarmFlow.ConfirmNo : FarmFlow.ConfirmYes); }
                    m.Answer(answer > 1);
                    break;
                case FlowScreen.Farm:
                    if (next(5) > 0)
                    {
                        AppLab.Sleep(flow);
                        m.Sleep();
                    }
                    else
                    {
                        AppLab.Tap(flow, InputButton.Cancel);
                        (m.Screen, m.Cursor) = (FlowScreen.Paused, 0);
                    }

                    break;
                case FlowScreen.Night:
                    AppLab.Tap(flow, InputButton.Confirm);
                    m.Screen = m.Day == 8 ? FlowScreen.Result : FlowScreen.Farm;
                    break;
                case FlowScreen.Paused:
                    var items = m.Unsaved ? 3 : 2;
                    Assert.That(flow.PauseItems, Is.EqualTo(items));
                    var item = next(items);
                    Choose(flow, item);
                    if (item == 0) { m.Screen = FlowScreen.Farm; }
                    else if (item == 1) { m.SaveTitle(); }
                    else { m.Ask(ConfirmKind.LeaveTitle); }
                    break;
                default:
                    var again = next(2) == 0;
                    Choose(flow, again ? FarmFlow.ResultAgain : FarmFlow.ResultTitle);
                    if (again) { m.Start(); }
                    else { m.ToTitle(); }
                    break;
            }
        }
    }
}
