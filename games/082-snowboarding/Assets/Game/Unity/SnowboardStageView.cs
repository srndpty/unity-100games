#nullable enable
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 3D コースステージ（雪面メッシュ・キッカー・旗門・障害岩・ゴール）とライダーモデルの表示同期。
    /// </summary>
    public sealed class SnowboardStageView : MonoBehaviour
    {
        private const float InvMeter = 1f / Vec3i.Meter;
        private const float InvNormal = 1f / Vec3i.NormalOne;
        private const float DegPerAngleUnit = 360f / Trig.FullTurn;

        [SerializeField]
        private MeshFilter? _courseMeshFilter;

        [SerializeField]
        private Transform? _riderRoot;

        [SerializeField]
        private Transform? _riderBoardPivot;

        [SerializeField]
        private Transform? _riderTorso;

        [SerializeField]
        private Renderer[] _gateBannerRenderers = System.Array.Empty<Renderer>();

        [SerializeField]
        private Material? _gateIdleMat;

        [SerializeField]
        private Material? _gatePassedMat;

        [SerializeField]
        private int _bakedCourseLengthMeters;

        [SerializeField]
        private int _bakedKickerCount;

        [SerializeField]
        private int _bakedGateCount;

        [SerializeField]
        private int _bakedObstacleCount;

        [SerializeField]
        private uint _bakedRulesFingerprint;

        [SerializeField]
        private int _bakedVertexCount;

        [SerializeField]
        private int _bakedTriangleIndexCount;

        public Transform? RiderRoot => _riderRoot;

        public Mesh? CourseMesh => _courseMeshFilter != null ? _courseMeshFilter.sharedMesh : null;

        public void ConfigureBakedReferences(
            MeshFilter courseMeshFilter,
            Transform riderRoot,
            Transform riderBoardPivot,
            Transform riderTorso,
            Renderer[] gateBannerRenderers,
            Material gateIdleMat,
            Material gatePassedMat,
            SnowboardRules rules)
        {
            _courseMeshFilter = courseMeshFilter;
            _riderRoot = riderRoot;
            _riderBoardPivot = riderBoardPivot;
            _riderTorso = riderTorso;
            _gateBannerRenderers = gateBannerRenderers;
            _gateIdleMat = gateIdleMat;
            _gatePassedMat = gatePassedMat;
            _bakedCourseLengthMeters = rules.CourseLength / Vec3i.Meter;
            _bakedKickerCount = rules.Kickers.Count;
            _bakedGateCount = rules.Gates.Count;
            _bakedObstacleCount = rules.Obstacles.Count;
            _bakedRulesFingerprint = rules.Fingerprint;
            var mesh = courseMeshFilter.sharedMesh;
            _bakedVertexCount = mesh != null ? mesh.vertexCount : 0;
            _bakedTriangleIndexCount = mesh != null ? mesh.triangles.Length : 0;
        }

        /// <summary>Core の <see cref="SnowboardRun"/> の状態を 3D ライダー姿勢と旗門表示へ同期する。</summary>
        public void Sync(SnowboardRun run)
        {
            if (_riderRoot == null || _riderBoardPivot == null)
            {
                return;
            }

            var pos = ToWorld(run.Position);
            _riderRoot.position = pos;

            var headingDeg = run.HeadingYaw * DegPerAngleUnit;
            var normal = new Vector3(
                run.GroundNormal.X * InvNormal,
                run.GroundNormal.Y * InvNormal,
                run.GroundNormal.Z * InvNormal).normalized;

            if (run.State == RiderState.Grounded || run.State == RiderState.Finished)
            {
                var horizForward = Quaternion.Euler(0f, headingDeg, 0f) * Vector3.forward;
                var slopeForward = Vector3.ProjectOnPlane(horizForward, normal);
                if (slopeForward.sqrMagnitude < 0.0001f)
                {
                    slopeForward = horizForward;
                }

                var baseRot = Quaternion.LookRotation(slopeForward.normalized, normal);
                var carveRoll = -run.CurrentSteer * 20f;
                _riderBoardPivot.rotation = baseRot * Quaternion.Euler(0f, 0f, carveRoll);
                _riderBoardPivot.localPosition = Vector3.zero;
            }
            else if (run.State == RiderState.Airborne)
            {
                var airYawDeg = headingDeg + (run.Trick.AirYaw * DegPerAngleUnit);
                var airPitchDeg = Vec3i.NormalizeSignedAngle(run.Trick.AirPitch) * DegPerAngleUnit;
                var grabRoll = run.Trick.ActiveGrab == TrickKind.MethodGrab ? 26f
                    : run.Trick.ActiveGrab == TrickKind.IndyGrab ? -14f : 0f;
                _riderBoardPivot.rotation = Quaternion.Euler(airPitchDeg, airYawDeg, grabRoll);
                _riderBoardPivot.localPosition = Vector3.zero;
            }
            else
            {
                // 転倒ポーズ（横に倒れ込む）
                var crashRot = Quaternion.Euler(0f, headingDeg, 78f);
                _riderBoardPivot.rotation = crashRot;
                _riderBoardPivot.localPosition = new Vector3(0f, 0.25f, 0f);
            }

            // クラウチ・グラブ時の上半身前傾
            if (_riderTorso != null)
            {
                var crouchTilt = run.IsCrouching ? 28f
                    : run.Trick.ActiveGrab == TrickKind.IndyGrab ? 45f
                    : run.Trick.ActiveGrab == TrickKind.MethodGrab ? 36f
                    : 8f;
                _riderTorso.localRotation = Quaternion.Euler(crouchTilt, 0f, 0f);
            }

            // 旗門の通過色更新
            if (_gateIdleMat != null && _gatePassedMat != null)
            {
                for (var i = 0; i < _gateBannerRenderers.Length; i++)
                {
                    var rend = _gateBannerRenderers[i];
                    if (rend != null)
                    {
                        var targetMat = run.IsGatePassed(i) ? _gatePassedMat : _gateIdleMat;
                        if (rend.sharedMaterial != targetMat)
                        {
                            rend.sharedMaterial = targetMat;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// ビルド前検証用：焼かれた Stage Prefab・コースメッシュ・キッカーリップ不連続点がルール定義と厳密一致するか照合する。
        /// </summary>
        public string? FindMismatch(SnowboardRules rules)
        {
            if (_riderRoot == null || _riderBoardPivot == null)
            {
                return "ライダーの Transform 参照が未設定です。";
            }

            if (_bakedRulesFingerprint != rules.Fingerprint)
            {
                return $"ルール指紋が不一致です（Prefab=0x{_bakedRulesFingerprint:X8}, Rules=0x{rules.Fingerprint:X8}）。シーンを再生成してください。";
            }

            var expectedLen = rules.CourseLength / Vec3i.Meter;
            if (_bakedCourseLengthMeters != expectedLen)
            {
                return $"コース長が不一致です（Prefab={_bakedCourseLengthMeters}m, Rules={expectedLen}m）。";
            }

            if (_bakedKickerCount != rules.Kickers.Count)
            {
                return $"キッカー数が不一致です（Prefab={_bakedKickerCount}, Rules={rules.Kickers.Count}）。";
            }

            if (_bakedGateCount != rules.Gates.Count || _gateBannerRenderers.Length != rules.Gates.Count)
            {
                return $"旗門数が不一致です（Prefab={_bakedGateCount}, Renderers={_gateBannerRenderers.Length}, Rules={rules.Gates.Count}）。";
            }

            if (_bakedObstacleCount != rules.Obstacles.Count)
            {
                return $"障害岩数が不一致です（Prefab={_bakedObstacleCount}, Rules={rules.Obstacles.Count}）。";
            }

            if (_courseMeshFilter == null || _courseMeshFilter.sharedMesh == null)
            {
                return "コース雪面メッシュが未設定です。";
            }

            var mesh = _courseMeshFilter.sharedMesh;
            if (mesh.vertexCount != _bakedVertexCount || mesh.triangles.Length != _bakedTriangleIndexCount)
            {
                return $"コースメッシュの頂点・三角形数が焼き込み時と一致しません（V={mesh.vertexCount}/{_bakedVertexCount}, T={mesh.triangles.Length}/{_bakedTriangleIndexCount}）。";
            }

            // リップ不連続点（上側・下側）のメッシュ頂点高さと SlopeSurface の直接照合
            var surface = new SlopeSurface(rules);
            var verts = mesh.vertices;
            const float tolerance = 0.02f;

            for (var i = 0; i < rules.Kickers.Count; i++)
            {
                var k = rules.Kickers[i];
                var targetX = k.CenterX * InvMeter;
                var targetZ = k.LipZ * InvMeter;
                var expectedTopY = surface.SampleHeight(k.CenterX, k.LipZ) * InvMeter;
                var expectedBottomY = surface.SampleBaseAndBankHeight(k.CenterX, k.LipZ) * InvMeter;

                var foundTop = false;
                var foundBottom = false;
                for (var v = 0; v < verts.Length; v++)
                {
                    var p = verts[v];
                    if (Mathf.Abs(p.x - targetX) <= 0.01f && Mathf.Abs(p.z - targetZ) <= 0.01f)
                    {
                        if (Mathf.Abs(p.y - expectedTopY) <= tolerance)
                        {
                            foundTop = true;
                        }

                        if (Mathf.Abs(p.y - expectedBottomY) <= tolerance)
                        {
                            foundBottom = true;
                        }
                    }
                }

                if (!foundTop || !foundBottom)
                {
                    return $"キッカー {i} のリップ頂点が分離・一致していません（foundTop={foundTop}, foundBottom={foundBottom}）。";
                }
            }

            return null;
        }

        public static Vector3 ToWorld(Vec3i p) =>
            new(p.X * InvMeter, p.Y * InvMeter, p.Z * InvMeter);
    }
}
