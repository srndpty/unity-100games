using System;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>読めない記録のつくりなおし（F09）。正常な記録を消す機能ではない。</summary>
    public sealed class RemakeTests
    {
        private const string Broken = "壊れた成績";

        [Test]
        public void RejectedRecordIsRemadeFromUnsavedClears()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            SaveSteps.Clear(flow);
            Assert.That(store.Content, Is.EqualTo(Broken));
            Open(flow);
            Assert.That(flow.RemakeBody, Does.Contain("失われるもの"));
            Assert.That(flow.RemakeBody, Does.Contain("まだ保存していないクリア 2回"));
            flow.TakeEvents();
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(2));
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
            Assert.That(flow.Notice, Is.Null);

            SaveSteps.Choose(flow, "もどる");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.ShowsSaveItems, Is.False);
        }

        /// <summary>設定が変わって指紋が合わない記録も、未保存がなければ 0 回の記録になる。</summary>
        [Test]
        public void TitleRemakesARecordOfOtherRules()
        {
            var original = SaveCodec.Encode(new CoopConfig { DisconnectTicks = 60 }, 12);
            var store = new MemorySaveStore { Content = original };
            var flow = SaveSteps.NewFlow(store);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Retry), "未保存がなければ再試行は出さない");
            Open(flow);
            Assert.That(store.Content, Is.EqualTo(original));
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.Zero);
        }

        [Test]
        public void VanishedRecordCanBeRemade()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            store.ReadFailure = null;
            store.Content = null;
            SaveSteps.Clear(flow);
            Assert.That(store.Content, Is.Null, "消えた記録は、確かめるまで書かない");
            Assert.That(flow.Notice, Does.Contain("見つからなくなりました"));
            Assert.That(flow.Notice!.Contains("保護しています", StringComparison.Ordinal), Is.False);
            Open(flow);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(1));
        }

        [Test]
        public void UnreadableRecordCannotBeRemade()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9), ReadFailure = "ロック中" };
            var flow = SaveSteps.NewFlow(store);
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.TitleItems.Append("記録を読みなおす")));
            SaveSteps.Clear(flow);
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, flow.CurrentItems.Length);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void HealthyRecordOffersNoRemake()
        {
            var store = new MemorySaveStore { Content = SaveSteps.Saved(9) };
            var flow = SaveSteps.NewFlow(store);
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.TitleItems));
            SaveSteps.Clear(flow);
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.ResultItems));
            store.WriteFailure = "書き込み不可";
            SaveSteps.Clear(flow);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), "書けないだけなら、つくりなおさせない");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelKeepsTheFileAndTheUnsavedClear(bool byEscape)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Open(flow);
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo("やめる"), "既定");
            SaveSteps.Tap(flow, byEscape ? FlowKey.Back : FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(SaveSteps.Remake));
            Assert.That(store.Content, Is.EqualTo(Broken));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(flow.Clears, Is.EqualTo(1));
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
        }

        [Test]
        public void RecordRecoveredDuringTheQuestionIsMerged()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Open(flow);
            store.Content = SaveSteps.Saved(9);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(10));
            Assert.That(flow.RemakeBody, Does.Contain("通算クリア 10回"));
        }

        [Test]
        public void ReadFailureDuringTheQuestionBlocksTheRemake()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Open(flow);
            flow.TakeEvents();
            store.ReadFailure = "ロック中";
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(store.Content, Is.EqualTo(Broken));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            Assert.That(flow.Notice, Does.Contain("ロック中"));
            SaveSteps.Choose(flow, "もどる");
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
        }

        /// <summary>失敗したら、前の確認は残らない。次の再試行も、もう一度の決定も書かない。</summary>
        [Test]
        public void FailedRemakeNeedsAnotherConfirmation()
        {
            var store = new MemorySaveStore { Content = Broken, WriteFailure = "書き込み不可" };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            Open(flow);
            flow.TakeEvents();
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            Assert.That(flow.Notice, Does.Contain("書き込み不可"));
            store.WriteFailure = null;
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(store.Content, Is.EqualTo(Broken));

            SaveSteps.Choose(flow, "もどる");
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(Broken), "再試行は前の確認を使わない");
            Assert.That(flow.Notice!.Contains("書き込み不可", StringComparison.Ordinal), Is.False);

            Open(flow);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(SaveSteps.Stored(store), Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HeldOrMashedConfirmNeverPassesTheQuestion(bool hold)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Remake);
            for (var i = 0; i < 61; i++)
            {
                if (hold)
                {
                    flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
                    flow.StepOneTick();
                }
                else
                {
                    SaveSteps.Tap(flow, FlowKey.Confirm);
                }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(store.Content, Is.EqualTo(Broken));
        }

        /// <summary>同じフレームに積まれたクリックは、確認が出る前に押したもの。</summary>
        [Test]
        public void ClicksQueuedBeforeTheQuestionAreDropped()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            var time = SaveSteps.Now(flow);
            flow.MenuClick(time, flow.MenuVersion, SaveSteps.IndexOf(flow, SaveSteps.Remake));
            flow.MenuClick(time + 0.001, flow.MenuVersion, 1);
            flow.MenuClick(time + 0.002, flow.MenuVersion, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(store.Content, Is.EqualTo(Broken));
        }

        /// <summary>結果が出る前に押した「やめる」は、結果の「もどる」に効かない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ClickQueuedBeforeTheRemakeResultIsDropped(bool writeFails)
        {
            var store = new MemorySaveStore { Content = Broken, WriteFailure = writeFails ? "書き込み不可" : null };
            var flow = SaveSteps.NewFlow(store);
            Open(flow);
            flow.TakeEvents();
            var time = SaveSteps.Now(flow);
            flow.MenuClick(time, flow.MenuVersion, 1);
            flow.MenuClick(time + 0.001, flow.MenuVersion, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.IsDone(1), Is.True);
            Assert.That(SaveSteps.SaveEvents(flow), Has.Count.EqualTo(1));
        }

        [Test]
        public void MashingAfterTheRemakeStaysOnTheDoneItem()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = SaveSteps.NewFlow(store);
            Open(flow);
            SaveSteps.MoveTo(flow, "つくりなおす");
            for (var i = 0; i < 10; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.IsDone(flow.Cursor), Is.True);
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        /// <summary>ホストの結果画面から確認を開いても、参加側への応答を続ける。</summary>
        [TestCase(MatchMode.Host, true)]
        [TestCase(MatchMode.VirtualLibrarian, false)]
        public void QuestionFromTheResultKeepsTheConnection(MatchMode mode, bool usesUdp)
        {
            var config = new CoopConfig { TimeLimitTicks = 60 };
            var store = new MemorySaveStore { Content = Broken };
            var flow = new CoopFlow(config, new FlowSettings(), store);
            flow.Start(0);
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, (int)mode);
            flow.StepOneTick();
            if (mode == MatchMode.Host)
            {
                var guest = new CoopFlow(config, new FlowSettings(), new MemorySaveStore());
                guest.Start(0);
                guest.MenuClick(SaveSteps.Now(guest), guest.MenuVersion, (int)MatchMode.Guest);
                for (var i = 0; i < 300 && flow.Screen == FlowScreen.Play; i++)
                {
                    guest.StepOneTick();
                    foreach (var packet in guest.TakeOutgoing())
                    {
                        if (flow.ReceivePacket(packet, out var reply) && reply != null) { guest.ReceivePacket(reply, out _); }
                    }

                    flow.StepOneTick();
                }
            }
            else
            {
                for (var i = 0; i < 100; i++) { flow.StepOneTick(); }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.UsesUdp, Is.EqualTo(usesUdp));
            var attempt = flow.NetworkAttempt;
            Open(flow);
            Assert.That(flow.UsesUdp, Is.EqualTo(usesUdp));
            SaveSteps.Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.NetworkAttempt, Is.EqualTo(attempt));
        }

        private static void Open(CoopFlow flow)
        {
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
        }
    }

    /// <summary>作品側の共通契約（test-matrix の T9・T16・T18）と失敗理由の表示。</summary>
    public sealed class SaveContractTests
    {
        /// <summary>
        /// 失敗・復旧・破損・消失・つくりなおし・画面の行き来を混ぜ、素朴に数えた回数と毎回照合する。
        /// 期待値はファイルの中身と「書けていないクリアの数」だけから作る。
        /// </summary>
        [Test]
        public void RandomOperationsNeverLoseOrDoubleCountClears()
        {
            var clears = 0;
            var remakes = 0;
            var merges = 0;
            var rereads = 0;
            for (var seed = 1; seed <= 60; seed++)
            {
                var random = new Xorshift((uint)seed);
                var stored = random.Next(20);
                var store = new MemorySaveStore { Content = SaveSteps.Saved(stored) };
                var start = random.Next(3);
                if (start == 0) { store.ReadFailure = "ロック中"; }
                if (start == 1) { store.Content = "壊れた成績"; }
                var flow = SaveSteps.NewFlow(store);
                var known = start == 2;
                var unsaved = 0;
                for (var step = 0; step < 25; step++)
                {
                    var before = store.Content;
                    switch (random.Next(8))
                    {
                        case 0:
                        case 1:
                            SaveSteps.Clear(flow);
                            unsaved++;
                            clears++;
                            Expect(store, before, true);
                            break;
                        case 2:
                            store.ReadFailure = random.Next(2) == 0 ? "ロック中" : null;
                            break;
                        case 3:
                            store.WriteFailure = random.Next(2) == 0 ? "書き込み不可" : null;
                            break;
                        case 4 when !known:
                            store.Content = random.Next(3) switch { 0 => null, 1 => "壊れた成績", _ => SaveSteps.Saved(stored) };
                            break;
                        case 5 when flow.CurrentItems.Contains(SaveSteps.Retry):
                            SaveSteps.Choose(flow, SaveSteps.Retry);
                            Expect(store, before, true);
                            break;
                        case 5 when flow.CurrentItems.Contains("記録を読みなおす"):
                            var writes = store.Writes;
                            SaveSteps.Choose(flow, "記録を読みなおす");
                            Assert.That(store.Content, Is.EqualTo(before), $"シード {seed}：読みなおしでは書かない");
                            Assert.That(store.Writes, Is.EqualTo(writes), $"シード {seed}：読みなおしでは書かない");
                            known = store.ReadFailure == null && before != null &&
                                SaveCodec.TryDecode(before, new CoopConfig(), out _, out _);
                            if (known) { merges++; }
                            rereads++;
                            break;
                        case 6 when flow.CurrentItems.Contains(SaveSteps.Remake):
                            SaveSteps.Choose(flow, SaveSteps.Remake);
                            if (random.Next(2) == 0) { SaveSteps.Choose(flow, "つくりなおす"); Expect(store, before, false); }
                            SaveSteps.Tap(flow, FlowKey.Back);
                            break;
                        case 7:
                            if (flow.Screen == FlowScreen.Result) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
                            SaveSteps.Choose(flow, Texts.TitleItems[0]);
                            SaveSteps.Tap(flow, FlowKey.Back);
                            SaveSteps.Choose(flow, SaveSteps.ToTitle);
                            break;
                    }

                    var where = $"シード {seed}・{step} 手目";
                    Assert.That(flow.Clears, Is.EqualTo((known ? stored : 0) + unsaved), where);
                    Assert.That(flow.CurrentItems.Contains(SaveSteps.Retry), Is.EqualTo(unsaved > 0), where);
                    Assert.That((flow.Notice ?? "").Contains("未保存", StringComparison.Ordinal), Is.EqualTo(unsaved > 0), where);
                    if (known) { Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), where); }
                    else { Assert.That(flow.ShowsSaveItems, Is.True, where + "：読めない間は、必ず復旧の操作がある"); }
                }

                // 保存を試した後のファイルを、書けるはずだったかで決める
                void Expect(MemorySaveStore target, string? before, bool keepsBroken)
                {
                    var readable = target.ReadFailure == null;
                    var valid = before != null && SaveCodec.TryDecode(before, new CoopConfig(), out _, out _);
                    var wasKnown = known;
                    if (!known && readable && valid) { known = true; }
                    var mayWrite = known || (!keepsBroken && readable);
                    if (!mayWrite || target.WriteFailure != null)
                    {
                        Assert.That(target.Content, Is.EqualTo(before), $"シード {seed}：書かない");
                        return;
                    }

                    if (!known) { stored = 0; remakes++; }
                    else if (!wasKnown) { merges++; }
                    known = true;
                    stored += unsaved;
                    unsaved = 0;
                    Assert.That(SaveSteps.Stored(target), Is.EqualTo(stored), $"シード {seed}");
                }
            }

            TestContext.Out.WriteLine($"クリア {clears}・つくりなおし {remakes}・復旧後の合算 {merges}・読みなおし {rereads}");
            Assert.That(clears, Is.GreaterThan(200));
            Assert.That(remakes, Is.GreaterThan(5), "つくりなおしを通っている");
            Assert.That(merges, Is.GreaterThan(5), "復旧後の合算を通っている");
            Assert.That(rereads, Is.GreaterThan(5), "読みなおしを通っている");
        }

        [Test]
        public void MergeIsASaturatingSum()
        {
            var values = new[] { 0, 1, 2, SaveCodec.MaxClears - 1, SaveCodec.MaxClears, int.MaxValue };
            Assert.That(SaveCodec.Merge(9, 1), Is.EqualTo(10));
            Assert.That(SaveCodec.Merge(int.MaxValue, int.MaxValue), Is.EqualTo(SaveCodec.MaxClears));
            foreach (var a in values)
            {
                if (a <= SaveCodec.MaxClears) { Assert.That(SaveCodec.Merge(0, a), Is.EqualTo(a), "空が単位元"); }
                foreach (var b in values)
                {
                    Assert.That(SaveCodec.Merge(a, b), Is.EqualTo(SaveCodec.Merge(b, a)));
                    foreach (var c in values)
                    {
                        Assert.That(
                            SaveCodec.Merge(SaveCodec.Merge(a, b), c), Is.EqualTo(SaveCodec.Merge(a, SaveCodec.Merge(b, c))));
                    }
                }
            }
        }

        [Test]
        public void LongReasonKeepsBothEndsAndStaysShort()
        {
            var reason = "始まり\n" + new string('あ', 5000) + "\r\n終わり";
            var store = new MemorySaveStore { Content = "壊れた成績", WriteFailure = reason };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, "つくりなおす");
            Assert.That(flow.Notice, Does.Contain("始まり"));
            Assert.That(flow.Notice, Does.Contain("終わり"));
            Assert.That(flow.Notice!.Length, Is.LessThan(400));
            Assert.That(flow.Notice.Split('\n'), Has.Length.EqualTo(3));
        }

        /// <summary>テストの操作列だけに使う乱数（.NET と Mono で同じ列にする）。</summary>
        private sealed class Xorshift
        {
            private uint _state;

            public Xorshift(uint seed) => _state = seed * 2654435761u;

            public int Next(int count)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)((_state >> 8) % (uint)count);
            }
        }
    }
}
