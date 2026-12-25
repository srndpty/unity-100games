using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存と通信のテストで使う操作。項目は番号でなく名前で選ぶ。</summary>
    internal static class SaveSteps
    {
        public const string Retry = "保存を再試行";
        public const string Reread = "記録を読みなおす";
        public const string Remake = "読めない記録をつくりなおす";
        public const string RemakeYes = "つくりなおす";
        public const string Cancel = "やめる";
        public const string ToTitle = "タイトルへ";
        public const string Rematch = "再戦";
        public const string Broken = "壊れた記録";

        /// <summary>1 点で終わり、球が速い規則。保存の指紋にも入る。</summary>
        public static PongConfig Rules => new() { WinScore = 1, BallSpeed = 1024, PaddleSpeed = 1024 };

        /// <summary>既定値とは全ての項目が違う回線の設定。</summary>
        public static readonly (int Delay, int Jitter, int Loss, int Reorder) Tuned = (9, 1, 40, 250);

        public static readonly (int Delay, int Jitter, int Loss, int Reorder) Default = (6, 3, 100, 100);

        public static RallyFlow NewFlow(ISaveStore store, int seed = 2026)
        {
            var flow = new RallyFlow(Rules, new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        /// <summary>設定の付いた記録。何も言わなければ <see cref="Tuned"/>。</summary>
        public static string Saved(int wins, int losses, (int Delay, int Jitter, int Loss, int Reorder)? link = null)
        {
            var (delay, jitter, loss, reorder) = link ?? Tuned;
            return SaveCodec.Encode(Rules, wins, losses, new LinkSettings
            {
                DelayTicks = delay,
                JitterTicks = jitter,
                LossPermille = loss,
                ReorderPermille = reorder,
            });
        }

        public static (int Wins, int Losses) Stored(string? content)
        {
            Assert.That(SaveCodec.TryDecode(content, Rules, out var wins, out var losses, out _, out var reason), Is.True, reason);
            return (wins, losses);
        }

        /// <summary>画面に出る通算。</summary>
        public static (int Wins, int Losses) Shown(RallyFlow flow) => (flow.Wins, flow.Losses);

        /// <summary>次の対戦に使う回線の設定。</summary>
        public static (int Delay, int Jitter, int Loss, int Reorder) Link(RallyFlow flow) =>
            (flow.Link.DelayTicks, flow.Link.JitterTicks, flow.Link.LossPermille, flow.Link.ReorderPermille);

        /// <summary>タイトルからその方式で始める。結果か同期失敗の画面なら「再戦」。</summary>
        public static void Begin(RallyFlow flow, MatchMode mode = MatchMode.Host)
        {
            Rest(flow);
            MoveTo(flow, flow.CurrentItems[flow.Screen == FlowScreen.Title ? (int)mode : 0]);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>待ち受けて相手と 1 試合し、指定の勝敗にする。途中で出た例外を返す。</summary>
        public static Exception? Win(RallyFlow flow, bool won)
        {
            Begin(flow);
            var peer = NewFlow(new MemorySaveStore());
            Begin(peer, MatchMode.Guest);
            return Play(flow, peer, won);
        }

        /// <summary>始まっている試合を、入力と受け渡しだけで決着させる。相手の画面は決着の前のこともある。</summary>
        public static Exception? Play(RallyFlow flow, RallyFlow peer, bool won)
        {
            Exception? thrown = null;
            for (var i = 0; i < 1200 && flow.Screen != FlowScreen.Result; i++)
            {
                Steer(flow, won);
                Steer(peer, !won);
                thrown = Catch(flow.StepOneTick) ?? thrown;
                Catch(peer.StepOneTick);
                Exchange(flow, peer);
                Exchange(peer, flow);
            }

            Assert.That((flow.Screen, flow.Won), Is.EqualTo((FlowScreen.Result, won)));
            Steer(flow, won);
            Steer(peer, !won);
            return thrown;
        }

        /// <summary>遊んでいる途中なら一時停止して、「タイトルへ」を選べる画面にする。</summary>
        public static string ToTitleFromPlay(RallyFlow flow)
        {
            if (flow.Screen == FlowScreen.Play) { Tap(flow, FlowKey.Back); }
            return ToTitle;
        }

        /// <summary>たまった分を届ける。接続要求への応答も返す。</summary>
        public static void Exchange(RallyFlow from, RallyFlow to)
        {
            foreach (var packet in from.TakeOutgoing()) { Deliver(packet, from, to); }
        }

        public static void Deliver(byte[] packet, RallyFlow from, RallyFlow to)
        {
            to.ReceivePacket(packet, out var reply);
            if (reply != null) { from.ReceivePacket(reply, out _); }
        }

        /// <summary>勝つ側は球を追い、負ける側は球の着く所から逃げる。遊んでいなければ手を離す。</summary>
        public static void Steer(RallyFlow flow, bool track)
        {
            var direction = 0;
            if (flow.Screen == FlowScreen.Play)
            {
                var state = flow.Session.State;
                var left = flow.Session.LocalPlayer == 0;
                var me = left ? state.LeftY : state.RightY;
                var target = PongMatch.FieldHeight / 2;
                if (track) { target = state.BallY; }
                else if (state.BallVx != 0 && left == state.BallVx < 0)
                {
                    target = Arrival(state, left) > PongMatch.FieldHeight / 2 ? 0 : PongMatch.FieldHeight;
                }

                direction = target > me + Rules.PaddleSpeed ? 1 : target < me - Rules.PaddleSpeed ? -1 : 0;
            }

            flow.Key(Now(flow), FlowKey.Up, direction > 0, 50);
            flow.Key(Now(flow), FlowKey.Down, direction < 0, 51);
        }

        private static int Arrival(PongState state, bool left)
        {
            var y = state.BallY;
            var speed = state.BallVy;
            for (var x = state.BallX; left ? x > PongMatch.PaddleX : x < PongMatch.FieldWidth - PongMatch.PaddleX; x += state.BallVx)
            {
                y += speed;
                if (y is < 0 or > PongMatch.FieldHeight) { speed = -speed; }
            }

            return y;
        }

        public static Exception? Catch(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (NotSupportedException error)
            {
                return error;
            }
        }

        public static void Tap(RallyFlow flow, FlowKey key)
        {
            var time = Now(flow);
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        public static double Now(RallyFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        public static void MoveTo(RallyFlow flow, string label)
        {
            var index = Array.IndexOf(flow.CurrentItems, label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{label}」がない：{string.Join("／", flow.CurrentItems)}");
            for (var i = 0; flow.Cursor != index; i++)
            {
                Assert.That(i, Is.LessThan(10), "カーソルが届かない");
                Tap(flow, FlowKey.Down);
            }
        }

        /// <summary>手を休めてから、キーで項目を選んで決定する。</summary>
        public static void Choose(RallyFlow flow, string label)
        {
            Rest(flow);
            MoveTo(flow, label);
            Tap(flow, FlowKey.Confirm);
        }

        /// <summary>連打とみなされない長さだけ待つ。</summary>
        public static void Rest(RallyFlow flow)
        {
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        public static FlowEvent[] SaveEvents(RallyFlow flow) =>
            flow.TakeEvents().Where(e => e is FlowEvent.Saved or FlowEvent.SaveFailed).ToArray();

        public static bool Has(string? text, string part) => text != null && text.Contains(part, StringComparison.Ordinal);
    }

    /// <summary>
    /// 両側を同じ入力・同じ遅れと欠け方で進め、保存以外の全てを 1 回ずつ並べる。
    /// 保存の結末が違っても同じになることと、移行前のコードの値と同じことを確かめる。
    /// </summary>
    internal static class NetTrace
    {
        public static string[] Of(RallyFlow host, RallyFlow guest, out int errors)
        {
            var lines = new List<string>();
            var ids = new List<long> { 0 };
            var wires = new List<(int At, byte[] Data, bool ToGuest)>();
            var old = new List<byte[]>();
            var failed = 0;
            void Do(Action action)
            {
                if (SaveSteps.Catch(action) != null) { failed++; }
            }

            static void Tap(RallyFlow flow, FlowKey key)
            {
                var time = SaveSteps.Now(flow);
                flow.Key(time, key, true, (int)key + 1);
                flow.Key(time, key, false, (int)key + 1);
            }

            for (var step = 0; step < 900; step++)
            {
                if (step == 1) { Tap(host, FlowKey.Down); }
                if (step is 5 or 300 or 604) { Tap(host, FlowKey.Confirm); }
                if (step is 1 or 3) { Tap(guest, FlowKey.Down); }
                if (step is 9 or 304 or 600) { Tap(guest, FlowKey.Confirm); }
                if (step == 330) { Tap(guest, FlowKey.Back); }
                if (step == 335) { Tap(guest, FlowKey.Confirm); }
                var hostWins = step is < 300 or >= 600;
                SaveSteps.Steer(host, hostWins);
                SaveSteps.Steer(guest, !hostWins);
                Do(() => host.Advance((step + 1) * 0.0173));
                Do(() => guest.Advance((step + 1) * 0.0173));

                // 3〜5 回ぶん遅れ、7 回に 1 回欠け、順も入れ替わる
                var (down, up) = (host.TakeOutgoing(), guest.TakeOutgoing());
                foreach (var packet in down) { if (step % 7 != 3) { wires.Add((step + 3 + (step % 5 == 0 ? 2 : 0), packet, true)); } }
                foreach (var packet in up) { if (step % 7 != 5) { wires.Add((step + 4 - (step % 6 == 0 ? 1 : 0), packet, false)); } }
                if (step is 60 or 250) { old.AddRange(down); old.AddRange(up); }
                foreach (var wire in wires.Where(wire => wire.At <= step).ToArray())
                {
                    wires.Remove(wire);
                    Do(() => SaveSteps.Deliver(wire.Data, wire.ToGuest ? host : guest, wire.ToGuest ? guest : host));
                }

                // 前の試合のパケットが遅れて届く
                if (step is 290 or 400 or 700)
                {
                    foreach (var packet in old) { Do(() => host.ReceivePacket(packet, out _)); Do(() => guest.ReceivePacket(packet, out _)); }
                }

                lines.Add($"{step} H[{State(host)}] G[{State(guest)}] ↓{Name(down, ids)} ↑{Name(up, ids)}");
            }

            errors = failed;
            return lines.ToArray();
        }

        public static string State(RallyFlow flow)
        {
            var events = flow.TakeEvents().Where(e => e is not (FlowEvent.Saved or FlowEvent.SaveFailed));
            var session = flow.Session;
            return $"{flow.Tick} {flow.Screen} {flow.Cursor} {flow.Mode} {flow.UsesUdp} {flow.NetworkAttempt} " +
                $"{session.CurrentTick} {session.Hash()} {session.ConfirmedStateTick} {session.RollbackCount} {session.MaxRollbackTicks} " +
                $"{session.PredictionMisses} {flow.HashComparisons} {flow.HashMismatch} {string.Join(",", events)}";
        }

        /// <summary>毎回変わる試合・接続の番号は、出てきた順の番号に替える。</summary>
        private static string Name(List<byte[]> packets, List<long> ids)
        {
            string Id(long id)
            {
                if (!ids.Contains(id)) { ids.Add(id); }
                return "#" + ids.IndexOf(id);
            }

            return string.Join(" & ", packets.Select(data =>
            {
                Assert.That(PacketCodec.TryDecode(data, out var packet), Is.True);
                return $"{packet!.Kind} {Id(packet.SessionId)} {Id(packet.JoinId)} {packet.Seed} {packet.FinishTick} {packet.FinishHash} " +
                    $"{packet.HashTick} {packet.Hash} {string.Join(",", packet.Inputs.Select(input => $"{input.Tick}:{input.Input}"))}";
            }));
        }

        /// <summary>実行ごとに変わらない要約（FNV-1a）。</summary>
        public static uint Digest(IEnumerable<string> lines)
        {
            var hash = 2166136261u;
            foreach (var letter in string.Join("\n", lines)) { hash = unchecked((hash ^ letter) * 16777619u); }
            return hash;
        }
    }
}
