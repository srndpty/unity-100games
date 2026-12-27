using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>既存のセーブと今の家の両方を守る（F06）：読めない・壊れた・消えた・現れたセーブの上書き、保存の失敗、破棄。</summary>
    public sealed class SaveProtectionTests
    {
        private static readonly string _a = HouseA();

        // ---- 既存のセーブの状態ごと ----

        [Test]
        public void MissingFromTheStart_SavesWithoutAsking()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Missing));
            Assert.That(flow.Notice, Is.Empty);
            StartNew(flow);
            Build(flow, 0);
            Save(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            AssertSameHouse(Read(store.Content), flow.Builder!);
            Build2AndSave(flow, store);
        }

        [Test]
        public void ValidFromTheStart_KeepsTheOldBehaviour([Values(true, false)] bool fromContinue)
        {
            var store = new MemorySaveStore { Content = _a };
            var flow = NewFlow(store);
            Assert.That(flow.CanContinue, Is.True);
            if (fromContinue)
            {
                Pick(flow, BuildFlow.TitleContinue);
                AssertSameHouse(flow.Builder!, Read(_a));
            }
            else
            {
                StartNew(flow);
            }

            Assert.That(store.Content, Is.EqualTo(_a), "始めただけでは書かない");
            Build(flow, 11);
            Build2AndSave(flow, store);
        }

        private static void Build2AndSave(BuildFlow flow, MemorySaveStore store)
        {
            if (flow.Screen == FlowScreen.Paused) { Key(flow, InputKey.Back); }
            Build(flow, 10);
            Save(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "確認を出さない");
            AssertSameHouse(Read(store.Content), flow.Builder!);
        }

        [Test]
        public void Unreadable_IsNeverWritten_AndPlayGoesOn([Values(BuildFlow.PauseSave, BuildFlow.PauseSaveAndTitle)] int row)
        {
            var memory = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var store = new ProbeStore(memory);
            var flow = NewFlow(store);
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.True);
            StartNew(flow);
            for (var i = 0; i < 3; i++)
            {
                Build(flow, i);
                var house = HouseSaveCodec.Encode(flow.Builder!);
                var rejects = flow.Cues.Reject;
                Pause(flow, row);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                Assert.That(flow.NoticeIsWarning && flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.True, flow.Notice);
                Assert.That((flow.SaveFailed, flow.Cues.Reject - rejects, flow.Cues.Save), Is.EqualTo((true, 1, 0)), "知らせは 1 回");
                Assert.That(HouseSaveCodec.Encode(flow.Builder!), Is.EqualTo(house));
                Key(flow, InputKey.Back);
            }

            Assert.That((store.WriteCalls, store.DeleteCalls, memory.Content), Is.EqualTo((0, 0, _a)));
        }

        [Test]
        public void Rejected_IsWrittenOnlyAfterAsking()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Rejected));
            StartNew(flow);
            Assert.That(store.Content, Is.EqualTo(Broken));
            Build(flow, 0);
            Save(flow);
            AssertAsking(flow);
            Assert.That(store.Content, Is.EqualTo(Broken));
            Yes(flow);
            Assert.That((flow.Screen, flow.Cues.Save, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, 1, false)));
            AssertSameHouse(Read(store.Content), flow.Builder!);
            Build2AndSave(flow, store);
        }

        [Test]
        public void Vanished_IsNotTreatedAsMissing_HoweverOftenItIsRead()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            store.Content = null;
            store.ReadFailure = null;
            for (var i = 0; i < 3; i++)
            {
                Pick(flow, BuildFlow.TitleHowTo);
                Key(flow, InputKey.Back);
                Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Vanished));
                Assert.That(flow.CanContinue, Is.False);
            }

            StartNew(flow);
            Build(flow, 0);
            for (var i = 0; i < 3; i++)
            {
                Save(flow);
                AssertAsking(flow);
                No(flow);
                Assert.That(store.Content, Is.Null);
            }

            Save(flow);
            Yes(flow);
            AssertSameHouse(Read(store.Content), flow.Builder!);
        }

        /// <summary>始めたときには無かったセーブが、最初の保存の前に現れた。</summary>
        [Test]
        public void SaveThatAppearsAfterStarting_IsNotOverwrittenWithoutAsking()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            store.Content = _a;
            Save(flow);
            AssertAsking(flow);
            Assert.That(flow.ConfirmMessage.Contains(Texts.House(Read(_a)), StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            Assert.That(flow.ConfirmMessage.Contains(Texts.House(flow.Builder!), StringComparison.Ordinal), Is.True);
            No(flow);
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        // ---- 最重要の操作列 ----

        [Test]
        public void RecoveredSaveAndCurrentHouseAreBothKept()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Build(flow, 1);
            var b = flow.Builder!;
            var first = HouseSaveCodec.Encode(b);
            store.ReadFailure = null;

            Save(flow);
            AssertAsking(flow);
            Assert.That(flow.Builder, Is.SameAs(b), "読み直しで今の家を置き換えない");
            No(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(store.Content, Is.EqualTo(_a));
            Assert.That(HouseSaveCodec.Encode(b), Is.EqualTo(first));
            AssertSameHouse(flow.Builder!, Read(first));

            Key(flow, InputKey.Back);
            Build(flow, 2);
            Save(flow);
            AssertAsking(flow);
            Assert.That(store.Content, Is.EqualTo(_a), "取り消した後も確かめる");
            Yes(flow);
            Assert.That(flow.Builder, Is.SameAs(b));
            Assert.That(b.House.Pieces.Count, Is.EqualTo(3));
            AssertSameHouse(Read(store.Content), b);

            var again = NewFlow(store);
            Pick(again, BuildFlow.TitleContinue);
            AssertSameHouse(again.Builder!, b);
        }

        /// <summary>候補を今の家に使い回さない：上書きの確認の後に編集しても、続きから始める家は変わらない。</summary>
        [Test]
        public void DiscardingTheCurrentHouse_LeavesTheRecoveredSaveToContinue()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            store.ReadFailure = null;
            Save(flow);
            No(flow);
            Pause(flow, BuildFlow.PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            Yes(flow);
            Assert.That((flow.Screen, flow.Builder), Is.EqualTo((FlowScreen.Title, (Builder?)null)));
            Assert.That((store.Content, store.Writes), Is.EqualTo((_a, 0)));

            Pick(flow, BuildFlow.TitleContinue);
            AssertSameHouse(flow.Builder!, Read(_a));
            Build(flow, 11);
            Save(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "続きから始めたセーブは、確かめずに書ける");
            AssertSameHouse(Read(store.Content), flow.Builder!);
        }

        /// <summary>復旧を見つける経路に依らず、別の家を始めたら確かめる（050 で直した経路）。</summary>
        [TestCase("操作説明")]
        [TestCase("依頼選び")]
        [TestCase("破棄")]
        public void RecoverySeenOnTheTitle_StillAsksBeforeOverwriting(string route)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            if (route == "破棄") { StartNew(flow); }
            store.ReadFailure = null;
            switch (route)
            {
                case "操作説明":
                    Pick(flow, BuildFlow.TitleHowTo);
                    Key(flow, InputKey.Back);
                    break;
                case "依頼選び":
                    Pick(flow, BuildFlow.TitleStart);
                    Key(flow, InputKey.Back);
                    break;
                default:
                    Pause(flow, BuildFlow.PauseTitle);
                    break;
            }

            Assert.That((flow.Screen, flow.CanContinue, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true, true)));
            Assert.That(flow.Notice.Contains(Texts.House(Read(_a)), StringComparison.Ordinal), Is.True, flow.Notice);
            Pick(flow, BuildFlow.TitleHowTo);
            Key(flow, InputKey.Back);
            StartNew(flow);
            Build(flow, 0);
            Save(flow);
            AssertAsking(flow);
            Key(flow, InputKey.Back);
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        [Test]
        public void ContinueRereadsAnUnreadableSave()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            for (var i = 1; i <= 2; i++)
            {
                Pick(flow, BuildFlow.TitleContinue);
                Assert.That((flow.Screen, flow.Cues.Reject), Is.EqualTo((FlowScreen.Title, i)));
                Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.True);
            }

            store.ReadFailure = null;
            Pick(flow, BuildFlow.TitleContinue);
            AssertSameHouse(flow.Builder!, Read(_a));
            Assert.That((flow.FoundSave, flow.HasUnsaved, store.Writes), Is.EqualTo((false, false, 0)));
        }

        /// <summary>タイトルで見つけた後、選ぶ前にまた変わったセーブを、案内したときの写しで始めない（参照モデルの照合で見つかった）。</summary>
        [TestCase(null)]
        [TestCase(Broken)]
        public void FoundSaveThatChangesAgain_IsReadAgainBeforeContinuing(string? now)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            store.ReadFailure = null;
            Pick(flow, BuildFlow.TitleHowTo);
            Key(flow, InputKey.Back);
            Assert.That(flow.FoundSave, Is.True);
            store.Content = now;
            Pick(flow, BuildFlow.TitleContinue);
            Assert.That((flow.Screen, flow.CanContinue), Is.EqualTo((FlowScreen.Title, false)));
        }

        /// <summary>「続きから」で読み直して、読めない理由がタイトルで見たときと変わっていたら、今の理由を案内する。</summary>
        [TestCase(Broken, ExistingSave.Rejected)]
        [TestCase(null, ExistingSave.Vanished)]
        public void FailedContinue_TellsTheCurrentReason(string? now, ExistingSave expected)
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.True);
            store.ReadFailure = null;
            store.Content = now;
            Pick(flow, BuildFlow.TitleContinue);
            Assert.That((flow.Screen, flow.Existing, flow.NoticeIsWarning), Is.EqualTo((FlowScreen.Title, expected, true)));
            Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.False);
            Assert.That(flow.Notice.Contains("新しい家を保存するとき", StringComparison.Ordinal), Is.True);
        }

        // ---- 確認の間の変化 ----

        [TestCase("壊れた", "読めた")]
        [TestCase("壊れた", "読めない")]
        [TestCase("壊れた", "消えた")]
        [TestCase("消えた", "読めた")]
        [TestCase("消えた", "読めない")]
        [TestCase("現れた", "読めない")]
        [TestCase("現れた", "壊れた")]
        [TestCase("現れた", "消えた")]
        public void ChangeDuringTheQuestion_IsNotOverwritten(string asked, string now)
        {
            var memory = new MemorySaveStore();
            var store = new ProbeStore(memory);
            if (asked != "現れた") { memory.Content = Broken; }
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            var house = HouseSaveCodec.Encode(flow.Builder!);
            void Set(string state)
            {
                memory.ReadFailure = state == "読めない" ? Locked : null;
                if (state is "読めた" or "現れた") { memory.Content = _a; }
                else if (state == "壊れた") { memory.Content = Broken; }
                else if (state == "消えた") { memory.Content = null; }
            }

            Set(asked);
            Pause(flow, BuildFlow.PauseSaveAndTitle);
            AssertAsking(flow);
            Set(now);
            var content = memory.Content;

            // 続けて押しても、戻った画面の同じ行にしか効かない（「はい」は確認の画面だけの行）
            var version = flow.PickVersion;
            FlowTests.Send(
                flow, Intent.Pick(PickTarget.Menu, BuildFlow.ConfirmYes, version), Intent.Pick(PickTarget.Menu, BuildFlow.ConfirmYes, version));
            Assert.That((flow.Screen, flow.NoticeIsWarning, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, true, true)));
            Assert.That((store.WriteCalls, memory.Content), Is.EqualTo((0, content)));
            Assert.That(HouseSaveCodec.Encode(flow.Builder!), Is.EqualTo(house));

            Pause(flow, BuildFlow.PauseSave);
            if (now == "読めない") { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused)); }
            else if (asked == "現れた" && now == "消えた") { Assert.That(memory.Content, Is.EqualTo(house), "上書きする相手がいない"); }
            else
            {
                AssertAsking(flow);
                Assert.That(memory.Content, Is.EqualTo(content));
                Yes(flow);
                Assert.That(memory.Content, Is.EqualTo(house));
            }
        }

        /// <summary>確認を開いたときのセーブと、決めるときのセーブ（null は無い、<see cref="Locked"/> は読めない）。</summary>
        private static IEnumerable<TestCaseData> Replacements()
        {
            var other = HouseSaveCodec.Encode(new Builder(HouseRules.Default, 2));
            var body = _a.Substring(0, _a.LastIndexOf("checksum=", StringComparison.Ordinal));
            var version = SaveLines.Sign(body.Replace("version=1\n", "version=2\n", StringComparison.Ordinal));
            var kind = SaveLines.Sign(body.Replace("kind=house\n", "kind=ship\n", StringComparison.Ordinal));
            var fingerprint = Array.Find(body.Split('\n'), line => line.StartsWith("fingerprint=", StringComparison.Ordinal))!;
            string Fingerprint(string value) => SaveLines.Sign(body.Replace(fingerprint, "fingerprint=" + value, StringComparison.Ordinal));
            var cases = new (string Name, string Asked, string? Now)[]
            {
                ("壊れた→別の壊れた（理由は同じ）", Broken, Broken2),
                ("版違い→種類違い", version, kind),
                ("版違い→指紋違い", version, Fingerprint("00000001")),
                ("指紋違い→別の指紋違い", Fingerprint("00000001"), Fingerprint("00000002")),
                ("壊れた→読める", Broken, _a),
                ("読める→別の読める", _a, other),
                ("読める→壊れた", _a, Broken),
                ("壊れた→読めない", Broken, Locked),
                ("壊れた→無い", Broken, null),
            };
            foreach (var c in cases)
            {
                foreach (var leave in new[] { false, true })
                {
                    yield return new TestCaseData(c.Asked, c.Now, leave).SetName($"ReplacedDuringTheQuestion({c.Name}, {(leave ? "保存してタイトルへ" : "保存する")})");
                }
            }
        }

        /// <summary>相手の状態か中身が変わっていたら、前の確認では書かない。やめても改めて確かめても、変わった後の相手を守る。</summary>
        [TestCaseSource(nameof(Replacements))]
        public void ReplacedDuringTheQuestion(string asked, string? now, bool leave)
        {
            var memory = new MemorySaveStore();
            var store = new ProbeStore(memory);
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            var builder = flow.Builder!;
            var house = HouseSaveCodec.Encode(builder);
            memory.Content = asked;
            var row = leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave;
            Pause(flow, row);
            AssertAsking(flow);

            var content = now == Locked ? asked : now;
            memory.Content = content;
            memory.ReadFailure = now == Locked ? Locked : null;
            void AssertKept(string when)
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, memory.Content), Is.EqualTo((0, 0, content)), when);
                Assert.That(flow.Builder, Is.SameAs(builder), when);
                Assert.That((HouseSaveCodec.Encode(builder), flow.HasUnsaved, flow.Cues.Save), Is.EqualTo((house, true, 0)), when);
            }

            Yes(flow);
            AssertKept("前の確認");
            Assert.That((flow.Screen, flow.MenuCursor, flow.SaveFailed, flow.Cues.Reject), Is.EqualTo((FlowScreen.Paused, row, true, 1)));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Is.EqualTo(now == Locked ? Texts.SaveBlocked(Locked) : Texts.SaveChanged(flow.Existing)));

            memory.ReadFailure = null;
            Pause(flow, row);
            AssertAsking(flow);
            No(flow);
            AssertKept("やめた");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));

            Pause(flow, row);
            AssertAsking(flow);
            Yes(flow);
            Assert.That((store.WriteCalls, memory.Content), Is.EqualTo((1, house)), "確かめ直せば書ける");
            Assert.That(flow.Screen, Is.EqualTo(leave ? FlowScreen.Title : FlowScreen.Paused));
        }

        [Test]
        public void TwoBrokenSavesCanHaveTheSameReason()
        {
            var first = NewFlow(new MemorySaveStore { Content = Broken });
            var second = NewFlow(new MemorySaveStore { Content = Broken2 });
            Assert.That((first.Existing, second.Existing), Is.EqualTo((ExistingSave.Rejected, ExistingSave.Rejected)));
            Assert.That(second.Notice, Is.EqualTo(first.Notice));
        }

        [Test]
        public void SameBrokenSave_IsOverwrittenByTheFirstYes([Values(true, false)] bool leave)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            var house = HouseSaveCodec.Encode(flow.Builder!);
            Pause(flow, leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave);
            store.Content = new string(Broken.ToCharArray());
            Yes(flow);
            Assert.That((store.Writes, store.Content), Is.EqualTo((1, house)));
            Assert.That(flow.Screen, Is.EqualTo(leave ? FlowScreen.Title : FlowScreen.Paused));
        }

        /// <summary>確かめたセーブと違う内容に入れ替わっていたら、どちらも読めても書かない。</summary>
        [Test]
        public void SaveReplacedDuringTheQuestion_IsNotOverwritten()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            store.Content = _a;
            Save(flow);
            AssertAsking(flow);
            var other = HouseSaveCodec.Encode(new Builder(HouseRules.Default, 2));
            store.Content = other;
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((FlowScreen.Paused, true, other)));
            Save(flow);
            Assert.That(flow.ConfirmMessage.Contains(Texts.House(Read(other)), StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void FailedOverwrite_AsksAgain([Values(true, false)] bool broken)
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            store.Content = broken ? Broken : _a;
            store.WriteFailure = "容量が足りません";
            for (var i = 1; i <= 3; i++)
            {
                Pause(flow, BuildFlow.PauseSaveAndTitle);
                AssertAsking(flow);
                Yes(flow);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                Assert.That(flow.Notice.Contains("容量が足りません", StringComparison.Ordinal), Is.True);
                Assert.That((flow.Cues.Reject, flow.Cues.Save, store.Writes), Is.EqualTo((i, 0, 0)));
                Assert.That(store.Content, Is.EqualTo(broken ? Broken : _a));
            }

            store.WriteFailure = null;
            Pause(flow, BuildFlow.PauseSaveAndTitle);
            AssertAsking(flow);
            var house = HouseSaveCodec.Encode(flow.Builder!);
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.Content, Is.EqualTo(house));
        }

        // ---- 保存の失敗と進行 ----

        [Test]
        public void HouseBuiltAfterFailuresIsInTheNextSave([Values(BuildFlow.PauseSave, BuildFlow.PauseSaveAndTitle)] int row)
        {
            var store = new MemorySaveStore { Content = _a };
            var flow = NewFlow(store);
            Pick(flow, BuildFlow.TitleContinue);
            store.WriteFailure = "書き込めません";
            for (var i = 0; i < 3; i++)
            {
                FlowTests.Gesture(flow, Command.PaintFloor(new Vec2i(0, i), new Vec2i(0, i), FloorKind.Tatami));
                var builder = flow.Builder;
                Pause(flow, row);
                Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((FlowScreen.Paused, true, true)));
                Assert.That(flow.Builder, Is.SameAs(builder));
                Assert.That(store.Content, Is.EqualTo(_a));
                Key(flow, InputKey.Back);
            }

            FlowTests.Gesture(flow, Command.PaintFloor(new Vec2i(0, 3), new Vec2i(0, 3), FloorKind.Tatami));
            var expected = flow.Builder!.Clone();
            store.WriteFailure = null;
            Pause(flow, row);
            Assert.That((flow.SaveFailed, flow.Cues.Save), Is.EqualTo((false, 1)));
            Assert.That(flow.NoticeIsWarning, Is.False, "古い失敗の案内が残らない");
            Assert.That(flow.Notice, Is.EqualTo(row == BuildFlow.PauseSave ? "保存しました" : ""));
            AssertSameHouse(Read(store.Content), expected);
            for (var y = 0; y < 4; y++) { Assert.That(Read(store.Content).House.FloorAt(new Vec2i(0, y)), Is.EqualTo(FloorKind.Tatami)); }
        }

        [Test]
        public void FailedSaveCanStillBeDiscarded()
        {
            var store = new MemorySaveStore { Content = _a, WriteFailure = "書き込めません" };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Pause(flow, BuildFlow.PauseSaveAndTitle);
            Pause(flow, BuildFlow.PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            Yes(flow);
            Assert.That((flow.Screen, flow.CanContinue, store.Content), Is.EqualTo((FlowScreen.Title, true, _a)));
        }

        // ---- 破棄 ----

        [Test]
        public void DiscardAsksOnlyWhenSomethingWouldBeLost()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Assert.That(flow.HasUnsaved, Is.False, "まだ何も建てていない");
            Build(flow, 0);
            Assert.That(flow.HasUnsaved, Is.True);
            for (var i = 0; i < 2; i++) { Key(flow, InputKey.Undo); }
            Assert.That(flow.HasUnsaved, Is.False, "始めた時点に戻した");
            Key(flow, InputKey.Redo);
            Save(flow);
            Assert.That(flow.HasUnsaved, Is.False);
            Key(flow, InputKey.Back);
            Send(flow, InputKey.ToolWall, InputKey.Rotate);
            Assert.That(flow.HasUnsaved, Is.False, "道具や向きはセーブに入らない");
            Pause(flow, BuildFlow.PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>セーブに入る全ての種類の変更が、未保存になる。</summary>
        [Test]
        public void EveryKindOfEditIsUnsaved()
        {
            var flow = NewFlow(new MemorySaveStore());
            StartNew(flow);
            var edits = new[]
            {
                Command.PaintFloor(new Vec2i(2, 2), new Vec2i(6, 6), FloorKind.Wood),
                Command.BuildWalls(new Vec2i(2, 2), new Vec2i(7, 2)),
                Command.PlaceDoor(Edge.Horizontal(4, 2)),
                Command.PlaceWindow(Edge.Horizontal(5, 2)),
                Command.PlaceFurniture(18, new Vec2i(3, 4), 0),
                Command.RemoveFurniture(1),
            };
            foreach (var edit in edits)
            {
                Assert.That(flow.HasUnsaved, Is.False);
                FlowTests.Gesture(flow, edit);
                Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.None));
                Assert.That(flow.HasUnsaved, Is.True, edit.ToString());
                Save(flow);
                Key(flow, InputKey.Back);
            }

            Key(flow, InputKey.Undo);
            Assert.That(flow.HasUnsaved, Is.True, "取り消しも変更");
        }

        [Test]
        public void CancelledDiscardLosesNothing([Values(FlowScreen.Paused, FlowScreen.Result)] FlowScreen from)
        {
            var store = new ProbeStore(new MemorySaveStore { Content = _a });
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            var builder = flow.Builder!;
            var hash = builder.StateHash();
            var row = from == FlowScreen.Paused ? BuildFlow.PauseTitle : BuildFlow.ResultTitle;
            Key(flow, from == FlowScreen.Paused ? InputKey.Back : InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(from));
            foreach (var cancel in new Action[] { () => No(flow), () => Key(flow, InputKey.Back), () => Key(flow, InputKey.Confirm) })
            {
                Pick(flow, row);
                Assert.That((flow.Screen, flow.MenuCursor), Is.EqualTo((FlowScreen.DiscardConfirm, BuildFlow.ConfirmCancel)));
                cancel();
                Assert.That((flow.Screen, flow.MenuCursor), Is.EqualTo((from, row)));
                Assert.That(flow.Builder, Is.SameAs(builder));
                Assert.That(builder.StateHash(), Is.EqualTo(hash), "取り消しの履歴も残る");
            }

            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
            Pick(flow, row);
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)), "捨てる許可で書かない・消さない");
        }

        /// <summary>破棄を許した後でも、上書きは改めて確かめる。</summary>
        [Test]
        public void DiscardIsNotPermissionToOverwrite()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            for (var i = 0; i < 2; i++)
            {
                StartNew(flow);
                Build(flow, 0);
                Pause(flow, BuildFlow.PauseTitle);
                Yes(flow);
                Assert.That(store.Content, Is.EqualTo(Broken));
            }

            StartNew(flow);
            Build(flow, 0);
            Save(flow);
            AssertAsking(flow);
        }

        /// <summary>合格した家はもう編集できないので、確かめずに終える（移行前と同じ）。</summary>
        [Test]
        public void PassedHouseLeavesWithoutAsking([Values(BuildFlow.ResultPrimary, BuildFlow.ResultTitle)] int row)
        {
            var flow = NewFlow(new MemorySaveStore());
            StartNew(flow);
            new Architect(Blueprints.For(flow.Rules, 0)).BuildAll(flow);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.LastEvaluation!.Passed, Is.True);
            Pick(flow, row);
            Assert.That(flow.Screen, Is.EqualTo(row == BuildFlow.ResultPrimary ? FlowScreen.Briefs : FlowScreen.Title));
        }

        // ---- 知らせ（音）の数 ----

        /// <summary>1 回の操作で数える知らせは、決定・保存・拒否のどれか 1 つだけ。</summary>
        [Test]
        public void EachOperationCountsOneCue()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            void Expect(string what, Action operation, int choose, int save = 0, int reject = 0)
            {
                var (c, s, r) = (flow.Cues.Choose, flow.Cues.Save, flow.Cues.Reject);
                operation();
                Assert.That((flow.Cues.Choose - c, flow.Cues.Save - s, flow.Cues.Reject - r), Is.EqualTo((choose, save, reject)), what);
            }

            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            Expect("一時停止から破棄の確認", () => Pick(flow, BuildFlow.PauseTitle), 1);
            Expect("破棄をやめる", () => No(flow), 1);
            Expect("上書きの確認", () => Pick(flow, BuildFlow.PauseSave), 1);
            Expect("上書きを Esc でやめる", () => Key(flow, InputKey.Back), 1);
            Pick(flow, BuildFlow.PauseSave);
            store.Content = Broken2;
            Expect("相手が変わった", () => Yes(flow), 0, reject: 1);
            Pick(flow, BuildFlow.PauseSave);
            store.WriteFailure = "容量が足りません";
            Expect("上書きに失敗", () => Yes(flow), 0, reject: 1);
            store.WriteFailure = null;
            Pick(flow, BuildFlow.PauseSave);
            Expect("上書きを確定", () => Yes(flow), 0, save: 1);
            Expect("確認なしの保存", () => Pick(flow, BuildFlow.PauseSave), 0, save: 1);
            Expect("未保存なしでタイトルへ", () => Pick(flow, BuildFlow.PauseTitle), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));

            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Expect("不合格の結果から破棄の確認", () => Pick(flow, BuildFlow.ResultTitle), 1);
            Expect("破棄を確定", () => Yes(flow), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));

            StartNew(flow);
            Key(flow, InputKey.Confirm);
            Expect("不合格の結果から未保存なしでタイトルへ", () => Pick(flow, BuildFlow.ResultTitle), 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        // ---- 入力 ----

        /// <summary>決定・クリックを続けて送っても、選び直さない限り「はい」に届かない。分けて届いても、同じフレームに積まれても同じ。</summary>
        [Test]
        public void RepeatedConfirmNeverPassesTheQuestion([Values(BuildFlow.PauseSave, BuildFlow.PauseSaveAndTitle, BuildFlow.PauseTitle)] int row, [Values(true, false)] bool sameFrame)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            for (var i = 0; i < row; i++) { Key(flow, InputKey.Down); }
            var builder = flow.Builder;
            var opened = 0;
            for (var i = 0; i < 20; i++)
            {
                if (sameFrame) { Send(flow, InputKey.Confirm, InputKey.Down, InputKey.Confirm); }
                else { Key(flow, InputKey.Confirm); }
                if (flow.Screen != FlowScreen.Paused) { opened++; }
                Assert.That(flow.Builder, Is.SameAs(builder));
                Assert.That(store.Content, Is.EqualTo(Broken));
                if (sameFrame && flow.Screen != FlowScreen.Paused)
                {
                    Assert.That(flow.MenuCursor, Is.EqualTo(BuildFlow.ConfirmCancel), "開く前に積まれた ↓ と決定は捨てる");
                    Key(flow, InputKey.Back);
                }
            }

            Assert.That(opened, Is.GreaterThan(5), "確認は開いている");
        }

        [Test]
        public void ClickFromBeforeTheQuestionIsDropped()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            var version = flow.PickVersion;
            var save = Intent.Pick(PickTarget.Menu, BuildFlow.PauseSave, version);
            var yes = Intent.Pick(PickTarget.Menu, BuildFlow.ConfirmYes, version);
            FlowTests.Send(flow, save, yes);
            AssertAsking(flow);
            FlowTests.Send(flow, yes);
            AssertAsking(flow);
            Assert.That(store.Content, Is.EqualTo(Broken));
        }

        [Test]
        public void FocusLossDuringTheQuestionChangesNothing()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Save(flow);
            Key(flow, InputKey.Down);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.OnFocusChanged(false, 1.0);
            flow.Advance();
            flow.OnFocusChanged(true, 2.0);
            flow.Advance();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(store.Content, Is.EqualTo(Broken));
        }

        private static void Send(BuildFlow flow, params InputKey[] keys)
        {
            foreach (var k in keys) { flow.Enqueue(Intent.KeyPress(k)); }
            flow.Advance();
        }

        /// <summary>上書きの確認が開いていて、既定が「やめる」。</summary>
        private static void AssertAsking(BuildFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(flow.MenuCursor, Is.EqualTo(BuildFlow.ConfirmCancel));
            Assert.That(flow.Notice, Is.Empty, "前の失敗の案内を残さない");
            Assert.That(flow.ConfirmMessage.Contains("失うもの", StringComparison.Ordinal) && flow.ConfirmMessage.Contains("保存するもの", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void LateHouseInput([Values(BuildFlow.PauseSave, BuildFlow.PauseSaveAndTitle, BuildFlow.PauseTitle)] int row,
            [Values(true, false)] bool oldDirection, [Values(true, false)] bool oldDecision,
            [Values(true, false)] bool split)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            for (var i = 0; i < row; i++) { Key(flow, InputKey.Down); }
            var hash = flow.Builder!.StateHash();
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, 10));
            flow.Advance();
            var question = row == BuildFlow.PauseTitle ? FlowScreen.DiscardConfirm : FlowScreen.OverwriteConfirm;
            Assert.That(flow.Screen, Is.EqualTo(question));
            flow.Enqueue(Intent.KeyPress(InputKey.Down, oldDirection ? 1 : 10));
            if (split) { flow.Advance(); }
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, oldDecision ? 1 : 10));
            flow.Advance();
            var approved = !oldDirection && !oldDecision;
            Assert.That(store.Writes, Is.EqualTo(approved && row != BuildFlow.PauseTitle ? 1 : 0));
            if (!approved)
            {
                Assert.That(flow.Screen, Is.EqualTo(oldDecision ? question : FlowScreen.Paused));
                if (oldDecision) { Assert.That(flow.MenuCursor, Is.EqualTo(oldDirection ? 0 : 1)); }
                Assert.That(flow.Builder!.StateHash(), Is.EqualTo(hash));
                Assert.That(flow.HasUnsaved, Is.True);
                Assert.That(store.Content, Is.EqualTo(Broken));
            }
            else if (row != BuildFlow.PauseSave)
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(flow.Builder, Is.Null);
            }
        }

        [Test]
        public void ReopenedHouseRejectsPreviousClick([Values(-1, 0, 1)] int offset,
            [Values(true, false)] bool staleVersion)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            Key(flow, InputKey.Down);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, 10));
            flow.Advance();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            var previous = flow.PickVersion;
            No(flow);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, 300));
            flow.Advance();
            flow.Enqueue(Intent.Pick(PickTarget.Menu, BuildFlow.ConfirmYes,
                staleVersion ? previous : flow.PickVersion, 300 + (offset * 0.0001)));
            flow.Advance();
            Assert.That(store.Writes, Is.EqualTo(staleVersion || offset < 0 ? 0 : 1));
        }

        [Test]
        public void LatePressBeforeHudOrFocus([Values(false, true)] bool restore)
        {
            var flow = NewFlow(new MemorySaveStore { Content = Broken });
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            Key(flow, InputKey.Down);
            void Tap(InputKey button, double time)
            {
                flow.Enqueue(Intent.KeyPress(button, time));
                flow.Advance();
            }

            Tap(InputKey.Confirm, 10);
            flow.MarkConfirmationDrawn(11);
            if (restore)
            {
                flow.OnFocusChanged(false, 11.1);
                flow.OnFocusChanged(true, 12);
                flow.OnFocusChanged(true, 13);
            }

            flow.MarkConfirmationDrawn(14);
            var boundary = restore ? 12 : 11;
            Tap(InputKey.Down, boundary - 0.001);
            Assert.That(flow.MenuCursor, Is.Zero);
            Tap(InputKey.Down, boundary);
            Assert.That(flow.MenuCursor, Is.EqualTo(1));
        }

        [Test]
        public void DuplicateRestoreKeepsClickBoundary([Values] bool discard, [Values(11.99, 12, 12.05, 12.25, 12.251, 13.05)] double at)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            Key(flow, InputKey.Back);
            var row = discard ? BuildFlow.PauseTitle : BuildFlow.PauseSave;
            for (var i = 0; i < row; i++) { Key(flow, InputKey.Down); }
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm, 10));
            flow.Advance();
            flow.OnFocusChanged(false, 11);
            flow.OnFocusChanged(true, 12);
            flow.OnFocusChanged(true, 13);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, BuildFlow.ConfirmYes, flow.PickVersion, at));
            flow.Advance();
            var accepted = at > 12.25;
            Assert.That(store.Writes, Is.EqualTo(accepted && !discard ? 1 : 0));
            if (!accepted)
            {
                Assert.That(flow.HasUnsaved, Is.True);
                Assert.That(store.Content, Is.EqualTo(Broken));
                Assert.That(flow.MenuCursor, Is.Zero);
            }
            else if (discard) { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title)); }
        }
    }
}
