using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 人の席の操縦役（撮影・テスト・遊べるかの検証）：人と同じキーの意図で、<see cref="CpuPlayer.Best"/> の種類を選んでから Space で振る。
    /// 1 フレームに 1 つだけ送り、次のフレームで Flow の記録を送ったキーの受付番号で確かめる：種類の選択は「その試合・そのラウンドで狙った種類を当てた」、
    /// 振るは「その試合の・自分の座席の・狙った種類で・受理された」こと。別の入力が同じ種類を選んだ・振った記録は、受付番号が違うので成功に数えない。
    /// 試合が終わったら <see cref="Finish"/> で残りを照合する（069・071・073）。
    /// 1 試合専用：最初に操作した試合だけを操作し、別の試合に替わったら失敗に数えて止まる。
    /// </summary>
    public sealed class Pilot
    {
        private readonly PartyFlow _flow;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;
        private int _match = -1;
        private bool _stopped;
        private Pending? _pending;

        public Pilot(PartyFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _failuresView = _failures.AsReadOnly();
        }

        /// <summary>送ったキーの数。</summary>
        public int Sent { get; private set; }

        /// <summary>照合を終えたキーの数（受理・失敗とも）。</summary>
        public int Verified { get; private set; }

        /// <summary>受理を照合した振るの数。</summary>
        public int Rolls { get; private set; }

        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>失敗がなく、送ったキーを全て照合した。</summary>
        public bool Clean => _failures.Count == 0 && _pending == null && Sent == Verified;

        /// <summary>前に送ったキーを照合し、人の番なら次のキーを 1 つ送る。</summary>
        public void Step()
        {
            Check();
            if (_pending != null || _stopped || !_flow.CanRoll) { return; }
            if (_match < 0) { _match = _flow.MatchNumber; }
            else if (_match != _flow.MatchNumber)
            {
                _stopped = true;
                _failures.Add($"1 試合専用の操縦役が別の試合（{_flow.MatchNumber}）に替わった（操作し始めた試合 {_match}）");
                return;
            }

            var match = _flow.Match!;
            var want = CpuPlayer.Best(match, PartyFlow.HumanSeat);
            if (_flow.SelectedDie != want)
            {
                Send(new Pending(-1, _flow.MatchNumber, match.Round, want, isRoll: false), Intent.Press(InputKey.Die, (int)want, _flow.InputVersion, double.NaN));
                return;
            }

            Send(new Pending(_flow.Executed + 1, _flow.MatchNumber, match.Round, want, isRoll: true), Intent.Press(InputKey.Confirm, _flow.InputVersion));
        }

        /// <summary>試合の後：最後に送ったキーを照合する（照合できなければ失敗に数える）。</summary>
        public void Finish()
        {
            Check();
            if (_pending is Pending p) { Fail(p, "届かずに試合が終わった"); }
        }

        private void Send(Pending pending, Intent intent)
        {
            Sent++;
            var ticket = _flow.Enqueue(intent);
            if (ticket == 0) { Fail(pending, "列があふれて捨てられた"); return; }
            _pending = pending.With(ticket);
        }

        private void Check()
        {
            if (_pending is not Pending p) { return; }
            if (_flow.QueuedIntents > 0) { return; }
            if (!p.IsRoll)
            {
                if (_flow.FindChoice(p.Ticket) is not DieChoiceRecord c) { Fail(p, "届かず（当てる前に捨てられた）"); return; }
                if (c.Match != p.Match || c.Round != p.Round || c.Die != p.Die) { Fail(p, $"取り違え {c}"); return; }
                Done();
                return;
            }

            if (_flow.Executed < p.Index) { Fail(p, "届かず（当てる前に捨てられた）"); return; }
            if (_flow.Find(p.Index) is not CommandRecord r) { Fail(p, "記録がない"); return; }
            if (r.Ticket != p.Ticket || r.Match != p.Match || r.Round != p.Round || r.Seat != PartyFlow.HumanSeat || r.Die != p.Die) { Fail(p, $"取り違え {r}"); return; }
            if (r.Result != TurnResult.Done) { Fail(p, $"拒否 {r}"); return; }
            Rolls++;
            Done();
        }

        private void Done()
        {
            _pending = null;
            Verified++;
        }

        private void Fail(Pending p, string reason)
        {
            _failures.Add($"{(p.IsRoll ? "振る" : "種類")} ラウンド {p.Round} {p.Die}: {reason}");
            _pending = null;
            Verified++;
        }

        private readonly struct Pending
        {
            public Pending(int index, int match, int round, DieKind die, bool isRoll, int ticket = 0)
            {
                Index = index;
                Match = match;
                Round = round;
                Die = die;
                IsRoll = isRoll;
                Ticket = ticket;
            }

            public int Index { get; }
            public int Match { get; }
            public int Round { get; }
            public DieKind Die { get; }
            public bool IsRoll { get; }

            /// <summary>送ったキーの受付番号。</summary>
            public int Ticket { get; }

            public Pending With(int ticket) => new(Index, Match, Round, Die, IsRoll, ticket);
        }
    }
}
