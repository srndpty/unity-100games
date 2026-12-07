using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役：<see cref="DispatchPolicy.Decide"/> が決めた進路の列を、人と同じクリックの意図（始点の信号 → 行き先の信号）で設定する。
    /// 1 フレームに 1 クリックだけ送り、次のフレームで Flow の命令の記録により「その試合の・狙った命令（選択・進路）が・受理された」ことを照合する
    /// （進路は待ちではなく開通 <see cref="RouteResult.Set"/> であること）。照合できたら次のクリックを送る。
    /// 使い方は毎フレーム <see cref="Step"/> → <see cref="DispatchFlow.Advance"/>。試合が終わったら <see cref="Finish"/> で残りを照合する（069・071・073）。
    /// 1 試合専用：最初に操作した試合だけを操作する。別の試合に替わったら失敗に数えて止まる。
    /// </summary>
    public sealed class Dispatcher
    {
        private readonly DispatchFlow _flow;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;
        private readonly Queue<int> _plan = new();
        private int _match = -1;
        private bool _stopped;
        private Pending? _pending;

        private readonly Func<RailRun, int, bool>? _allow;

        /// <param name="flow">操作する Flow。</param>
        /// <param name="allow">進路を設定する列車の条件（null なら全て。<see cref="DispatchPolicy.Decide(RailRun, Func{RailRun, int, bool})"/>）。</param>
        public Dispatcher(DispatchFlow flow, Func<RailRun, int, bool>? allow = null)
        {
            _failuresView = _failures.AsReadOnly();
            _flow = flow;
            _allow = allow;
        }

        /// <summary>送ったクリックの数。</summary>
        public int Sent { get; private set; }

        /// <summary>照合を終えたクリックの数（受理・失敗とも）。</summary>
        public int Verified { get; private set; }

        /// <summary>開通を照合した進路の数。</summary>
        public int RoutesSet { get; private set; }

        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>失敗がなく、送ったクリックを全て照合した。</summary>
        public bool Clean => _failures.Count == 0 && _pending == null && Sent == Verified;

        /// <summary>前に送ったクリックを照合し、運行中なら次のクリックを 1 つ送る。</summary>
        public void Step()
        {
            Check();
            var run = _flow.Run;
            if (_pending != null || _stopped || _flow.Screen != FlowScreen.Running || run == null) { return; }
            if (_match < 0) { _match = _flow.Match; }
            else if (_match != _flow.Match)
            {
                _stopped = true;
                _failures.Add($"1 試合専用の操縦役が別の試合（{_flow.Match}）に替わった（操作し始めた試合 {_match}）");
                return;
            }

            if (_plan.Count == 0)
            {
                foreach (var decided in DispatchPolicy.Decide(run, _allow)) { _plan.Enqueue(decided); }
                if (_plan.Count == 0) { return; }
            }

            var route = _flow.Layout.RouteAt(_plan.Peek());
            if (_flow.SelectedSignal != route.From)
            {
                Send(Intent.Pick(PickTarget.Signal, route.From, _flow.PickVersion), CommandKind.Select, route.From);
                return;
            }

            Send(Intent.Pick(PickTarget.Signal, route.To, _flow.PickVersion), CommandKind.SetRoute, route.Id);
        }

        /// <summary>試合の後：最後に送ったクリックを照合する（照合できなければ失敗に数える）。</summary>
        public void Finish()
        {
            Check();
            if (_pending is Pending p) { Fail(p, "届かずに試合が終わった"); }
        }

        private void Send(Intent intent, CommandKind kind, int value)
        {
            _pending = new Pending(_flow.Executed + 1, _flow.Match, kind, value);
            Sent++;
            _flow.Enqueue(intent);
        }

        private void Check()
        {
            if (_pending is not Pending p) { return; }
            if (_flow.Executed < p.Index)
            {
                // まだ当たっていない（Advance の前）か、捨てられた（古い版・フォーカスの直後・画面が替わったフレーム）。
                if (_flow.Match != p.Match || (_flow.Screen != FlowScreen.Running && _flow.Screen != FlowScreen.Paused)) { Fail(p, "届かず（画面が替わった）"); }
                else if (_flow.QueuedIntents == 0) { Fail(p, "届かず（当てる前に捨てられた）"); }
                return;
            }

            if (_flow.Find(p.Index) is not CommandRecord r) { Fail(p, "記録がない"); return; }
            if (r.Match != p.Match) { Fail(p, $"別の試合の記録 {r}"); return; }
            if (r.Kind != p.Kind || r.Value != p.Value) { Fail(p, $"取り違え {r}"); return; }
            if (!r.Accepted) { Fail(p, $"拒否 {r}"); return; }
            if (r.Kind == CommandKind.SetRoute && r.Answer.Result != RouteResult.Set) { Fail(p, $"開通せず {r}"); return; }

            if (r.Kind == CommandKind.SetRoute)
            {
                _plan.Dequeue();
                RoutesSet++;
            }

            _pending = null;
            Verified++;
        }

        private void Fail(Pending p, string reason)
        {
            _failures.Add($"{p.Kind} {p.Value}: {reason}");
            _pending = null;
            _plan.Clear();
            Verified++;
        }

        private readonly struct Pending
        {
            public Pending(int index, int match, CommandKind kind, int value)
            {
                Index = index;
                Match = match;
                Kind = kind;
                Value = value;
            }

            public int Index { get; }
            public int Match { get; }
            public CommandKind Kind { get; }
            public int Value { get; }
        }
    }
}
