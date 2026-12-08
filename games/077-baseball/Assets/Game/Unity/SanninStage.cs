#nullable enable
using System;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 球場の描画（Prefab）。Core の地面の座標（本塁が原点の mm、X は一塁側、Y はセンター方向）と高さを、
    /// そのまま m の世界座標（x ＝ X、y ＝ 高さ、z ＝ Y）に写す（<see cref="World"/>）。
    /// 塁・柵・ファウルライン・野手の守備位置・ストライクゾーンの枠は Core の値（<see cref="FieldLayout"/>）から置き、
    /// 照合（<see cref="Mismatch"/>）は同じ関数の値と比べる（027）。Prefab はタイトルの表示（守備位置・走者なし）で置いてある。
    /// 毎フレーム Flow の試合の状態をそのまま描く（補間しない）：投球中は球の軌跡（<see cref="PitchFlight.At"/>）、
    /// 打球の間は球・野手・走者の動き（<see cref="PlayOutcome"/>）の Tick の位置。
    /// </summary>
    public sealed class SanninStage : MonoBehaviour
    {
        public const int FenceSegments = 18;
        public const float FenceThickness = 0.3f;
        public const float PlayerHeight = 1.8f;
        public const float PlayerWidth = 0.7f;
        public const float BallScale = 0.24f;
        public const float BarWidth = 0.02f;

        /// <summary>見下ろしの視点で人を大きく描く倍率（遠くても見分けられるように。位置と当たりは Core のまま）。</summary>
        public const float FieldPeopleScale = 2.2f;

        /// <summary>見下ろしの視点で球と影を大きく描く倍率。</summary>
        public const float FieldBallScale = 5f;

        /// <summary>球の影の直径（捕手の後ろの視点）。</summary>
        public const float ShadowSize = 0.35f;

        /// <summary>バットの構え（振る前）と振った後の向き。</summary>
        public static readonly Quaternion BatRest = Quaternion.Euler(0f, 0f, -30f);

        public static readonly Quaternion BatSwung = Quaternion.Euler(0f, 90f, 90f);

        /// <summary>打者の立つ位置（本塁から三塁側、右打者。捕手の後ろから見て左）。</summary>
        public static readonly Vector3 BatterBox = new(-0.9f, PlayerHeight / 2f, 0.1f);

        [SerializeField] private Transform[] _bases = Array.Empty<Transform>();
        [SerializeField] private Transform[] _fence = Array.Empty<Transform>();
        [SerializeField] private Renderer[] _fielders = Array.Empty<Renderer>();
        [SerializeField] private Renderer? _pitcher;
        [SerializeField] private Renderer? _batter;
        [SerializeField] private Transform? _bat;
        [SerializeField] private Renderer[] _runners = Array.Empty<Renderer>();
        [SerializeField] private Transform? _ball;
        [SerializeField] private Transform? _ballShadow;
        [SerializeField] private Transform[] _zone = Array.Empty<Transform>();
        [SerializeField] private Transform? _cursor;
        [SerializeField] private Transform? _courseMark;
        [SerializeField] private Material? _visitors;
        [SerializeField] private Material? _home;

        public Transform Ball => _ball!;

        public Transform Cursor => _cursor!;

        public Transform CourseMark => _courseMark!;

        public Renderer FielderOf(Fielder fielder) => _fielders[(int)fielder];

        public Renderer Runner(int index) => _runners[index];

        public Renderer Batter => _batter!;

        /// <summary>地面の点と高さ（mm）の世界座標。</summary>
        public static Vector3 World(Vec2i ground, int height = 0) => new(ground.X / 1000f, height / 1000f, ground.Y / 1000f);

        /// <summary>本塁の面（z ＝ 0）の点（ゾーン・カーソル・コースの面）。</summary>
        public static Vector3 Plate(Vec2i point) => new(point.X / 1000f, point.Y / 1000f, 0f);

        /// <summary>柵の i 番目の部品の中心と向き（Y 軸まわりの角度）。左翼線から右翼線まで等分。</summary>
        public static (Vector3 Position, float Angle) FenceSegment(int i)
        {
            var angle = -45f + ((i + 0.5f) * 90f / FenceSegments);
            var r = FieldLayout.FenceDistance / 1000f;
            var rad = angle * Mathf.Deg2Rad;
            return (new Vector3(r * Mathf.Sin(rad), FieldLayout.FenceHeight / 2000f, r * Mathf.Cos(rad)), angle);
        }

        /// <summary>柵の部品の長さ（隙間なく並ぶ弦の長さ）。</summary>
        public static float FenceLength => 2f * (FieldLayout.FenceDistance / 1000f) * Mathf.Sin(45f / FenceSegments * Mathf.Deg2Rad) + 0.05f;

        /// <summary>ストライクゾーンの枠の 4 本（左・右・下・上）の中心と大きさ。</summary>
        public static (Vector3 Position, Vector3 Scale) ZoneBar(int i)
        {
            var half = FieldLayout.ZoneHalfWidth / 1000f;
            var bottom = FieldLayout.ZoneBottom / 1000f;
            var top = FieldLayout.ZoneTop / 1000f;
            var height = top - bottom;
            return i switch
            {
                0 => (new Vector3(-half, bottom + (height / 2f), 0f), new Vector3(BarWidth, height + BarWidth, BarWidth)),
                1 => (new Vector3(half, bottom + (height / 2f), 0f), new Vector3(BarWidth, height + BarWidth, BarWidth)),
                2 => (new Vector3(0f, bottom, 0f), new Vector3((2f * half) + BarWidth, BarWidth, BarWidth)),
                _ => (new Vector3(0f, top, 0f), new Vector3((2f * half) + BarWidth, BarWidth, BarWidth)),
            };
        }

        /// <summary>野手・走者の立つ位置（足が地面）。scale は描く倍率。</summary>
        public static Vector3 Standing(Vec2i ground, float scale = 1f) => World(ground) + new Vector3(0f, PlayerHeight * scale / 2f, 0f);

        /// <summary>人の大きさ（Capsule の localScale）。</summary>
        public static Vector3 Body(float scale) => new Vector3(PlayerWidth, PlayerHeight / 2f, PlayerWidth) * scale;

        /// <summary>視点ごとの人の倍率。</summary>
        public static float PeopleScale(bool pitchView) => pitchView ? 1f : FieldPeopleScale;

        /// <summary>出ていない走者を置く場所（タイトルの表示。r 番目は r + 1 塁、4 人目は三塁）。</summary>
        public static Vector3 RunnerHome(int r) => Standing(FieldLayout.Base(Math.Min(r + 1, 3)), FieldPeopleScale);

        /// <summary>投手の位置。</summary>
        public static Vector3 PitcherSpot(float scale = 1f) => Standing(FieldLayout.Mound, scale);

        /// <summary>投げる前の球（投手の手の高さ）。</summary>
        public static Vector3 BallInHand => new(0.4f, FieldLayout.ReleaseHeight / 1000f, FieldLayout.PitcherDistance / 1000f);

        /// <summary>生成スクリプトが部品をつなぐ。</summary>
        public void Assign(Transform[] bases, Transform[] fence, Renderer[] fielders, Renderer pitcher, Renderer batter, Transform bat, Renderer[] runners,
            Transform ball, Transform shadow, Transform[] zone, Transform cursor, Transform courseMark, Material visitors, Material home)
        {
            _bases = bases;
            _fence = fence;
            _fielders = fielders;
            _pitcher = pitcher;
            _batter = batter;
            _bat = bat;
            _runners = runners;
            _ball = ball;
            _ballShadow = shadow;
            _zone = zone;
            _cursor = cursor;
            _courseMark = courseMark;
            _visitors = visitors;
            _home = home;
        }

        /// <summary>試合の前の表示（守備位置に後攻のチーム、走者なし、球は投手の手、カーソルなし）。</summary>
        public void ShowStart()
        {
            ShowFielding(1);
            Scale(false);

            // 隠れている打者・走者も先攻の色に戻す（前の試合の色を残さない、021）
            _batter!.sharedMaterial = TeamMaterial(0);
            foreach (var r in _runners) { r.sharedMaterial = TeamMaterial(0); }
            _bat!.localRotation = BatRest;
            for (var f = 0; f < _fielders.Length; f++) { _fielders[f].transform.localPosition = Standing(FieldLayout.FielderHome((Fielder)f), FieldPeopleScale); }
            _pitcher!.transform.localPosition = PitcherSpot(FieldPeopleScale);
            _batter!.gameObject.SetActive(false);
            for (var r = 0; r < _runners.Length; r++)
            {
                _runners[r].gameObject.SetActive(false);
                _runners[r].transform.localPosition = RunnerHome(r);
            }

            SetBall(BallInHand, true);
            _cursor!.gameObject.SetActive(false);
            _courseMark!.gameObject.SetActive(false);
        }

        /// <summary>Flow の今の状態を描く。pitchView は捕手の後ろの視点か（見下ろしでは人と球を大きく描く）。</summary>
        public void Show(BallFlow flow, bool pitchView)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var game = flow.Game;
            if (game == null)
            {
                ShowStart();
                return;
            }

            var config = game.Config;
            var phase = game.Phase;
            var tick = game.PhaseTick;
            var play = phase == BallPhase.InPlay ? game.Play : null;
            var scale = PeopleScale(pitchView);
            Scale(pitchView);
            ShowFielding(game.FieldingTeam);
            _batter!.sharedMaterial = TeamMaterial(game.BattingTeam);
            foreach (var r in _runners) { r.sharedMaterial = TeamMaterial(game.BattingTeam); }

            for (var f = 0; f < _fielders.Length; f++)
            {
                var at = play == null ? FieldLayout.FielderHome((Fielder)f) : play.FielderAt((Fielder)f, tick, config.FielderReactTicks, config.FielderSpeed);
                _fielders[f].transform.localPosition = Standing(at, scale);
            }

            _pitcher!.transform.localPosition = PitcherSpot(scale);

            // 打者：打席の間（打球が飛んだら走者として描く）
            var batting = phase is BallPhase.PitchSelect or BallPhase.Windup or BallPhase.InFlight or BallPhase.PitchResult;
            _batter.gameObject.SetActive(batting);
            _batter.transform.localPosition = BatterBox;
            var swung = game.SwingTick >= 0 && (phase == BallPhase.InFlight || phase == BallPhase.PitchResult);
            _bat!.localRotation = swung ? BatSwung : BatRest;

            ShowRunners(game, play, tick, scale);

            // 球
            switch (phase)
            {
                case BallPhase.InFlight:
                    var (x, depth, height) = game.Flight!.Value.At(tick);
                    SetBall(new Vector3(x / 1000f, height / 1000f, depth / 1000f), true);
                    break;
                case BallPhase.InPlay when play != null:
                    var (ground, h) = play.BallAt(tick);
                    SetBall(World(ground, h), true);
                    break;
                case BallPhase.PitchSelect:
                case BallPhase.Windup:
                    SetBall(BallInHand, true);
                    break;
                default:
                    SetBall(BallInHand, false);
                    break;
            }

            // ミートカーソル：投球を待つ間から判定まで
            var cursorShown = batting;
            _cursor!.gameObject.SetActive(cursorShown);
            if (cursorShown)
            {
                var d = game.CursorRadius * 2 / 1000f;
                _cursor.localPosition = Plate(game.Cursor) + new Vector3(0f, 0f, -0.02f);
                _cursor.localScale = new Vector3(d, 0.004f, d);
            }

            // 人の投球の狙い
            var aim = flow.HumanPitches && (phase == BallPhase.PitchSelect || phase == BallPhase.Windup);
            _courseMark!.gameObject.SetActive(aim);
            if (aim)
            {
                var course = phase == BallPhase.PitchSelect ? flow.SelectedCourse : game.Course;
                _courseMark.localPosition = Plate(course.Target) + new Vector3(0f, 0f, -0.01f);
            }
        }

        private void ShowRunners(BallGame game, PlayOutcome? play, int tick, float scale)
        {
            var used = 0;
            if (play != null)
            {
                foreach (var move in play.Runners)
                {
                    if (used >= _runners.Length) { break; }
                    var gone = (move.OutTick >= 0 && tick >= move.OutTick) || (move.To >= 4 && tick >= move.Arrive);
                    if (gone) { continue; }
                    var r = _runners[used++];
                    r.gameObject.SetActive(true);
                    r.transform.localPosition = Standing(move.At(tick), scale);
                }
            }
            else if (game.Phase != BallPhase.Change && game.Phase != BallPhase.GameOver)
            {
                for (var b = 1; b <= 3; b++)
                {
                    if (!game.Bases.Occupied(b)) { continue; }
                    var r = _runners[used++];
                    r.gameObject.SetActive(true);
                    r.transform.localPosition = Standing(FieldLayout.Base(b), scale);
                }
            }

            for (var i = used; i < _runners.Length; i++) { _runners[i].gameObject.SetActive(false); }
        }

        /// <summary>視点に合わせて人・球・影の大きさを決める（打者は捕手の後ろの視点でだけ出るので変えない）。</summary>
        private void Scale(bool pitchView)
        {
            var body = Body(PeopleScale(pitchView));
            foreach (var f in _fielders) { f.transform.localScale = body; }
            foreach (var r in _runners) { r.transform.localScale = body; }
            _pitcher!.transform.localScale = body;
            var ball = pitchView ? 1f : FieldBallScale;
            _ball!.localScale = Vector3.one * (BallScale * ball);
            _ballShadow!.localScale = new Vector3(ShadowSize * ball, 0.005f, ShadowSize * ball);
        }

        private void SetBall(Vector3 position, bool visible)
        {
            _ball!.gameObject.SetActive(visible);
            _ballShadow!.gameObject.SetActive(visible && position.y > 0.05f);
            _ball.localPosition = position;
            _ballShadow.localPosition = new Vector3(position.x, 0.03f, position.z);
        }

        private void ShowFielding(int team)
        {
            var material = TeamMaterial(team);
            foreach (var f in _fielders) { f.sharedMaterial = material; }
            _pitcher!.sharedMaterial = material;
        }

        private Material TeamMaterial(int team) => team == 0 ? _visitors! : _home!;

        /// <summary>部品が揃い、塁・柵・守備位置・ゾーンが Core の値と一致するか（一致すれば null）。</summary>
        public string? Mismatch()
        {
            if (_bases.Length != 4) { return $"塁が {_bases.Length} 個（4 個のはず）"; }
            for (var b = 0; b < 4; b++)
            {
                if (_bases[b] == null) { return $"塁 {b} がありません"; }
                var want = World(FieldLayout.Base(b));
                if (Flat(_bases[b].localPosition - want) > 0.01f) { return $"塁 {b} の位置 {_bases[b].localPosition}（{want} のはず）"; }
            }

            if (_fence.Length != FenceSegments) { return $"柵が {_fence.Length} 個（{FenceSegments} 個のはず）"; }
            for (var i = 0; i < FenceSegments; i++)
            {
                if (_fence[i] == null) { return $"柵 {i} がありません"; }
                var (position, angle) = FenceSegment(i);
                if ((_fence[i].localPosition - position).magnitude > 0.01f || Mathf.Abs(Mathf.DeltaAngle(_fence[i].localEulerAngles.y, angle)) > 0.1f)
                {
                    return $"柵 {i} の置き方 {_fence[i].localPosition} {_fence[i].localEulerAngles.y}（{position} {angle} のはず）";
                }
            }

            if (_fielders.Length != FieldLayout.Fielders) { return $"野手が {_fielders.Length} 人（{FieldLayout.Fielders} 人のはず）"; }
            for (var f = 0; f < _fielders.Length; f++)
            {
                if (_fielders[f] == null) { return $"野手 {(Fielder)f} がありません"; }
                var want = Standing(FieldLayout.FielderHome((Fielder)f), FieldPeopleScale);
                if ((_fielders[f].transform.localPosition - want).magnitude > 0.01f) { return $"野手 {(Fielder)f} の位置 {_fielders[f].transform.localPosition}（{want} のはず）"; }
                if ((_fielders[f].transform.localScale - Body(FieldPeopleScale)).magnitude > 0.001f) { return $"野手 {(Fielder)f} の大きさ {_fielders[f].transform.localScale}（タイトルの見下ろしの {Body(FieldPeopleScale)} のはず）"; }
            }

            if (_zone.Length != 4) { return $"ゾーンの枠が {_zone.Length} 本（4 本のはず）"; }
            for (var i = 0; i < 4; i++)
            {
                if (_zone[i] == null) { return $"ゾーンの枠 {i} がありません"; }
                var (position, scale) = ZoneBar(i);
                if ((_zone[i].localPosition - position).magnitude > 0.001f || (_zone[i].localScale - scale).magnitude > 0.001f) { return $"ゾーンの枠 {i} の置き方（{position} {scale} のはず）"; }
            }

            if (_runners.Length < 4) { return $"走者が {_runners.Length} 人（打者走者を含めて 4 人は要る）"; }
            foreach (var r in _runners)
            {
                if (r == null) { return "走者が欠けています"; }
            }

            if (_pitcher == null || _batter == null || _bat == null || _ball == null || _ballShadow == null || _cursor == null || _courseMark == null) { return "投手・打者・バット・球・影・カーソル・狙いの印のどれかがありません"; }
            if (_visitors == null || _home == null) { return "チームの素材がありません"; }
            if (Quaternion.Angle(_bat.localRotation, BatRest) > 0.1f) { return $"バットの向き {_bat.localRotation.eulerAngles}（構え {BatRest.eulerAngles} のはず）"; }
            return null;
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
