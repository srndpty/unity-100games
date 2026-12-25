using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>F21：タイトルへ戻る途中で保存領域が例外を投げても、画面と家の組が崩れない。家を失うのは、保存できたか、捨てると決めたときだけ。</summary>
    public sealed class TitleExceptionTests
    {
        private const string Clean = "変更なし";
        private const string Discard = "捨てると決めた";
        private const string Save = "保存してタイトルへ";
        private const string Overwrite = "上書きしてタイトルへ";
        private const string Failed = "不合格の結果";
        private const string Passed = "合格の結果";
        private const string Briefs = "依頼選び";
        private const string HowTo = "遊び方";

        private static readonly string _a = HouseA();

        /// <summary>あと 1 回の操作でタイトルへ移る所。戻り値がその操作。</summary>
        private static Action BeforeTitle(string route, out BuildFlow flow, out ProbeStore store)
        {
            store = new ProbeStore(route == Overwrite ? Broken : _a);
            var f = flow = NewFlow(store);
            switch (route)
            {
                case Briefs:
                    Pick(f, BuildFlow.TitleStart);
                    return () => Key(f, InputKey.Back);
                case HowTo:
                    Pick(f, BuildFlow.TitleHowTo);
                    return () => Key(f, InputKey.Back);
            }

            StartNew(f);
            switch (route)
            {
                case Clean:
                    Key(f, InputKey.Back);
                    return () => Pick(f, BuildFlow.PauseTitle);
                case Discard:
                    Build(f, 0);
                    Pause(f, BuildFlow.PauseTitle);
                    Assert.That(f.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
                    return () => Yes(f);
                case Save:
                    Build(f, 0);
                    Key(f, InputKey.Back);
                    return () => Pick(f, BuildFlow.PauseSaveAndTitle);
                case Overwrite:
                    Build(f, 0);
                    Pause(f, BuildFlow.PauseSaveAndTitle);
                    Assert.That(f.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                    return () => Yes(f);
                case Failed:
                    Build(f, 0);
                    Key(f, InputKey.Confirm);
                    Pick(f, BuildFlow.ResultTitle);
                    Assert.That(f.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
                    return () => Yes(f);
                case Passed:
                    new Architect(Blueprints.For(f.Rules, 0)).BuildAll(f);
                    Key(f, InputKey.Confirm);
                    Assert.That(f.LastEvaluation!.Passed, Is.True);
                    return () => Pick(f, BuildFlow.ResultTitle);
                default:
                    throw new ArgumentException(route);
            }
        }

        /// <summary>タイトルの読み直しでだけ起こす（保存してから戻る道では、書けた後の読み込み）。</summary>
        private static void BreakTitleRead(string route, ProbeStore store, Action<ProbeStore> how)
        {
            if (route is Save or Overwrite) { store.AfterWrite = () => how(store); }
            else { how(store); }
        }

        private static void ThrowsInjected(ProbeStore store, Action operation)
        {
            var error = Assert.Throws<NotSupportedException>(() => operation());
            Assert.That(error, Is.SameAs(store.LastInjected), "元の例外をそのまま伝える");
        }

        [Test]
        public void ReadExceptionOnTheWayToTheTitle_LeavesAUsableTitle(
            [Values(Clean, Discard, Save, Overwrite, Failed, Passed, Briefs, HowTo)] string route,
            [Values("始める", "続きから", "遊び方")] string next)
        {
            var leave = BeforeTitle(route, out var flow, out var store);
            BreakTitleRead(route, store, s => s.ReadThrows = true);
            ThrowsInjected(store, leave);
            Assert.That((flow.Screen, flow.Builder, flow.LastEvaluation), Is.EqualTo((FlowScreen.Title, (Builder?)null, (Evaluation?)null)));
            var content = store.Content;
            Assert.That(store.WriteCalls, Is.EqualTo(route is Save or Overwrite ? 1 : 0));

            store.ReadThrows = false;
            switch (next)
            {
                case "始める":
                    StartNew(flow);
                    Build(flow, 1);
                    break;
                case "続きから":
                    Pick(flow, BuildFlow.TitleContinue);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
                    AssertSameHouse(flow.Builder!, Read(content));
                    break;
                default:
                    Pick(flow, BuildFlow.TitleHowTo);
                    Key(flow, InputKey.Back);
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                    break;
            }

            Assert.That(store.Content, Is.EqualTo(content), "既存のセーブは変わらない");
        }

        /// <summary>I/O の失敗は例外にせず、これまでどおりタイトルで理由を出す。</summary>
        [Test]
        public void ReadFailureOnTheWayToTheTitle_IsExplained([Values(Clean, Discard, Save, Overwrite, Failed, Passed, Briefs, HowTo)] string route)
        {
            var leave = BeforeTitle(route, out var flow, out var store);
            BreakTitleRead(route, store, s => s.ReadFailure = Locked);
            leave();
            Assert.That((flow.Screen, flow.Builder, flow.NoticeIsWarning), Is.EqualTo((FlowScreen.Title, (Builder?)null, true)));
            Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.True, flow.Notice);
        }

        /// <summary>例外で抜けた回に残っていた入力は、替わった後のタイトルには当てない。</summary>
        [Test]
        public void InputLeftBehindByTheException_DoesNothingOnTheTitle([Values(Clean, Discard, Save, Overwrite, Failed, Passed, Briefs, HowTo)] string route)
        {
            BeforeTitle(route, out var flow, out var store);
            BreakTitleRead(route, store, s => s.ReadThrows = true);
            var row = route is Discard or Overwrite or Failed ? BuildFlow.ConfirmYes : route == Save ? BuildFlow.PauseSaveAndTitle : route == Passed ? BuildFlow.ResultTitle : BuildFlow.PauseTitle;
            flow.Enqueue(route is Briefs or HowTo ? Intent.KeyPress(InputKey.Back) : Intent.Pick(PickTarget.Menu, row, flow.PickVersion));
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            ThrowsInjected(store, flow.Advance);
            store.ReadThrows = false;
            flow.Advance();
            Assert.That((flow.Screen, flow.Builder), Is.EqualTo((FlowScreen.Title, (Builder?)null)));
        }

        /// <summary>保存できなければ、家も編集も捨てずに一時停止へ残り、直ればそのまま保存して戻れる。</summary>
        [Test]
        public void SaveThatDoesNotFinish_NeverLeavesOrLosesTheHouse(
            [Values(Save, Overwrite)] string route, [Values("失敗", "例外", "読み込みの例外")] string how)
        {
            var leave = BeforeTitle(route, out var flow, out var store);
            var (builder, hash, before) = (flow.Builder!, flow.Builder!.StateHash(), store.Content);
            if (how == "失敗") { store.WriteFailure = "ディスクがいっぱいです"; }
            store.WriteThrows = how == "例外";
            store.ReadThrows = how == "読み込みの例外";
            if (how == "失敗")
            {
                leave();
                Assert.That((flow.SaveFailed, flow.NoticeIsWarning), Is.EqualTo((true, true)));
            }
            else if (how == "読み込みの例外" && route == Save)
            {
                // 自分のセーブと分かっているので、書く前には読まない。書けた後のタイトルの読み込みで起きる
                ThrowsInjected(store, leave);
                Assert.That((flow.Screen, flow.Builder, store.SuccessfulWrites), Is.EqualTo((FlowScreen.Title, (Builder?)null, 1)));
                return;
            }
            else
            {
                ThrowsInjected(store, leave);
            }

            Assert.That((flow.Screen, store.Content, flow.HasUnsaved), Is.EqualTo((FlowScreen.Paused, before, true)));
            Assert.That(flow.Builder, Is.SameAs(builder));
            Assert.That(builder.StateHash(), Is.EqualTo(hash));

            store.WriteFailure = null;
            store.WriteThrows = store.ReadThrows = false;
            Pick(flow, BuildFlow.PauseResume);
            Build(flow, 1);
            var built = HouseSaveCodec.Encode(builder);
            Pause(flow, BuildFlow.PauseSaveAndTitle);
            if (route == Overwrite) { Yes(flow); }
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Title, built)));
        }

        /// <summary>どの操作の途中で例外が起きても、家が要る画面には必ず家があり、同じ操作を続けられる。家が消えるのは決めた遷移のときだけ。</summary>
        [Test]
        public void RandomExceptionsNeverSeparateTheScreenFromTheHouse([Range(1, 40)] int seed)
        {
            var rng = new IntGeometry.SeededRandom(seed);
            var store = new ProbeStore(seed % 3 == 0 ? Broken : seed % 3 == 1 ? _a : null);
            var flow = NewFlow(store);
            var seen = new HashSet<FlowScreen>();
            for (var i = 0; i < 400; i++)
            {
                store.ReadThrows = rng.Next(4) == 0;
                store.WriteThrows = rng.Next(4) == 0;
                store.ReadFailure = rng.Next(8) == 0 ? Locked : null;
                var (screen, builder, asked) = (flow.Screen, flow.Builder, flow.HasUnsaved);
                var writes = store.SuccessfulWrites;
                var count = 1 + rng.Next(3);
                for (var k = 0; k < count; k++)
                {
                    flow.Enqueue(rng.Next(3) == 0 && flow.Screen != FlowScreen.Editing
                        ? Intent.Pick(PickTarget.Menu, rng.Next(4), flow.PickVersion)
                        : Intent.KeyPress((InputKey)new[] { (int)InputKey.Up, (int)InputKey.Down, (int)InputKey.Confirm, (int)InputKey.Back }[rng.Next(4)]));
                }

                try { flow.Advance(); }
                catch (NotSupportedException error) { Assert.That(error, Is.SameAs(store.LastInjected)); }

                seen.Add(flow.Screen);
                if (flow.Screen is FlowScreen.Editing or FlowScreen.Paused or FlowScreen.Result or FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm)
                {
                    Assert.That(flow.Builder, Is.Not.Null, $"{i}: {screen} → {flow.Screen}");
                }

                if (flow.Screen == FlowScreen.Title) { Assert.That(flow.Builder, Is.Null, $"{i}: {screen} → Title"); }
                if (builder != null && asked && flow.Builder == null)
                {
                    Assert.That(screen == FlowScreen.DiscardConfirm || store.SuccessfulWrites > writes, Is.True, $"{i}: {screen} で、確かめずに家を捨てた");
                }

                if (flow.Screen == FlowScreen.Editing && rng.Next(2) == 0)
                {
                    Build(flow, rng.Next(12), tolerant: true);
                }
            }

            Assert.That(seen.Count, Is.GreaterThanOrEqualTo(5));
        }

        private static void Build(BuildFlow flow, int row, bool tolerant = false)
        {
            if (!tolerant) { SaveSteps.Build(flow, row); }
            else { FlowTests.Gesture(flow, Command.PaintFloor(new IntGeometry.Vec2i(0, row), new IntGeometry.Vec2i(2, row), FloorKind.Tile)); }
        }
    }
}
