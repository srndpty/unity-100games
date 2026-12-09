#nullable enable
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 2D 工場盤面・設備・アイテム・複数ボット・衝突赤枠の描画。
    /// プレイ前から Scene ビューで見える Prefab として構成される。
    /// </summary>
    public sealed class AutomationStage : MonoBehaviour
    {
        public const int MaxWidth = 7;
        public const int MaxHeight = 5;
        public const int MaxCells = MaxWidth * MaxHeight;
        public const int MaxBots = 2;

        // 画面左側（HUD パネルと重ならない領域）の中心とセル間隔
        private static readonly Vector2 BoardCenter = new(-3.8f, -0.15f);
        private const float CellSpacing = 1.16f;

        private static readonly Color FloorColor = new(0.16f, 0.20f, 0.25f, 1f);
        private static readonly Color WallColor = new(0.08f, 0.10f, 0.13f, 1f);
        private static readonly Color InputColor = new(0.15f, 0.42f, 0.56f, 1f);
        private static readonly Color ProcessorColor = new(0.56f, 0.36f, 0.14f, 1f);
        private static readonly Color CombinerColor = new(0.45f, 0.22f, 0.56f, 1f);
        private static readonly Color OutputColor = new(0.16f, 0.50f, 0.32f, 1f);

        private static readonly Color BotAColor = new(0.24f, 0.68f, 0.96f, 1f);
        private static readonly Color BotBColor = new(0.96f, 0.58f, 0.20f, 1f);
        private static readonly Color SyncTint = new(0.95f, 0.92f, 0.38f, 1f);

        [SerializeField] private SpriteRenderer? _boardBg;
        [SerializeField] private SpriteRenderer[] _tileRenderers = new SpriteRenderer[MaxCells];
        [SerializeField] private SpriteRenderer[] _itemRenderers = new SpriteRenderer[MaxCells];
        [SerializeField] private SpriteRenderer[] _botRenderers = new SpriteRenderer[MaxBots];
        [SerializeField] private SpriteRenderer[] _botCarryRenderers = new SpriteRenderer[MaxBots];
        [SerializeField] private SpriteRenderer[] _botSyncRings = new SpriteRenderer[MaxBots];
        [SerializeField] private SpriteRenderer[] _conflictMarkers = new SpriteRenderer[MaxBots];

        [SerializeField] private Sprite? _floorSprite;
        [SerializeField] private Sprite? _wallSprite;
        [SerializeField] private Sprite? _inputSprite;
        [SerializeField] private Sprite? _processorSprite;
        [SerializeField] private Sprite? _combinerSprite;
        [SerializeField] private Sprite? _outputSprite;
        [SerializeField] private Sprite? _itemSprite;
        [SerializeField] private Sprite? _botSprite;
        [SerializeField] private Sprite? _ringSprite;
        [SerializeField] private Sprite? _conflictSprite;

        public int ActiveBotCount { get; private set; }
        public int ActiveTileCount { get; private set; }
        public bool ConflictHighlighted { get; private set; }

        public string? Mismatch()
        {
            if (_boardBg == null) { return "BoardBg が未設定です。"; }
            if (_tileRenderers == null || _tileRenderers.Length != MaxCells) { return "TileRenderers の数が不正です。"; }
            if (_itemRenderers == null || _itemRenderers.Length != MaxCells) { return "ItemRenderers の数が不正です。"; }
            if (_botRenderers == null || _botRenderers.Length != MaxBots) { return "BotRenderers の数が不正です。"; }
            if (_botCarryRenderers == null || _botCarryRenderers.Length != MaxBots) { return "BotCarryRenderers の数が不正です。"; }
            if (_botSyncRings == null || _botSyncRings.Length != MaxBots) { return "BotSyncRings の数が不正です。"; }
            if (_conflictMarkers == null || _conflictMarkers.Length != MaxBots) { return "ConflictMarkers の数が不正です。"; }

            for (int i = 0; i < MaxCells; i++)
            {
                if (_tileRenderers[i] == null || _itemRenderers[i] == null) { return $"セル {i} の Renderer が欠けています。"; }
            }

            for (int i = 0; i < MaxBots; i++)
            {
                if (_botRenderers[i] == null || _botCarryRenderers[i] == null || _botSyncRings[i] == null || _conflictMarkers[i] == null)
                {
                    return $"ボット {i} の Renderer が欠けています。";
                }
            }

            if (_floorSprite == null || _wallSprite == null || _inputSprite == null ||
                _processorSprite == null || _combinerSprite == null || _outputSprite == null ||
                _itemSprite == null || _botSprite == null || _ringSprite == null || _conflictSprite == null)
            {
                return "必要なスプライト参照が不足しています。";
            }

            return null;
        }

        public void Render(AutomationFlow flow)
        {
            bool showBoard = flow.Screen == ScreenId.Workbench ||
                             flow.Screen == ScreenId.Result ||
                             (flow.Screen == ScreenId.HowTo && flow.ReturnScreen == ScreenId.Workbench) ||
                             (flow.Screen == ScreenId.Hint && flow.ReturnScreen == ScreenId.Workbench);

            var spec = flow.CurrentPuzzle;
            RenderPuzzleState(spec, flow.CurrentFrame, flow.IsAtFailureFrame ? flow.ActiveTrace?.Failure : null, showBoard);
        }

        public void RenderPreview(PuzzleSpec spec)
        {
            RenderPuzzleState(spec, null, null, true);
        }

        private void RenderPuzzleState(PuzzleSpec spec, CycleFrame? frame, FailureInfo? failure, bool visible)
        {
            if (_boardBg != null)
            {
                _boardBg.enabled = visible;
                _boardBg.transform.position = new Vector3(BoardCenter.x, BoardCenter.y, 1f);
                _boardBg.transform.localScale = new Vector3((spec.Width * CellSpacing) + 0.65f, (spec.Height * CellSpacing) + 0.65f, 1f);
            }

            ActiveTileCount = 0;
            ActiveBotCount = 0;
            ConflictHighlighted = false;

            for (int i = 0; i < MaxCells; i++)
            {
                _tileRenderers[i].enabled = false;
                _itemRenderers[i].enabled = false;
            }

            for (int i = 0; i < MaxBots; i++)
            {
                _botRenderers[i].enabled = false;
                _botCarryRenderers[i].enabled = false;
                _botSyncRings[i].enabled = false;
                _conflictMarkers[i].enabled = false;
            }

            if (!visible)
            {
                return;
            }

            // 盤面タイル & アイテム描画
            for (int y = 0; y < spec.Height; y++)
            {
                for (int x = 0; x < spec.Width; x++)
                {
                    int idx = (y * spec.Width) + x;
                    var tile = spec.TileAt(x, y);
                    var gridPos = new Vec2i(x, y);
                    var worldPos = GridToWorld(spec, gridPos);

                    var tileSr = _tileRenderers[idx];
                    tileSr.enabled = true;
                    tileSr.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
                    tileSr.transform.localScale = Vector3.one * (CellSpacing * 0.94f);
                    ApplyTileVisual(tileSr, tile);
                    ActiveTileCount++;

                    ItemKind boardItem = frame != null
                        ? frame.BoardItems[idx]
                        : (tile.Kind == TileKind.Input ? tile.SupplyItem : ItemKind.None);

                    var itemSr = _itemRenderers[idx];
                    if (boardItem != ItemKind.None)
                    {
                        bool botOnTile = IsAnyBotAt(spec, frame, gridPos);
                        itemSr.enabled = true;
                        if (botOnTile)
                        {
                            // ボットと重なる足元アイテムは右下隅・手前に描画して存在を明示
                            itemSr.transform.position = new Vector3(
                                worldPos.x + (CellSpacing * 0.28f),
                                worldPos.y - (CellSpacing * 0.28f),
                                -0.65f);
                            itemSr.transform.localScale = Vector3.one * (CellSpacing * 0.36f);
                            itemSr.sortingOrder = 6;
                        }
                        else
                        {
                            itemSr.transform.position = new Vector3(worldPos.x, worldPos.y, -0.2f);
                            itemSr.transform.localScale = Vector3.one * (CellSpacing * 0.48f);
                            itemSr.sortingOrder = 2;
                        }

                        itemSr.sprite = _itemSprite;
                        itemSr.color = ItemColor(boardItem);
                    }
                }
            }

            // アクチュエータ描画
            for (int i = 0; i < spec.Actuators.Count && i < MaxBots; i++)
            {
                Vec2i botPos = frame != null ? frame.Actuators[i].Pos : spec.Actuators[i].Pos;
                ItemKind holding = frame != null ? frame.Actuators[i].Holding : ItemKind.None;
                bool waitingSync = frame != null && frame.Actuators[i].WaitingSync;

                var worldPos = GridToWorld(spec, botPos);
                var botSr = _botRenderers[i];
                botSr.enabled = true;
                botSr.transform.position = new Vector3(worldPos.x, worldPos.y, -0.4f);
                botSr.transform.localScale = Vector3.one * (CellSpacing * 0.72f);
                botSr.sprite = _botSprite;
                botSr.color = i == 0 ? BotAColor : BotBColor;
                ActiveBotCount++;

                var carrySr = _botCarryRenderers[i];
                if (holding != ItemKind.None)
                {
                    carrySr.enabled = true;
                    carrySr.transform.position = new Vector3(worldPos.x, worldPos.y + 0.04f, -0.55f);
                    carrySr.transform.localScale = Vector3.one * (CellSpacing * 0.36f);
                    carrySr.sprite = _itemSprite;
                    carrySr.color = ItemColor(holding);
                }

                var ringSr = _botSyncRings[i];
                if (waitingSync)
                {
                    ringSr.enabled = true;
                    ringSr.transform.position = new Vector3(worldPos.x, worldPos.y, -0.5f);
                    ringSr.transform.localScale = Vector3.one * (CellSpacing * 0.88f);
                    ringSr.sprite = _ringSprite;
                    ringSr.color = SyncTint;
                }
            }

            // 失敗箇所の赤ハイライト
            if (failure != null)
            {
                ConflictHighlighted = true;
                ShowConflictMarker(0, spec, failure.PrimaryPos);
                if (failure.SecondaryBot >= 0 && failure.SecondaryPos != failure.PrimaryPos)
                {
                    ShowConflictMarker(1, spec, failure.SecondaryPos);
                }
            }
        }

        private static bool IsAnyBotAt(PuzzleSpec spec, CycleFrame? frame, Vec2i pos)
        {
            for (int i = 0; i < spec.Actuators.Count && i < MaxBots; i++)
            {
                Vec2i botPos = frame != null ? frame.Actuators[i].Pos : spec.Actuators[i].Pos;
                if (botPos == pos) { return true; }
            }

            return false;
        }

        private void ShowConflictMarker(int markerIdx, PuzzleSpec spec, Vec2i gridPos)
        {
            if (markerIdx < 0 || markerIdx >= _conflictMarkers.Length) { return; }
            var clamped = new Vec2i(
                Mathf.Clamp(gridPos.X, 0, spec.Width - 1),
                Mathf.Clamp(gridPos.Y, 0, spec.Height - 1));
            var worldPos = GridToWorld(spec, clamped);
            var sr = _conflictMarkers[markerIdx];
            sr.enabled = true;
            sr.transform.position = new Vector3(worldPos.x, worldPos.y, -0.8f);
            sr.transform.localScale = Vector3.one * (CellSpacing * 0.96f);
            sr.sprite = _conflictSprite;
            sr.color = new Color(1f, 0.22f, 0.22f, 0.95f);
        }

        private void ApplyTileVisual(SpriteRenderer sr, TileCell tile)
        {
            switch (tile.Kind)
            {
                case TileKind.Wall:
                    sr.sprite = _wallSprite;
                    sr.color = WallColor;
                    break;
                case TileKind.Input:
                    sr.sprite = _inputSprite;
                    sr.color = InputColor;
                    break;
                case TileKind.Processor:
                    sr.sprite = _processorSprite;
                    sr.color = ProcessorColor;
                    break;
                case TileKind.Combiner:
                    sr.sprite = _combinerSprite;
                    sr.color = CombinerColor;
                    break;
                case TileKind.Output:
                    sr.sprite = _outputSprite;
                    sr.color = OutputColor;
                    break;
                default:
                    sr.sprite = _floorSprite;
                    sr.color = FloorColor;
                    break;
            }
        }

        public static Vector2 GridToWorld(PuzzleSpec spec, Vec2i pos)
        {
            float ox = (spec.Width - 1) * 0.5f;
            float oy = (spec.Height - 1) * 0.5f;
            return new Vector2(
                BoardCenter.x + ((pos.X - ox) * CellSpacing),
                BoardCenter.y + ((pos.Y - oy) * CellSpacing));
        }

        public static Color ItemColor(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Raw: return new Color(0.76f, 0.78f, 0.82f, 1f);
                case ItemKind.Refined: return new Color(0.95f, 0.78f, 0.30f, 1f);
                case ItemKind.Part: return new Color(0.45f, 0.92f, 0.65f, 1f);
                case ItemKind.Core: return new Color(0.86f, 0.42f, 0.96f, 1f);
                case ItemKind.Unit: return new Color(0.32f, 0.96f, 0.92f, 1f);
                case ItemKind.Blue: return new Color(0.35f, 0.75f, 1f, 1f);
                case ItemKind.Amber: return new Color(1f, 0.65f, 0.25f, 1f);
                default: return Color.white;
            }
        }
    }
}
