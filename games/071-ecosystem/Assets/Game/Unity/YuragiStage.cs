#nullable enable
using System;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面（既定の地図から作った 1 枚絵：むき出しの土・岩・水）と、草・動物・印の 3 つの四角形の層（<see cref="QuadLayer"/>）を描画順を分けて持つ。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数はマス数から決めた容量で足り、実行時に GameObject を作らない。
    /// 草の層は草のあるマスに草の房を量に応じた濃さで、焼けたマスに燃えさしを描く。動物の層は草食をマスの左下、肉食を右上に（同じマスに 1 頭ずつ共存できる）、
    /// 成熟前の若い個体は小さく描く。印の層は予定の介入（範囲の枠・放つ位置の点）・ドラッグのプレビュー（受け付けるなら緑、拒否なら赤）・マウスの下の枠を描く。
    /// 開始前の設定の画面では、その設定で始まる生態系（シードごとの配置）を描く（設定が変わったときだけ作る）。
    /// プレイ前の Scene ビューでも配置が見えるよう、シーン生成が試合の始めの状態（<see cref="ShowStart"/>）を 3 層の Mesh に焼いて Prefab に保存する。
    /// </summary>
    public sealed class YuragiStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int GrassOrder = 1;
        public const int AnimalOrder = 2;
        public const int MarkOrder = 3;

        /// <summary>1 マスの動物の上限（草食 1・肉食 1）。</summary>
        public const int AnimalsPerCell = 2;

        /// <summary>1 マスに描く印の上限（プレビューの塗り・マウスの枠）。予定の介入の分は <see cref="MaxPendingMarks"/> で足す。</summary>
        public const int MarksPerCell = 2;

        /// <summary>描く予定の介入の上限（1 つにつき枠か点の 1 枚）。既定の回数の合計（23）より十分多い。超えた分は描かない。</summary>
        public const int MaxPendingMarks = 128;

        public static readonly Color32 White = new(255, 255, 255, 255);
        public static readonly Color32 GrassColor = new(92, 178, 70, 255);
        public static readonly Color32 EmberColor = new(255, 150, 70, 230);
        public static readonly Color32 PreviewOk = new(120, 230, 140, 110);
        public static readonly Color32 PreviewNg = new(240, 80, 70, 120);
        public static readonly Color32 HoverFrame = new(255, 255, 255, 200);
        public static readonly Color32 PendingFrame = new(255, 226, 90, 230);

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _grass;
        [SerializeField] private QuadLayer? _animals;
        [SerializeField] private QuadLayer? _marks;

        private Ecosystem? _setupPreview;
        private EcoSetup _previewSetup;
        private int _matureSerial = -1;
        private int _herbivoreMature;
        private int _carnivoreMature;

        public SpriteRenderer Ground => _ground!;

        public QuadLayer Grass => _grass!;

        public QuadLayer Animals => _animals!;

        public QuadLayer Marks => _marks!;

        public static int CellCount => YuragiLayout.DefaultMap.CellCount;

        public static int MarkCapacity => (CellCount * MarksPerCell) + MaxPendingMarks;

        /// <summary>草のマスの不透明度：量 0 で 0、上限で 1 に近い（少し残して土を透かす）。</summary>
        public static byte GrassAlpha(int amount, int max) => (byte)Mathf.RoundToInt(Mathf.Clamp01(amount / (float)Math.Max(1, max)) * 235f);

        /// <summary>草食を描く位置（マスの左下寄り）。</summary>
        public static Vector2 HerbivoreAt(EcoMap map, int cell) => (Vector2)YuragiLayout.CellCenter(map, cell) + new Vector2(-0.12f, -0.12f);

        /// <summary>肉食を描く位置（マスの右上寄り）。</summary>
        public static Vector2 CarnivoreAt(EcoMap map, int cell) => (Vector2)YuragiLayout.CellCenter(map, cell) + new Vector2(0.12f, 0.14f);

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - YuragiLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - YuragiLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{YuragiLayout.FieldWidth}, {YuragiLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            var layers = new[]
            {
                (_grass, GrassOrder, CellCount, "草"),
                (_animals, AnimalOrder, CellCount * AnimalsPerCell, "動物"),
                (_marks, MarkOrder, MarkCapacity, "印"),
            };
            Material? shared = null;
            foreach (var (layer, order, capacity, label) in layers)
            {
                if (layer == null) { return $"{label}の層がありません"; }
                var r = layer.GetComponent<MeshRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{label}の層の描画順は {order}"; }
                if (layer.Capacity < capacity) { return $"{label}の層の容量は {capacity} 以上（{layer.Capacity}）"; }
                if (r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return $"{label}の層にタイル帳のマテリアルがありません"; }
                if (shared != null && r.sharedMaterial != shared) { return "3 つの層は同じマテリアル"; }
                shared = r.sharedMaterial;
                if (layer.transform.position.sqrMagnitude > 1e-6f || layer.transform.lossyScale != Vector3.one) { return $"{label}の層は原点・等倍"; }
            }

            return null;
        }

        /// <summary>今の Flow を描く。<paramref name="hover"/> はマウスの下のマス（地図の外・HUD の上は −1）。</summary>
        public void Show(EcoFlow flow, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            switch (flow.Screen)
            {
                case FlowScreen.Setup:
                    Draw(SetupPreview(flow), null, -1);
                    break;
                case FlowScreen.Playing:
                case FlowScreen.Paused:
                case FlowScreen.Result:
                    Draw(flow.Eco, flow, hover);
                    break;
                default:
                    Draw(null, null, -1);
                    break;
            }
        }

        /// <summary>試合の始めの状態を、予定・プレビュー・マウスの枠なしで描く（シーン生成が Prefab に焼く初期表示）。</summary>
        public void ShowStart(Ecosystem eco) => Draw(eco ?? throw new ArgumentNullException(nameof(eco)), null, -1);

        /// <summary>開始前の設定で始まる生態系（設定が変わったときだけ作り直す。描画のために毎フレーム作らない、008）。</summary>
        private Ecosystem SetupPreview(EcoFlow flow)
        {
            var s = flow.SetupValue;
            if (_setupPreview == null || s.Herbivores != _previewSetup.Herbivores || s.Carnivores != _previewSetup.Carnivores
                || s.RegrowLevel != _previewSetup.RegrowLevel || s.Seed != _previewSetup.Seed)
            {
                _setupPreview = Ecosystem.Create(flow.Config, s);
                _previewSetup = s;
                _matureSerial = -1;
            }

            return _setupPreview;
        }

        private void Draw(Ecosystem? eco, EcoFlow? flow, int hover)
        {
            _grass!.Begin();
            _animals!.Begin();
            _marks!.Begin();
            if (eco != null)
            {
                var map = eco.Map;
                var max = eco.GrassMax;
                for (var cell = 0; cell < map.CellCount; cell++)
                {
                    if (map.GroundAt(cell) != Game.Core.Ground.Meadow) { continue; }
                    var c = (Vector2)YuragiLayout.CellCenter(map, cell);
                    var g = eco.GrassAt(cell);
                    if (g > 0)
                    {
                        var color = GrassColor;
                        color.a = GrassAlpha(g, max);
                        _grass.Add(c, Vector2.one, YuragiAtlas.Tuft, color);
                    }
                    else if (eco.BurnLeft(cell) > 0)
                    {
                        _grass.Add(c, Vector2.one * 0.8f, YuragiAtlas.Ember, EmberColor);
                    }
                }

                SyncMature(eco, flow);
                // ReadOnlyCollection の foreach は列挙子を箱に入れて毎フレーム割り当てるので、添字で回す（027）
                var creatures = eco.Creatures;
                for (var i = 0; i < creatures.Count; i++)
                {
                    var cr = creatures[i];
                    if (cr.Gone) { continue; }
                    var cell = map.IndexOf(cr.Position);
                    if (cr.Animal == Animal.Herbivore)
                    {
                        _animals.Add(HerbivoreAt(map, cell), Vector2.one * (cr.Age < _herbivoreMature ? 0.56f : 0.80f), YuragiAtlas.Herbivore, White);
                    }
                    else
                    {
                        _animals.Add(CarnivoreAt(map, cell), Vector2.one * (cr.Age < _carnivoreMature ? 0.64f : 0.92f), YuragiAtlas.Carnivore, White);
                    }
                }

                if (flow != null)
                {
                    ShowPending(eco);
                    ShowPreview(flow, map, hover);
                }

                if (hover >= 0 && hover < map.CellCount) { _marks.Add(YuragiLayout.CellCenter(map, hover), Vector2.one, YuragiAtlas.Frame, HoverFrame); }
            }

            _grass.End();
            _animals.End();
            _marks.End();
        }

        /// <summary>成熟の年齢は試合ごとに 1 度だけ読む（<see cref="Ecosystem.Config"/> は深い複製なので毎フレーム読まない）。</summary>
        private void SyncMature(Ecosystem eco, EcoFlow? flow)
        {
            var serial = flow?.Serial ?? -2;
            if (serial == _matureSerial && serial != -2) { return; }
            var config = eco.Config;
            _herbivoreMature = config.Herbivore.MatureTicks;
            _carnivoreMature = config.Carnivore.MatureTicks;
            _matureSerial = serial;
        }

        /// <summary>次の Tick の始めに当たる予定の介入：範囲は枠、放つは点。</summary>
        private void ShowPending(Ecosystem eco)
        {
            var n = Math.Min(eco.Pending.Count, MaxPendingMarks);
            for (var i = 0; i < n; i++)
            {
                var iv = eco.Pending[i];
                if (iv.IsRelease)
                {
                    var cell = eco.Map.IndexOf(new Vec2i(iv.Area.MinX, iv.Area.MinY));
                    var at = iv.Kind == InterventionKind.ReleaseHerbivore ? HerbivoreAt(eco.Map, cell) : CarnivoreAt(eco.Map, cell);
                    _marks!.Add(at, Vector2.one * 0.5f, YuragiAtlas.Dot, PendingFrame);
                    continue;
                }

                var a = iv.Area;
                var center = new Vector2((a.MinX + a.MaxX + 1) / 2f, (a.MinY + a.MaxY + 1) / 2f);
                _marks!.Add(center, new Vector2(a.Columns, a.Rows), YuragiAtlas.Frame, PendingFrame);
            }
        }

        private void ShowPreview(EcoFlow flow, EcoMap map, int hover)
        {
            if (flow.Screen != FlowScreen.Playing || flow.Preview(hover) is not { } preview) { return; }
            var iv = preview.Intervention;
            var ok = preview.Refusal == Refusal.None;
            var fill = ok ? PreviewOk : PreviewNg;
            if (iv.IsRelease)
            {
                var cell = map.IndexOf(new Vec2i(iv.Area.MinX, iv.Area.MinY));
                _marks!.Add(YuragiLayout.CellCenter(map, cell), Vector2.one, YuragiAtlas.Solid, fill);
                if (!ok) { _marks.Add(YuragiLayout.CellCenter(map, cell), Vector2.one * 0.8f, YuragiAtlas.Cross, PreviewNg); }
                return;
            }

            var a = iv.Area;
            for (var y = Math.Max(0, a.MinY); y <= Math.Min(map.Height - 1, a.MaxY); y++)
            {
                for (var x = Math.Max(0, a.MinX); x <= Math.Min(map.Width - 1, a.MaxX); x++)
                {
                    _marks!.Add(YuragiLayout.CellCenter(map, map.IndexOf(new Vec2i(x, y))), Vector2.one, YuragiAtlas.Solid, fill);
                }
            }
        }
    }
}
