using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 操縦役（撮影・テスト・既定値の測定・ビルド前の検証で使う）。人と同じクリックの意図を Flow に送って予約する。
    /// 予約は列に <see cref="Lookahead"/> 件までにとどめ（先の状況の変化に合わせて選び直せるように）、
    /// 会計 → 配膳 → 注文 → 案内 → 片付けの優先度に、客の満足度の低さと給仕からの近さを加えて 1 件を選ぶ。
    /// 送った予約は Flow の通し番号と結果で受理を確かめてから次を選ぶ（048・061）。届かない・拒否された・取り違えたは <see cref="Failures"/> に残す。
    /// </summary>
    public sealed class Hostess
    {
        /// <summary>送った予約が Flow に届くまで待つ上限（Tick）。</summary>
        public const int PendingLimit = 30;

        private readonly List<string> _failures = new();
        private TaskRequest _expect;
        private int _expectSubmitted = -1;
        private int _pendingTicks;
        private int _serial = -1;

        /// <summary>列に積んでおく作業の数の上限。</summary>
        public int Lookahead { get; set; } = 2;

        /// <summary>期待どおりにならなかった予約。</summary>
        public IReadOnlyList<string> Failures => _failures;

        /// <summary>受理された予約の数。</summary>
        public int Accepted { get; private set; }

        /// <summary>試合が替わったら判断の状態を捨てる（023）。</summary>
        public void Reset()
        {
            _expectSubmitted = -1;
            _pendingTicks = 0;
            _serial = -1;
        }

        /// <summary>今の画面で送る意図。営業中でなければ空。</summary>
        public IReadOnlyList<Intent> Next(DinerFlow flow)
        {
            var list = new List<Intent>();
            if (flow.Serial != _serial)
            {
                Reset();
                _serial = flow.Serial;
            }

            if (flow.Screen != FlowScreen.Service || flow.Day == null) { return list; }
            var day = flow.Day;
            if (_expectSubmitted >= 0)
            {
                if (flow.Submitted < _expectSubmitted)
                {
                    if (++_pendingTicks <= PendingLimit) { return list; }
                    _failures.Add($"Tick {day.Tick}：{_expect} が届かない");
                }
                else if (flow.Submitted > _expectSubmitted || flow.LastRequest != _expect)
                {
                    _failures.Add($"Tick {day.Tick}：{_expect} の代わりに {flow.LastRequest} が送られた");
                }
                else if (flow.LastResult != Refusal.None)
                {
                    _failures.Add($"Tick {day.Tick}：{_expect} が拒否された（{flow.LastResult}）");
                }
                else
                {
                    Accepted++;
                }

                _expectSubmitted = -1;
                _pendingTicks = 0;
            }

            if (day.IsClosed || day.Tasks.Count >= Math.Min(Lookahead, day.TaskCapacity)) { return list; }
            var choice = Choose(day);
            if (!choice.HasValue) { return list; }
            var r = choice.Value;
            if (flow.SelectedParty >= 0 && r.Kind != TaskKind.Seat) { list.Add(Intent.Back()); }
            if (r.Kind == TaskKind.Seat)
            {
                var slot = day.Queue.IndexOf(r.Party);
                if (flow.SelectedParty != r.Party) { list.Add(Click(day.Layout.QueueSlots[slot])); }
                list.Add(Click(day.Layout.Tables[r.Table].Center));
            }
            else
            {
                list.Add(Click(day.Layout.Tables[r.Table].Center));
            }

            _expect = r;
            _expectSubmitted = flow.Submitted + 1;
            return list;
        }

        private static Intent Click(Vec2i p) => Intent.Select(p.X, p.Y);

        /// <summary>次に予約する作業（予約できる物がなければ null）。</summary>
        public static TaskRequest? Choose(Day day)
        {
            var layout = day.Layout;
            var from = EndNode(day);
            TaskRequest? best = null;
            var bestScore = long.MinValue;
            void Consider(TaskRequest r, long baseScore, int party)
            {
                if (day.Check(r) != Refusal.None) { return; }
                var score = baseScore;
                if (party >= 0) { score += (DinerConfig.MaxSatisfaction - day.Parties[party].Satisfaction) * 4L; }
                var node = r.Kind == TaskKind.Seat ? DinerLayout.HostNode : r.Kind == TaskKind.Serve ? DinerLayout.PassNode : layout.Tables[r.Table].Node;
                score -= layout.Distance(from, node) * 20L / DinerLayout.Cell;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = r;
                }
            }

            for (var t = 0; t < layout.Tables.Count; t++)
            {
                var party = day.PartyAt(t);
                if (party < 0) { continue; }
                switch (day.Parties[party].State)
                {
                    case PartyState.WaitingCheck: Consider(new TaskRequest(TaskKind.Checkout, party, t), 500, party); break;
                    case PartyState.WaitingFood: Consider(new TaskRequest(TaskKind.Serve, party, t), 400, party); break;
                    case PartyState.WaitingOrder: Consider(new TaskRequest(TaskKind.TakeOrder, party, t), 300, party); break;
                    default: break;
                }
            }

            // 案内：行列の前から、入る席のうち小さい順に最初の席
            var order = new List<int>();
            for (var t = 0; t < layout.Tables.Count; t++) { order.Add(t); }
            order.Sort((a, b) => layout.Tables[a].Seats != layout.Tables[b].Seats ? layout.Tables[a].Seats.CompareTo(layout.Tables[b].Seats) : a.CompareTo(b));
            var waitingForTable = false;
            foreach (var party in day.Queue)
            {
                var seated = false;
                foreach (var t in order)
                {
                    var r = Day.Seat(party, t);
                    if (day.Check(r) != Refusal.None) { continue; }
                    Consider(r, 200 + (day.Parties[party].Size * 10L), party);
                    seated = true;
                    break;
                }

                if (!seated) { waitingForTable = true; }
            }

            // 片付け：席を待つ組がいれば案内より先に
            for (var t = 0; t < layout.Tables.Count; t++)
            {
                Consider(new TaskRequest(TaskKind.Clear, -1, t), waitingForTable ? 350 : 100, -1);
            }

            return best;
        }

        /// <summary>列の作業を全て終えたときに給仕がいる節点。</summary>
        public static int EndNode(Day day)
        {
            if (day.Tasks.Count == 0) { return day.Path.Count > 0 ? day.Path[0] : day.WaiterNode; }
            var last = day.Tasks[day.Tasks.Count - 1];
            var layout = day.Layout;
            return last.Kind switch
            {
                TaskKind.Clear => DinerLayout.ReturnNode,
                _ => layout.Tables[last.Table].Node,
            };
        }
    }
}
