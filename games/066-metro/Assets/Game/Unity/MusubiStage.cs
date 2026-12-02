#nullable enable
using System;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面・路線（LineRenderer）・ドラッグのプレビュー・駅（形のスプライト）・混雑の円弧・待つ乗客・列車と乗る乗客を、
    /// 描画順を分けた部品で持つ。駅は既定の地図の位置に Prefab で置いてあり（プレイ前から Scene ビューで見える）、照合（<see cref="Mismatch"/>）で確かめる。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数は駅・路線・定員の上限で決まり、実行時に作らない。
    /// 同じ区間を通る路線は色ごとに横へずらし、待つ乗客のうち今の路線で目的の形へ届かない人は薄く描く。
    /// </summary>
    public sealed class MusubiStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int LineOrder = 1;
        public const int PreviewOrder = 2;
        public const int StationOrder = 3;
        public const int WaitingOrder = 4;
        public const int TrainOrder = 5;
        public const int TrainRiderOrder = 6;
        public const int CrowdOrder = 7;

        /// <summary>駅ごとに描く待つ乗客の数（これより多い分は描かず、混雑の円弧で伝える）。</summary>
        public const int WaitingSlots = 18;

        /// <summary>列車に描ける乗客の数（定員の上限、設定アセットの検証で限る）。</summary>
        public const int TrainSlots = 8;

        public const int WaitingPerRow = 6;
        public const float WaitingStep = 0.30f;
        public const int ArcPoints = 41;
        public const float ArcRadius = 0.52f;
        public const float LineWidth = 0.13f;
        public const float SelectedWidth = 0.19f;
        public const float LineGap = 0.15f;
        public const float StationSize = 0.62f;
        public const float TrainRiderScale = 0.62f;

        /// <summary>路線の色（赤・青・黄）。HUD の札と同じ。</summary>
        public static readonly Color[] LineColors = { new(0.89f, 0.27f, 0.25f, 1f), new(0.20f, 0.50f, 0.90f, 1f), new(0.95f, 0.68f, 0.10f, 1f) };

        public static readonly Color RiderColor = new(0.16f, 0.17f, 0.20f, 1f);
        public static readonly Color StrandedColor = new(0.16f, 0.17f, 0.20f, 0.30f);
        public static readonly Color CrowdColor = new(0.90f, 0.22f, 0.20f, 0.9f);
        public static readonly Color PreviewOk = new(0.20f, 0.20f, 0.24f, 0.55f);
        public static readonly Color PreviewNg = new(0.90f, 0.25f, 0.20f, 0.65f);

        [SerializeField] private Sprite[] _shapeSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _riderSprites = Array.Empty<Sprite>();
        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private SpriteRenderer[] _stations = Array.Empty<SpriteRenderer>();
        [SerializeField] private LineRenderer[] _crowd = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _waiting = Array.Empty<SpriteRenderer>();
        [SerializeField] private LineRenderer[] _lines = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _trains = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _trainRiders = Array.Empty<SpriteRenderer>();
        [SerializeField] private LineRenderer? _preview;

        private readonly Vector3[] _points = new Vector3[2 * MetroConfig.MaxStations];

        private void Awake()
        {
            // Sprites/Default は SpriteRenderer が渡す色（_RendererColor）と反転（_Flip）を掛ける。LineRenderer は渡さないので、
            // 直前の描画の値が残らないよう明示的に渡す（030）
            var block = new MaterialPropertyBlock();
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            foreach (var lr in _lines) { lr.SetPropertyBlock(block); }
            foreach (var lr in _crowd) { lr.SetPropertyBlock(block); }
            _preview!.SetPropertyBlock(block);
        }

        public SpriteRenderer[] Stations => _stations;

        public LineRenderer[] Lines => _lines;

        public SpriteRenderer[] Trains => _trains;

        public LineRenderer Preview => _preview!;

        /// <summary>駅 <paramref name="station"/> の混雑の円弧。</summary>
        public LineRenderer CrowdArc(int station) => _crowd[station];

        /// <summary>駅に描いている待つ乗客の数（テストの照合）。</summary>
        public int ShownWaiting(int station)
        {
            var n = 0;
            for (var i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[(station * WaitingSlots) + i].enabled) { n++; }
            }

            return n;
        }

        /// <summary>列車に描いている乗客の数（テストの照合）。</summary>
        public int ShownRiders(int slot)
        {
            var n = 0;
            for (var i = 0; i < TrainSlots; i++)
            {
                if (_trainRiders[(slot * TrainSlots) + i].enabled) { n++; }
            }

            return n;
        }

        /// <summary>待つ乗客の i 番目の描画（テストの照合）。</summary>
        public SpriteRenderer WaitingAt(int station, int i) => _waiting[(station * WaitingSlots) + i];

        /// <summary>形のスプライト（駅・乗客）。</summary>
        public Sprite ShapeSprite(StationShape shape) => _shapeSprites[(int)shape];

        public Sprite RiderSprite(StationShape shape) => _riderSprites[(int)shape];

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            var rules = MetroRules.Default;
            var n = rules.StationCount;
            if (_shapeSprites.Length != MetroConfig.Shapes || _riderSprites.Length != MetroConfig.Shapes) { return "形のスプライトは 3 つずつ"; }
            foreach (var s in _shapeSprites) { if (s == null) { return "駅のスプライトが欠けています"; } }
            foreach (var s in _riderSprites) { if (s == null) { return "乗客のスプライトが欠けています"; } }
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            // Renderer の bounds は Prefab アセットでは決まらないので、スプライトの範囲と置き場所で確かめる
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - MusubiLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - MusubiLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{MusubiLayout.FieldWidth}, {MusubiLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            if (_stations.Length != n || _crowd.Length != n || _waiting.Length != n * WaitingSlots) { return $"駅の部品は {n} 駅ぶん"; }
            if (_lines.Length != MetroConfig.MaxLines || _trains.Length != MetroConfig.MaxLines || _trainRiders.Length != MetroConfig.MaxLines * TrainSlots) { return "路線の部品は 3 本ぶん"; }
            if (_preview == null || _preview.sortingOrder != PreviewOrder) { return "プレビューの線がありません"; }
            for (var s = 0; s < n; s++)
            {
                var st = _stations[s];
                if (st == null || st.sprite != _shapeSprites[(int)rules.ShapeOf(s)] || st.sortingOrder != StationOrder) { return $"駅 {s} の形・描画順が違います"; }
                if ((st.transform.position - MusubiLayout.ToWorld(rules.Position(s))).sqrMagnitude > 1e-6f) { return $"駅 {s} の位置が地図と違います"; }
                if (_crowd[s] == null || _crowd[s].sortingOrder != CrowdOrder) { return $"駅 {s} の混雑の円弧がありません"; }
                for (var i = 0; i < WaitingSlots; i++)
                {
                    var w = _waiting[(s * WaitingSlots) + i];
                    if (w == null || w.sortingOrder != WaitingOrder) { return $"駅 {s} の待つ乗客 {i} がありません"; }
                }
            }

            for (var k = 0; k < MetroConfig.MaxLines; k++)
            {
                if (_lines[k] == null || _lines[k].sortingOrder != LineOrder) { return $"路線 {k} の線がありません"; }
                if (_trains[k] == null || _trains[k].sortingOrder != TrainOrder) { return $"列車 {k} がありません"; }
                for (var i = 0; i < TrainSlots; i++)
                {
                    var r = _trainRiders[(k * TrainSlots) + i];
                    if (r == null || r.sortingOrder != TrainRiderOrder || r.transform.parent != _trains[k].transform || r.transform.localScale != Vector3.one * TrainRiderScale) { return $"列車 {k} の乗客 {i} は列車の子（大きさ {TrainRiderScale}）"; }
                }
            }

            return null;
        }

        /// <summary>今の Flow を描く。ドラッグ中なら押した駅から <paramref name="pointer"/>（地図の座標）へプレビューを引く。</summary>
        public void Show(MetroFlow flow, Vec2i? pointer)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Screen == FlowScreen.Title || flow.Screen == FlowScreen.HowTo ? null : flow.Run;
            ShowLines(run, flow.SelectedLine);
            ShowStations(run);
            ShowTrains(run);
            ShowPreview(flow, run, pointer);
        }

        private void ShowLines(MetroRun? run, int selected)
        {
            for (var k = 0; k < MetroConfig.MaxLines; k++)
            {
                var lr = _lines[k];
                var line = run?.Lines[k];
                if (line == null)
                {
                    lr.enabled = false;
                    continue;
                }

                var count = LinePoints(run!.Rules, line, _points);
                lr.positionCount = count;
                for (var i = 0; i < count; i++) { lr.SetPosition(i, _points[i]); }
                var width = k == selected ? SelectedWidth : LineWidth;
                lr.startWidth = width;
                lr.endWidth = width;
                var c = LineColors[k];
                if (line.Retiring) { c.a = 0.35f; }
                lr.startColor = c;
                lr.endColor = c;
                lr.enabled = true;
            }
        }

        /// <summary>
        /// 路線の i 番目の駅を、色ごとのずれだけ動かした点。区間ごとのずれは区間の向きに依らない法線（<see cref="Normal"/>）に沿うので、
        /// 同じ区間を通る路線は駅の並びの向きに依らず色ごとに別の位置になる。駅では両側の区間をずらした線の交点にする
        /// （ほぼまっすぐな所は両側のずれの平均、交点が遠すぎる所はずれの 2 倍で切る。ずれの側が入れ替わる駅は入る区間の側、<see cref="LinePoints"/>）。
        /// </summary>
        public static Vector3 OffsetPoint(MetroRules rules, MetroLine line, int i)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (line == null) { throw new ArgumentNullException(nameof(line)); }
            var stops = line.Stops;
            var p = MusubiLayout.ToWorld(rules.Position(stops[i]));
            var shift = Shift(line.Slot);
            if (shift == 0f) { return p; }
            var n1 = i > 0 ? Normal(rules, stops[i - 1], stops[i]) : Normal(rules, stops[i], stops[i + 1]);
            if (SidesFlip(rules, line, i)) { return new Vector3(p.x + (n1.x * shift), p.y + (n1.y * shift), 0f); }
            var n2 = i < stops.Count - 1 ? Normal(rules, stops[i], stops[i + 1]) : n1;
            Vector2 d;
            var det = (n1.x * n2.y) - (n1.y * n2.x);
            if (Mathf.Abs(det) < 0.2f)
            {
                d = (n1 + n2) * (shift / 2f);
            }
            else
            {
                // d・n1 = shift かつ d・n2 = shift
                d = new Vector2(shift * (n2.y - n1.y), shift * (n1.x - n2.x)) / det;
                var max = 2f * Mathf.Abs(shift);
                if (d.magnitude > max) { d = d.normalized * max; }
            }

            return new Vector3(p.x + d.x, p.y + d.y, 0f);
        }

        /// <summary>
        /// 路線の折れ線の点を <paramref name="points"/> に書き、点の数を返す（駅の数〜その 2 倍）。駅ごとに <see cref="OffsetPoint"/>。
        /// ただし駅の番号の並びが折り返す駅（5 → 4 → 0 のように、両側の区間でずれの側が入れ替わる）では、
        /// 入る区間と出る区間のずれた線の上に 1 点ずつ置き、駅のところで隣の側へ渡る。
        /// </summary>
        public static int LinePoints(MetroRules rules, MetroLine line, Vector3[] points)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (line == null) { throw new ArgumentNullException(nameof(line)); }
            if (points == null) { throw new ArgumentNullException(nameof(points)); }
            var stops = line.Stops;
            var n = 0;
            for (var i = 0; i < stops.Count; i++)
            {
                if (SidesFlip(rules, line, i))
                {
                    var p = MusubiLayout.ToWorld(rules.Position(stops[i]));
                    var shift = Shift(line.Slot);
                    var a = Normal(rules, stops[i - 1], stops[i]) * shift;
                    var b = Normal(rules, stops[i], stops[i + 1]) * shift;
                    points[n++] = new Vector3(p.x + a.x, p.y + a.y, 0f);
                    points[n++] = new Vector3(p.x + b.x, p.y + b.y, 0f);
                }
                else
                {
                    points[n++] = OffsetPoint(rules, line, i);
                }
            }

            return n;
        }

        /// <summary>途中の駅 i で、入る区間と出る区間のずれの側（進む向きの左右）が入れ替わるか。</summary>
        private static bool SidesFlip(MetroRules rules, MetroLine line, int i)
        {
            var stops = line.Stops;
            if (i <= 0 || i >= stops.Count - 1 || Shift(line.Slot) == 0f) { return false; }
            var inward = stops[i - 1] < stops[i];
            var outward = stops[i] < stops[i + 1];
            return inward != outward;
        }

        /// <summary>色ごとのずれの量（赤 −、青 0、黄 ＋）。</summary>
        public static float Shift(int slot) => (slot - 1) * LineGap;

        /// <summary>区間の法線。駅の番号の小さい方から大きい方への向きで決め、引数の順に依らない。</summary>
        public static Vector2 Normal(MetroRules rules, int a, int b)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var pa = rules.Position(Math.Min(a, b));
            var pb = rules.Position(Math.Max(a, b));
            var v = new Vector2(pb.X - pa.X, pb.Y - pa.Y).normalized;
            return new Vector2(-v.y, v.x);
        }

        private void ShowStations(MetroRun? run)
        {
            for (var s = 0; s < _stations.Length; s++)
            {
                var center = _stations[s].transform.position;
                var waiting = run?.Waiting(s);
                var count = waiting?.Count ?? 0;
                for (var i = 0; i < WaitingSlots; i++)
                {
                    var w = _waiting[(s * WaitingSlots) + i];
                    if (i >= count)
                    {
                        w.enabled = false;
                        continue;
                    }

                    var rider = waiting![i];
                    w.sprite = _riderSprites[(int)rider.Target];
                    w.color = run!.Routes.Reaches(rider.Target, s) ? RiderColor : StrandedColor;
                    w.transform.position = center + WaitingOffset(i);
                    w.enabled = true;
                }

                var crowd = run?.Crowd(s) ?? 0;
                var arc = _crowd[s];
                if (crowd <= 0)
                {
                    arc.enabled = false;
                    continue;
                }

                var fraction = Mathf.Clamp01(crowd / (float)run!.Rules.CrowdLimit);
                var points = Mathf.Max(2, Mathf.CeilToInt(fraction * (ArcPoints - 1)) + 1);
                arc.positionCount = points;
                for (var i = 0; i < points; i++)
                {
                    // 真上から時計回りに伸びる
                    var a = (Mathf.PI / 2f) - (2f * Mathf.PI * fraction * i / (points - 1));
                    arc.SetPosition(i, center + new Vector3(Mathf.Cos(a) * ArcRadius, Mathf.Sin(a) * ArcRadius, 0f));
                }

                arc.enabled = true;
            }
        }

        /// <summary>待つ乗客の i 番目の位置（駅の右上から 6 人ずつの行）。</summary>
        public static Vector3 WaitingOffset(int i) => new(0.55f + ((i % WaitingPerRow) * WaitingStep), 0.32f - ((i / WaitingPerRow) * WaitingStep), 0f);

        private void ShowTrains(MetroRun? run)
        {
            for (var k = 0; k < MetroConfig.MaxLines; k++)
            {
                var train = _trains[k];
                var line = run?.Lines[k];
                if (line == null)
                {
                    train.enabled = false;
                    for (var i = 0; i < TrainSlots; i++) { _trainRiders[(k * TrainSlots) + i].enabled = false; }
                    continue;
                }

                var rules = run!.Rules;
                var t = line.Train;
                var from = rules.Position(line.Stops[t.StopIndex]);
                var to = rules.Position(MetroRun.NextStop(line));
                var dir = new Vector2(to.X - from.X, to.Y - from.Y);
                var angle = dir.sqrMagnitude > 0f ? Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg : 0f;

                // 停車中は駅の点、走っている間は区間の法線へ路線と同じだけずらす
                Vector3 p;
                if (t.Moving)
                {
                    var lo = Mathf.Min(t.StopIndex, t.StopIndex + t.Direction);
                    var n = Normal(rules, line.Stops[lo], line.Stops[lo + 1]) * Shift(k);
                    p = MusubiLayout.ToWorld(run.TrainPosition(k)) + new Vector3(n.x, n.y, 0f);
                }
                else
                {
                    p = OffsetPoint(rules, line, t.StopIndex);
                }

                train.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, 0f, angle));
                var c = LineColors[k];
                if (line.Retiring) { c.a = 0.5f; }
                train.color = c;
                train.enabled = true;
                var riders = t.Riders;
                for (var i = 0; i < TrainSlots; i++)
                {
                    var r = _trainRiders[(k * TrainSlots) + i];
                    if (i >= riders.Count)
                    {
                        r.enabled = false;
                        continue;
                    }

                    r.sprite = _riderSprites[(int)riders[i].Target];
                    r.enabled = true;
                }
            }
        }

        /// <summary>列車の中の乗客の i 番目の位置（列車の座標、4 人ずつ 2 列）。</summary>
        public static Vector3 TrainRiderOffset(int i) => new(-0.255f + ((i % 4) * 0.17f), (i / 4) == 0 ? 0.09f : -0.09f, 0f);

        private void ShowPreview(MetroFlow flow, MetroRun? run, Vec2i? pointer)
        {
            var p = _preview!;
            if (run == null || flow.Screen != FlowScreen.Playing || flow.DragStation < 0 || pointer is not { } at)
            {
                p.enabled = false;
                return;
            }

            var from = MusubiLayout.ToWorld(run.Rules.Position(flow.DragStation));
            var station = flow.StationAt(at);
            var target = station >= 0 ? MusubiLayout.ToWorld(run.Rules.Position(station)) : MusubiLayout.ToWorld(at);
            var color = PreviewOk;
            if (flow.Preview(at) is { } preview)
            {
                // 受け付ける編集は使う色で、拒否される編集は赤で引く
                if (!preview.Outcome.Accepted)
                {
                    color = PreviewNg;
                }
                else
                {
                    color = LineColors[preview.Command.Line];
                    color.a = 0.6f;
                }
            }

            p.positionCount = 2;
            p.SetPosition(0, from);
            p.SetPosition(1, target);
            p.startColor = color;
            p.endColor = color;
            p.enabled = true;
        }
    }
}
