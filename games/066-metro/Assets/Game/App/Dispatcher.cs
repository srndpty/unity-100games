using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役の方針（測定とビルド前の検証で比べる）。</summary>
    public enum DispatchStrategy
    {
        /// <summary>何もしない（路線がないので誰も運べない）。</summary>
        Idle,

        /// <summary>全ての駅を 1 本で結ぶ（列車が 1 本）。</summary>
        OneLine,

        /// <summary>はじめに 3 本で結ぶ（上の列 ＋ 下の列の右端・下の列・左の縦）。</summary>
        Network,

        /// <summary>下の列だけで始め、2 日目に上の列、3 日目に左の縦を足す（途中の改善）。</summary>
        Grow,
    }

    /// <summary>計画の 1 本：この日（0 から）になったら、この色でこの駅の列を引く。</summary>
    public readonly struct LinePlan
    {
        public LinePlan(int day, int slot, IReadOnlyList<int> stops)
        {
            Day = day;
            Slot = slot;
            Stops = stops;
        }

        public int Day { get; }
        public int Slot { get; }
        public IReadOnlyList<int> Stops { get; }

        public override string ToString() => $"{Day} 日目 路線 {Slot}：{string.Join("-", Stops)}";
    }

    /// <summary>
    /// 操縦役（撮影・テスト・既定値の測定・ビルド前の検証で使う）。方針ごとの路線の計画を駅の座標から作り、
    /// 計画の日になったら、人と同じ「路線の札のクリック → 駅から駅へのドラッグ」の意図を送る。
    /// 送った編集が狙いどおりの命令として受理されたかを Flow の記録で確かめる（048・061）。
    /// </summary>
    public sealed class Dispatcher
    {
        /// <summary>送った編集が実行されないまま、この回数だけ <see cref="Next"/>・<see cref="Verify"/> を呼んだら（MaxWait 回目で）行方不明とする。</summary>
        public const int MaxWait = 30;

        private readonly List<string> _failures = new();
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<string> _failuresView;
        private readonly List<(int Day, MetroCommand Command)> _steps;
        private int _cursor;
        private int _pending = -1;
        private int _pendingPick;
        private int _pendingSerial;
        private int _pendingCalls;
        private MetroCommand _pendingCommand;
        private MetroFlow? _flow;
        private int _serial = -1;
        private readonly uint _fingerprint;

        /// <summary>この規則（地図）専用の操縦役。計画は駅の番号で持つので、別の規則の Flow には使えない。</summary>
        public Dispatcher(MetroRules rules, DispatchStrategy strategy)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            _fingerprint = rules.Fingerprint;
            _failuresView = _failures.AsReadOnly();
            Strategy = strategy;
            Plan = PlanFor(rules, strategy);
            _steps = Commands(Plan);
        }

        public DispatchStrategy Strategy { get; }

        public IReadOnlyList<LinePlan> Plan { get; }

        /// <summary>送った編集が狙いどおりに受理されなかった記録（空であるべき）。</summary>
        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>送った編集の数。<c>Sent = Accepted + Rejected + Mismatched + Dropped + Missing + (Pending ? 1 : 0)</c>。</summary>
        public int Sent { get; private set; }

        /// <summary>狙いどおりの命令・試合で受理された。</summary>
        public int Accepted { get; private set; }

        /// <summary>Core が拒否した。</summary>
        public int Rejected { get; private set; }

        /// <summary>別の命令・別の試合になった。</summary>
        public int Mismatched { get; private set; }

        /// <summary>送ったが画面が替わって捨てられた（届かなかった）。</summary>
        public int Dropped { get; private set; }

        /// <summary>画面が替わらないまま <see cref="MaxWait"/> 回待っても実行されなかった。</summary>
        public int Missing { get; private set; }

        public bool Pending => _pending >= 0;

        /// <summary>計画を全て送り終えた。</summary>
        public bool Done => _cursor >= _steps.Count;

        // ---- 計画（駅の座標だけから決める） ----

        /// <summary>
        /// 方針の路線の計画。駅を y の大きい半分（上の列）と残り（下の列）に分け、それぞれ x の順に並べる。
        /// 3 本：上の列 ＋ 下の列の右端、下の列、上の列の左端 ＋ 下の列の左端。1 本：左端の駅から最寄りの未訪問の駅をたどる。
        /// 同じ距離・座標は番号の小さい駅を先にする（058）。
        /// </summary>
        public static IReadOnlyList<LinePlan> PlanFor(MetroRules rules, DispatchStrategy strategy)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var n = rules.StationCount;
            var all = Enumerable.Range(0, n).ToArray();
            var byY = all.OrderByDescending(s => rules.Position(s).Y).ThenBy(s => s).ToArray();
            var top = byY.Take((n + 1) / 2).OrderBy(s => rules.Position(s).X).ThenBy(s => s).ToList();
            var bottom = byY.Skip((n + 1) / 2).OrderBy(s => rules.Position(s).X).ThenBy(s => s).ToList();
            var upper = new List<int>(top);
            if (bottom.Count > 0) { upper.Add(bottom[bottom.Count - 1]); }
            var left = bottom.Count > 0 ? new List<int> { top[0], bottom[0] } : new List<int>();
            var plans = new List<LinePlan>();
            switch (strategy)
            {
                case DispatchStrategy.Idle:
                    break;
                case DispatchStrategy.OneLine:
                    plans.Add(new LinePlan(0, 0, Nearest(rules, all)));
                    break;
                case DispatchStrategy.Network:
                    Add(plans, 0, 0, upper);
                    Add(plans, 0, 1, bottom);
                    Add(plans, 0, 2, left);
                    break;
                case DispatchStrategy.Grow:
                    Add(plans, 0, 1, bottom);
                    Add(plans, 1, 0, upper);
                    Add(plans, 2, 2, left);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(strategy));
            }

            return plans.AsReadOnly();
        }

        private static void Add(List<LinePlan> plans, int day, int slot, List<int> stops)
        {
            if (stops.Count >= 2) { plans.Add(new LinePlan(day, slot, stops.AsReadOnly())); }
        }

        private static System.Collections.ObjectModel.ReadOnlyCollection<int> Nearest(MetroRules rules, int[] stations)
        {
            var left = stations.OrderBy(s => rules.Position(s).X).ThenBy(s => s).First();
            var path = new List<int> { left };
            var rest = new List<int>(stations.Where(s => s != left));
            while (rest.Count > 0)
            {
                var from = path[path.Count - 1];
                var next = rest.OrderBy(s => rules.Distance(from, s)).ThenBy(s => s).First();
                path.Add(next);
                rest.Remove(next);
            }

            return path.AsReadOnly();
        }

        /// <summary>計画を命令の列（新設 → 延長）にする。日の順に並べる（同じ日は計画の順）。</summary>
        private static List<(int Day, MetroCommand Command)> Commands(IReadOnlyList<LinePlan> plans)
        {
            var list = new List<(int, MetroCommand)>();
            foreach (var p in plans.OrderBy(p => p.Day))
            {
                list.Add((p.Day, MetroCommand.Open(p.Stops[0], p.Stops[1], p.Slot)));
                for (var i = 2; i < p.Stops.Count; i++) { list.Add((p.Day, MetroCommand.Extend(p.Slot, p.Stops[i - 1], p.Stops[i]))); }
            }

            return list;
        }

        // ---- Core を直接動かす（測定） ----

        /// <summary>Core だけで 1 試合を最後まで進める（測定・テスト）。命令は計画の日の始めに当てる。<paramref name="maxTicks"/> Tick で終わらなければ例外。</summary>
        public static MetroRun PlayCore(MetroRules rules, int seed, DispatchStrategy strategy, long maxTicks = 1_000_000)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var run = new MetroRun(rules, seed);
            var steps = Commands(PlanFor(rules, strategy));
            var cursor = 0;
            while (!run.Finished)
            {
                while (cursor < steps.Count && steps[cursor].Day <= run.Day)
                {
                    var o = run.Apply(steps[cursor].Command);
                    if (!o.Accepted) { throw new InvalidOperationException($"操縦役の編集が拒否されました：{steps[cursor].Command}（{o}）"); }
                    cursor++;
                }

                run.Tick();
                if (run.Ticks >= maxTicks && !run.Finished) { throw new InvalidOperationException($"{maxTicks} Tick で終わりません"); }
            }

            return run;
        }

        // ---- Flow を通す（撮影・テスト・ビルド前の検証） ----

        /// <summary>
        /// Flow に送る意図。タイトルでは「はじめる」、一時停止では再開、試合では計画の日になった編集を 1 つ
        /// （路線の札のクリック → 駅から駅へのドラッグ。前に送った編集を確かめてから）。結果の画面では何もしない（再プレイはテストと撮影が決める）。
        /// </summary>
        public IReadOnlyList<Intent> Next(MetroFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Rules.Fingerprint != _fingerprint) { throw new ArgumentException("操縦役を作った規則と Flow の規則が違います（計画は駅の番号で持つ）", nameof(flow)); }
            if (!ReferenceEquals(_flow, flow))
            {
                // 別の Flow に使い回したら、前の Flow の保留を捨てる（同じ試合番号でも別の試合）
                if (Pending) { Dropped++; }
                _flow = flow;
                _pending = -1;
                _serial = -1;
            }

            Verify(flow);
            var list = new List<Intent>();
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    list.Add(Intent.Press(flow.MenuCursor != MetroFlow.TitleStart ? InputKey.Up : InputKey.Confirm));
                    return list;
                case FlowScreen.HowTo:
                    list.Add(Intent.Press(InputKey.Confirm));
                    return list;
                case FlowScreen.Paused:
                    list.Add(Intent.Press(InputKey.Cancel));
                    return list;
                case FlowScreen.Playing:
                    break;
                default:
                    return list;
            }

            var run = flow.Run!;
            if (_serial != flow.Serial)
            {
                // 新しい試合は計画のはじめから
                _serial = flow.Serial;
                _cursor = 0;
            }

            if (Pending || _cursor >= _steps.Count || _steps[_cursor].Day > run.Day) { return list; }
            var cmd = _steps[_cursor].Command;
            _cursor++;
            var pick = flow.PickVersion;
            _pending = flow.Executed + 1;
            _pendingPick = pick;
            _pendingSerial = flow.Serial;
            _pendingCalls = 0;
            _pendingCommand = cmd;
            Sent++;
            list.Add(Intent.Pick(PickTarget.Line, cmd.Line, pick));
            list.Add(Intent.DragBegin(flow.Rules.Position(cmd.From), pick));
            list.Add(Intent.DragEnd(flow.Rules.Position(cmd.To), pick));
            return list;
        }

        /// <summary>送った編集の結果を確かめて、受理・拒否・取り違え・届かず・行方不明のどれか 1 つに数える。</summary>
        public void Verify(MetroFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (!Pending) { return; }
            if (flow.Executed < _pending)
            {
                if (flow.PickVersion != _pendingPick || flow.Serial != _pendingSerial)
                {
                    _pending = -1;
                    Dropped++;
                    _cursor--;
                }
                else if (++_pendingCalls >= MaxWait)
                {
                    _pending = -1;
                    Missing++;
                    _failures.Add($"編集 {_pendingCommand} が {MaxWait} 回待っても実行されません");
                }

                return;
            }

            var record = flow.Find(_pending);
            var cmd = _pendingCommand;
            _pending = -1;
            if (record is not { } r || r.Command != cmd || r.Serial != _pendingSerial)
            {
                Mismatched++;
                _failures.Add($"編集 {cmd}（試合 {_pendingSerial}）が {(record is { } x ? x.ToString() : "記録なし")} になりました");
                return;
            }

            if (!r.Outcome.Accepted)
            {
                Rejected++;
                _failures.Add($"編集 {r} が拒否されました");
                return;
            }

            Accepted++;
        }
    }
}
