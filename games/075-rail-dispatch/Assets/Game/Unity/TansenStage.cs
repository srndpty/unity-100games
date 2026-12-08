#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 路線の描画（Prefab）。セクションごとの線（LineRenderer。両端を少し縮めて閉塞の継ぎ目を見せる）、単線区間の向きの矢印、
    /// 信号（台座と向きの三角の灯。表示だけでクリックしない）、列車の帯と先頭の矢印と光（選択・指示待ち）、行き先の印（番線と出口の上の◆）を、
    /// 描画順を分けた部品で持つ。部品の位置は Core の模式図から <see cref="SectionLine"/>・<see cref="SignalWorld"/>・<see cref="ArrowWorld"/>・<see cref="MarkerWorld"/>
    /// で決め、Prefab に置いてある（プレイ前から Scene ビューで見える）。照合（<see cref="Mismatch"/>）は同じ関数の値と比べる（027）。
    /// 毎フレーム Flow の状態をそのまま描く（補間しない）。
    /// <list type="bullet">
    /// <item>セクションの色：列車が占有＝赤、開通（進路の予約）＝緑、行程の予約（空いたら開通）＝橙、空き＝灰。</item>
    /// <item>信号の灯：進行＝緑、停止＝赤。三角は列車の進む向き。出口の境界の信号は出さない。</item>
    /// <item>列車の光：選んだ列車＝黄、指示待ちの列車＝白（薄い）。</item>
    /// <item>行き先の印：選んだ列車の行き先ごとに、今開通できる＝緑、他の列車のせいで予約になる＝橙。</item>
    /// </list>
    /// </summary>
    public sealed class TansenStage : MonoBehaviour
    {
        public const int TrackOrder = 1;
        public const int ArrowOrder = 2;
        public const int GlowOrder = 3;
        public const int TrainOrder = 4;
        public const int HeadOrder = 5;
        public const int MarkerOrder = 6;
        public const int PlateOrder = 7;
        public const int LampOrder = 8;

        public const float TrackWidth = 0.09f;
        public const float TrainWidth = 0.2f;
        public const float GlowWidth = 0.44f;

        /// <summary>閉塞の継ぎ目として、セクションの線の両端を縮める長さ。</summary>
        public const float JointGap = 0.035f;

        /// <summary>信号の位置の、セクションの端からの距離（進行方向の手前へ・線路の脇へ）。</summary>
        public const float SignalBack = 0.14f;

        public const float SignalSide = 0.24f;

        /// <summary>単線の向きの矢印の、線路からの高さ。</summary>
        public const float ArrowRise = 0.34f;

        public const float MarkerPickRadius = 0.3f;
        public const float TrainPickRadius = 0.22f;
        public const float SectionPickRadius = 0.15f;
        public const int MaxTrainPoints = 32;

        public static readonly Color FreeColor = new(0.42f, 0.46f, 0.54f, 1f);
        public static readonly Color ReservedColor = new(0.30f, 0.86f, 0.46f, 1f);
        public static readonly Color OccupiedColor = new(0.92f, 0.30f, 0.28f, 1f);
        public static readonly Color BookedColor = new(0.96f, 0.64f, 0.20f, 1f);
        public static readonly Color ProceedLamp = new(0.36f, 1f, 0.50f, 1f);
        public static readonly Color StopLamp = new(1f, 0.30f, 0.26f, 1f);
        public static readonly Color ArrowColor = new(0.30f, 0.86f, 0.46f, 0.9f);
        public static readonly Color SelectedGlow = new(1f, 0.88f, 0.30f, 0.75f);
        public static readonly Color WaitingGlow = new(1f, 1f, 1f, 0.3f);
        public static readonly Color MarkerClear = new(0.36f, 0.94f, 0.50f, 1f);
        public static readonly Color MarkerBook = new(0.98f, 0.66f, 0.20f, 1f);

        /// <summary>列車の色（橙・空色・桃・黄緑）。HUD の表と同じ。</summary>
        public static readonly Color[] TrainColors =
        {
            new(1f, 0.60f, 0.20f, 1f), new(0.36f, 0.72f, 1f, 1f), new(0.96f, 0.46f, 0.76f, 1f), new(0.76f, 0.92f, 0.30f, 1f),
        };

        [SerializeField] private LineRenderer[] _sections = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _arrows = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _plates = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _lamps = Array.Empty<SpriteRenderer>();
        [SerializeField] private LineRenderer[] _glows = Array.Empty<LineRenderer>();
        [SerializeField] private LineRenderer[] _trains = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _heads = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _markers = Array.Empty<SpriteRenderer>();

        private readonly Vector3[] _points = new Vector3[MaxTrainPoints];
        private Heading[] _headings = Array.Empty<Heading>();
        private int[] _markerSections = Array.Empty<int>();

        public LineRenderer[] Sections => _sections;

        public SpriteRenderer[] Arrows => _arrows;

        public SpriteRenderer[] Plates => _plates;

        public SpriteRenderer[] Lamps => _lamps;

        public LineRenderer[] Glows => _glows;

        public LineRenderer[] Trains => _trains;

        public SpriteRenderer[] Heads => _heads;

        /// <summary>行き先の印（<see cref="MarkerSections"/> の順）。</summary>
        public SpriteRenderer[] Markers => _markers;

        private void Awake()
        {
            // Sprites/Default は SpriteRenderer が渡す色（_RendererColor）と反転（_Flip）を掛ける。LineRenderer は渡さないので明示的に渡す（030）
            var block = new MaterialPropertyBlock();
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            foreach (var lr in _sections) { lr.SetPropertyBlock(block); }
            foreach (var lr in _glows) { lr.SetPropertyBlock(block); }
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

        /// <summary>行き先の印を置くセクション（行程の終わりになる番線と境界の引き上げ線）。番号の順。</summary>
        public static int[] MarkerSections(TrackLayout layout)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var sections = new List<int>();
            for (var s = 0; s < layout.SectionCount; s++)
            {
                if (layout.SectionAt(s).Kind is SectionKind.Platform or SectionKind.Portal) { sections.Add(s); }
            }

            return sections.ToArray();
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
        /// 信号の位置：セクションの進む向きの端（3 点以上の折れ線なら番線の直線部の端）から手前へ <see cref="SignalBack"/>、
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

        /// <summary>信号を描くか（出口の境界の信号は進路の始めにならないので描かない）。</summary>
        public static bool ShowsSignal(TrackLayout layout, int signal)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            return layout.RoutesFrom(signal).Count > 0;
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

        /// <summary>行き先の印の位置：番線・引き上げ線の折れ線の長さの中央（線路の上）。</summary>
        public static Vector3 MarkerWorld(TrackLayout layout, int section) => SectionMiddle(layout, section);

        /// <summary>ワールドの点に最も近い行き先の印の行程（<paramref name="itineraries"/> のうち <see cref="MarkerPickRadius"/> 以内、なければ -1）。</summary>
        public static int HitMarker(TrackLayout layout, Vector2 world, IReadOnlyList<int> itineraries)
        {
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            if (itineraries == null) { throw new ArgumentNullException(nameof(itineraries)); }
            var best = -1;
            var bestDistance = MarkerPickRadius;
            foreach (var itinerary in itineraries)
            {
                var d = Vector2.Distance(world, MarkerWorld(layout, layout.ItineraryAt(itinerary).End));
                if (d > bestDistance) { continue; }
                best = itinerary;
                bestDistance = d;
            }

            return best;
        }

        /// <summary>ワールドの点に最も近い列車（体の帯から <see cref="TrainPickRadius"/> 以内、なければ -1）。</summary>
        public static int HitTrain(RailRun run, Vector2 world)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var points = new Vector3[MaxTrainPoints];
            var best = -1;
            var bestDistance = TrainPickRadius;
            for (var t = 0; t < run.TrainCount; t++)
            {
                var view = run.TrainAt(t);
                if (view.Phase != TrainPhase.Running || view.Body.Count == 0) { continue; }
                var n = BodyPoints(run.Layout, view, points);
                for (var i = 1; i < n; i++)
                {
                    var d = DistanceToSegment(world, points[i - 1], points[i]);
                    if (d > bestDistance) { continue; }
                    best = t;
                    bestDistance = d;
                }
            }

            return best;
        }

        /// <summary>列車の体の折れ線の長さの中央（札とクリックの位置）。線路の上にいなければ null。</summary>
        public static Vector3? TrainMiddle(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var view = run.TrainAt(train);
            if (view.Phase != TrainPhase.Running || view.Body.Count == 0) { return null; }
            var points = new Vector3[MaxTrainPoints];
            var n = BodyPoints(run.Layout, view, points);
            if (n == 1) { return points[0]; }
            var total = 0f;
            for (var i = 1; i < n; i++) { total += Vector3.Distance(points[i - 1], points[i]); }
            var target = total / 2f;
            for (var i = 1; i < n; i++)
            {
                var d = Vector3.Distance(points[i - 1], points[i]);
                if (target <= d) { return Vector3.Lerp(points[i - 1], points[i], d <= 0f ? 0f : target / d); }
                target -= d;
            }

            return points[n - 1];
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

        /// <summary>セクションの折れ線の長さの中央。</summary>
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

            if (_plates.Length != layout.SignalCount || _lamps.Length != layout.SignalCount) { return $"信号の台座と灯は {layout.SignalCount} 個"; }
            for (var s = 0; s < layout.SignalCount; s++)
            {
                var at = SignalWorld(layout, s);
                var name = layout.SignalAt(s).Name;
                if (_plates[s] == null || _plates[s].sprite == null || _plates[s].sortingOrder != PlateOrder) { return $"信号 {name} の台座がありません"; }
                if (_lamps[s] == null || _lamps[s].sprite == null || _lamps[s].sortingOrder != LampOrder) { return $"信号 {name} の灯がありません"; }
                if ((_plates[s].transform.position - at).sqrMagnitude > 1e-6f || (_lamps[s].transform.position - at).sqrMagnitude > 1e-6f) { return $"信号 {name} の位置が違います"; }
            }

            if (_trains.Length != RailConfig.MaxTrains || _heads.Length != RailConfig.MaxTrains || _glows.Length != RailConfig.MaxTrains) { return $"列車の部品は {RailConfig.MaxTrains} 本ぶん"; }
            for (var t = 0; t < RailConfig.MaxTrains; t++)
            {
                if (_trains[t] == null || _trains[t].sortingOrder != TrainOrder || !_trains[t].useWorldSpace || _trains[t].sharedMaterial == null) { return $"列車 {t} の帯がありません"; }
                if (_glows[t] == null || _glows[t].sortingOrder != GlowOrder || !_glows[t].useWorldSpace || _glows[t].sharedMaterial == null) { return $"列車 {t} の光がありません"; }
                if (_heads[t] == null || _heads[t].sprite == null || _heads[t].sortingOrder != HeadOrder) { return $"列車 {t} の先頭がありません"; }
            }

            var markers = MarkerSections(layout);
            if (_markers.Length != markers.Length) { return $"行き先の印は {markers.Length} 個"; }
            for (var m = 0; m < markers.Length; m++)
            {
                if (_markers[m] == null || _markers[m].sprite == null || _markers[m].sortingOrder != MarkerOrder) { return $"行き先の印 {m} がありません"; }
                if ((_markers[m].transform.position - MarkerWorld(layout, markers[m])).sqrMagnitude > 1e-6f) { return $"行き先の印 {layout.SectionAt(markers[m]).Name} の位置が違います"; }
            }

            return null;
        }

        /// <summary>今の Flow を描く。タイトル・遊び方では試合を描かない（空いた路線と停止の信号）。</summary>
        public void Show(DispatchFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var layout = flow.Layout;
            var run = flow.Screen is FlowScreen.Title or FlowScreen.HowTo ? null : flow.Run;
            if (_headings.Length != RailConfig.MaxTrains) { _headings = new Heading[RailConfig.MaxTrains]; }
            if (_markerSections.Length != _markers.Length) { _markerSections = MarkerSections(layout); }

            for (var s = 0; s < _sections.Length; s++)
            {
                _sections[s].startColor = SectionColor(run, s);
                _sections[s].endColor = _sections[s].startColor;
            }

            var selected = run != null && flow.Screen == FlowScreen.Running ? flow.SelectedTrain : -1;
            ShowTrains(run, layout, selected, flow.Screen == FlowScreen.Running);
            ShowArrows(run, layout);
            ShowSignals(run, layout);
            ShowMarkers(run, layout, selected);
        }

        /// <summary>セクションの色（描画とテストの照合が使う）。</summary>
        public static Color SectionColor(RailRun? run, int section)
        {
            if (run == null) { return FreeColor; }
            if (run.IsOccupied(section)) { return OccupiedColor; }
            if (run.OwnerOf(section) >= 0) { return ReservedColor; }
            for (var t = 0; t < run.TrainCount; t++)
            {
                var booking = run.BookingOf(t);
                if (booking < 0) { continue; }
                foreach (var route in run.Layout.ItineraryAt(booking).Routes)
                {
                    if (run.Layout.RouteAt(route).Sections.Contains(section)) { return BookedColor; }
                }
            }

            return FreeColor;
        }

        private void ShowTrains(RailRun? run, TrackLayout layout, int selected, bool running)
        {
            for (var t = 0; t < _trains.Length; t++)
            {
                var lr = _trains[t];
                var glow = _glows[t];
                var head = _heads[t];
                if (run == null || t >= run.TrainCount)
                {
                    lr.enabled = false;
                    glow.enabled = false;
                    head.enabled = false;
                    continue;
                }

                var view = run.TrainAt(t);
                _headings[t] = view.Heading;
                if (view.Phase != TrainPhase.Running || view.Body.Count == 0)
                {
                    lr.enabled = false;
                    glow.enabled = false;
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

                var glowColor = GlowColor(run, t, selected, running);
                glow.enabled = glowColor.a > 0f;
                if (!glow.enabled) { continue; }
                glow.positionCount = n;
                glow.SetPositions(_points);
                glow.startColor = glowColor;
                glow.endColor = glowColor;
            }
        }

        /// <summary>列車の光の色：選んだ列車は黄、運行中の指示待ちは薄い白、それ以外は透明（光らせない）。</summary>
        public static Color GlowColor(RailRun run, int train, int selected, bool running)
        {
            if (train == selected) { return SelectedGlow; }
            return running && Orders.NeedsOrder(run, train) ? WaitingGlow : Color.clear;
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

        private void ShowSignals(RailRun? run, TrackLayout layout)
        {
            for (var s = 0; s < _lamps.Length; s++)
            {
                var shown = ShowsSignal(layout, s);
                _plates[s].enabled = shown;
                _lamps[s].enabled = shown;
                _lamps[s].flipX = layout.SignalAt(s).Heading == Heading.West;
                _lamps[s].color = run != null && run.AspectOf(s) == Aspect.Proceed ? ProceedLamp : StopLamp;
            }
        }

        private void ShowMarkers(RailRun? run, TrackLayout layout, int selected)
        {
            foreach (var m in _markers) { m.enabled = false; }
            if (run == null || selected < 0) { return; }
            foreach (var itinerary in Orders.Destinations(run, selected))
            {
                var index = Array.IndexOf(_markerSections, layout.ItineraryAt(itinerary).End);
                if (index < 0) { continue; }
                _markers[index].enabled = true;
                _markers[index].color = MarkerColor(run, selected, itinerary);
            }
        }

        /// <summary>行き先の印の色：今開通できれば緑、できなければ（予約になる）橙。</summary>
        public static Color MarkerColor(RailRun run, int train, int itinerary)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            return run.CheckItinerary(train, itinerary).Result == RouteResult.Set ? MarkerClear : MarkerBook;
        }
    }
}
