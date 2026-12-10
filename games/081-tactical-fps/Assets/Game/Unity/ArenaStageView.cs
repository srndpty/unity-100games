#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 3D アリーナ Stage Prefab・敵 3 体アバター・弾道トレーサー・着弾弾痕を管理する描画コンポーネント。
    /// 座標変換は Core (X=東, Y=北, Z=上, 256単位=1m) → Unity (X=東, Y=上, Z=北) で統一する。
    /// </summary>
    public sealed class ArenaStageView : MonoBehaviour
    {
        public const float UnitsToMeters = 1f / Units.Tile;

        [SerializeField]
        private Transform? _obstaclesRoot;

        [SerializeField]
        private Transform[] _enemyRoots = Array.Empty<Transform>();

        [SerializeField]
        private Material? _tracerPlayerMat;

        [SerializeField]
        private Material? _tracerEnemyMat;

        [SerializeField]
        private Material? _impactMat;

        private readonly List<TracerInstance> _tracers = new();
        private readonly List<ImpactInstance> _impacts = new();
        private Material[] _enemyBodyMats = Array.Empty<Material>();
        private Mesh? _impactMesh;

        private sealed class TracerInstance
        {
            public GameObject Go = null!;
            public LineRenderer Line = null!;
            public float RemainingSeconds;
        }

        private sealed class ImpactInstance
        {
            public GameObject Go = null!;
            public float RemainingSeconds;
        }

        public static Vector3 CoreToUnity(Vec3i p) =>
            new(p.X * UnitsToMeters, p.Z * UnitsToMeters, p.Y * UnitsToMeters);

        public static Vector3 CoreXYToUnity(Vec2i xy, float heightMeters = 0f) =>
            new(xy.X * UnitsToMeters, heightMeters, xy.Y * UnitsToMeters);

        public static float CoreYawToUnityDegrees(int yaw) => 90f - (yaw * 360f / Trig.FullTurn);

        public static float CorePitchToUnityDegrees(int pitch) => -(pitch * 360f / Trig.FullTurn);

        public void ConfigureReferences(
            Transform obstaclesRoot,
            Transform[] enemyRoots,
            Material tracerPlayerMat,
            Material tracerEnemyMat,
            Material impactMat)
        {
            _obstaclesRoot = obstaclesRoot;
            _enemyRoots = enemyRoots;
            _tracerPlayerMat = tracerPlayerMat;
            _tracerEnemyMat = tracerEnemyMat;
            _impactMat = impactMat;
        }

        /// <summary>Stage Prefab の遮蔽物数が Core の <see cref="ArenaMap"/> と一致するかを検証する。</summary>
        public string? FindMismatch(ArenaMap map)
        {
            if (map == null) { return "ArenaMap が null です。"; }
            if (_obstaclesRoot == null) { return "ObstaclesRoot が未設定です。"; }
            if (_obstaclesRoot.childCount != map.ObstacleBoxes.Count)
            {
                return $"遮蔽物数が一致しません（Stage: {_obstaclesRoot.childCount}, Core: {map.ObstacleBoxes.Count}）。";
            }

            if (_enemyRoots == null || _enemyRoots.Length != ArenaMap.EnemyCount)
            {
                return $"敵アバター数が一致しません（Stage: {_enemyRoots?.Length ?? 0}, Core: {ArenaMap.EnemyCount}）。";
            }

            return null;
        }

        public void EnsureRuntimeVisuals()
        {
            if (_enemyBodyMats.Length != _enemyRoots.Length)
            {
                _enemyBodyMats = new Material[_enemyRoots.Length];
                for (var i = 0; i < _enemyRoots.Length; i++)
                {
                    if (_enemyRoots[i] == null) { continue; }
                    var body = _enemyRoots[i].Find("Body");
                    if (body != null && body.TryGetComponent<Renderer>(out var rend) && rend.sharedMaterial != null)
                    {
                        var inst = new Material(rend.sharedMaterial);
                        rend.sharedMaterial = inst;
                        _enemyBodyMats[i] = inst;
                    }
                }
            }

            if (_impactMesh == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _impactMesh = Instantiate(tmp.GetComponent<MeshFilter>().sharedMesh);
                Destroy(tmp);
            }
        }

        /// <summary>Core の敵状態（または試合外の初期配置）を 3D アバターへ反映する。</summary>
        public void SyncEnemies(TacticalMatch? match, ArenaMap map)
        {
            if (_enemyRoots == null) { return; }
            for (var i = 0; i < _enemyRoots.Length; i++)
            {
                var root = _enemyRoots[i];
                if (root == null) { continue; }

                if (match == null)
                {
                    var spawn = map.EnemySpawns[i].CenterXY;
                    root.gameObject.SetActive(true);
                    root.position = CoreXYToUnity(spawn, 0f);
                    root.rotation = Quaternion.Euler(0f, CoreYawToUnityDegrees(Trig.Down), 0f);
                    SetEnemyTint(i, new Color(0.85f, 0.25f, 0.22f));
                    continue;
                }

                var enemy = match.Enemies[i];
                root.gameObject.SetActive(enemy.IsAlive);
                if (!enemy.IsAlive) { continue; }

                root.position = CoreXYToUnity(enemy.PositionXY, 0f);
                root.rotation = Quaternion.Euler(0f, CoreYawToUnityDegrees(enemy.FacingYaw), 0f);

                var color = enemy.State switch
                {
                    EnemyTacticState.Engage => new Color(0.95f, 0.18f, 0.15f),
                    EnemyTacticState.TakeCover => new Color(0.95f, 0.65f, 0.15f),
                    EnemyTacticState.Flank => new Color(0.88f, 0.25f, 0.72f),
                    EnemyTacticState.Investigate => new Color(0.92f, 0.45f, 0.20f),
                    _ => new Color(0.75f, 0.28f, 0.28f),
                };
                SetEnemyTint(i, color);
            }
        }

        public void SpawnShotEffect(ShotTraceEvent trace)
        {
            var start = CoreToUnity(trace.Origin);
            var end = CoreToUnity(trace.ImpactPoint);

            // トレーサー（始点を目線から少し下へオフセットして見やすくする）
            var visualStart = trace.FromPlayer ? start + new Vector3(0f, -0.08f, 0f) : start;
            var go = new GameObject("ShotTracer");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.SetPosition(0, visualStart);
            lr.SetPosition(1, end);
            lr.startWidth = trace.FromPlayer ? 0.025f : 0.03f;
            lr.endWidth = 0.01f;
            lr.useWorldSpace = true;
            lr.sharedMaterial = trace.FromPlayer ? _tracerPlayerMat : _tracerEnemyMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            _tracers.Add(new TracerInstance { Go = go, Line = lr, RemainingSeconds = 0.12f });

            // 遮蔽物命中時は弾痕キューブを残す
            if (trace.Zone == HitZone.Obstacle && _impactMesh != null && _impactMat != null)
            {
                var mark = new GameObject("ImpactMark");
                mark.transform.SetParent(transform, false);
                mark.transform.position = end;
                mark.transform.localScale = new Vector3(0.08f, 0.08f, 0.08f);
                var mf = mark.AddComponent<MeshFilter>();
                mf.sharedMesh = _impactMesh;
                var mr = mark.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _impactMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _impacts.Add(new ImpactInstance { Go = mark, RemainingSeconds = 4.0f });
                if (_impacts.Count > 32)
                {
                    Destroy(_impacts[0].Go);
                    _impacts.RemoveAt(0);
                }
            }
        }

        public void TickEffects(float deltaSeconds)
        {
            for (var i = _tracers.Count - 1; i >= 0; i--)
            {
                _tracers[i].RemainingSeconds -= deltaSeconds;
                if (_tracers[i].RemainingSeconds <= 0f)
                {
                    if (_tracers[i].Go != null) { Destroy(_tracers[i].Go); }
                    _tracers.RemoveAt(i);
                }
            }

            for (var i = _impacts.Count - 1; i >= 0; i--)
            {
                _impacts[i].RemainingSeconds -= deltaSeconds;
                if (_impacts[i].RemainingSeconds <= 0f)
                {
                    if (_impacts[i].Go != null) { Destroy(_impacts[i].Go); }
                    _impacts.RemoveAt(i);
                }
            }
        }

        public void ClearEffects()
        {
            for (var i = 0; i < _tracers.Count; i++)
            {
                if (_tracers[i].Go != null) { Destroy(_tracers[i].Go); }
            }

            _tracers.Clear();

            for (var i = 0; i < _impacts.Count; i++)
            {
                if (_impacts[i].Go != null) { Destroy(_impacts[i].Go); }
            }

            _impacts.Clear();
        }

        private void SetEnemyTint(int index, Color color)
        {
            if (index < 0 || index >= _enemyBodyMats.Length) { return; }
            var mat = _enemyBodyMats[index];
            if (mat != null)
            {
                mat.color = color;
            }
        }

        private void OnDestroy()
        {
            ClearEffects();
            for (var i = 0; i < _enemyBodyMats.Length; i++)
            {
                if (_enemyBodyMats[i] != null)
                {
                    Destroy(_enemyBodyMats[i]);
                }
            }

            if (_impactMesh != null)
            {
                Destroy(_impactMesh);
                _impactMesh = null;
            }
        }
    }
}
