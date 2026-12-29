using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static RallyFlow NewFlow(MemorySaveStore? store = null, PongConfig? config = null)
        {
            var flow = new RallyFlow(config ?? new PongConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(RallyFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void DeviceDirectionsDriveMatch([Values] bool useGuest)
        {
            var flow = NewFlow();
            var peer = NewFlow();
            SaveSteps.Begin(flow, useGuest ? MatchMode.Guest : MatchMode.Host);
            SaveSteps.Begin(peer, useGuest ? MatchMode.Host : MatchMode.Guest);
            for (var i = 0; i < 5; i++)
            {
                flow.StepOneTick();
                peer.StepOneTick();
                SaveSteps.Exchange(flow, peer);
                SaveSteps.Exchange(peer, flow);
            }

            void Change(FlowKey key, bool down, long device, int expected)
            {
                flow.Key(SaveSteps.Now(flow), key, down, key == FlowKey.Up ? 0 : 2, device);
                flow.StepOneTick();
                Assert.That(flow.Session.RecentLocalInputs(1)[0].Input, Is.EqualTo(expected));
            }

            Change(FlowKey.Up, true, 1, 1);
            Change(FlowKey.Up, true, 2, 1);
            Change(FlowKey.Down, true, 3, 0);
            Change(FlowKey.Up, false, 1, 0);
            Change(FlowKey.Down, false, 3, 1);
            Change(FlowKey.Up, false, 2, 0);
            Change(FlowKey.Up, true, 4, 1);
            flow.FocusLost();
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session.RecentLocalInputs(1)[0].Input, Is.Zero);
        }

        // 接続別の押下世代と次の絶対リピート時刻だけからタイトルのカーソルを予測する。
        [TestCase(7)]
        [TestCase(2026)]
        [TestCase(96)]
        public void DeviceCursorModel(int seed)
        {
            var random = new System.Random(seed);
            var flow = NewFlow();
            var count = flow.CurrentItems.Length;
            var settings = new FlowSettings();
            var generations = new int[3, 4];
            var devices = new long[] { 1, 2, 3 };
            var epoch = 1;
            var cursor = 0;
            var direction = 0;
            var next = long.MaxValue;
            for (var step = 0; step < 2000; step++)
            {
                var board = random.Next(3);
                var slot = random.Next(4);
                var op = random.Next(24);
                var time = SaveSteps.Now(flow);
                void Send(int index, bool down)
                {
                    var delta = index < 2 ? -1 : 1;
                    flow.Key(time, delta < 0 ? FlowKey.Up : FlowKey.Down, down, index, devices[board]);
                    if (!down) { generations[board, index] = 0; }
                    else if (generations[board, index] == 0)
                    {
                        generations[board, index] = epoch;
                        direction = delta;
                        cursor = (cursor + count + delta) % count;
                        next = flow.Tick + settings.RepeatDelayTicks;
                    }
                }

                if (op == 0)
                {
                    flow.MenuClick(time, flow.MenuVersion, 3);
                    flow.StepOneTick();
                    Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
                    Tap(flow, FlowKey.Back);
                    epoch++;
                    cursor = direction = 0;
                }
                else if (op == 1)
                {
                    while (direction != 0 && next <= flow.Tick + settings.MaxTicksPerFrame)
                    {
                        cursor = (cursor + count + direction) % count;
                        next += settings.RepeatIntervalTicks;
                    }

                    flow.Advance(flow.TimeOf(flow.Tick + 12) + 0.001);
                    direction = 0;
                }
                else
                {
                    if (op == 2)
                    {
                        for (var i = 0; i < 4; i++) { Send(i, false); }
                        devices[board] += 3;
                    }
                    else if (op < 14) { Send(slot, op < 9); }

                    flow.StepOneTick();
                    var active = false;
                    var first = direction < 0 ? 0 : 2;
                    for (var i = 0; i < 3; i++)
                    {
                        active |= generations[i, first] == epoch || generations[i, first + 1] == epoch;
                    }

                    if (!active) { direction = 0; }
                    if (direction != 0 && flow.Tick == next)
                    {
                        cursor = (cursor + count + direction) % count;
                        next += settings.RepeatIntervalTicks;
                    }
                }

                Assert.That(flow.Cursor, Is.EqualTo(cursor), $"step {step}");
            }
        }

        [Test]
        public void TitleToVirtualMatchAndPause()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Mode, Is.EqualTo(MatchMode.Virtual));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Session.CurrentTick;
            flow.StepOneTick();
            Assert.That(flow.Session.CurrentTick, Is.EqualTo(tick), "一時停止中は進まない");
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void HostWaitsForGuestAndBothConfirmTheSameResult()
        {
            var config = new PongConfig { WinScore = 1 };
            var host = NewFlow(config: config);
            var guest = NewFlow(config: config);
            Tap(host, FlowKey.Down);
            Tap(host, FlowKey.Confirm);
            for (var i = 0; i < 300; i++)
            {
                host.StepOneTick();
            }

            Assert.That(host.Session.CurrentTick, Is.Zero);
            Tap(guest, FlowKey.Down);
            Tap(guest, FlowKey.Down);
            Tap(guest, FlowKey.Confirm);

            host.FocusLost();
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(host, FlowKey.Back);
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Paused));
            guest.Key(guest.TimeOf(guest.Tick), FlowKey.Down, true);

            for (var i = 0; i < 3600 &&
                (host.Screen != FlowScreen.Result || guest.Screen != FlowScreen.Result); i++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                Exchange(host, guest);
                Exchange(guest, host);
                if (i == 30)
                {
                    Assert.That(host.Session.CurrentTick, Is.Positive);
                    Tap(host, FlowKey.Back);
                    host.Key(host.TimeOf(host.Tick), FlowKey.Up, true);
                }
            }

            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(host.Won, Is.EqualTo(!guest.Won));
            Assert.That(host.Session.State.Winner, Is.EqualTo(guest.Session.State.Winner));
            Assert.That(host.HashComparisons, Is.Positive);
            Assert.That(guest.HashComparisons, Is.Positive);
            Assert.That(host.HashMismatch || guest.HashMismatch, Is.False);
        }

        private static void Exchange(RallyFlow from, RallyFlow to)
        {
            foreach (var packet in from.TakeOutgoing())
            {
                to.ReceivePacket(packet, out var reply);
                if (reply != null)
                {
                    from.ReceivePacket(reply, out _);
                }
            }
        }

        [TestCase(15, false)]
        [TestCase(16, true)]
        [TestCase(17, true)]
        public void BurstLossUsesOnlyTheProductionPacketWindow(int dropped, bool fails)
        {
            var store = new MemorySaveStore();
            var host = NewFlow(store);
            var guest = NewFlow();
            Select(host, (int)MatchMode.Host);
            Select(guest, (int)MatchMode.Guest);
            for (var i = 0; i < 250; i++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                Exchange(host, guest);
                if (i >= 60 && i < 60 + dropped)
                {
                    guest.TakeOutgoing();
                }
                else
                {
                    Exchange(guest, host);
                }
            }

            Assert.That(host.Screen, Is.EqualTo(fails ? FlowScreen.SyncFailed : FlowScreen.Play));
            Assert.That(store.Writes, Is.Zero);
            if (fails)
            {
                Assert.That(host.MatchNotice, Does.Contain("未着"));
            }
            else
            {
                Assert.That(host.Session.ConfirmedStateTick, Is.EqualTo(host.Session.CurrentTick));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HashMismatchCannotSaveAResult(bool finalHash)
        {
            var config = new PongConfig { WinScore = 1 };
            var store = new MemorySaveStore();
            var host = NewFlow(store, config);
            var guest = NewFlow(config: config);
            Select(host, (int)MatchMode.Host);
            Select(guest, (int)MatchMode.Guest);
            HoldApart(host, guest);
            for (var i = 0; i < 3600 && host.Screen == FlowScreen.Play; i++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                Exchange(host, guest);
                foreach (var data in guest.TakeOutgoing())
                {
                    Assert.That(PacketCodec.TryDecode(data, out var packet), Is.True);
                    if (finalHash && packet!.FinishTick >= 0)
                    {
                        packet.FinishHash ^= 1;
                    }
                    else if (!finalHash && packet!.HashTick >= 0)
                    {
                        packet.Hash ^= 1;
                    }

                    host.ReceivePacket(PacketCodec.Encode(packet!), out var reply);
                    if (reply != null)
                    {
                        guest.ReceivePacket(reply, out _);
                    }
                }
            }

            Assert.That(host.HashMismatch, Is.True);
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            Assert.That(host.Wins + host.Losses, Is.Zero);
            Assert.That(store.Writes, Is.Zero);
        }

        [Test]
        public void DisconnectWhileWaitingForFinalHashEndsWithoutSaving()
        {
            var config = new PongConfig { WinScore = 1 };
            var store = new MemorySaveStore();
            var host = NewFlow(store, config);
            var guest = NewFlow(config: config);
            Select(host, (int)MatchMode.Host);
            Select(guest, (int)MatchMode.Guest);
            HoldApart(host, guest);
            var cut = false;
            for (var i = 0; i < 3600 && host.Screen == FlowScreen.Play; i++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                foreach (var data in host.TakeOutgoing())
                {
                    Assert.That(PacketCodec.TryDecode(data, out var packet), Is.True);
                    cut |= packet!.FinishTick >= 0;
                    if (!cut)
                    {
                        guest.ReceivePacket(data, out _);
                    }
                }

                foreach (var data in guest.TakeOutgoing())
                {
                    Assert.That(PacketCodec.TryDecode(data, out var packet), Is.True);
                    if (!cut)
                    {
                        packet!.FinishTick = -1;
                        host.ReceivePacket(PacketCodec.Encode(packet), out var reply);
                        if (reply != null)
                        {
                            guest.ReceivePacket(reply, out _);
                        }
                    }
                }
            }

            Assert.That(cut, Is.True);
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            Assert.That(host.MatchNotice, Does.Contain("タイムアウト"));
            Assert.That(store.Writes, Is.Zero);
        }

        [Test]
        public void ThreeMatchesAndEitherPeerRestartRejectOldPackets()
        {
            var config = new PongConfig { WinScore = 1 };
            var host = NewFlow(config: config);
            var guest = NewFlow(config: config);
            Select(host, (int)MatchMode.Host);
            Select(guest, (int)MatchMode.Guest);
            byte[]? firstInput = null;
            long firstSession = 0;
            for (var match = 0; match < 3; match++)
            {
                if (match == 1)
                {
                    host = NewFlow(config: config);
                    Select(host, (int)MatchMode.Host);
                    Select(guest, 0);
                }
                else if (match == 2)
                {
                    Select(host, 0);
                    for (var i = 0; i < 30; i++)
                    {
                        host.StepOneTick();
                    }

                    Assert.That(host.Session.CurrentTick, Is.Zero);
                    guest = NewFlow(config: config);
                    Select(guest, (int)MatchMode.Guest);
                    Assert.That(guest.ReceivePacket(firstInput!, out _), Is.False);
                }

                HoldApart(host, guest);
                for (var i = 0; i < 3600 &&
                    (host.Screen != FlowScreen.Result || guest.Screen != FlowScreen.Result); i++)
                {
                    host.StepOneTick();
                    guest.StepOneTick();
                    if (match == 2)
                    {
                        Assert.That(guest.ReceivePacket(firstInput!, out _), Is.False);
                    }

                    foreach (var data in host.TakeOutgoing())
                    {
                        if (match == 0 && firstInput == null)
                        {
                            firstInput = data;
                            firstSession = host.NetworkSessionId;
                        }

                        guest.ReceivePacket(data, out _);
                    }

                    Exchange(guest, host);
                }

                Assert.That(host.Screen, Is.EqualTo(FlowScreen.Result), $"試合 {match}");
                Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result), $"試合 {match}");
                Assert.That(guest.NetworkSessionId, Is.EqualTo(host.NetworkSessionId));
                if (match > 0)
                {
                    Assert.That(host.NetworkSessionId, Is.Not.EqualTo(firstSession));
                }
            }
        }

        [Test]
        public void TransportFailureBoundsPendingPacketsAndAllowsRetry()
        {
            var flow = NewFlow();
            Select(flow, (int)MatchMode.Guest);
            for (var i = 0; i < 100; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.TakeOutgoing().Count, Is.EqualTo(1));
            flow.FailTransport("ポートを開けません");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            Assert.That(flow.MatchNotice, Does.Contain("ポート"));
            Assert.That(flow.TakeOutgoing(), Is.Empty);
            Select(flow, 0);
            Assert.That(flow.TakeOutgoing().Count, Is.EqualTo(1));
        }

        private static void Select(RallyFlow flow, int choice)
        {
            flow.MenuClick(flow.TimeOf(flow.Tick), flow.MenuVersion, choice);
            flow.StepOneTick();
        }

        private static void HoldApart(RallyFlow host, RallyFlow guest)
        {
            host.Key(host.TimeOf(host.Tick), FlowKey.Up, true);
            guest.Key(guest.TimeOf(guest.Tick), FlowKey.Down, true);
        }

        [Test]
        public void InputInSkippedIntervalDoesNotFireLater()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Up, true);
            for (var i = 0; i < 5; i++)
            {
                flow.StepOneTick();
            }

            flow.Key(0.5, FlowKey.Up, false);
            flow.Key(0.5, FlowKey.Back, true);
            flow.Key(0.6, FlowKey.Back, false);
            flow.Advance(1);
            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(1).Within(0.000001));
            var tick = flow.Tick;
            flow.Advance(1);
            Assert.That(flow.Tick, Is.EqualTo(tick));
            flow.Advance(1.1);
            var height = flow.Session.State.LeftY;
            flow.Advance(1.16);
            Assert.That(flow.Session.State.LeftY, Is.EqualTo(height));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HeldMovementSurvivesSkippedTime(bool pressedInSkippedInterval)
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            var pressedAt = pressedInSkippedInterval ? 0.5 : flow.TimeOf(flow.Tick);
            flow.Key(pressedAt, FlowKey.Up, true);
            flow.Advance(1);
            var height = flow.Session.State.LeftY;
            flow.Advance(1.1);
            Assert.That(flow.Session.State.LeftY, Is.GreaterThan(height));
        }

        [TestCase("locked")]
        [TestCase("broken")]
        [TestCase("fingerprint")]
        public void UnreadableSaveIsReportedAndProtected(string problem)
        {
            var config = new PongConfig();
            var storedConfig = problem == "fingerprint" ? new PongConfig { WinScore = 2 } : config;
            var content = problem == "broken" ? "broken data" :
                SaveCodec.Encode(storedConfig, 4, 2, new LinkSettings());
            var store = new MemorySaveStore { Content = content };
            if (problem == "locked")
            {
                store.ReadFailure = "ロック中";
            }

            var flow = NewFlow(store, config);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("読み込めません"));
            if (problem == "locked")
            {
                Assert.That(flow.Notice, Does.Contain("ロック中"));
            }

            store.ReadFailure = null;
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            if (problem == "locked")
            {
                // 読めるようになっていれば、起動し直さなくても元の成績に足して保存する
                Assert.That(flow.Notice, Is.Null);
                Assert.That(store.Writes, Is.EqualTo(1));
                Assert.That(SaveCodec.TryDecode(store.Content, config, out var wins, out var losses, out _, out _), Is.True);
                Assert.That((wins, losses), Is.EqualTo(flow.Won ? (5, 2) : (4, 3)));
                return;
            }

            Assert.That(flow.Notice, Does.Contain("保護しています"));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(content));
            Select(flow, 1);
            Assert.That(flow.Notice, Does.Contain("読み込めません"));
        }

        [Test]
        public void ResultAtTheSaveLimitCanBeReloadedForBothPeers()
        {
            const int limit = 1_000_000;
            var config = new PongConfig { WinScore = 1 };
            var saved = SaveCodec.Encode(config, limit, limit, new LinkSettings());
            var hostStore = new MemorySaveStore { Content = saved };
            var guestStore = new MemorySaveStore { Content = saved };
            var host = NewFlow(hostStore, config);
            var guest = NewFlow(guestStore, config);
            Select(host, (int)MatchMode.Host);
            Select(guest, (int)MatchMode.Guest);
            HoldApart(host, guest);
            for (var i = 0; i < 3600 &&
                (host.Screen != FlowScreen.Result || guest.Screen != FlowScreen.Result); i++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                Exchange(host, guest);
                Exchange(guest, host);
            }

            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(host.Won, Is.Not.EqualTo(guest.Won));
            foreach (var store in new[] { hostStore, guestStore })
            {
                Assert.That(store.Writes, Is.EqualTo(1));
                var reloaded = NewFlow(store, config);
                Assert.That(reloaded.Wins, Is.EqualTo(limit));
                Assert.That(reloaded.Losses, Is.EqualTo(limit));
            }
        }

        [Test]
        public void ResultSurvivesFailedSaveAndReplayClearsHeldInput()
        {
            var store = new MemorySaveStore { WriteFailure = "書き込み失敗" };
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Notice, Does.Contain("書き込み失敗"));
            Assert.That(store.Content, Is.Null);
            Assert.That(flow.Wins + flow.Losses, Is.EqualTo(1));

            store.WriteFailure = null;
            Assert.That(flow.CurrentItems, Has.Member("保存を再試行"));
            flow.MenuClick(flow.TimeOf(flow.Tick), flow.MenuVersion, 2);
            flow.StepOneTick();
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.CurrentItems, Has.No.Member("保存を再試行"));
            var reloaded = NewFlow(store);
            Assert.That(reloaded.Wins, Is.EqualTo(flow.Wins));
            Assert.That(reloaded.Losses, Is.EqualTo(flow.Losses));

            // 保存の操作の直後の決定は、連打とみなして捨てる
            for (var i = 0; i < RallyFlow.GuardTicks; i++)
            {
                flow.StepOneTick();
            }

            var time = flow.TimeOf(flow.Tick);
            flow.Key(time, FlowKey.Up, true, 100);
            flow.MenuClick(time, flow.MenuVersion, 0);
            flow.Key(time, FlowKey.Down, true, 101);
            for (var i = 0; i < 10; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session.State.LeftY, Is.EqualTo(PongMatch.FieldHeight / 2));
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }
    }

    public sealed class NetTests
    {
        [Test]
        public void PacketRoundTrip()
        {
            var packet = new InputPacket { Seed = 42, HashTick = 90, Hash = 0xDEADBEEF };
            packet.Inputs.Add((10, 1));
            packet.Inputs.Add((11, -1));
            packet.Inputs.Add((12, 0));
            Assert.That(PacketCodec.TryDecode(PacketCodec.Encode(packet), out var decoded), Is.True);
            Assert.That(decoded!.Seed, Is.EqualTo(42));
            Assert.That(decoded.Hash, Is.EqualTo(0xDEADBEEF));
            Assert.That(decoded.Inputs.Count, Is.EqualTo(3));
            Assert.That(decoded.Inputs[1].Input, Is.EqualTo(-1));
        }

        [Test]
        public void CodecRejectsExcessEntriesAndTrailingBytes()
        {
            var packet = new InputPacket();
            for (var i = 0; i < PacketCodec.InputLimit + 1; i++)
            {
                packet.Inputs.Add((i, 0));
            }

            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(packet));
            var bytes = PacketCodec.Encode(new InputPacket());
            System.Array.Resize(ref bytes, bytes.Length + 1);
            Assert.That(PacketCodec.TryDecode(bytes, out _), Is.False);
        }

        [Test]
        public void GarbagePacketIsRejected()
        {
            Assert.That(PacketCodec.TryDecode(new byte[] { 1, 2, 3 }, out _), Is.False);
            Assert.That(PacketCodec.TryDecode(null, out _), Is.False);
        }

        [Test]
        public void SimulatedLinkDelaysAndDrops()
        {
            var link = new SimulatedLink(
                new LinkSettings { DelayTicks = 5, JitterTicks = 0, LossPermille = 0, ReorderPermille = 0 },
                1);
            link.Send(0, new InputPacket());
            Assert.That(link.Poll(4), Is.Empty);
            Assert.That(link.Poll(5).Count, Is.EqualTo(1));

            var lossy = new SimulatedLink(
                new LinkSettings { DelayTicks = 0, JitterTicks = 0, LossPermille = 1000, ReorderPermille = 0 },
                1);
            lossy.Send(0, new InputPacket());
            Assert.That(lossy.Poll(100), Is.Empty);
            Assert.That(lossy.Dropped, Is.EqualTo(1));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new PongConfig();
            var link = new LinkSettings { DelayTicks = 9, LossPermille = 250 };
            var text = SaveCodec.Encode(config, 3, 2, link);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var wins, out var losses, out var loaded, out var reason),
                Is.True, reason);
            Assert.That(wins, Is.EqualTo(3));
            Assert.That(losses, Is.EqualTo(2));
            Assert.That(loaded!.DelayTicks, Is.EqualTo(9));
            Assert.That(loaded.LossPermille, Is.EqualTo(250));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new PongConfig();
            var text = SaveCodec.Encode(config, 0, 0, new LinkSettings());
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _, out _, out _),
                    Is.False, $"length {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotFinishesVirtualMatch()
        {
            var flow = new RallyFlow(new PongConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(flow.HashComparisons, Is.Positive);
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Session.RollbackCount, Is.GreaterThan(0), "疑似回線で巻き戻しが起きる");
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new PongConfig()), Is.Empty);
        }
    }
}
