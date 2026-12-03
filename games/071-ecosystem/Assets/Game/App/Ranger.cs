using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 操縦役（森番）：個体数を見て介入を決め、人と同じ入力（道具の数字キー・マウスのドラッグ）に直して Flow へ送る。
    /// 送った介入は Flow の記録（<see cref="EcoFlow.Log"/>）で、狙った介入そのものが予定に積めたかを照合し、
    /// さらに Core の予定の番号で、次の Tick の始めに実際に当たったか（当てる時点の拒否でないか）を照合する（048・067・069）。
    /// 照合は試合の画面でなくても行い（最後の Tick の介入は結果の画面に移った後に当たる）、試合を終えたら <see cref="Finish"/> で残りを照合する。
    /// 判断は <see cref="DecisionTicks"/> ごと：肉食が獲物に比べて多すぎれば肉食の多い所を間引き、草食が多すぎれば草食の多い所を間引き、
    /// 肉食が絶えそうなら草食の多い所へ肉食を放ち、草食が絶えそうなら草が多く肉食の遠い所へ草食を放つ。
    /// 数は全て試合ごと（新しい試合を見つけたら 0 から数え直す、023）。
    /// </summary>
    public sealed class Ranger
    {
        private readonly List<string> _failures = new();
        private int _pending = -1;
        private int _ticket;
        private Intervention _expected;
        private int _serial = -1;
        private long _nextDecision;
        private bool _resumeSent;

        public Ranger()
        {
            Failures = new ReadOnlyCollection<string>(_failures);
        }

        /// <summary>判断の間隔（Tick）。</summary>
        public int DecisionTicks { get; set; } = 6;

        /// <summary>肉食 1 頭あたりに要る草食の数。これより獲物が少なければ肉食を間引く。</summary>
        public int PreyPerPredator { get; set; } = 6;

        /// <summary>草食がこの数を超えたら間引く。</summary>
        public int HerbivoreCrowd { get; set; } = 450;

        /// <summary>肉食がこの数以下なら放つ。</summary>
        public int PredatorLow { get; set; } = 8;

        /// <summary>草食がこの数以下なら放つ。</summary>
        public int HerbivoreLow { get; set; } = 25;

        /// <summary>介入せずに眺めるだけ（比較の基準）。</summary>
        public bool Passive { get; set; }

        public int Accepted { get; private set; }

        public int Rejected { get; private set; }

        public int Mismatched { get; private set; }

        /// <summary>記録に届かなかった介入の数。</summary>
        public int Lost { get; private set; }

        /// <summary>予定に積めたが、当てる時点で拒否された介入の数。</summary>
        public int LateRejected { get; private set; }

        /// <summary><see cref="Finish"/> の時点で、まだ照合できていなかった介入の数。</summary>
        public int Unresolved { get; private set; }

        /// <summary>送った介入の照合が終わっていない。</summary>
        public bool Waiting => _pending >= 0 || _ticket > 0;

        /// <summary>時間を動かせたか。</summary>
        public bool Resumed { get; private set; }

        /// <summary>照合に失敗した介入の理由（書き換えられない窓口、066）。</summary>
        public IReadOnlyList<string> Failures { get; }

        /// <summary>全ての介入が狙いどおりに受理されて当たり、照合の残りもない。</summary>
        public bool Clean => !Waiting && Rejected == 0 && Mismatched == 0 && Lost == 0 && LateRejected == 0 && Unresolved == 0 && _failures.Count == 0;

        /// <summary>
        /// 1 回の判断：前に送った介入を照合し（試合の画面でなくても）、試合中なら次の介入の入力を Flow にためる。
        /// </summary>
        public void Act(EcoFlow flow, double time = double.NaN)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Eco == null) { return; }
            Sync(flow);
            if (Waiting) { Verify(flow); }
            if (flow.Screen != FlowScreen.Playing) { return; }
            Decide(flow, time);
        }

        /// <summary>試合を終えた（または打ち切った）後に呼ぶ：送った介入を照合し、それでも照合できないものは未照合として失敗に数える。</summary>
        public void Finish(EcoFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Eco == null || _serial != flow.Serial) { return; }
            if (Waiting) { Verify(flow); }
            if (!Waiting) { return; }
            Unresolved++;
            _failures.Add($"未照合：{_expected}（{(_ticket > 0 ? "まだ当たっていない" : "記録を待っている")}）");
            _pending = -1;
            _ticket = 0;
        }

        /// <summary>新しい試合を見つけたら、数を 0 から数え直す（023）。</summary>
        private void Sync(EcoFlow flow)
        {
            if (_serial != flow.Serial)
            {
                _serial = flow.Serial;
                _pending = -1;
                _ticket = 0;
                _nextDecision = 0;
                _resumeSent = false;
                Resumed = false;
                Accepted = 0;
                Rejected = 0;
                Mismatched = 0;
                Lost = 0;
                LateRejected = 0;
                Unresolved = 0;
                _failures.Clear();
            }
        }

        private void Decide(EcoFlow flow, double time)
        {
            var eco = flow.Eco!;
            if (!Resumed)
            {
                if (flow.Speed != GameSpeed.Stopped)
                {
                    Resumed = true;
                }
                else if (!_resumeSent)
                {
                    _resumeSent = true;
                    flow.Enqueue(Intent.Press(InputKey.Stop, time));
                    return;
                }
                else
                {
                    _failures.Add("再開できない：Space を送っても時間が動かない");
                    _resumeSent = false;
                    return;
                }
            }

            if (Passive || Waiting || eco.Tick < _nextDecision) { return; }
            _nextDecision = eco.Tick + DecisionTicks;
            var plan = Decide(eco);
            if (plan is { } p) { Send(flow, p.Tool, p.From, p.To, time); }
        }

        /// <summary>今の個体数から介入を 1 つ選ぶ（なければ null）。</summary>
        internal (ToolKind Tool, Vec2i From, Vec2i To)? Decide(Ecosystem eco)
        {
            var h = eco.HerbivoreCount;
            var c = eco.CarnivoreCount;
            var side = eco.MaxAreaSide;
            if (c > PredatorLow && (long)c * PreyPerPredator > h && eco.UsesAvailable(InterventionKind.Cull) > 0)
            {
                var a = Densest(eco, Animal.Carnivore, side);
                return (ToolKind.CullCarnivore, a, a + new Vec2i(side - 1, side - 1));
            }

            if (h > HerbivoreCrowd && eco.UsesAvailable(InterventionKind.Cull) > 0)
            {
                var a = Densest(eco, Animal.Herbivore, side);
                return (ToolKind.CullHerbivore, a, a + new Vec2i(side - 1, side - 1));
            }

            if (c <= PredatorLow && eco.UsesAvailable(InterventionKind.ReleaseCarnivore) > 0 && h > 0)
            {
                var a = Densest(eco, Animal.Herbivore, side);
                if (FreeCell(eco, Animal.Carnivore, a + new Vec2i(side / 2, side / 2), false) is Vec2i cell) { return (ToolKind.ReleaseCarnivore, cell, cell); }
            }

            if (h <= HerbivoreLow && eco.UsesAvailable(InterventionKind.ReleaseHerbivore) > 0)
            {
                if (FreeCell(eco, Animal.Herbivore, Grassiest(eco), true) is Vec2i cell) { return (ToolKind.ReleaseHerbivore, cell, cell); }
            }

            return null;
        }

        /// <summary>辺 <paramref name="side"/> の正方形のうち、その種が一番多い位置（左上）。地図の中に収まる位置だけを見る。</summary>
        private static Vec2i Densest(Ecosystem eco, Animal animal, int side)
        {
            var map = eco.Map;
            var w = map.Width;
            var hgt = map.Height;
            var sum = new int[(w + 1) * (hgt + 1)];
            foreach (var cr in eco.Creatures)
            {
                if (cr.Animal == animal) { sum[((cr.Position.Y + 1) * (w + 1)) + cr.Position.X + 1]++; }
            }

            for (var y = 1; y <= hgt; y++)
            {
                for (var x = 1; x <= w; x++)
                {
                    sum[(y * (w + 1)) + x] += sum[((y - 1) * (w + 1)) + x] + sum[(y * (w + 1)) + x - 1] - sum[((y - 1) * (w + 1)) + x - 1];
                }
            }

            var s = Math.Min(side, Math.Min(w, hgt));
            var best = -1;
            var at = Vec2i.Zero;
            for (var y = 0; y + s <= hgt; y++)
            {
                for (var x = 0; x + s <= w; x++)
                {
                    var n = sum[((y + s) * (w + 1)) + x + s] - sum[(y * (w + 1)) + x + s] - sum[((y + s) * (w + 1)) + x] + sum[(y * (w + 1)) + x];
                    if (n > best)
                    {
                        best = n;
                        at = new Vec2i(x, y);
                    }
                }
            }

            return at;
        }

        /// <summary>草が一番多く、肉食から 4 マス以上離れた草地（なければ一番草の多い草地）。</summary>
        private static Vec2i Grassiest(Ecosystem eco)
        {
            var map = eco.Map;
            var best = -1;
            var at = Vec2i.Zero;
            for (var i = 0; i < map.CellCount; i++)
            {
                if (map.GroundAt(i) != Ground.Meadow) { continue; }
                var p = map.PointOf(i);
                var score = (eco.GrassAt(i) * 2) + (NearCarnivore(eco, p, 4) ? 0 : 1000);
                if (score > best)
                {
                    best = score;
                    at = p;
                }
            }

            return at;
        }

        private static bool NearCarnivore(Ecosystem eco, Vec2i p, int r)
        {
            for (var y = p.Y - r; y <= p.Y + r; y++)
            {
                for (var x = p.X - r; x <= p.X + r; x++)
                {
                    if (eco.CarnivoreAt(new Vec2i(x, y)) != null) { return true; }
                }
            }

            return false;
        }

        /// <summary><paramref name="near"/> から近い順に、その種のいない草地（予定の放つと重ならない）を探す。</summary>
        private static Vec2i? FreeCell(Ecosystem eco, Animal animal, Vec2i near, bool avoidPredators)
        {
            for (var r = 0; r < 8; r++)
            {
                for (var y = near.Y - r; y <= near.Y + r; y++)
                {
                    for (var x = near.X - r; x <= near.X + r; x++)
                    {
                        if (Math.Max(Math.Abs(x - near.X), Math.Abs(y - near.Y)) != r) { continue; }
                        var p = new Vec2i(x, y);
                        if (avoidPredators && NearCarnivore(eco, p, 1)) { continue; }
                        if (eco.Check(Intervention.Release(animal, p)) == Refusal.None) { return p; }
                    }
                }
            }

            return null;
        }

        /// <summary>テスト用：その種が一番多い正方形の左上と、その数。</summary>
        internal static int DensestForTests(Ecosystem eco, Animal animal, int side, out Vec2i at)
        {
            at = Densest(eco, animal, side);
            var n = 0;
            foreach (var cr in eco.Creatures)
            {
                var q = cr.Position;
                if (cr.Animal == animal && !cr.Gone && q.X >= at.X && q.Y >= at.Y && q.X < at.X + side && q.Y < at.Y + side) { n++; }
            }

            return n;
        }

        /// <summary>テスト用：決めた介入を人と同じ入力で送る（照合は通常どおり）。</summary>
        internal void SendForTests(EcoFlow flow, ToolKind tool, Vec2i from, Vec2i to)
        {
            Sync(flow);
            Send(flow, tool, from, to, double.NaN);
        }

        private void Send(EcoFlow flow, ToolKind tool, Vec2i from, Vec2i to, double time)
        {
            var map = flow.Map;
            var clampedTo = new Vec2i(Math.Min(map.Width - 1, to.X), Math.Min(map.Height - 1, to.Y));
            var a = map.IndexOf(from);
            var b = map.IndexOf(clampedTo);
            if (flow.Tool != tool) { flow.Enqueue(Intent.Press(InputKey.Digit1 + (int)tool, time)); }
            var version = flow.PickVersion;
            flow.Enqueue(Intent.DragBegin(a, PointerButton.Left, version, time));
            flow.Enqueue(Intent.DragEnd(b, PointerButton.Left, version, time));
            _expected = flow.Resolve(a, b, tool);
            _pending = flow.Executed + 1;
        }

        /// <summary>送った介入が記録にあれば狙った介入そのものが積めたかを、積めていれば Core で当たったかを照合する。当たる前なら待つ。</summary>
        private void Verify(EcoFlow flow)
        {
            if (_ticket > 0)
            {
                var resolution = flow.Eco!.Resolution(_ticket);
                if (resolution is not { } r) { return; }
                _ticket = 0;
                if (r == Refusal.None)
                {
                    Accepted++;
                    return;
                }

                LateRejected++;
                _failures.Add($"当てる時点で拒否：{_expected} {r}");
                return;
            }

            var index = _pending;
            _pending = -1;
            if (flow.Find(index) is not { } record || record.Serial != flow.Serial)
            {
                Lost++;
                _failures.Add($"届かず：{_expected}");
                return;
            }

            if (record.Intervention != _expected)
            {
                Mismatched++;
                _failures.Add($"取り違え：{record.Intervention}（計画 {_expected}）");
                return;
            }

            if (!record.Accepted)
            {
                Rejected++;
                _failures.Add($"拒否：{_expected} {record.Refusal}");
                return;
            }

            // 積めた。当たったかは次の Tick の始めの後に照合する（もう当たっていれば今）
            _ticket = record.Ticket;
            Verify(flow);
        }
    }
}
