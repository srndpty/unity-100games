using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
        public const string Broken = "壊れた記録";

        /// <summary>すぐに決着させられる規則。保存の指紋にも入る。</summary>
        public static DeductionConfig Rules => new() { KillCooldownTicks = 1200, MeetingTicks = 60, VotingTicks = 60 };

        public static DeductionFlow NewFlow(ISaveStore store, int seed = 2026)
        {
            var flow = new DeductionFlow(Rules, new FlowSettings(), store, seed);
            flow.Start(0);
            return flow;
        }

        public static string Saved(int crew, int impostor) => SaveCodec.Encode(Rules, crew, impostor);

        public static (int Crew, int Impostor) Stored(string? content)
        {
            Assert.That(SaveCodec.TryDecode(content, Rules, out var crew, out var impostor, out var reason), Is.True, reason);
            return (crew, impostor);
        }

        /// <summary>画面に出る通算。</summary>
        public static (int Crew, int Impostor) Shown(DeductionFlow flow) => (flow.CrewWins, flow.ImpostorWins);

        /// <summary>タイトルからその方式で始める。結果の画面なら「もう一度」。</summary>
        public static void Begin(DeductionFlow flow, MatchMode mode = MatchMode.Virtual)
        {
            Rest(flow);
            var index = flow.Screen == FlowScreen.Title ? (int)mode : 0;
            while (flow.Cursor != index) { Tap(flow, FlowKey.Up); }
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>1 台で対戦し、指定の陣営を勝たせる。決着した Tick で出た例外を返す。</summary>
        public static Exception? Win(DeductionFlow flow, bool crew)
        {
            Begin(flow);
            Settle(flow.Session, crew);
            return Catch(flow.StepOneTick);
        }

        /// <summary>始まったばかりの試合を、規則に沿った行動だけで決着させる。画面はまだ進めない。</summary>
        public static void Settle(DeductionSession session, bool crew)
        {
            // 他の行動と重ならない番号。試合ごとに同じ番号から始める（番号もハッシュに入る）
            var sequence = 1000000L;
            void Do(int player, ActionKind kind, int arg) =>
                Assert.That(session.Apply(new PlayerAction(player, ++sequence, kind, arg)), Is.True, $"P{player + 1} {kind}");

            var impostor = Enumerable.Range(0, 4).Single(player => session.ViewFor(player).IAmImpostor);
            if (crew)
            {
                Do(0, ActionKind.Emergency, 0);
                Wait(session, session.PhaseTicksLeft);
                for (var player = 0; player < 4; player++) { Do(player, ActionKind.Vote, impostor); }
            }
            else
            {
                foreach (var victim in Enumerable.Range(0, 4).Where(player => player != impostor).Take(2))
                {
                    Wait(session, session.ViewFor(impostor).KillCooldownLeft);
                    Do(victim, ActionKind.Move, 5);
                    Do(impostor, ActionKind.Move, 5);
                    Do(impostor, ActionKind.Kill, victim);
                }
            }

            Assert.That((session.Finished, session.CrewWon), Is.EqualTo((true, crew)));
        }

        private static void Wait(DeductionSession session, int ticks)
        {
            for (var i = 0; i < ticks; i++) { session.Advance(); }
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

        public static void Tap(DeductionFlow flow, FlowKey key)
        {
            var time = Now(flow);
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        public static double Now(DeductionFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        public static void MoveTo(DeductionFlow flow, string label)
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
        public static void Choose(DeductionFlow flow, string label)
        {
            Rest(flow);
            MoveTo(flow, label);
            Tap(flow, FlowKey.Confirm);
        }

        /// <summary>連打とみなされない長さだけ待つ。</summary>
        public static void Rest(DeductionFlow flow)
        {
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
        }

        public static FlowEvent[] SaveEvents(DeductionFlow flow) =>
            flow.TakeEvents().Where(e => e is FlowEvent.Saved or FlowEvent.SaveFailed).ToArray();

        public static bool Has(string? text, string part) => text != null && text.Contains(part, StringComparison.Ordinal);
    }

    /// <summary>
    /// 参加側へ送るパケットだけを作る、規則を持たないホスト。通算（接続中の累計）・試合・順番を自由に決められる。
    /// </summary>
    internal sealed class FakeHost
    {
        public Guid Connection;
        public Guid Match = Guid.NewGuid();
        public long Sequence;
        public int Crew;
        public int Impostor;

        /// <summary>参加側の最初の呼びかけから接続の番号を知る。</summary>
        public static FakeHost Of(DeductionFlow guest)
        {
            var hello = guest.TakeOutgoing()[0];
            Assert.That(PacketCodec.TryDecodeAction(hello, out var action, out _, out var connection), Is.True);
            Assert.That(action.Kind, Is.EqualTo(ActionKind.Heartbeat));
            return new FakeHost { Connection = connection };
        }

        public void NextMatch() => Match = Guid.NewGuid();

        /// <summary>次の順番のパケット。<paramref name="winner"/> があれば決着した画面。</summary>
        public byte[] Next(bool? winner = null)
        {
            var view = new DeductionSession(SaveSteps.Rules, 1).ViewFor(1);
            if (winner is bool crew)
            {
                (view.Finished, view.Phase, view.CrewWon, view.ImpostorId) = (true, Phase.Finished, crew, 2);
            }

            return PacketCodec.EncodeView(view, Match, ++Sequence, Connection, (Crew, Impostor));
        }

        /// <summary>この試合を決着させ、累計に足したパケット。</summary>
        public byte[] Finish(bool crew)
        {
            if (crew) { Crew++; } else { Impostor++; }
            return Next(crew);
        }
    }

    /// <summary>
    /// ホストと参加側を同じ入力・同じ順の受け渡しで進め、保存以外の全てを 1 Tick ずつ並べる。
    /// 保存の結末が違っても同じになることと、移行前のコードの値と同じことを確かめる。
    /// </summary>
    internal static class NetTrace
    {
        public static string[] Of(DeductionFlow host, DeductionFlow guest, out int errors)
        {
            var lines = new List<string>();
            var ids = new List<string>();
            var failed = 0;
            void Do(Action action)
            {
                if (SaveSteps.Catch(action) != null) { failed++; }
            }

            void Tap(DeductionFlow flow, FlowKey key)
            {
                var time = SaveSteps.Now(flow);
                flow.Key(time, key, true, (int)key + 1);
                flow.Key(time, key, false, (int)key + 1);
            }

            var late = new List<byte[]>();
            for (var step = 0; step < 900; step++)
            {
                // ホストは 5 Tick 目、参加側は 9 Tick 目に接続の項目を選ぶ
                if (step == 1) { Tap(host, FlowKey.Down); }
                if (step == 5) { Tap(host, FlowKey.Confirm); }
                if (step is 1 or 3) { Tap(guest, FlowKey.Down); }
                if (step == 9) { Tap(guest, FlowKey.Confirm); }
                if (step == 60) { Tap(guest, FlowKey.Button3); }
                if (step == 62) { Tap(guest, FlowKey.Back); }
                if (step == 90) { Tap(guest, FlowKey.Confirm); }
                if (step is 100 or 300 or 500) { SaveSteps.Settle(host.Session, step != 300); }
                if (step == 200) { Tap(host, FlowKey.Confirm); }
                if (step == 340) { Tap(guest, FlowKey.Confirm); }
                if (step == 420) { Tap(host, FlowKey.Confirm); }
                if (step == 600) { Tap(host, FlowKey.Confirm); }
                if (step == 700) { Tap(guest, FlowKey.Back); }
                Do(() => host.Advance((step + 1) * 0.0173));
                Do(() => guest.Advance((step + 1) * 0.0173));

                // 2 試合目の結果は届かず、次の試合で累計だけが届く
                var dropped = step is >= 295 and < 430;
                var up = guest.TakeOutgoing();
                foreach (var packet in up) { Do(() => host.ReceivePacket(packet)); }
                var down = host.TakeOutgoing();
                if (step == 100) { late.AddRange(down); }
                if (!dropped)
                {
                    foreach (var packet in down) { Do(() => guest.ReceivePacket(packet)); }
                }

                if (step is 101 or 250 or 640) { foreach (var packet in late) { Do(() => guest.ReceivePacket(packet)); } }
                lines.Add($"{step} H[{State(host, ids)}] G[{State(guest, ids)}] ↑{Name(up, ids)} ↓{Name(down, ids)}");
            }

            errors = failed;
            return lines.ToArray();
        }

        private static string State(DeductionFlow flow, List<string> ids)
        {
            var view = PacketCodec.EncodeView(flow.View, _fixedId, 1, _fixedId, default);
            var goals = flow.TakeEvents().Where(e => e is not (FlowEvent.Saved or FlowEvent.SaveFailed));
            return $"{flow.Tick} {flow.Screen} {flow.Cursor} {flow.Mode} {flow.UsesUdp} {flow.WaitingForGuest} {flow.WaitingForMatch} " +
                $"{flow.NetworkAttempt} {flow.Session.Hash()} {string.Join(",", goals)} {Name(new List<byte[]> { view }, ids)}";
        }

        private static readonly Guid _fixedId = new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);

        /// <summary>毎回変わる試合・接続の番号を、出てきた順の番号に替える。</summary>
        private static string Name(List<byte[]> packets, List<string> ids)
        {
            var names = new List<string>();
            foreach (var packet in packets)
            {
                names.Add(string.Join("|", Encoding.UTF8.GetString(packet).Split('|').Select(part =>
                {
                    if (!Guid.TryParseExact(part, "N", out _)) { return part.Replace("\n", "／"); }
                    if (!ids.Contains(part)) { ids.Add(part); }
                    return "#" + ids.IndexOf(part);
                })));
            }

            return string.Join(" & ", names);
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
