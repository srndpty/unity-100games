using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static DeductionFlow NewFlow() => new(
            new DeductionConfig(), new FlowSettings(), new MemorySaveStore());

        private static void Tap(DeductionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToMatchAndPause()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void AiVotingVariesWithSeedAndCanEjectAnotherImpostor()
        {
            var ejected = new HashSet<int>();
            var ejectedOtherImpostor = false;
            for (var seed = 0; seed < 32; seed++)
            {
                var a = RunAiVote(seed, out var target);
                var b = RunAiVote(seed, out var repeated);
                Assert.That(a.Session.Hash(), Is.EqualTo(b.Session.Hash()));
                Assert.That(target, Is.EqualTo(repeated));
                ejected.Add(target);
                ejectedOtherImpostor |= target > 0 && a.View.Finished && a.View.CrewWon;
            }

            Assert.That(ejected, Has.Some.GreaterThan(0));
            Assert.That(ejectedOtherImpostor, Is.True);
        }

        private static DeductionFlow RunAiVote(int seed, out int target)
        {
            var config = new DeductionConfig { MeetingTicks = 60, VotingTicks = 60 };
            var flow = new DeductionFlow(config, new FlowSettings(), new MemorySaveStore(), seed);
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Session.Apply(new PlayerAction(0, 100, ActionKind.Emergency, 0)), Is.True);
            for (var tick = 0; tick < config.MeetingTicks + 30; tick++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.View.VotesCast, Is.EqualTo(3));
            Assert.That(flow.Session.Apply(new PlayerAction(0, 101, ActionKind.Vote, -1)), Is.True);
            target = Array.FindIndex(flow.View.Players, player => !player.Alive);
            return flow;
        }

        [Test]
        public void AiVotesOnlyForLivingPlayers()
        {
            var flow = new DeductionFlow(new DeductionConfig
            {
                MeetingTicks = 60,
                KillCooldownTicks = 60,
            }, new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            var impostor = 0;
            while (!flow.Session.ViewFor(impostor).IAmImpostor)
            {
                impostor++;
            }

            var victim = impostor == 1 ? 2 : 1;
            var room = flow.Session.ViewFor(victim).Players[victim].Room;
            for (var i = 0; i < 30; i++)
            {
                flow.Session.Advance();
            }

            Assert.That(flow.Session.Apply(new PlayerAction(impostor, 100, ActionKind.Move, room)), Is.True);
            Assert.That(flow.Session.Apply(new PlayerAction(impostor, 101, ActionKind.Kill, victim)), Is.True);
            Assert.That(flow.Session.Apply(new PlayerAction(0, 102, ActionKind.Emergency, 0)), Is.True);
            for (var i = 0; i < 90; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.View.VotesCast, Is.EqualTo(2), "生存 AI の投票がすべて受理される");
        }

        [Test]
        public void ImpostorCanLandFirstKillAcrossSeeds()
        {
            var impostorSeeds = 0;
            for (var seed = 0; seed < 64; seed++)
            {
                var rules = new DeductionConfig();
                var flow = new DeductionFlow(rules, new FlowSettings(), new MemorySaveStore(), seed);
                flow.Start(0);
                Tap(flow, FlowKey.Confirm);
                if (!flow.View.IAmImpostor)
                {
                    continue;
                }

                impostorSeeds++;
                while (flow.Session.Tick < rules.KillCooldownTicks / 2 && !flow.View.Finished)
                {
                    flow.StepOneTick();
                }

                Assert.That(flow.View.Phase, Is.EqualTo(Phase.Action), $"シード {seed}");
                Assert.That(flow.View.KillCooldownLeft, Is.Zero, $"シード {seed}");
                var room = flow.View.Players[1].Room;
                Tap(flow, (FlowKey)((int)FlowKey.Button1 + room));
                Tap(flow, FlowKey.Kill);
                Assert.That(Array.Exists(flow.View.Players, player => player.HasBody), Is.True, $"シード {seed}");
            }

            Assert.That(impostorSeeds, Is.GreaterThanOrEqualTo(8));
        }

        [Test]
        public void FrameStallDropsActionsAndKeepsOrderedKeyState()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.Key(0.03, FlowKey.Button2, true, (int)FlowKey.Button2 + 1);
            flow.Key(0.40, FlowKey.Button2, false, (int)FlowKey.Button2 + 1);
            flow.Key(0.50, FlowKey.Button3, true, (int)FlowKey.Button3 + 1);
            flow.Key(0.60, FlowKey.Emergency, true);
            flow.Key(0.70, FlowKey.Emergency, false);
            flow.Advance(1.001);
            Assert.That(flow.Tick, Is.EqualTo(9));
            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(1).Within(0.000001));
            flow.Advance(1.001);
            Assert.That(flow.Tick, Is.EqualTo(9), "同じフレーム時刻を再度渡しても進めない");

            Tap(flow, FlowKey.Button4);
            Assert.That(flow.View.Players[0].Room, Is.EqualTo(3));
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Button3, true, (int)FlowKey.Button3 + 1);
            flow.StepOneTick();
            Assert.That(flow.View.Players[0].Room, Is.EqualTo(3), "飛ばした区間で押したキーは保持中");
            Assert.That(flow.View.Phase, Is.EqualTo(Phase.Action), "飛ばした緊急ボタンは発火しない");

            Tap(flow, FlowKey.Button2);
            Assert.That(flow.View.Players[0].Room, Is.EqualTo(1), "飛ばした区間の解放は有効");
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, FlowKey.Button3, false, (int)FlowKey.Button3 + 1);
            flow.StepOneTick();
            Tap(flow, FlowKey.Button3);
            Assert.That(flow.View.Players[0].Room, Is.EqualTo(2));
        }

        [Test]
        public void FrameStallDropsMenuClickButKeepsInputAtNewBoundary()
        {
            var flow = NewFlow();
            flow.Start(0);
            flow.MenuClick(0.5, flow.MenuVersion, 3);
            flow.MenuClick(1.0, flow.MenuVersion, 0);
            flow.Advance(1.001);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void FocusLossPauses()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }
    }

    public sealed class NetTests
    {
        [Test]
        public void ActionRoundTrip()
        {
            var matchId = Guid.NewGuid();
            var connectionId = Guid.NewGuid();
            var packet = PacketCodec.EncodeAction(
                new PlayerAction(1, 42, ActionKind.Vote, 3), matchId, connectionId);
            Assert.That(PacketCodec.TryDecodeAction(packet, out var action, out var match, out var connection), Is.True);
            Assert.That(match, Is.EqualTo(matchId));
            Assert.That(connection, Is.EqualTo(connectionId));
            Assert.That(action.Player, Is.EqualTo(1));
            Assert.That(action.Sequence, Is.EqualTo(42));
            Assert.That(action.Arg, Is.EqualTo(3));
        }

        [Test]
        public void ViewRoundTripKeepsRoleSecret()
        {
            var session = new DeductionSession(new DeductionConfig(), 2026);
            var crew = 0;
            while (session.ViewFor(crew).IAmImpostor)
            {
                crew++;
            }

            var packet = PacketCodec.EncodeView(session.ViewFor(crew), Guid.NewGuid(), 1, Guid.NewGuid(), default);
            var text = System.Text.Encoding.UTF8.GetString(packet);
            Assert.That(PacketCodec.TryDecodeView(packet, out var view, out _, out _, out _, out _), Is.True);
            Assert.That(view.IAmImpostor, Is.False);
            Assert.That(view.ImpostorId, Is.EqualTo(-1));
            Assert.That(text, Does.Not.Contain("impostor"));
        }

        [Test]
        public void RepeatedMeetingSpeechFitsInOneView()
        {
            var session = new DeductionSession(new DeductionConfig { TasksPerCrew = 6 }, 2026);
            session.Apply(new PlayerAction(0, 1, ActionKind.Emergency, 0));
            for (var seq = 2; seq < 2_000; seq++)
            {
                session.Apply(new PlayerAction(0, seq, ActionKind.Say, seq % 4));
            }

            var expected = session.ViewFor(1);
            var packet = PacketCodec.EncodeView(expected, Guid.NewGuid(), long.MaxValue, Guid.NewGuid(), default);
            Assert.That(PacketCodec.TryDecodeView(packet, out var view, out _, out var sequence, out _, out _), Is.True);
            Assert.That(sequence, Is.EqualTo(long.MaxValue));
            Assert.That(expected.Log.Count, Is.EqualTo(DeductionSession.MaxLogEntries));
            Assert.That(view.Log, Is.EqualTo(expected.Log));
            Assert.That(view.Log[view.Log.Count - 1], Is.EqualTo("P1「P4 が怪しい」"));

            expected.Log.Add(new string('会', 700));
            expected.Log.Add("最新");
            packet = PacketCodec.EncodeView(expected, Guid.NewGuid(), 1, Guid.NewGuid(), default);
            Assert.That(PacketCodec.TryDecodeView(packet, out view, out _, out _, out _, out _), Is.True);
            Assert.That(view.Log.Count, Is.EqualTo(1));
            Assert.That(view.Log[0], Is.EqualTo("最新"));
        }

        [Test]
        public void HostWaitsForGuestBeforeAdvancingOrApplyingInput()
        {
            var host = Start(MatchMode.Host);
            var before = host.Session.Hash();
            var time = host.TimeOf(host.Tick) + 0.001;
            host.Key(time, FlowKey.Button6, true);
            host.Key(time, FlowKey.Emergency, true);
            for (var i = 0; i < 4000; i++)
            {
                host.StepOneTick();
            }

            Assert.That(host.WaitingForGuest, Is.True);
            Assert.That(host.Session.Tick, Is.Zero);
            Assert.That(host.Session.Hash(), Is.EqualTo(before));
            Assert.That(host.TakeOutgoing(), Is.Empty);

            var guest = Start(MatchMode.Guest);
            Assert.That(host.ReceivePacket(guest.TakeOutgoing()[0]), Is.True);
            Assert.That(host.WaitingForGuest, Is.False);
            var firstView = host.TakeOutgoing()[0];
            Assert.That(guest.ReceivePacket(firstView), Is.True);
            Assert.That(guest.View.Phase, Is.EqualTo(Phase.Action));
            Assert.That(guest.View.Players[0].Room, Is.Zero);
            host.StepOneTick();
            Assert.That(host.Session.Tick, Is.EqualTo(1));
        }

        [Test]
        public void DroppedFinalViewsAreCountedOnceAfterRematches()
        {
            var host = Start(MatchMode.Host);
            var store = new MemorySaveStore();
            var guest = Start(MatchMode.Guest, store);
            var hello = guest.TakeOutgoing()[0];
            Assert.That(host.ReceivePacket(hello), Is.True);
            Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);

            byte[] delayedFinal = Array.Empty<byte>();
            for (var round = 0; round < 2; round++)
            {
                Assert.That(host.Session.Apply(new PlayerAction(0, 100, ActionKind.Emergency, 0)), Is.True);
                for (var tick = 0; tick < 60; tick++)
                {
                    host.Session.Advance();
                }

                FinishWithCrewWin(host);
                delayedFinal = host.TakeOutgoing()[0];
                Click(host, 0);
                Assert.That(host.WaitingForGuest, Is.False);
                Assert.That(host.Session.Tick, Is.EqualTo(1), "接続済みの再戦は操作した Tick で始まる");
                if (round == 0)
                {
                    host.TakeOutgoing();
                }
            }

            var rematch = host.TakeOutgoing()[0];
            Assert.That(guest.CrewWins, Is.Zero);
            Assert.That(guest.ReceivePacket(rematch), Is.True);
            Assert.That(guest.View.Phase, Is.EqualTo(Phase.Action));
            Assert.That(guest.CrewWins, Is.EqualTo(2));
            Assert.That(guest.ReceivePacket(delayedFinal), Is.False);
            Assert.That(guest.ReceivePacket(rematch), Is.False);
            Assert.That(host.ReceivePacket(hello), Is.True);
            Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);
            Assert.That(guest.CrewWins, Is.EqualTo(2));
            Assert.That(Start(MatchMode.Guest, store).CrewWins, Is.EqualTo(2));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RematchRejectsPreviousActionsAndResults(bool guestFirst)
        {
            var host = Start(MatchMode.Host);
            var store = new MemorySaveStore();
            var guest = Start(MatchMode.Guest, store);
            var hello = guest.TakeOutgoing()[0];
            Assert.That(host.ReceivePacket(hello), Is.True);
            var initial = host.TakeOutgoing()[0];
            Assert.That(guest.ReceivePacket(initial), Is.True);
            Assert.That(guest.WaitingForMatch, Is.False);
            Assert.That(PacketCodec.TryDecodeView(initial, out _, out var oldMatch, out _, out var connection, out _), Is.True);

            var emergency = PacketCodec.EncodeAction(new PlayerAction(1, 20, ActionKind.Emergency, 0), oldMatch, connection);
            Assert.That(host.ReceivePacket(emergency), Is.True);
            var meeting = host.TakeOutgoing()[0];
            for (var i = 0; i < 60; i++)
            {
                host.Session.Advance();
            }

            Assert.That(host.ReceivePacket(hello), Is.True);
            Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);
            Assert.That(guest.ReceivePacket(meeting), Is.False);
            Assert.That(guest.View.Phase, Is.EqualTo(Phase.Voting));

            FinishWithCrewWin(host);
            var result = host.TakeOutgoing()[0];
            Assert.That(guest.ReceivePacket(result), Is.True);
            Assert.That(guest.CrewWins, Is.EqualTo(1));
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            var saved = store.Content;

            if (guestFirst)
            {
                Click(guest, 0);
                Assert.That(host.ReceivePacket(guest.TakeOutgoing()[0]), Is.True);
                Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);
                Assert.That(guest.WaitingForMatch, Is.True);
                Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Play));
            }

            Click(host, 0);
            var fresh = host.TakeOutgoing()[0];
            Assert.That(guest.ReceivePacket(fresh), Is.True);
            Assert.That(guest.ReceivePacket(result), Is.False);
            Assert.That(host.ReceivePacket(emergency), Is.False);
            Assert.That(guest.WaitingForMatch, Is.False);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(guest.View.Phase, Is.EqualTo(Phase.Action));
            Assert.That(host.View.Phase, Is.EqualTo(Phase.Action));
            Assert.That(guest.CrewWins, Is.EqualTo(1));
            Assert.That(store.Content, Is.EqualTo(saved));
        }

        private static void FinishWithCrewWin(DeductionFlow host)
        {
            var impostor = 0;
            while (!host.Session.ViewFor(impostor).IAmImpostor)
            {
                impostor++;
            }

            for (var player = 0; player < 4; player++)
            {
                Assert.That(host.Session.Apply(new PlayerAction(player, 101, ActionKind.Vote, impostor)), Is.True);
            }

            host.StepOneTick();
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Result));
        }

        private static DeductionFlow Start(MatchMode mode, MemorySaveStore? store = null)
        {
            var flow = new DeductionFlow(
                new DeductionConfig { MeetingTicks = 60 }, new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            Click(flow, (int)mode);
            return flow;
        }

        private static void Click(DeductionFlow flow, int index)
        {
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, index);
            flow.StepOneTick();
        }

        [Test]
        public void ResultCanRetryAReadFailureWithoutMergingTwice()
        {
            var config = new DeductionConfig();
            var saved = SaveCodec.Encode(config, 8, 5);
            var store = new MemorySaveStore { Content = saved, ReadFailure = "読込失敗" };
            var flow = new DeductionFlow(config, new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.SaveFailed));
            Assert.That(flow.CurrentItems, Has.Member("保存を再試行"));
            Click(flow, 1);
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(saved));

            var expectedCrew = 8 + flow.CrewWins;
            var expectedImpostor = 5 + flow.ImpostorWins;
            store.ReadFailure = null;
            store.WriteFailure = "書込失敗";
            SaveSteps.Rest(flow);
            Click(flow, 1);
            Assert.That(flow.CurrentItems, Has.Member("保存を再試行"));
            Assert.That(store.Content, Is.EqualTo(saved));
            store.WriteFailure = null;
            SaveSteps.Rest(flow);
            Click(flow, 1);

            Assert.That(flow.CurrentItems, Has.No.Member("保存を再試行"));
            var reloaded = new DeductionFlow(config, new FlowSettings(), store);
            Assert.That(reloaded.CrewWins, Is.EqualTo(expectedCrew));
            Assert.That(reloaded.ImpostorWins, Is.EqualTo(expectedImpostor));
        }

        [Test]
        public void GarbageRejected()
        {
            Assert.That(
                PacketCodec.TryDecodeAction(new byte[] { 1, 2, 3 }, out _, out _, out _), Is.False);
            Assert.That(
                PacketCodec.TryDecodeView(System.Text.Encoding.UTF8.GetBytes("VIEW|x"), out _, out _, out _, out _, out _),
                Is.False);
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new DeductionConfig();
            var text = SaveCodec.Encode(config, 3, 2);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var crew, out var impostor, out _),
                Is.True);
            Assert.That(crew, Is.EqualTo(3));
            Assert.That(impostor, Is.EqualTo(2));
        }

        [Test]
        public void EveryTruncationRejected()
        {
            var config = new DeductionConfig();
            var text = SaveCodec.Encode(config, 3, 2);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(
                        text.Substring(0, length), config, out _, out _, out _),
                    Is.False,
                    $"長さ {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotFinishesMatch()
        {
            var flow = new DeductionFlow(
                new DeductionConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.CrewWins + flow.ImpostorWins, Is.EqualTo(1));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new DeductionConfig()), Is.Empty);
        }
    }
}
