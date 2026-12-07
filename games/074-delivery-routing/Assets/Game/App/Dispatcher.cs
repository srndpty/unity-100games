using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役：決めた案（既定は最適化後）を、人と同じクリックの意図で組んで出発する。
    /// 送った意図ごとに、Flow の命令の記録で「その試合の・狙った命令が・受理され・案が狙いどおりの途中まで組めた」ことを照合し、
    /// 出発では出発した案が狙いの案そのもの（<see cref="Plan.SameAs"/>）であることを照合する（総距離の一致では割り当ての違いを見逃す）。
    /// 使い方は毎フレーム <see cref="Step"/> → <see cref="RoutingFlow.Advance"/>。試合が終わったら <see cref="Finish"/> で残りを照合する（071・073）。
    /// 1 試合専用：最初に組み始めた試合だけを組み、統計（<see cref="Sent"/>・<see cref="Verified"/>・<see cref="Failures"/>）もその試合の分。
    /// 別の試合に替わったら失敗に数えて止まる（次の試合は新しい操縦役で組む）。
    /// </summary>
    public sealed class Dispatcher
    {
        private readonly RoutingFlow _flow;
        private readonly ShownPlan _target;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;
        private int _serial = -1;
        private Plan? _goal;
        private int _vehicle;
        private int _job;
        private bool _selected;
        private bool _departed;
        private bool _stopped;
        private Pending? _pending;

        public Dispatcher(RoutingFlow flow, ShownPlan target = ShownPlan.Optimized)
        {
            _failuresView = _failures.AsReadOnly();
            _flow = flow;
            _target = target;
        }

        /// <summary>送った意図の数。</summary>
        public int Sent { get; private set; }

        /// <summary>照合を終えた意図の数（受理・失敗とも）。</summary>
        public int Verified { get; private set; }

        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>失敗がなく、送った意図を全て照合した。</summary>
        public bool Clean => _failures.Count == 0 && _pending == null && Sent == Verified;

        /// <summary>前に送った意図を照合し、計画の画面なら次の意図を 1 つ送る。</summary>
        public void Step()
        {
            Check();
            if (_pending != null || _flow.Screen != FlowScreen.Planning || _flow.Round == null || _stopped) { return; }
            if (_serial < 0)
            {
                _serial = _flow.Serial;
                _goal = _flow.PlanOf(_target);
            }
            else if (_serial != _flow.Serial)
            {
                _stopped = true;
                _failures.Add($"1 試合専用の操縦役が別の試合（{_flow.Serial}）に替わった（組み始めた試合 {_serial}）");
                return;
            }

            var goal = _goal!;
            while (_vehicle < goal.VehicleCount && _job >= goal.JobCount(_vehicle))
            {
                _vehicle++;
                _job = 0;
                _selected = false;
            }

            if (_vehicle < goal.VehicleCount)
            {
                if (!_selected)
                {
                    _selected = true;
                    Send(Intent.Pick(PickTarget.Vehicle, _vehicle, _flow.PickVersion), PlanCommand.Select(_vehicle), null, 0);
                    return;
                }

                var job = goal.JobAt(_vehicle, _job);
                _job++;
                Send(Intent.Pick(PickTarget.Order, job.Order, _flow.PickVersion), PlanCommand.Add(_vehicle, job.Order), goal, _job);
                return;
            }

            if (!_departed)
            {
                _departed = true;
                Send(Intent.Pick(PickTarget.Depart, 0, _flow.PickVersion), PlanCommand.Depart(), goal, 0);
            }
        }

        /// <summary>試合の後：最後に送った意図を照合する（照合できなければ失敗に数える）。</summary>
        public void Finish()
        {
            Check();
            if (_pending == null) { return; }
            Fail(_pending.Value, "届かずに試合が終わった");
        }

        private void Send(Intent intent, PlanCommand command, Plan? goal, int prefix)
        {
            _pending = new Pending(_flow.Executed + 1, _flow.Serial, command, goal, prefix);
            Sent++;
            _flow.Enqueue(intent);
        }

        private void Check()
        {
            if (_pending is not Pending p) { return; }
            if (_flow.Executed < p.Index)
            {
                // まだ当たっていない（Advance の前で、意図が列に残っている）か、捨てられた（列が空：古い画面の版・フォーカスの直後など）。
                if (_flow.Serial != p.Serial || (_flow.Screen != FlowScreen.Planning && _flow.Screen != FlowScreen.Paused)) { Fail(p, "届かず（画面が替わった）"); }
                else if (_flow.QueuedIntents == 0) { Fail(p, "届かず（当てる前に捨てられた）"); }
                return;
            }

            var found = _flow.Find(p.Index);
            if (found is not CommandRecord r) { Fail(p, "記録がない"); return; }
            if (r.Serial != p.Serial) { Fail(p, $"別の試合の記録 {r}"); return; }
            if (r.Command != p.Command) { Fail(p, $"取り違え {r}"); return; }
            if (!r.Accepted) { Fail(p, $"拒否 {r}"); return; }
            if (p.Goal != null && p.Prefix > 0 && !Matches(r.After.Route(p.Command.Vehicle), p.Goal.Route(p.Command.Vehicle), p.Prefix))
            {
                Fail(p, $"案が狙いと違う {r.After}");
                return;
            }

            if (p.Command.Kind == CommandKind.Depart && p.Goal != null && !r.After.SameAs(p.Goal))
            {
                Fail(p, $"出発した案が狙いと違う {r.After}");
                return;
            }

            _pending = null;
            Verified++;
        }

        private static bool Matches(ReadOnlyCollection<Job> actual, ReadOnlyCollection<Job> goal, int prefix)
        {
            if (actual.Count != prefix) { return false; }
            for (var i = 0; i < prefix; i++)
            {
                if (actual[i] != goal[i]) { return false; }
            }

            return true;
        }

        private void Fail(Pending p, string reason)
        {
            _failures.Add($"{p.Command}: {reason}");
            _pending = null;
            Verified++;
        }

        private readonly struct Pending
        {
            public Pending(int index, int serial, PlanCommand command, Plan? goal, int prefix)
            {
                Index = index;
                Serial = serial;
                Command = command;
                Goal = goal;
                Prefix = prefix;
            }

            public int Index { get; }
            public int Serial { get; }
            public PlanCommand Command { get; }
            public Plan? Goal { get; }

            /// <summary>命令の後にその車両の列がそろっているはずの長さ（照合しないなら 0 以下）。</summary>
            public int Prefix { get; }
        }
    }
}
