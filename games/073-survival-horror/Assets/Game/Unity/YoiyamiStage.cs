using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 洋館の 3D の Stage。壁・床・扉・品・敵・プレイヤーは Prefab に置いてあり（シーン生成が Core の地図から作る）、
    /// ここでは <see cref="PlayerView"/>（人が知ってよいことだけ）を写す。視界の外の敵は描かない。
    /// 補間はせず、その Tick の状態をそのまま描く。
    /// </summary>
    public sealed class YoiyamiStage : MonoBehaviour
    {
        /// <summary>聞こえた音の印の数（同時に出せる数）。</summary>
        public const int MarkerCount = 8;

        [SerializeField] private MeshFilter _walls;
        [SerializeField] private int[] _wallCells = Array.Empty<int>();
        [SerializeField] private Transform _exit;
        [SerializeField] private Transform[] _doors = Array.Empty<Transform>();
        [SerializeField] private Renderer[] _doorPanels = Array.Empty<Renderer>();
        [SerializeField] private Material _doorWood;
        [SerializeField] private Material _doorCopper;
        [SerializeField] private Material _doorSilver;
        [SerializeField] private Transform[] _items = Array.Empty<Transform>();
        [SerializeField] private Transform[] _enemies = Array.Empty<Transform>();
        [SerializeField] private Transform _player;
        [SerializeField] private Renderer[] _playerRenderers = Array.Empty<Renderer>();
        [SerializeField] private Transform _gun;
        [SerializeField] private MeshFilter _light;
        [SerializeField] private MeshFilter _ambient;
        [SerializeField] private Renderer[] _markers = Array.Empty<Renderer>();
        [SerializeField] private Material[] _markerMaterials = Array.Empty<Material>();
        [SerializeField] private LineRenderer _shot;

        private readonly List<Vector3> _vertices = new();
        private readonly List<int> _triangles = new();
        private readonly List<HeardMark> _heard = new();
        private int[] _lightAngles = Array.Empty<int>();
        private int[] _lightReach = Array.Empty<int>();
        private int[] _ambientAngles = Array.Empty<int>();
        private int[] _ambientReach = Array.Empty<int>();
        private Mesh _lightMesh;
        private Mesh _ambientMesh;
        private object _heardOwner;

        public Transform Player => _player;

        public IReadOnlyList<Transform> Enemies => _enemies;

        public IReadOnlyList<Transform> Items => _items;

        public IReadOnlyList<Transform> Doors => _doors;

        public IReadOnlyList<Renderer> DoorPanels => _doorPanels;

        public Mesh LightMesh => EnsureMeshes()._lightMesh;

        public Mesh AmbientMesh => EnsureMeshes()._ambientMesh;

        public IReadOnlyList<Renderer> Markers => _markers;

        public LineRenderer Shot => _shot;

        // 光の Mesh は毎フレーム頂点を書き換える。範囲は洋館の全体で 1 回だけ置く（040：作ったときの bounds のままだと消える）。
        // ゲームの Awake から先に描かれることがある（Awake の順は決まらない）ので、最初に要るときに作る。
        private YoiyamiStage EnsureMeshes()
        {
            if (_lightMesh != null) { return this; }
            _lightMesh = NewDynamicMesh("YoiyamiLight");
            _ambientMesh = NewDynamicMesh("YoiyamiAmbient");
            _light.sharedMesh = _lightMesh;
            _ambient.sharedMesh = _ambientMesh;
            return this;
        }

        private void OnDestroy()
        {
            if (_lightMesh != null) { Destroy(_lightMesh); }
            if (_ambientMesh != null) { Destroy(_ambientMesh); }
        }

        /// <summary>
        /// 試合の窓口を描く。<paramref name="owner"/> は試合の識別（変わったら聞こえた音の記録を捨てる）。
        /// <paramref name="heard"/> は前回の描画の後に進めた全ての Tick に聞こえた音（Flow がためたもの。1 フレームに数 Tick 進めても落とさない）。
        /// </summary>
        public void Render(PlayerView view, object owner, IReadOnlyList<HeardMark> heard, int lightRays, int ambientRays, int heardShowTicks, int shotShowTicks)
        {
            if (view == null) { throw new ArgumentNullException(nameof(view)); }
            EnsureMeshes();
            RenderPlayer(view);
            RenderDoors(view);
            RenderItems(view);
            RenderEnemies(view);
            RenderLight(view, lightRays, ambientRays);
            RenderHeard(view, owner, heard, heardShowTicks);
            RenderShot(view, shotShowTicks);
        }

        /// <summary>Prefab が Core の洋館と一致しなければ理由を返す（一致すれば null）。種類と位置まで比べる（023）。</summary>
        public string Mismatch(Mansion mansion)
        {
            if (mansion == null) { throw new ArgumentNullException(nameof(mansion)); }
            var map = mansion.Map;
            var walls = StageMath.WallCells(map);
            if (_wallCells == null || _wallCells.Length != walls.Length) { return $"壁のマスの数が違います（Prefab {_wallCells?.Length ?? 0}、地図 {walls.Length}）"; }
            for (var i = 0; i < walls.Length; i++)
            {
                if (_wallCells[i] != walls[i]) { return $"壁のマス {map.CellAt(walls[i])} が Prefab と違います"; }
            }

            if (_walls == null || _walls.sharedMesh == null) { return "壁の Mesh がありません"; }
            if (_walls.sharedMesh.vertexCount != StageMath.WallVertexCount(map)) { return $"壁の Mesh の頂点の数が違います（{_walls.sharedMesh.vertexCount}、地図から {StageMath.WallVertexCount(map)}）"; }
            if (_exit == null || !Near(_exit.localPosition, StageMath.World(mansion.Exit))) { return "通用口の位置が違います"; }
            if (_doors.Length != map.Doors.Count || _doorPanels.Length != map.Doors.Count) { return $"扉の数が違います（Prefab {_doors.Length}、地図 {map.Doors.Count}）"; }
            for (var i = 0; i < map.Doors.Count; i++)
            {
                var cell = map.Doors[i];
                if (_doors[i] == null || _doorPanels[i] == null) { return $"扉 {i} がありません"; }
                if (!Near(_doors[i].localPosition, StageMath.World(cell))) { return $"扉 {i} の位置が {cell} と違います"; }
                if (_doors[i].name != DoorName(i, map)) { return $"扉 {i} の種類が違います（{_doors[i].name}、地図 {DoorName(i, map)}）"; }
            }

            if (_items.Length != mansion.Items.Count) { return $"品の数が違います（Prefab {_items.Length}、洋館 {mansion.Items.Count}）"; }
            for (var i = 0; i < mansion.Items.Count; i++)
            {
                var item = mansion.Items[i];
                if (_items[i] == null) { return $"品 {i} がありません"; }
                if (!Near(_items[i].localPosition, StageMath.World(item.Cell))) { return $"品 {i} の位置が {item.Cell} と違います"; }
                if (_items[i].name != ItemName(i, item)) { return $"品 {i} の種類が違います（{_items[i].name}、洋館 {ItemName(i, item)}）"; }
            }

            if (_enemies.Length != mansion.Enemies.Count) { return $"敵の数が違います（Prefab {_enemies.Length}、洋館 {mansion.Enemies.Count}）"; }
            for (var i = 0; i < mansion.Enemies.Count; i++)
            {
                if (_enemies[i] == null) { return $"敵 {i} がありません"; }
                if (_enemies[i].name != EnemyName(i, mansion.Enemies[i])) { return $"敵 {i} の種類が違います（{_enemies[i].name}、洋館 {EnemyName(i, mansion.Enemies[i])}）"; }
            }

            if (_player == null || _gun == null || _light == null || _ambient == null || _shot == null) { return "プレイヤー・光・射線の部品がありません"; }
            if (_markers.Length != MarkerCount) { return $"音の印の数が違います（{_markers.Length}）"; }
            for (var i = 0; i < Enum.GetNames(typeof(SoundKind)).Length; i++)
            {
                if (_markerMaterials.Length <= i || _markerMaterials[i] == null) { return $"音の印の色 {(SoundKind)i} がありません"; }
            }

            return _doorWood == null || _doorCopper == null || _doorSilver == null ? "扉の素材がありません" : null;
        }

        public static string DoorName(int index, MansionMap map)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var cell = map.Doors[index];
            return map[cell] == TileKind.LockedDoor ? $"Door{index}_{map.LockOf(cell)}" : $"Door{index}";
        }

        public static string ItemName(int index, ItemPlan item) => item.Kind == ItemKind.Key ? $"Item{index}_{item.Kind}_{item.Key}" : $"Item{index}_{item.Kind}";

        public static string EnemyName(int index, EnemyPlan enemy)
        {
            if (enemy == null) { throw new ArgumentNullException(nameof(enemy)); }
            return $"Enemy{index}_{enemy.Kind}";
        }

        private void RenderPlayer(PlayerView view)
        {
            _player.localPosition = StageMath.World(view.Center);
            _player.localRotation = StageMath.Facing(view.Facing);

            // 銃はいつも前へ向けて構える（すぐ撃てる）。突き飛ばされている間は下げる。
            _gun.localPosition = view.KnockLeft > 0 ? new Vector3(0.24f, 0.62f, 0.14f) : new Vector3(0.12f, 0.95f, 0.42f);
            _gun.localRotation = view.KnockLeft > 0 ? Quaternion.Euler(50f, 0f, 0f) : Quaternion.identity;

            // 無敵の間は Tick で点滅させる（撮影でも同じ絵になる）。
            var visible = view.Invulnerable <= 0 || (view.Invulnerable / 6) % 2 == 0;
            foreach (var r in _playerRenderers) { r.enabled = visible; }
        }

        private void RenderDoors(PlayerView view)
        {
            var map = view.Map;
            for (var i = 0; i < _doors.Length; i++)
            {
                var state = view.KnownDoor(i);
                var panel = _doorPanels[i];
                panel.enabled = state != DoorState.Open;
                if (state == DoorState.Locked) { panel.sharedMaterial = map.LockOf(map.Doors[i]) == KeyKind.Copper ? _doorCopper : _doorSilver; }
                else { panel.sharedMaterial = _doorWood; }
            }
        }

        private void RenderItems(PlayerView view)
        {
            foreach (var item in _items) { item.gameObject.SetActive(false); }
            var items = view.Items;
            for (var i = 0; i < items.Count; i++)
            {
                var item = _items[items[i].Id];
                item.gameObject.SetActive(true);

                // 鍵だけゆっくり回して目立たせる（Tick で決める）。
                item.localRotation = items[i].Kind == ItemKind.Key ? Quaternion.Euler(0f, view.Ticks % 240 * 1.5f, 0f) : Quaternion.identity;
            }
        }

        private void RenderEnemies(PlayerView view)
        {
            foreach (var enemy in _enemies) { enemy.gameObject.SetActive(false); }
            var enemies = view.Enemies;
            for (var i = 0; i < enemies.Count; i++)
            {
                var e = enemies[i];
                var t = _enemies[e.Id];
                t.gameObject.SetActive(true);
                t.localPosition = StageMath.World(e.Position);
                var tilt = e.Mode switch
                {
                    EnemyMode.Dead => Quaternion.Euler(-90f, 0f, 0f),
                    EnemyMode.Stunned => Quaternion.Euler(-22f, 0f, 0f),
                    _ => Quaternion.identity,
                };
                t.localRotation = StageMath.Facing(e.Facing) * tilt;
            }
        }

        private void RenderLight(PlayerView view, int lightRays, int ambientRays)
        {
            if (_lightAngles.Length != lightRays)
            {
                _lightAngles = new int[lightRays];
                _lightReach = new int[lightRays];
            }

            if (_ambientAngles.Length != ambientRays)
            {
                _ambientAngles = new int[ambientRays];
                _ambientReach = new int[ambientRays];
            }

            for (var i = 0; i < lightRays; i++)
            {
                _lightAngles[i] = Vision.FanAngle(view.Facing, view.Light.HalfAngle, i, lightRays);
                _lightReach[i] = view.LightReach(i, lightRays);
            }

            for (var i = 0; i < ambientRays; i++)
            {
                _ambientAngles[i] = (int)((long)IntGeometry.Trig.FullTurn * i / ambientRays);
                _ambientReach[i] = view.AmbientReach(i, ambientRays);
            }

            var center = StageMath.World(view.Center);
            Fill(_lightMesh, center, _lightAngles, _lightReach, false);
            Fill(_ambientMesh, center, _ambientAngles, _ambientReach, true);
        }

        private void Fill(Mesh mesh, Vector3 center, int[] angles, int[] reach, bool closed)
        {
            StageMath.FanPolygon(center, angles, reach, angles.Length, closed, _vertices, _triangles);
            mesh.Clear(false);
            mesh.SetVertices(_vertices);
            mesh.SetTriangles(_triangles, 0, false);
            mesh.bounds = MeshBounds;
        }

        private void RenderHeard(PlayerView view, object owner, IReadOnlyList<HeardMark> heard, int showTicks)
        {
            if (heard == null) { throw new ArgumentNullException(nameof(heard)); }
            if (!ReferenceEquals(owner, _heardOwner))
            {
                _heardOwner = owner;
                _heard.Clear();
            }

            for (var i = 0; i < heard.Count; i++) { _heard.Add(heard[i]); }

            for (var i = _heard.Count - 1; i >= 0; i--)
            {
                if (view.Ticks - _heard[i].Tick >= showTicks) { _heard.RemoveAt(i); }
            }

            while (_heard.Count > _markers.Length) { _heard.RemoveAt(0); }
            var center = StageMath.World(view.Center);
            for (var i = 0; i < _markers.Length; i++)
            {
                var marker = _markers[i];
                if (i >= _heard.Count)
                {
                    marker.enabled = false;
                    continue;
                }

                var kind = _heard[i].Kind;
                var angle = _heard[i].Angle;
                var radians = IntGeometry.Trig.Normalize(angle) * (Mathf.PI * 2f / IntGeometry.Trig.FullTurn);
                marker.enabled = true;
                marker.sharedMaterial = _markerMaterials[(int)kind];
                marker.transform.localPosition = center + new Vector3(Mathf.Cos(radians) * 1.1f, 0.05f, Mathf.Sin(radians) * 1.1f);
                marker.transform.localRotation = StageMath.Facing(angle) * Quaternion.Euler(90f, 0f, 0f);
            }
        }

        private void RenderShot(PlayerView view, int showTicks)
        {
            var shot = view.LastShot;
            var visible = shot.HasValue && view.Ticks - shot.Value.Tick < showTicks;
            _shot.enabled = visible;
            if (!visible) { return; }
            _shot.SetPosition(0, StageMath.World(shot.Value.From, 0.9f));
            _shot.SetPosition(1, StageMath.World(shot.Value.To, 0.9f));
        }

        private static Mesh NewDynamicMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            mesh.bounds = MeshBounds;
            return mesh;
        }

        // 洋館の全体を覆う範囲（地図は 64 マス以内）。
        private static readonly Bounds MeshBounds = new(new Vector3(32f, 0f, 32f), new Vector3(128f, 4f, 128f));

        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-6f;
    }
}
