using System;
using System.Linq;
using System.Reflection;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存の失敗・保留・例外。進行と通信は変えず、例外は伝え、成績は失わず二重に数えない。</summary>
    public sealed class StoreExceptionTests
    {
        /// <summary>
        /// どちらかの保存の結末が違っても、同じ入力と受け渡しなら、画面・Tick・ハッシュ・巻き戻しの回数・
        /// 送ったパケットの中身と順が 1 回ずつ一致する。
        /// </summary>
        [Test]
        public void SaveNeverChangesTheMatchOrThePackets(
            [Values("書けない", "読めない", "破損", "読む例外", "書く例外")] string kind, [Values("ホスト", "参加", "両方")] string who)
        {
            var expected = NetTrace.Of(Flow("成功", 2026, out _), Flow("成功", 7, out _), out var none);
            Assert.That(none, Is.Zero);
            var host = Flow(who == "参加" ? "成功" : kind, 2026, out var hostStore);
            var guest = Flow(who == "ホスト" ? "成功" : kind, 7, out var guestStore);
            Assert.That(NetTrace.Of(host, guest, out var errors), Is.EqualTo(expected));
            var players = who == "両方" ? 2 : 1;
            Assert.That(errors, Is.EqualTo(kind.EndsWith("例外", StringComparison.Ordinal) ? 3 * players : 0), "3 試合ぶんを、それぞれ 1 回ずつ保存する");
            foreach (var (flow, store, won) in new[] { (host, hostStore, (2, 1)), (guest, guestStore, (1, 2)) })
            {
                var failed = store.Memory.ReadFailure != null || store.Memory.WriteFailure != null || store.ReadThrows || store.WriteThrows ||
                    store.Content == SaveSteps.Broken;
                Assert.That(flow.HasUnsaved, Is.EqualTo(failed));
                var (wins, losses) = won;
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo(flow.IsProtected ? won : (7 + wins, 3 + losses)));
            }
        }

        private static RallyFlow Flow(string kind, int seed, out ProbeStore store)
        {
            store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (kind == "書けない") { store.Memory.WriteFailure = "書き込み不可"; }
            if (kind is "読めない" or "読む例外") { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store, seed);
            store.ReadThrows = kind == "読む例外";
            store.WriteThrows = kind == "書く例外";
            return flow;
        }

        /// <summary>保存を呼ぶ時には、画面・ゴール・送る最終パケットがもう決まっている。</summary>
        [Test]
        public void EverythingIsSettledBeforeSaving()
        {
            var (flow, peer, store) = Playing();
            var checkedOnce = false;
            flow.TakeEvents();
            store.BeforeWrite = () =>
            {
                checkedOnce = true;
                Assert.That((flow.Screen, flow.Won), Is.EqualTo((FlowScreen.Result, true)));
                Assert.That(flow.TakeEvents().Last(), Is.EqualTo(FlowEvent.Goal));
                Assert.That(PacketCodec.TryDecode(flow.TakeOutgoing().Single(), out var packet), Is.True);
                Assert.That(packet!.FinishTick, Is.EqualTo(flow.Session.State.FinishTick));
            };
            SaveSteps.Play(flow, peer, won: true);
            Assert.That(checkedOnce, Is.True);
        }

        /// <summary>例外は元の物がそのまま伝わる。まとめて進めたときも、残りの Tick を進めてから。</summary>
        [Test]
        public void ExceptionIsTheOriginalAndArrivesAfterEveryTick()
        {
            var (flow, _, store) = ReadyToFinish();
            store.WriteThrows = true;
            var tick = flow.Tick;
            var error = SaveSteps.Catch(() => flow.Advance(flow.TimeOf(tick + 5) + 0.001));
            Assert.That(error, Is.SameAs(store.LastInjected).And.Not.Null);
            Assert.That(error!.StackTrace!.Contains(nameof(ProbeStore.TryWrite), StringComparison.Ordinal), Is.True, error.StackTrace);
            Assert.That((flow.Tick, flow.Screen), Is.EqualTo((tick + 5, FlowScreen.Result)));
            Assert.That(SaveSteps.Catch(flow.StepOneTick), Is.Null, "一度だけ伝わる");
        }

        /// <summary>まとめて進めた間に 2 回失敗しても、残りを終えてから最初の 1 つを伝える。後の失敗の理由は画面に出る。</summary>
        [Test]
        public void FirstOfTwoErrorsIsKept()
        {
            var (flow, _, store) = ReadyToFinish();
            store.WriteThrows = true;
            Exception? first = null;
            store.BeforeWrite = () => store.BeforeWrite = () => first = store.LastInjected;
            var tick = flow.Tick;

            // 決着で画面と項目の版が 2 つ進んだ後の「保存を再試行」
            flow.MenuClick(flow.TimeOf(tick + 1) + 0.001, flow.MenuVersion + 2, 2);
            flow.Advance(flow.TimeOf(tick + 4) + 0.001, out var error);
            Assert.That(store.WriteCalls, Is.EqualTo(2));
            Assert.That(first, Is.Not.Null.And.Not.SameAs(store.LastInjected));
            Assert.That(error?.SourceException, Is.SameAs(first));
            Assert.That(SaveSteps.Has(flow.Notice, "書く 2"), Is.True, flow.Notice);
            Assert.That((flow.Tick, SaveSteps.Shown(flow)), Is.EqualTo((tick + 4, (1, 0))));
            flow.Advance(flow.TimeOf(tick + 5) + 0.001, out error);
            Assert.That(error, Is.Null);
        }

        /// <summary>保存より前に起きた、保存以外の例外は持ち越さず、その場で伝わる。直れば、その試合を保存できる。</summary>
        [Test]
        public void OtherErrorsAreNotTreatedAsSaveErrors()
        {
            var (flow, _, store) = ReadyToFinish();
            store.WriteThrows = true;
            var property = typeof(RallyFlow).GetProperty(nameof(RallyFlow.Session))!;
            var session = flow.Session;
            property.SetValue(flow, null);
            var tick = flow.Tick;
            Assert.That(() => flow.Advance(flow.TimeOf(tick + 1) + 0.001, out _), Throws.InstanceOf<NullReferenceException>());
            Assert.That((flow.Tick, store.WriteCalls), Is.EqualTo((tick, 0)));
            property.SetValue(flow, session);
            flow.Advance(flow.TimeOf(tick + 1) + 0.001, out var error);
            Assert.That(error?.SourceException, Is.SameAs(store.LastInjected).And.Not.Null);
        }

        /// <summary>
        /// 同じ <see cref="RallyFlow.Advance(double)"/> の中で、保存の例外の後に別の例外が起きた。
        /// 別の例外がその場で伝わり、保存の例外は次の呼び出しで 1 回だけ伝わる。
        /// </summary>
        [Test]
        public void SaveErrorSurvivesALaterUnrelatedError()
        {
            var (flow, _, store) = ReadyToFinish();
            var field = typeof(RallyFlow).GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var config = (PongConfig)field.GetValue(flow)!;
            var winScore = config.WinScore;
            store.WriteThrows = true;

            // 保存の後で設定を壊し、2 Tick 後の「再戦」（決着で画面と項目の版が 2 つ進む）で新しい試合を作れなくする
            store.BeforeWrite = () => config.WinScore = 0;
            var tick = flow.Tick;
            flow.MenuClick(flow.TimeOf(tick + 2) + 0.001, flow.MenuVersion + 2, 0);
            Assert.That(() => flow.Advance(flow.TimeOf(tick + 4) + 0.001, out _), Throws.InstanceOf<ArgumentException>());
            var saveError = store.LastInjected;
            Assert.That(saveError, Is.Not.Null.And.Not.InstanceOf<ArgumentException>());
            Assert.That((flow.Tick, store.WriteCalls), Is.EqualTo((tick + 2, 1)), "保存の後の Tick で止まった");

            config.WinScore = winScore;
            flow.Advance(flow.TimeOf(tick + 4) + 0.001, out var error);
            Assert.That(error?.SourceException, Is.SameAs(saveError));
            Assert.That((flow.Tick, store.WriteCalls, SaveSteps.Shown(flow)), Is.EqualTo((tick + 4, 1, (1, 0))));
            flow.Advance(flow.TimeOf(tick + 5) + 0.001, out error);
            Assert.That(error, Is.Null, "一度だけ伝わる");
        }

        /// <summary>読む・書く例外の後は受理済み。何度やり直しても 1 回だけ数え、失敗の出来事は操作ごとに 1 回。</summary>
        [Test]
        public void MatchIsCountedOnceAfterAnException([Values(true, false)] bool onRead, [Values(1, 3)] int repeats)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            if (onRead) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = onRead;
            store.WriteThrows = !onRead;
            flow.TakeEvents();
            Assert.That(SaveSteps.Win(flow, won: false), Is.Not.Null);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            for (var i = 0; i < repeats; i++)
            {
                Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
                Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
                Assert.That(SaveSteps.Has(flow.Notice, onRead ? "読む" : "書く"), Is.True, flow.Notice);
                Assert.That(flow.Outcome, Is.Null);
                Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, 3)));
            }

            store.ReadThrows = store.WriteThrows = false;
            SaveSteps.Win(flow, won: true);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(8, 4)));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(flow.Notice, Is.Null);
        }

        /// <summary>読み直しと確認の途中の例外でも、前の画面に戻り、やり直せて、書かない。</summary>
        [Test]
        public void ExceptionWhileRereadingKeepsTheRecord([Values(true, false)] bool remake)
        {
            var store = new ProbeStore(remake ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (!remake) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = true;
            if (remake) { SaveSteps.Choose(flow, SaveSteps.Remake); }
            Assert.That(
                SaveSteps.Catch(() => SaveSteps.Choose(flow, remake ? SaveSteps.RemakeYes : SaveSteps.Reread)), Is.Not.Null);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.Notice, Is.Not.Null);
            store.ReadThrows = false;
            store.Memory.Content = SaveSteps.Saved(7, 3);
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 3)));
            Assert.That(flow.Notice, Is.Null);
        }

        private static (RallyFlow Flow, RallyFlow Peer, ProbeStore Store) Playing()
        {
            var store = new ProbeStore();
            var (flow, peer) = (SaveSteps.NewFlow(store), SaveSteps.NewFlow(new ProbeStore()));
            SaveSteps.Begin(flow);
            SaveSteps.Begin(peer, MatchMode.Guest);
            return (flow, peer, store);
        }

        /// <summary>双方の最終状態がそろい、次の Tick で勝ちが決まる所まで進める。</summary>
        private static (RallyFlow Flow, RallyFlow Peer, ProbeStore Store) ReadyToFinish()
        {
            var (flow, peer, store) = Playing();
            for (var i = 0; i < 1200; i++)
            {
                SaveSteps.Steer(flow, true);
                SaveSteps.Steer(peer, false);
                peer.StepOneTick();
                var last = peer.TakeOutgoing();
                foreach (var packet in last) { SaveSteps.Deliver(packet, peer, flow); }
                PacketCodec.TryDecode(last[0], out var sent);
                if (sent!.FinishTick >= 0) { return (flow, peer, store); }
                flow.StepOneTick();
                SaveSteps.Exchange(flow, peer);
            }

            throw new InvalidOperationException("決着しない");
        }
    }
}
