#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 路線の描画（Prefab）。セクションごとの線（LineRenderer。両端を少し縮めて閉塞の継ぎ目を見せる）、単線区間の向きの矢印、信号の灯と輪、
    /// 列車の帯と先頭の矢印を、描画順を分けた部品で持つ。部品の位置は Core の模式図から <see cref="SectionLine"/>・<see cref="SignalWorld"/>・<see cref="ArrowWorld"/>
    /// で決め、Prefab に置いてある（プレイ前から Scene ビューで見える）。照合（<see cref="Mismatch"/>）は同じ関数の値と比べる（027）。
    /// 毎フレーム Flow の状態をそのまま描く（補間しない）。
    /// <list type="bullet">
    /// <item>セクションの色：列車が占有＝赤、予約＝緑、待ちの進路＝橙、空き＝灰。</item>
    /// <item>信号の灯：進行＝緑、停止＝赤、出口の境界＝灰。輪：選んだ始点＝黄、待ちの進路がある＝橙、選んだ始点から行ける行き先＝水色。</item>
    /// </list>
    /// </summary>
    public sealed class TansenStage : MonoBehaviour
    {
        public const int TrackOrder = 1;
        public const int ArrowOrder = 2;
        public const int TrainOrder = 3;
        public const int HeadOrder = 4;
        public const int RingOrder = 5;
        public const int LampOrder = 6;

        public const float TrackWidth = 0.09f;
        public const float TrainWidth = 0.2f;

        /// <summary>閉塞の継ぎ目として、セクションの線の両端を縮める長さ。</summary>
        public const float JointGap = 0.035f;

        /// <summary>信号の灯の、セクションの端からの位置（進行方向の手前へ・線路の脇へ）。</summary>
        public const float SignalBack = 0.12f;

        public const float SignalSide = 0.22f;

        /// <summary>単線の向きの矢印の、線路からの高さ。</summary>
        public const float ArrowRise = 0.34f;

        public const float SignalPickRadius = 0.16f;
        public const float SectionPickRadius = 0.15f;
        public const int MaxTrainPoints = 32;

        public static readonly Color FreeColor = new(0.42f, 0.46f, 0.54f, 1f);
        public static readonly Color ReservedColor = new(0.30f, 0.86f, 0.46f, 1f);
        public static readonly Color OccupiedColor = new(0.92f, 0.30f, 0.28f, 1f);
        public static readonly Color PendingColor = new(0.96f, 0.68f, 0.22f, 1f);
        public static readonly Color ProceedLamp = new(0.36f, 1f, 0.50f, 1f);
        public static readonly Color StopLamp = new(1f, 0.30f, 0.26f, 1f);
        public static readonly Color ExitLamp = new(0.55f, 0.58f, 0.64f, 1f);
        public static readonly Color SelectedRing = new(1f, 0.88f, 0.30f, 1f);
        public static readonly Color PendingRing = new(0.96f, 0.62f, 0.18f, 1f);
        public static readonly Color CandidateRing = new(0.40f, 0.85f, 1f, 1f);
        public static readonly Color ArrowColor = new(0.30f, 0.86f, 0.46f, 0.9f);

        /// <summary>列車の色（橙・空色・桃・黄緑）。HUD の表と同じ。</summary>
        public static readonly Color[] TrainColors =
        {
            new(1f, 0.60f, 0.20f, 1f), new(0.36f, 0.72f, 1f, 1f), new(0.96f, 0.46f, 0.76f, 1f), new(0.76f, 0.92f, 0.30f, 1f),
        };

        [SerializeField] private LineRenderer[] _sections = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _arrows = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _lamps = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _rings = Array.Empty<SpriteRenderer>();
        [SerializeField] private LineRenderer[] _trains = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _heads = Array.Empty<SpriteRenderer>();

        private readonly Vector3[] _points = new Vector3[MaxTrainPoints];
        private bool[] _pending = Array.Empty<bool>();
        private Heading[] _headings = Array.Empty<Heading>();

        public LineRenderer[] Sections => _sections;

        public SpriteRenderer[] Arrows => _arrows;

        public SpriteRenderer[] Lamps => _lamps;

        public SpriteRenderer[] Rings => _rings;

        public LineRenderer[] Trains => _trains;

        public SpriteRenderer[] Heads => _heads;

        /// <summary>最後に描いた列車の先頭のワールドの点（線路の上にいなければ null）。</summary>
        public Vector3? HeadWorld(int train) => train >= 0 && train < _heads.Length && _heads[train].enabled ? _heads[train].transform.position : null;

        private void Awake()
        {
            // Sprites/Default は SpriteRenderer が渡す色（_RendererColor）と反転（_Flip）を掛ける。LineRenderer は渡さないので明示的に渡す（030）
            var block = new MaterialPropertyBlock();
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            foreach (var lr in _sections) { lr.SetPropertyBlock(block); }
            foreach (var lr in _trains) { lr.SetPropertyBlock(block); }
        }

        /// <summary>単線区間の数（セクションの <see cref="Section.Group"/> の最大 + 1）。</summary>
        public static int GroupCount(TrackLayout layout)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var groups = 0;
            for (var s = 0; s < layout.SectionCount; s++) { groups = Math.Max(groups, layout.SectionAt(s).Group + 1); }
            return groups;
        }

        /// <summary>セクションの模式図の折れ線（西 → 東）のワールドの点。</summary>
        public static Vector3[] SectionPoints(TrackLayout layout, int section)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var points = layout.SectionAt(section).Points;
            var world = new Vector3[points.Count];
            for (var i = 0; i < world.Length; i++) { world[i] = TansenLayout.ToWorld(points[i]); }
            return world;
        }

        /// <summary>セクションの線（両端を <see cref="JointGap"/> だけ縮めた折れ線）。</summary>
        public static Vector3[] SectionLine(TrackLayout layout, int section)
        {
            var p = SectionPoints(layout, section);
            var n = p.Length;
            p[0] = Vector3.MoveTowards(p[0], p[1], JointGap);
            p[n - 1] = Vector3.MoveTowards(p[n - 1], p[n - 2], JointGap);
            return p;
        }

        /// <summary>セクションの西の端から <paramref name="mm"/> の点（折れ線の長さの割合で置く）。</summary>
        public static Vector3 PointAt(TrackLayout layout, int section, long mm)
        {
            var p = SectionPoints(layout, section);
            var total = 0f;
            for (var i = 1; i < p.Length; i++) { total += Vector3.Distance(p[i - 1], p[i]); }
            var target = total * Mathf.Clamp01((float)((double)mm / layout.SectionAt(section).Length));
            for (var i = 1; i < p.Length; i++)
            {
                var d = Vector3.Distance(p[i - 1], p[i]);
                if (target <= d || i == p.Length - 1) { return Vector3.Lerp(p[i - 1], p[i], d <= 0f ? 0f : Mathf.Clamp01(target / d)); }
                target -= d;
            }

            return p[p.Length - 1];
        }

        /// <summary>
        /// 信号の灯の位置：セクションの進む向きの端（3 点以上の折れ線なら番線の直線部の端）から手前へ <see cref="SignalBack"/>、
        /// 東行きは線路の上、西行きは下へ <see cref="SignalSide"/>。
        /// </summary>
        public static Vector3 SignalWorld(TrackLayout layout, int signal)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var s = layout.SignalAt(signal);
            var p = SectionPoints(layout, s.Section);
            var n = p.Length;
            return s.Heading == Heading.East
                ? (n > 2 ? p[n - 2] : p[n - 1]) + new Vector3(-SignalBack, SignalSide, 0f)
                : (n > 2 ? p[1] : p[0]) + new Vector3(SignalBack, -SignalSide, 0f);
        }

        /// <summary>単線区間の向きの矢印の位置：区間の最初のセクションの中点の上。</summary>
        public static Vector3 ArrowWorld(TrackLayout layout, int group)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            for (var s = 0; s < layout.SectionCount; s++)
            {
                if (layout.SectionAt(s).Group != group) { continue; }
                var p = SectionPoints(layout, s);
                return ((p[0] + p[p.Length - 1]) / 2f) + new Vector3(0f, ArrowRise, 0f);
            }

            throw new ArgumentOutOfRangeException(nameof(group));
        }

        /// <summary>ワールドの点に最も近い信号（<see cref="SignalPickRadius"/> 以内、なければ -1）。</summary>
        public static int HitSignal(TrackLayout layout, Vector2 world)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var best = -1;
            var bestDistance = SignalPickRadius;
            for (var s = 0; s < layout.SignalCount; s++)
            {
                var d = Vector2.Distance(world, SignalWorld(layout, s));
                if (d > bestDistance) { continue; }
                best = s;
                bestDistance = d;
            }

            return best;
        }

        /// <summary>ワールドの点に最も近いセクション（線から <see cref="SectionPickRadius"/> 以内、なければ -1）。</summary>
        public static int HitSection(TrackLayout layout, Vector2 world)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var best = -1;
            var bestDistance = SectionPickRadius;
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var p = SectionPoints(layout, s);
                for (var i = 1; i < p.Length; i++)
                {
                    var d = DistanceToSegment(world, p[i - 1], p[i]);
                    if (d > bestDistance) { continue; }
                    best = s;
                    bestDistance = d;
                }
            }

            return best;
        }

        /// <summary>セクションをクリックするための点（折れ線の長さの中央）。</summary>
        public static Vector3 SectionMiddle(TrackLayout layout, int section) => PointAt(layout, section, layout.SectionAt(section).Length / 2);

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude <= 0f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + (ab * t));
        }

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            var layout = StandardLayout.Create();
            if (_sections.Length != layout.SectionCount) { return $"セクションの線は {layout.SectionCount} 本"; }
            for (var s = 0; s < _sections.Length; s++)
            {
                var lr = _sections[s];
                if (lr == null || lr.sortingOrder != TrackOrder || !lr.useWorldSpace || lr.sharedMaterial == null) { return $"セクション {s} の線がありません"; }
                var line = SectionLine(layout, s);
                if (lr.positionCount != line.Length) { return $"セクション {layout.SectionAt(s).Name} の点の数が模式図と違います"; }
                for (var i = 0; i < line.Length; i++)
                {
                    if ((lr.GetPosition(i) - line[i]).sqrMagnitude > 1e-6f) { return $"セクション {layout.SectionAt(s).Name} の線が模式図と違います"; }
                }
            }

            var groups = GroupCount(layout);
            if (_arrows.Length != groups) { return $"向きの矢印は {groups} 個"; }
            for (var g = 0; g < groups; g++)
            {
                if (_arrows[g] == null || _arrows[g].sprite == null || _arrows[g].sortingOrder != ArrowOrder) { return $"向きの矢印 {g} がありません"; }
                if ((_arrows[g].transform.position - ArrowWorld(layout, g)).sqrMagnitude > 1e-6f) { return $"向きの矢印 {g} の位置が違います"; }
            }

            if (_lamps.Length != layout.SignalCount || _rings.Length != layout.SignalCount) { return $"信号の灯と輪は {layout.SignalCount} 個"; }
            for (var s = 0; s < layout.SignalCount; s++)
            {
                var at = SignalWorld(layout, s);
                if (_lamps[s] == null || _lamps[s].sprite == null || _lamps[s].sortingOrder != LampOrder) { return $"信号 {layout.SignalAt(s).Name} の灯がありません"; }
                if (_rings[s] == null || _rings[s].sprite == null || _rings[s].sortingOrder != RingOrder) { return $"信号 {layout.SignalAt(s).Name} の輪がありません"; }
                if ((_lamps[s].transform.position - at).sqrMagnitude > 1e-6f || (_rings[s].transform.position - at).sqrMagnitude > 1e-6f) { return $"信号 {layout.SignalAt(s).Name} の位置が違います"; }
            }

            if (_trains.Length != RailConfig.MaxTrains || _heads.Length != RailConfig.MaxTrains) { return $"列車の部品は {RailConfig.MaxTrains} 本ぶん"; }
            for (var t = 0; t < RailConfig.MaxTrains; t++)
            {
                if (_trains[t] == null || _trains[t].sortingOrder != TrainOrder || !_trains[t].useWorldSpace || _trains[t].sharedMaterial == null) { return $"列車 {t} の帯がありません"; }
                if (_heads[t] == null || _heads[t].sprite == null || _heads[t].sortingOrder != HeadOrder) { return $"列車 {t} の先頭がありません"; }
            }

            return null;
        }

        /// <summary>今の Flow を描く。タイトル・遊び方では試合を描かない（空いた路線と停止の信号）。</summary>
        public void Show(DispatchFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var layout = flow.Layout;
            var run = flow.Screen is FlowScreen.Title or FlowScreen.HowTo ? null : flow.Run;
            if (_pending.Length != layout.SectionCount) { _pending = new bool[layout.SectionCount]; }
            Array.Clear(_pending, 0, _pending.Length);
            if (_headings.Length != RailConfig.MaxTrains) { _headings = new Heading[RailConfig.MaxTrains]; }

            if (run != null)
            {
                for (var s = 0; s < layout.SignalCount; s++)
                {
                    var p = run.PendingAt(s);
                    if (p < 0) { continue; }
                    foreach (var section in layout.RouteAt(p).Sections) { _pending[section] = true; }
                }
            }

            for (var s = 0; s < _sections.Length; s++)
            {
                var color = FreeColor;
                if (run != null)
                {
                    if (run.IsOccupied(s)) { color = OccupiedColor; }
                    else if (run.OwnerOf(s) >= 0) { color = ReservedColor; }
                    else if (_pending[s]) { color = PendingColor; }
                }

                _sections[s].startColor = color;
                _sections[s].endColor = color;
            }

            ShowTrains(run, layout);
            ShowArrows(run, layout);
            ShowSignals(flow, run, layout);
        }

        private void ShowTrains(RailRun? run, TrackLayout layout)
        {
            for (var t = 0; t < _trains.Length; t++)
            {
                var lr = _trains[t];
                var head = _heads[t];
                if (run == null || t >= run.TrainCount)
                {
                    lr.enabled = false;
                    head.enabled = false;
                    continue;
                }

                var view = run.TrainAt(t);
                _headings[t] = view.Heading;
                if (view.Phase != TrainPhase.Running || view.Body.Count == 0)
                {
                    lr.enabled = false;
                    head.enabled = false;
                    continue;
                }

                var n = BodyPoints(layout, view, _points);
                lr.positionCount = n;
                lr.SetPositions(_points);
                var color = TrainColors[t];
                lr.startColor = color;
                lr.endColor = color;
                lr.enabled = true;
                head.transform.position = _points[n - 1];
                head.flipX = view.Heading == Heading.West;
                head.color = color;
                head.enabled = true;
            }
        }

        /// <summary>列車の体の折れ線（最後尾 → 先頭）を <paramref name="points"/> に書き、点の数を返す。</summary>
        public static int BodyPoints(TrackLayout layout, TrainView view, Vector3[] points)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            if (points == null) { throw new ArgumentNullException(nameof(points)); }
            var n = 0;
            var east = view.Heading == Heading.East;
            foreach (var part in view.Body)
            {
                var section = layout.SectionAt(part.Section);
                var corners = SectionPoints(layout, part.Section);
                var from = east ? part.From : part.To;
                var to = east ? part.To : part.From;
                Add(PointAt(layout, part.Section, from));

                // 体の範囲に入る折れ線の角（進む順）
                var total = 0f;
                var lengths = new float[corners.Length];
                for (var i = 1; i < corners.Length; i++)
                {
                    total += Vector3.Distance(corners[i - 1], corners[i]);
                    lengths[i] = total;
                }

                for (var k = 1; k < corners.Length - 1; k++)
                {
                    var i = east ? k : corners.Length - 1 - k;
                    var mm = total <= 0f ? 0f : lengths[i] / total * section.Length;
                    if (mm > Math.Min(from, to) && mm < Math.Max(from, to)) { Add(corners[i]); }
                }

                Add(PointAt(layout, part.Section, to));
            }

            return n;

            void Add(Vector3 p)
            {
                if (n > 0 && (points[n - 1] - p).sqrMagnitude < 1e-8f) { return; }
                if (n < points.Length) { points[n++] = p; }
            }
        }

        private void ShowArrows(RailRun? run, TrackLayout layout)
        {
            for (var g = 0; g < _arrows.Length; g++)
            {
                var arrow = _arrows[g];
                arrow.enabled = false;
                if (run == null) { continue; }
                for (var s = 0; s < layout.SectionCount; s++)
                {
                    var owner = run.OwnerOf(s);
                    if (layout.SectionAt(s).Group != g || owner < 0) { continue; }
                    arrow.enabled = true;
                    arrow.flipX = _headings[owner] == Heading.West;
                    arrow.color = ArrowColor;
                    break;
                }
            }
        }

        private void ShowSignals(DispatchFlow flow, RailRun? run, TrackLayout layout)
        {
            var selected = run != null && flow.Screen == FlowScreen.Running ? flow.SelectedSignal : -1;
            for (var s = 0; s < _lamps.Length; s++)
            {
                var exit = layout.RoutesFrom(s).Count == 0;
                _lamps[s].color = exit ? ExitLamp : run != null && run.AspectOf(s) == Aspect.Proceed ? ProceedLamp : StopLamp;
                var ring = _rings[s];
                ring.enabled = false;
                if (run == null) { continue; }
                if (s == selected) { Ring(ring, SelectedRing); }
                else if (run.PendingAt(s) >= 0) { Ring(ring, PendingRing); }
            }

            if (selected < 0) { return; }
            foreach (var route in layout.RoutesFrom(selected))
            {
                var to = layout.RouteAt(route).To;
                if (to != selected && !_rings[to].enabled) { Ring(_rings[to], CandidateRing); }
            }
        }

        private static void Ring(SpriteRenderer ring, Color color)
        {
            ring.color = color;
            ring.enabled = true;
        }
    }
}
