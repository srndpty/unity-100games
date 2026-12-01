using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>操縦役の方針（測定とビルド前の検証で比べる）。</summary>
    public enum MayorStrategy
    {
        /// <summary>需要を見て区画を塗り、停電しそうなら発電所を足す。</summary>
        Balanced,

        /// <summary>発電所を建てない（停電の区画は育たないので届かないはず）。</summary>
        NoPlant,

        /// <summary>住宅だけを塗る（働き口がないので届かないはず）。</summary>
        ResidentialOnly,
    }

    /// <summary>操縦役の 1 回の建設。</summary>
    public readonly struct MayorCommand
    {
        public MayorCommand(BuildTool tool, Vec2i from, Vec2i to)
        {
            Tool = tool;
            From = from;
            To = to;
        }

        public BuildTool Tool { get; }
        public Vec2i From { get; }
        public Vec2i To { get; }

        public override string ToString() => $"{Tool} {From} → {To}";
    }

    /// <summary>
    /// 操縦役（撮影・テスト・既定値の測定・ビルド前の検証で使う）。固定マップの西側（川の手前）に、入口の行から上下へ
    /// 3 行おきの電線つき道路と、x = 1 の縦の電線つき道路を引き、道路に挟まれた 2 行の帯に需要の高い種類から区画を塗る。
    /// 発電所は下の端（y 0〜1）に並べ、停電しそうなら足す。判断は試合の状態だけから決める（内部の計画を持たない）ので、複製した試合でも同じ手になる。
    /// Flow を通すときは、人と同じドラッグの意図を送り、送った建設が狙いどおりに受理されたか（道具・範囲・試合）を記録で確かめる（048・061）。
    /// </summary>
    public sealed class Mayor
    {
        public const int MinX = 2;
        public const int MaxX = 15;
        public const int ConnectorX = 1;

        /// <summary>道路の行（展開する順）。</summary>
        public static readonly IReadOnlyList<int> RoadRows = Array.AsReadOnly(new[] { 11, 14, 2, 8, 17, 5, 20, 23 });

        /// <summary>区画の帯（下の行。上の行は +1）と、その帯に要る道路の行（展開する順）。</summary>
        public static readonly IReadOnlyList<(int Row, int Below, int Above)> Bands = Array.AsReadOnly(new[]
        {
            (12, 11, 14), (9, 8, 11), (15, 14, 17), (6, 5, 8), (18, 17, 20), (3, 2, 5), (21, 20, 23),
        });

        /// <summary>発電所の置き場（左下）。</summary>
        public static readonly IReadOnlyList<Vec2i> PlantSlots = Array.AsReadOnly(new[]
        {
            new Vec2i(2, 0), new Vec2i(4, 0), new Vec2i(6, 0), new Vec2i(8, 0), new Vec2i(10, 0), new Vec2i(12, 0), new Vec2i(14, 0),
        });

        private readonly List<string> _failures = new();
        /// <summary>送った建設が実行されないまま、この回数だけ <see cref="Next"/> を呼んだら行方不明とする。</summary>
        public const int MaxWait = 30;

        private int _pending = -1;
        private int _pendingPick;
        private int _pendingSerial;
        private long _pendingTicks;
        private long _pendingCost;
        private int[] _pendingTiles = Array.Empty<int>();
        private int _pendingStep;
        private MayorCommand _pendingCommand;
        private CityFlow? _flow;
        private int _serial = -1;
        private long _nextDecision;
        private int _steps;

        public Mayor(MayorStrategy strategy = MayorStrategy.Balanced, int decisionTicks = 5)
        {
            if (decisionTicks < 1) { throw new ArgumentOutOfRangeException(nameof(decisionTicks)); }
            Strategy = strategy;
            DecisionTicks = decisionTicks;
        }

        public MayorStrategy Strategy { get; }

        /// <summary>判断の間隔（Core の Tick）。</summary>
        public int DecisionTicks { get; }

        /// <summary>送った建設が狙いどおりに受理されなかった記録（空であるべき）。</summary>
        public IReadOnlyList<string> Failures => _failures;

        /// <summary>送った建設の数。<c>Sent = Accepted + Rejected + Mismatched + Changed + Dropped + Missing + (Pending ? 1 : 0)</c>。</summary>
        public int Sent { get; private set; }

        /// <summary>狙いどおりの道具・範囲・試合で受理され、置いたマスと費用が送った時点の見積もりと一致した。</summary>
        public int Accepted { get; private set; }

        /// <summary>Core が拒否した。</summary>
        public int Rejected { get; private set; }

        /// <summary>別の建設・別の試合になった、または送った時点と同じ Tick なのに置いたマスか費用が見積もりと違った。</summary>
        public int Mismatched { get; private set; }

        /// <summary>受理されたが、送ってから Tick が進んで地図が変わり、置いたマスか費用が見積もりと違った（計画時点から状態が変化した）。</summary>
        public int Changed { get; private set; }

        /// <summary>送った建設が、画面が替わらないまま <see cref="MaxWait"/> 回待っても実行されなかった。</summary>
        public int Missing { get; private set; }

        /// <summary>送ったが画面が替わって捨てられた（届かなかった）建設の数。</summary>
        public int Dropped { get; private set; }

        /// <summary>送った建設の結果をまだ確かめていない。</summary>
        public bool Pending => _pending >= 0;

        // ---- 判断（試合の状態だけから決める） ----

        /// <summary>次の建設（今は待つなら null）。</summary>
        public static MayorCommand? Decide(CityRun run, MayorStrategy strategy)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (run.Finished) { return null; }
            var rules = run.Rules;
            var reserve = Math.Max(200L, run.Upkeep * 3L);

            // 1. 入口の行・縦の道路・下の行（発電所をつなぐ）・入口の上の行
            foreach (var cmd in Infrastructure(run, 0, 3))
            {
                return Affordable(run, cmd, 0);
            }

            // 2. 電力：停電がある・余裕が少ないなら発電所を足す（足りなければ貯める）
            var conn = run.Connectivity;
            if (strategy != MayorStrategy.NoPlant && (conn.ShortZones > 0 || conn.Zones + 8 > conn.Capacity))
            {
                var slot = NextPlantSlot(run);
                if (slot is { } s)
                {
                    var plant = new MayorCommand(BuildTool.Plant, s, s);
                    return run.Funds >= rules.PlantCost + reserve ? plant : (MayorCommand?)null;
                }
            }

            // 3. 区画：需要の高い種類から、未発達の区画が少ないときだけ塗る
            var kinds = new List<int> { Zones.Residential, Zones.Commercial, Zones.Industrial };
            kinds.Sort((a, b) => run.Demand(b) != run.Demand(a) ? run.Demand(b).CompareTo(run.Demand(a)) : a.CompareTo(b));
            foreach (var kind in kinds)
            {
                if (strategy == MayorStrategy.ResidentialOnly && kind != Zones.Residential) { continue; }
                if (run.Demand(kind) <= 0 || Undeveloped(run, kind) >= 6) { continue; }
                var lots = NextLots(run);
                if (lots is { } l)
                {
                    var tool = kind switch
                    {
                        Zones.Residential => BuildTool.Residential,
                        Zones.Commercial => BuildTool.Commercial,
                        _ => BuildTool.Industrial,
                    };
                    return Affordable(run, new MayorCommand(tool, l.From, l.To), reserve);
                }

                // 4. 空き地がなければ次の帯の道路を引く
                foreach (var cmd in Infrastructure(run, 0, RoadRows.Count))
                {
                    return Affordable(run, cmd, reserve);
                }

                return null;
            }

            return null;
        }

        /// <summary>今の地図で受け付けられ（置けるマスがあり）、費用と予備費を払えるなら建てる。</summary>
        private static MayorCommand? Affordable(CityRun run, MayorCommand cmd, long reserve)
        {
            var plan = run.Plan(cmd.Tool, cmd.From, cmd.To);
            if (!run.CanBuild(cmd.Tool, cmd.From, cmd.To).Accepted) { return null; }
            return run.Funds >= plan.Cost + reserve ? cmd : (MayorCommand?)null;
        }

        /// <summary>道路の行 <paramref name="first"/>〜<paramref name="count"/> − 1 と縦の道路のうち、まだ足りない最初の 1 回分。</summary>
        private static IEnumerable<MayorCommand> Infrastructure(CityRun run, int first, int count)
        {
            var entrance = run.Rules.Entrance / CityConfig.Width;
            for (var k = first; k < count && k < RoadRows.Count; k++)
            {
                var y = RoadRows[k];

                // 縦の道路を、入口の行からこの行まで伸ばす
                foreach (var cmd in Segment(run, new Vec2i(ConnectorX, Math.Min(entrance, y)), new Vec2i(ConnectorX, Math.Max(entrance, y)))) { yield return cmd; }
                foreach (var cmd in Segment(run, new Vec2i(ConnectorX, y), new Vec2i(MaxX, y))) { yield return cmd; }
            }
        }

        /// <summary>電線つき道路の区間で、道路・電線の足りない方。</summary>
        private static IEnumerable<MayorCommand> Segment(CityRun run, Vec2i from, Vec2i to)
        {
            bool road = true, line = true;
            foreach (var i in CityRun.LinePath(from, to))
            {
                if (run.Rules.GroundAt(i) != Ground.Land) { continue; }
                road &= run.Tile(i).HasRoad;
                line &= run.Tile(i).HasLine;
            }

            if (!road) { yield return new MayorCommand(BuildTool.Road, from, to); }
            if (!line) { yield return new MayorCommand(BuildTool.Line, from, to); }
        }

        private static Vec2i? NextPlantSlot(CityRun run)
        {
            foreach (var s in PlantSlots)
            {
                if (!run.Plan(BuildTool.Plant, s, s).IsEmpty) { return s; }
            }

            return null;
        }

        /// <summary>種類ごとの段階 0 の区画の数。</summary>
        private static int Undeveloped(CityRun run, int kind)
        {
            var n = 0;
            for (var i = 0; i < CityConfig.Width * CityConfig.Height; i++)
            {
                var t = run.Tile(i);
                if (t.IsZone && Zones.KindOf(t.Facility) == kind && t.Level == 0) { n++; }
            }

            return n;
        }

        /// <summary>道路のできた帯の中で、最初の空き地から同じ行に並ぶ最大 4 マス。</summary>
        private static (Vec2i From, Vec2i To)? NextLots(CityRun run)
        {
            foreach (var (row, below, above) in Bands)
            {
                if (!RowBuilt(run, below) || !RowBuilt(run, above)) { continue; }
                for (var y = row; y <= row + 1; y++)
                {
                    for (var x = MinX; x <= MaxX; x++)
                    {
                        if (!Free(run, x, y)) { continue; }
                        var end = x;
                        while (end + 1 <= MaxX && end - x < 3 && Free(run, end + 1, y)) { end++; }
                        return (new Vec2i(x, y), new Vec2i(end, y));
                    }
                }
            }

            return null;
        }

        private static bool Free(CityRun run, int x, int y) => run.Rules.GroundAt(CityRules.Index(x, y)) == Ground.Land && run.Tile(x, y).Facility == Facility.None;

        private static bool RowBuilt(CityRun run, int y)
        {
            for (var x = ConnectorX; x <= MaxX; x++)
            {
                var t = run.Tile(x, y);
                if (!t.HasRoad || !t.HasLine) { return false; }
            }

            return true;
        }

        // ---- Core を直接動かす（測定） ----

        /// <summary>Core だけで 1 試合を最後まで進める（測定・テスト）。</summary>
        public static CityRun PlayCore(CityRules rules, int seed, MayorStrategy strategy, int decisionTicks = 5, Action<CityRun>? onMonth = null)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (decisionTicks < 1) { throw new ArgumentOutOfRangeException(nameof(decisionTicks)); }
            var run = new CityRun(rules, seed);
            var month = 0;
            while (!run.Finished)
            {
                if (run.Ticks % decisionTicks == 0 && Decide(run, strategy) is { } cmd)
                {
                    var o = run.Build(cmd.Tool, cmd.From, cmd.To);
                    if (!o.Accepted) { throw new InvalidOperationException($"操縦役の建設が拒否されました：{cmd}（{o}）"); }
                }

                run.Tick();
                if (run.Month != month)
                {
                    month = run.Month;
                    onMonth?.Invoke(run);
                }
            }

            return run;
        }

        // ---- Flow を通す（撮影・テスト・ビルド前の検証） ----

        /// <summary>
        /// Flow に送る意図。タイトルでは「はじめる」、試合では判断の間隔ごとに建設を 1 つ（前に送った建設を確かめてから）。
        /// 結果の画面では何もしない（再プレイはテストと撮影が決める）。
        /// </summary>
        public IReadOnlyList<Intent> Next(CityFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (!ReferenceEquals(_flow, flow))
            {
                // 別の Flow に使い回したら、前の Flow の判断の時刻と保留を捨てる（同じ試合番号でも別の試合）
                if (Pending) { Dropped++; }
                _flow = flow;
                _pending = -1;
                _serial = -1;
                _nextDecision = 0;
            }

            _steps++;
            Verify(flow);
            var list = new List<Intent>();
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    if (flow.MenuCursor != CityFlow.TitleStart) { list.Add(Intent.Press(InputKey.Up)); }
                    else { list.Add(Intent.Press(InputKey.Confirm)); }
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
                _serial = flow.Serial;
                _nextDecision = 0;
            }

            if (Pending || run.Ticks < _nextDecision) { return list; }
            _nextDecision = run.Ticks + DecisionTicks;
            if (Decide(run, Strategy) is not { } cmd) { return list; }
            var plan = run.Plan(cmd.Tool, cmd.From, cmd.To);
            _pending = flow.Executed + 1;
            _pendingPick = flow.PickVersion;
            _pendingSerial = flow.Serial;
            _pendingTicks = run.Ticks;
            _pendingCost = plan.Cost;
            _pendingTiles = new int[plan.Tiles.Count];
            for (var i = 0; i < _pendingTiles.Length; i++) { _pendingTiles[i] = plan.Tiles[i]; }
            _pendingStep = _steps;
            _pendingCommand = cmd;
            Sent++;
            list.Add(Intent.Drag(cmd.Tool, cmd.From, cmd.To, flow.PickVersion));
            return list;
        }

        /// <summary>
        /// 送った建設の結果を確かめて、受理・拒否・取り違え・状態の変化・届かず・行方不明のどれか 1 つに数える。
        /// 受理は、送った時点の試合・道具・範囲が一致し、置いたマスと費用が送った時点の見積もりと一致したときだけ。
        /// </summary>
        public void Verify(CityFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (!Pending) { return; }
            if (flow.Executed < _pending)
            {
                // 画面が替わって捨てられた（一時停止・フォーカス喪失・試合の終わり）なら届かなかったと数える
                if (flow.PickVersion != _pendingPick || flow.Serial != _pendingSerial)
                {
                    _pending = -1;
                    Dropped++;
                }
                else if (_steps - _pendingStep > MaxWait)
                {
                    _pending = -1;
                    Missing++;
                    _failures.Add($"建設 {_pendingCommand} が {MaxWait} 回待っても実行されません");
                }

                return;
            }

            var record = flow.Find(_pending);
            var cmd = _pendingCommand;
            _pending = -1;
            if (record is not { } r)
            {
                Mismatched++;
                _failures.Add($"建設 {cmd} の記録がありません");
                return;
            }

            if (r.Tool != cmd.Tool || r.From != cmd.From || r.To != cmd.To || r.Serial != _pendingSerial)
            {
                Mismatched++;
                _failures.Add($"建設 {cmd}（試合 {_pendingSerial}）が別の建設 {r} になりました");
                return;
            }

            if (!r.Outcome.Accepted)
            {
                Rejected++;
                _failures.Add($"建設 {r} が拒否されました");
                return;
            }

            if (r.Cost == _pendingCost && SameTiles(r.Tiles, _pendingTiles))
            {
                Accepted++;
                return;
            }

            if (r.Ticks == _pendingTicks)
            {
                Mismatched++;
                _failures.Add($"建設 {r} の置いたマス・費用が送った時点の見積もり（{_pendingTiles.Length} マス・{_pendingCost} 円）と違います");
                return;
            }

            Changed++;
        }

        private static bool SameTiles(IReadOnlyList<int> a, int[] b)
        {
            if (a.Count != b.Length) { return false; }
            for (var i = 0; i < b.Length; i++)
            {
                if (a[i] != b[i]) { return false; }
            }

            return true;
        }
    }
}
