#nullable enable
using System;
using Game.App;
using Game.Core;
using SaveText;
using UnityEngine;
using UnityEngine.UIElements;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（依頼・予算・今の道具）、右のカタログ（道具・床・家具 20・要件の一覧・回転と Undo/Redo と申告のボタン）、
    /// 下の帯（案内と、離したら何が起きるか／置けない理由）、タイトル・依頼選び・遊び方・一時停止・結果。
    /// 要素は作るときに 1 度だけ組み、表示の元（Flow の版・家の版・プレビュー）が変わったときだけ文字を書き換える。
    /// クリックは UI Toolkit のイベントではなく、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class MadoriHud
    {
        public const string Title = "間取り工房";
        public const string Subtitle = "MADORI ― 依頼どおりの家を、予算の中で";

        /// <summary>要件の一覧の行数（設定の検証も同じ数で限る、047）。</summary>
        public const int RequirementRows = 10;

        /// <summary>カタログに並べる家具の数（タイル帳の絵の数と同じ）。</summary>
        public const int CatalogSize = MadoriAtlas.FurnitureCount;

        private const int CatalogColumns = 4;

        /// <summary>一時停止の箱の上端（案内が 1 行のとき、箱が画面の中央に来る高さ）。</summary>
        private const int PauseTop = 332;

        private static readonly Color WindowBg = new(0.10f, 0.10f, 0.12f, 0.96f);
        private static readonly Color BandBg = new(0.11f, 0.11f, 0.13f, 0.95f);
        private static readonly Color Border = new(0.95f, 0.74f, 0.42f, 1f);
        private static readonly Color Light = new(0.96f, 0.95f, 0.92f, 1f);
        private static readonly Color Muted = new(0.62f, 0.62f, 0.64f, 1f);
        private static readonly Color Accent = new(1f, 0.78f, 0.42f, 1f);
        private static readonly Color Good = new(0.58f, 0.92f, 0.58f, 1f);
        private static readonly Color Alert = new(1f, 0.50f, 0.42f, 1f);
        private static readonly Color CardBg = new(0.17f, 0.17f, 0.19f, 1f);
        private static readonly Color CardOn = new(0.30f, 0.25f, 0.15f, 1f);
        private static readonly Color CardEdge = new(0.32f, 0.32f, 0.34f, 1f);

        private static readonly BuildTool[] _tools = { BuildTool.Floor, BuildTool.Wall, BuildTool.Door, BuildTool.Window, BuildTool.Furniture, BuildTool.Remove };
        private static readonly FloorKind[] _floors = { FloorKind.Wood, FloorKind.Tile, FloorKind.Tatami };

        private readonly MadoriIcons _icons;
        private readonly VisualElement _top;
        private readonly Label _brief;
        private readonly Label _money;
        private readonly Label _tool;

        private readonly VisualElement _side;
        private readonly Card[] _toolCards = new Card[6];
        private readonly Card[] _floorCards = new Card[3];
        private readonly Card[] _furnitureCards = new Card[CatalogSize];
        private readonly Label[] _requirements = new Label[RequirementRows];
        private readonly Card _rotate;
        private readonly Card _undo;
        private readonly Card _redo;
        private readonly Card _submit;

        private readonly VisualElement _bottom;
        private readonly Label _notice;
        private readonly Label _hint;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[BuildFlow.TitleCount];
        private readonly Label _titleNote;
        private readonly VisualElement _briefs;
        private readonly Row[] _briefRows = new Row[HouseConfig.MaxBriefs + 1];
        private readonly Label[] _briefNotes = new Label[HouseConfig.MaxBriefs + 1];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[BuildFlow.PauseCount];
        private readonly Label _pauseNote;
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[BuildFlow.ResultCount];
        private readonly VisualElement _confirm;
        private readonly Label _confirmTitle;
        private readonly Label _confirmText;
        private readonly Row[] _confirmRows = new Row[BuildFlow.ConfirmCount];

        private (int Version, int Serial, int House, FlowScreen Screen) _rendered = (-1, -1, -1, FlowScreen.Title);
        private (Command Command, Refusal Refusal, bool Shown) _hinted;
        private (int Row, int House, int Serial) _helped = (-1, -1, -1);

        public MadoriHud(VisualElement root, Font? font, MadoriIcons icons, HouseRules rules)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            _icons = icons ?? throw new ArgumentNullException(nameof(icons));
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // 上の帯
            _top = Band("top");
            _top.style.top = 0;
            _top.style.right = 0;
            _top.style.height = MadoriLayout.TopBand;
            root.Add(_top);
            var logo = Text("logo", 32, Accent);
            logo.text = Title;
            logo.style.width = 210;
            _top.Add(logo);
            _brief = Text("brief", 28, Light);
            _brief.style.width = 330;
            _top.Add(_brief);
            _money = Text("money", 26, Light);
            _money.style.flexGrow = 1;
            _top.Add(_money);
            _tool = Text("tool", 24, Accent);
            _tool.style.width = 560;
            _tool.style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_tool);

            // 右のカタログ
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.top = MadoriLayout.TopBand;
            _side.style.bottom = 0;
            _side.style.width = MadoriLayout.SidePanel;
            _side.style.backgroundColor = BandBg;
            _side.style.paddingLeft = 12;
            _side.style.paddingRight = 12;
            _side.style.paddingTop = 6;
            root.Add(_side);

            _side.Add(Head("tools-head", "道具（1〜6 キー）"));
            var tools = Line("tools");
            _side.Add(tools);
            for (var i = 0; i < _toolCards.Length; i++)
            {
                _toolCards[i] = new Card("tool-" + i, 102, 58, 30, true);
                _toolCards[i].SetIcon(_icons.Get(ToolTile(_tools[i])));
                _toolCards[i].Name.text = $"{i + 1} {Texts.Tool(_tools[i])}";
                tools.Add(_toolCards[i].Root);
            }

            _side.Add(Head("floors-head", "床（1 マスの価格）"));
            var floors = Line("floors");
            _side.Add(floors);
            for (var i = 0; i < _floorCards.Length; i++)
            {
                _floorCards[i] = new Card("floor-" + i, 198, 60, 40, false);
                _floorCards[i].SetIcon(_icons.Get(MadoriAtlas.FloorTile(_floors[i])));
                _floorCards[i].Name.text = Texts.Floor(_floors[i]);
                _floorCards[i].Price.text = Texts.Yen(rules.FloorPrice(_floors[i]));
                floors.Add(_floorCards[i].Root);
            }

            _side.Add(Head("catalog-head", "家具（札をクリック・R で回す）"));
            var grid = new VisualElement { name = "catalog", pickingMode = PickingMode.Ignore };
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            _side.Add(grid);
            for (var i = 0; i < _furnitureCards.Length; i++)
            {
                _furnitureCards[i] = new Card("furniture-" + i, 150, 64, 44, false);
                _furnitureCards[i].SetIcon(_icons.Get(MadoriAtlas.FurnitureTile(i)));
                var f = rules.Furniture[i];
                _furnitureCards[i].Name.text = f.Name;
                _furnitureCards[i].Price.text = $"{Texts.Yen(f.Price)}　{f.Width}×{f.Depth}";
                grid.Add(_furnitureCards[i].Root);
            }

            _side.Add(Head("req-head", "依頼の要件（行を指すと詳しい条件、クリックで下に残す）"));
            for (var i = 0; i < _requirements.Length; i++)
            {
                _requirements[i] = Text("req-" + i, 19, Light);
                _requirements[i].style.height = 25;
                _requirements[i].style.paddingLeft = 4;
                _requirements[i].style.borderTopLeftRadius = 4;
                _requirements[i].style.borderTopRightRadius = 4;
                _requirements[i].style.borderBottomLeftRadius = 4;
                _requirements[i].style.borderBottomRightRadius = 4;
                _side.Add(_requirements[i]);
            }

            var actions = Line("actions");
            actions.style.position = Position.Absolute;
            actions.style.left = 12;
            actions.style.right = 12;
            actions.style.bottom = 10;
            _side.Add(actions);
            _rotate = new Card("rotate", 100, 56, 0, true);
            _rotate.Name.text = "回転 R";
            actions.Add(_rotate.Root);
            _undo = new Card("undo", 132, 56, 0, true);
            _undo.Name.text = "戻す Ctrl+Z";
            actions.Add(_undo.Root);
            _redo = new Card("redo", 150, 56, 0, true);
            _redo.Name.text = "やり直す Ctrl+Y";
            actions.Add(_redo.Root);
            _submit = new Card("submit", 230, 56, 0, true);
            _submit.Name.text = "完成を申告 Enter";
            _submit.Name.style.color = Accent;
            actions.Add(_submit.Root);

            // 下の帯：案内とプレビューの見積もり（カタログの左まで）
            _bottom = Band("bottom");
            _bottom.style.bottom = 0;
            _bottom.style.right = MadoriLayout.SidePanel;
            _bottom.style.height = MadoriLayout.BottomBand;
            _bottom.style.flexDirection = FlexDirection.Column;
            _bottom.style.alignItems = Align.Stretch;
            _bottom.style.justifyContent = Justify.Center;
            root.Add(_bottom);
            _bottom.style.paddingLeft = 16;
            _bottom.style.paddingRight = 16;

            // 要件の説明は長いので、案内と 2 行目は折り返す（帯は 2 行ずつ入る高さ）
            _notice = Text("notice", 22, Good);
            _notice.style.whiteSpace = WhiteSpace.Normal;
            _bottom.Add(_notice);
            _hint = Text("hint", 20, Light);
            _hint.style.whiteSpace = WhiteSpace.Normal;
            _bottom.Add(_hint);

            // タイトル
            _title = Overlay("title");
            _title.style.backgroundColor = new Color(0.02f, 0.02f, 0.05f, 0.45f);
            root.Add(_title);
            var titleBox = Window("title-box");
            titleBox.style.width = 980;
            titleBox.style.alignItems = Align.Center;
            _title.Add(titleBox);
            var name = Text("title-name", 100, Accent);
            name.text = Title;
            titleBox.Add(name);
            var sub = Text("title-sub", 28, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 22;
            titleBox.Add(sub);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 36);
                _titleRows[i].Root.style.width = 440;
                titleBox.Add(_titleRows[i].Root);
            }

            _titleNote = Text("title-note", 22, Alert);
            _titleNote.style.marginTop = 14;
            _titleNote.style.maxWidth = 900;
            _titleNote.style.whiteSpace = WhiteSpace.Normal;
            titleBox.Add(_titleNote);

            // 依頼選び
            _briefs = Overlay("briefs");
            root.Add(_briefs);
            var briefBox = Window("briefs-box");
            briefBox.style.width = 1240;
            _briefs.Add(briefBox);
            var briefTitle = Text("briefs-title", 44, Accent);
            briefTitle.text = "依頼を選ぶ";
            briefBox.Add(briefTitle);
            for (var i = 0; i < _briefRows.Length; i++)
            {
                _briefRows[i] = new Row("brief-row-" + i, 32);
                briefBox.Add(_briefRows[i].Root);
                _briefNotes[i] = Text("brief-note-" + i, 20, Muted);
                _briefNotes[i].style.marginLeft = 48;
                _briefNotes[i].style.whiteSpace = WhiteSpace.Normal;
                briefBox.Add(_briefNotes[i]);
            }

            // 遊び方
            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howBox = Window("howto-box");
            howBox.style.width = 1600;
            _howTo.Add(howBox);
            var howTitle = Text("howto-title", 44, Accent);
            howTitle.text = "遊び方";
            howBox.Add(howTitle);
            _howToText = Text("howto-text", 23, Light);
            _howToText.style.whiteSpace = WhiteSpace.Normal;
            _howToText.style.marginTop = 10;
            _howToText.text = HowToText(rules);
            howBox.Add(_howToText);
            var howFoot = Text("howto-foot", 24, Muted);
            howFoot.text = "クリックか Enter でタイトルへ";
            howFoot.style.marginTop = 16;
            howBox.Add(howFoot);

            // 一時停止
            _pause = Overlay("pause");
            root.Add(_pause);
            // 案内の行数で行の位置が動くと、続けて押したクリックが隣の行に当たる。箱の上端をそろえる
            _pause.style.justifyContent = Justify.FlexStart;
            var pauseBox = Window("pause-box");
            pauseBox.style.marginTop = PauseTop;
            pauseBox.style.width = 700;
            pauseBox.style.alignItems = Align.Center;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 48, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 32);
                _pauseRows[i].Root.style.width = 620;
                pauseBox.Add(_pauseRows[i].Root);
            }

            _pauseNote = Text("pause-note", 22, Good);
            _pauseNote.style.marginTop = 10;
            _pauseNote.style.maxWidth = 620;
            _pauseNote.style.whiteSpace = WhiteSpace.Normal;
            pauseBox.Add(_pauseNote);

            // 結果
            _result = Overlay("result");
            _result.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 1100;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 60, Accent);
            resultBox.Add(_outcome);
            _resultDetail = Text("result-detail", 24, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.marginTop = 8;
            _resultDetail.style.marginBottom = 14;
            resultBox.Add(_resultDetail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 520;
                resultBox.Add(_resultRows[i].Root);
            }

            // 確認（上書き・破棄）。行は右端に置き、確認を開く行・戻った先の行（どれも中央の幅 620 まで）と重ねない。
            // 続けて押したクリックが「はい」に当たらず、「はい」の続きのクリックも戻った先の行に当たらない
            _confirm = Overlay("confirm");
            root.Add(_confirm);
            var confirmBox = Window("confirm-box");
            confirmBox.style.width = 1540;
            confirmBox.style.backgroundColor = new Color(WindowBg.r, WindowBg.g, WindowBg.b, 1f);
            _confirm.Add(confirmBox);
            _confirmTitle = Text("confirm-title", 44, Accent);
            confirmBox.Add(_confirmTitle);
            var confirmLine = Line("confirm-line");
            confirmLine.style.marginTop = 14;
            confirmLine.style.alignItems = Align.FlexEnd;
            confirmLine.style.justifyContent = Justify.SpaceBetween;
            confirmBox.Add(confirmLine);
            _confirmText = Text("confirm-text", 24, Light);
            _confirmText.style.whiteSpace = WhiteSpace.Normal;
            _confirmText.style.width = 1020;
            _confirmText.style.flexShrink = 0;
            confirmLine.Add(_confirmText);
            var confirmRows = new VisualElement { name = "confirm-rows", pickingMode = PickingMode.Ignore };
            confirmRows.style.width = 370;
            confirmRows.style.flexShrink = 0;
            confirmLine.Add(confirmRows);
            for (var i = 0; i < _confirmRows.Length; i++)
            {
                _confirmRows[i] = new Row("confirm-row-" + i, 28);
                confirmRows.Add(_confirmRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public string BriefText => _brief.text;

        public string MoneyText => _money.text;

        public string ToolText => _tool.text;

        public string NoticeText => _notice.text;

        public string HintText => _hint.text;

        /// <summary>マウスの下のパネルの点（毎フレーム進行役が渡す）。要件の行の上なら行を強調し、2 行目に詳しい条件を出す。</summary>
        public Vector2? Hover { get; set; }

        /// <summary>強調している要件の行（なければ -1）。</summary>
        public int HoveredRequirement => _helped.Row;

        public Rect RequirementBounds(int row) => _requirements[row].worldBound;

        public string ResultText => _outcome.text + "\n" + _resultDetail.text;

        /// <summary>要件の行の文（テストの照合）。</summary>
        public string RequirementText(int row) => _requirements[row].text;

        /// <summary>家具の札を選んだ印で描いたか。</summary>
        public bool FurnitureSelected(int kind) => _furnitureCards[kind].Selected;

        public bool ToolSelected(BuildTool tool) => _toolCards[(int)tool].Selected;

        public static string HowToText(HouseRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return "・依頼を選び、敷地に床・壁・扉・窓・家具を置いて家を建てる。完成したら「完成を申告」で要件を確かめる。\n" +
                "・道具は 1〜6 キーか右の札。床はドラッグした矩形に張り、壁はマスの角から角へまっすぐ引く。扉と窓は壁のある辺にだけ付く。\n" +
                "・家具は札を選んでクリックで置く。R で回す。置いた家具はドラッグで動かせる。撤去の道具は家具 → 扉・窓 → 壁 → 床の順に指した物を外す（全額戻る）。\n" +
                "・家具は床の上に、他の家具と重ねず、壁で割らずに置く。正面（矢印）の前の 1 マスは空ける。壁付けの家具は、正面があれば背面を、なければ（浴槽）どれか 1 辺を壁に付ける。扉の前もふさがない。\n" +
                "・壁で閉じた床のまとまりが部屋。ベッドで寝室、コンロ＋流し台＋冷蔵庫で台所、トイレ＋浴槽か洗面台で浴室、ソファ＋テレビ台で居間になる。\n" +
                "・片側に床のない扉が玄関。全ての部屋に玄関から扉でつながる必要がある。閉じていない床は赤、玄関から行けない部屋は青く見える。\n" +
                "・右の要件の行を指すと、詳しい条件と今の家に足りないものが下に出る。\n" +
                $"・置けない所はマウスの下が赤くなり、理由が下に出る。Ctrl+Z で戻す・Ctrl+Y でやり直す（{rules.HistoryLimit} 回まで）。Esc で一時停止・保存。";
        }

        /// <summary>道具の絵。</summary>
        public static int ToolTile(BuildTool tool) => tool switch
        {
            BuildTool.Floor => MadoriAtlas.FloorTile(FloorKind.Wood),
            BuildTool.Wall => MadoriAtlas.Wall,
            BuildTool.Door => MadoriAtlas.Door,
            BuildTool.Window => MadoriAtlas.Window,
            BuildTool.Furniture => MadoriAtlas.FurnitureTile(4),
            _ => MadoriAtlas.Cross,
        };

        public Rect ToolBounds(BuildTool tool) => _toolCards[(int)tool].Root.worldBound;

        public Rect FloorBounds(FloorKind kind) => _floorCards[(int)kind - 1].Root.worldBound;

        public Rect FurnitureBounds(int kind) => _furnitureCards[kind].Root.worldBound;

        public Rect ButtonBounds(PickTarget target) => target switch
        {
            PickTarget.Rotate => _rotate.Root.worldBound,
            PickTarget.Undo => _undo.Root.worldBound,
            PickTarget.Redo => _redo.Root.worldBound,
            PickTarget.Submit => _submit.Root.worldBound,
            _ => Rect.zero,
        };

        public Rect MenuRowBounds(FlowScreen screen, int i) => screen switch
        {
            FlowScreen.Title => _titleRows[i].Root.worldBound,
            FlowScreen.Briefs => _briefRows[i].Root.worldBound,
            FlowScreen.Paused => _pauseRows[i].Root.worldBound,
            FlowScreen.Result => _resultRows[i].Root.worldBound,
            FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm => _confirmRows[i].Root.worldBound,
            _ => Rect.zero,
        };

        /// <summary>パネルの点が HUD の上か（編集中は帯とカタログ、ほかの画面では全体）。HUD の上のクリックは敷地に届けない。</summary>
        public bool Covers(Vector2 p, BuildFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.Screen != FlowScreen.Editing) { return true; }
            return _top.worldBound.Contains(p) || _side.worldBound.Contains(p) || _bottom.worldBound.Contains(p);
        }

        /// <summary>パネルの座標の点が指すメニューの行・道具・札・ボタンを意図にする。何もなければ null。時刻は呼ぶ側が付け直す。</summary>
        public Intent? HitTest(Vector2 p, BuildFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var v = flow.PickVersion;
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    return MenuHit(_titleRows, BuildFlow.TitleCount, p, v);
                case FlowScreen.Briefs:
                    return MenuHit(_briefRows, flow.Rules.Briefs.Count + 1, p, v);
                case FlowScreen.HowTo:
                    return Intent.Pick(PickTarget.Next, 0, v);
                case FlowScreen.Paused:
                    return MenuHit(_pauseRows, BuildFlow.PauseCount, p, v);
                case FlowScreen.Result:
                    return MenuHit(_resultRows, BuildFlow.ResultCount, p, v);
                case FlowScreen.OverwriteConfirm:
                case FlowScreen.DiscardConfirm:
                    return MenuHit(_confirmRows, BuildFlow.ConfirmCount, p, v);
                case FlowScreen.Editing:
                    for (var i = 0; i < _toolCards.Length; i++)
                    {
                        if (_toolCards[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Tool, (int)_tools[i], v); }
                    }

                    for (var i = 0; i < _floorCards.Length; i++)
                    {
                        if (_floorCards[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Floor, (int)_floors[i], v); }
                    }

                    for (var i = 0; i < _furnitureCards.Length; i++)
                    {
                        if (_furnitureCards[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Furniture, i, v); }
                    }

                    if (_rotate.Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Rotate, 0, v); }
                    if (_undo.Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Undo, 0, v); }
                    if (_redo.Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Redo, 0, v); }
                    if (_submit.Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Submit, 0, v); }
                    var row = RequirementAt(p);
                    return row >= 0 ? Intent.Pick(PickTarget.Requirement, row, v) : null;
                default:
                    return null;
            }
        }

        private static Intent? MenuHit(Row[] rows, int count, Vector2 p, int version)
        {
            for (var i = 0; i < count; i++)
            {
                if (rows[i].Root.worldBound.Contains(p)) { return Intent.Pick(PickTarget.Menu, i, version); }
            }

            return null;
        }

        /// <summary>今の Flow を描く。<paramref name="preview"/> はマウスの下で離したら送る命令（編集中だけ）。</summary>
        public void Render(BuildFlow flow, PreviewInfo? preview)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var b = flow.Builder;
            var key = (flow.Version, flow.Serial, b?.Version ?? -1, flow.Screen);
            if (key != _rendered)
            {
                _rendered = key;
                RenderAll(flow);
            }

            RenderHint(flow, preview);
        }

        private void RenderAll(BuildFlow flow)
        {
            var screen = flow.Screen;
            var b = flow.Builder;
            var editing = b != null && screen is FlowScreen.Editing or FlowScreen.Paused or FlowScreen.Result or FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm;
            Show(_top, editing);
            Show(_side, editing);
            Show(_bottom, editing);
            Show(_title, screen == FlowScreen.Title);
            Show(_briefs, screen == FlowScreen.Briefs);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_confirm, screen is FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm);
            if (editing) { RenderEditing(flow, b!); }

            switch (screen)
            {
                case FlowScreen.Title:
                    _titleRows[BuildFlow.TitleStart].Set("はじめる", flow.MenuCursor == BuildFlow.TitleStart);
                    _titleRows[BuildFlow.TitleContinue].Set(flow.CanContinue ? "続きから" : flow.Existing == ExistingSave.Missing ? "続きから（セーブなし）" : "続きから（読めません）", flow.MenuCursor == BuildFlow.TitleContinue);
                    _titleRows[BuildFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == BuildFlow.TitleHowTo);
                    _titleRows[BuildFlow.TitleQuit].Set("終わる", flow.MenuCursor == BuildFlow.TitleQuit);
                    _titleNote.text = flow.Notice;
                    _titleNote.style.color = flow.NoticeIsWarning ? Alert : Good;
                    break;
                case FlowScreen.Briefs:
                    RenderBriefs(flow);
                    break;
                case FlowScreen.Paused:
                    _pauseRows[BuildFlow.PauseResume].Set("続ける", flow.MenuCursor == BuildFlow.PauseResume);
                    _pauseRows[BuildFlow.PauseSave].Set("保存する", flow.MenuCursor == BuildFlow.PauseSave);
                    _pauseRows[BuildFlow.PauseSaveAndTitle].Set("保存してタイトルへ", flow.MenuCursor == BuildFlow.PauseSaveAndTitle);
                    _pauseRows[BuildFlow.PauseTitle].Set("保存せずにタイトルへ", flow.MenuCursor == BuildFlow.PauseTitle);
                    _pauseNote.text = flow.Notice;
                    _pauseNote.style.color = flow.NoticeIsWarning ? Alert : Good;
                    break;
                case FlowScreen.Result:
                    RenderResult(flow);
                    break;
                case FlowScreen.OverwriteConfirm:
                case FlowScreen.DiscardConfirm:
                    _confirmTitle.text = screen == FlowScreen.OverwriteConfirm ? "セーブを上書きしますか" : "保存せずにタイトルへ戻りますか";
                    _confirmText.text = flow.ConfirmMessage;
                    _confirmRows[BuildFlow.ConfirmCancel].Set("やめる", flow.MenuCursor == BuildFlow.ConfirmCancel);
                    _confirmRows[BuildFlow.ConfirmYes].Set(flow.ConfirmYesText, flow.MenuCursor == BuildFlow.ConfirmYes);
                    break;
                default:
                    break;
            }
        }

        private void RenderEditing(BuildFlow flow, Builder b)
        {
            _brief.text = "依頼：" + b.Brief.Name;
            _money.text = $"予算 {Texts.Yen(b.Budget)}　使った {Texts.Yen(b.Spent)}　残り {Texts.Yen(b.Remaining)}";
            _money.style.color = b.Remaining * 10 < b.Budget ? Alert : Light;
            _tool.text = "道具：" + ToolDetail(flow);
            for (var i = 0; i < _toolCards.Length; i++) { _toolCards[i].Selected = flow.Tool == _tools[i]; }
            for (var i = 0; i < _floorCards.Length; i++) { _floorCards[i].Selected = flow.Tool == BuildTool.Floor && flow.FloorKind == _floors[i]; }
            for (var i = 0; i < _furnitureCards.Length; i++) { _furnitureCards[i].Selected = flow.Tool == BuildTool.Furniture && flow.FurnitureKind == i; }
            _undo.Enabled = b.CanUndo;
            _redo.Enabled = b.CanRedo;

            var evaluation = b.Evaluate();
            for (var i = 0; i < _requirements.Length; i++)
            {
                if (i >= evaluation.Results.Count)
                {
                    _requirements[i].text = "";
                    continue;
                }

                var r = evaluation.Results[i];
                _requirements[i].text = $"{(r.Passed ? "✔" : "✖")} {Texts.Requirement(r.Requirement)}（{Texts.Actual(r)}）";
                _requirements[i].style.color = r.Passed ? Good : Alert;
            }

            _notice.text = flow.Notice;
            _notice.style.color = flow.NoticeIsWarning ? Alert : Good;
        }

        /// <summary>上の帯の道具の説明（家具は種類と向き、床は種類）。</summary>
        public static string ToolDetail(BuildFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            return flow.Tool switch
            {
                BuildTool.Floor => $"床（{Texts.Floor(flow.FloorKind)}）",
                BuildTool.Furniture => $"家具（{flow.Rules.Furniture[flow.FurnitureKind].Name}・{Arrow(flow.Rotation)}向き）",
                _ => Texts.Tool(flow.Tool),
            };
        }

        /// <summary>向きの矢印（Core の <see cref="Facing"/> の順：南・西・北・東）。</summary>
        public static string Arrow(int rotation) => rotation switch
        {
            0 => "↓",
            1 => "←",
            2 => "↑",
            _ => "→",
        };

        /// <summary>下の帯の 2 行目：マウスの下で離したら何が起きるか、置けない理由。プレビューが変わったときだけ書き換える。</summary>
        private void RenderHint(BuildFlow flow, PreviewInfo? preview)
        {
            var b = flow.Builder;
            var row = flow.Screen == FlowScreen.Editing && b != null && Hover is { } at ? RequirementAt(at) : -1;
            var helped = (row, b?.Version ?? -1, flow.Serial);
            if (helped != _helped)
            {
                if (_helped.Row >= 0) { _requirements[_helped.Row].style.backgroundColor = Color.clear; }
                _helped = helped;
                if (row >= 0)
                {
                    _requirements[row].style.backgroundColor = CardOn;
                    _hint.text = Texts.Help(b!, b!.Evaluate().Results[row]);
                    _hint.style.color = Light;
                    _hinted = (default, default, true);
                    return;
                }

                // 行から離れたら、下の通常の 2 行目に戻す
                _hinted = (default, default, true);
            }

            if (row >= 0) { return; }
            if (flow.Screen != FlowScreen.Editing || preview is not { } p)
            {
                if (!_hinted.Shown) { return; }
                _hinted = default;
                _hint.text = flow.Screen == FlowScreen.Editing ? "敷地の上で道具を使う。Enter で完成を申告" : "";
                _hint.style.color = Muted;
                return;
            }

            if (_hinted.Shown && _hinted.Command == p.Command && _hinted.Refusal == p.Plan.Refusal) { return; }
            _hinted = (p.Command, p.Plan.Refusal, true);
            _hint.text = HintOf(flow.Rules, p);
            _hint.style.color = p.Plan.Accepted ? Light : Alert;
        }

        /// <summary>パネルの点にある要件の行（文のある行だけ）。なければ -1。</summary>
        private int RequirementAt(Vector2 p)
        {
            for (var i = 0; i < _requirements.Length; i++)
            {
                if (_requirements[i].text.Length > 0 && _requirements[i].worldBound.Contains(p)) { return i; }
            }

            return -1;
        }

        /// <summary>プレビューの文：受け付けるなら「離すと：○○（費用）」、拒否なら「できません：理由」。</summary>
        public static string HintOf(HouseRules rules, PreviewInfo p)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (!p.Plan.Accepted) { return "できません：" + Texts.Refusal(p.Plan.Refusal); }
            return "離すと：" + Texts.Will(p.Command, p.Plan.Cost, rules);
        }

        private void RenderBriefs(BuildFlow flow)
        {
            var briefs = flow.Rules.Briefs;
            for (var i = 0; i < _briefRows.Length; i++)
            {
                var visible = i <= briefs.Count;
                Show(_briefRows[i].Root, visible);
                Show(_briefNotes[i], visible && i < briefs.Count);
                if (!visible) { continue; }
                if (i == briefs.Count)
                {
                    _briefRows[i].Set("戻る", flow.MenuCursor == i);
                    continue;
                }

                var b = briefs[i];
                _briefRows[i].Set($"{b.Name}（予算 {Texts.Yen(b.Budget)}）", flow.MenuCursor == i);
                var reqs = "";
                foreach (var r in b.Requirements) { reqs += (reqs.Length > 0 ? "・" : "") + Texts.Requirement(r); }
                _briefNotes[i].text = $"{b.Summary}\n要件：{reqs}";
            }
        }

        private void RenderResult(BuildFlow flow)
        {
            var e = flow.LastEvaluation;
            if (e == null) { return; }
            _outcome.text = e.Passed ? "合格！ 依頼どおりの家です" : "まだ要件を満たしていません";
            _outcome.style.color = e.Passed ? Accent : Alert;
            var s = $"使った額 {Texts.Yen(e.Spent)} ／ 予算 {Texts.Yen(e.Budget)}　部屋 {e.RoomCount}\n";
            foreach (var r in e.Results) { s += $"{(r.Passed ? "✔" : "✖")} {Texts.Requirement(r.Requirement)}（{Texts.Actual(r)}）\n"; }
            _resultDetail.text = s.TrimEnd('\n');
            _resultRows[BuildFlow.ResultPrimary].Set(e.Passed ? "別の依頼を建てる" : "編集に戻る", flow.MenuCursor == BuildFlow.ResultPrimary);
            _resultRows[BuildFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == BuildFlow.ResultTitle);
        }

        // ---- 部品 ----

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
        }

        private static void Show(VisualElement? e, bool visible)
        {
            if (e != null) { e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }
        }

        private static Label Text(string name, int size, Color color)
        {
            var l = new Label { name = name, pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.marginLeft = 0;
            l.style.marginRight = 0;
            l.style.paddingLeft = 0;
            l.style.paddingRight = 0;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            return l;
        }

        private static Label Head(string name, string text)
        {
            var l = Text(name, 19, Muted);
            l.text = text;
            l.style.marginTop = 6;
            l.style.marginBottom = 2;
            return l;
        }

        private static VisualElement Line(string name)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.style.flexDirection = FlexDirection.Row;
            return e;
        }

        private static VisualElement Band(string name)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.flexDirection = FlexDirection.Row;
            e.style.alignItems = Align.Center;
            e.style.backgroundColor = BandBg;
            e.style.paddingLeft = 18;
            e.style.paddingRight = 18;
            return e;
        }

        private static VisualElement Overlay(string name)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Fill(e);
            e.style.alignItems = Align.Center;
            e.style.justifyContent = Justify.Center;
            e.style.backgroundColor = new Color(0f, 0f, 0f, 0.4f);
            return e;
        }

        private static void Frame(VisualElement w, Color color, int width, int radius)
        {
            w.style.borderTopColor = color;
            w.style.borderBottomColor = color;
            w.style.borderLeftColor = color;
            w.style.borderRightColor = color;
            w.style.borderTopWidth = width;
            w.style.borderBottomWidth = width;
            w.style.borderLeftWidth = width;
            w.style.borderRightWidth = width;
            w.style.borderTopLeftRadius = radius;
            w.style.borderTopRightRadius = radius;
            w.style.borderBottomLeftRadius = radius;
            w.style.borderBottomRightRadius = radius;
        }

        private static VisualElement Window(string name)
        {
            var w = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            w.style.backgroundColor = WindowBg;
            w.style.paddingLeft = 36;
            w.style.paddingRight = 36;
            w.style.paddingTop = 24;
            w.style.paddingBottom = 24;
            Frame(w, Border, 3, 10);
            return w;
        }

        /// <summary>札：絵・名前・価格。選んだ札は縁と下地の色を変える。押せないボタンは文字を薄くする。</summary>
        private sealed class Card
        {
            private readonly VisualElement _icon;
            private bool _selected = true;
            private bool _enabled = true;

            public Card(string name, int width, int height, int icon, bool centered)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.width = width - 4;
                Root.style.height = height;
                Root.style.marginRight = 4;
                Root.style.marginBottom = 4;
                Root.style.paddingLeft = 4;
                Root.style.paddingRight = 4;
                if (centered) { Root.style.justifyContent = Justify.Center; }
                _icon = new VisualElement { name = name + "-icon", pickingMode = PickingMode.Ignore };
                _icon.style.width = icon;
                _icon.style.height = icon;
                _icon.style.marginRight = icon > 0 ? 4 : 0;
                _icon.style.flexShrink = 0;
                Root.Add(_icon);
                var lines = new VisualElement { pickingMode = PickingMode.Ignore };
                lines.style.flexShrink = 1;
                lines.style.justifyContent = Justify.Center;
                Root.Add(lines);

                // 名前と価格は縁から離し、2 行の間も少し空ける（ラベルの既定の上下の余白は使わない）
                Name = Text(name + "-name", 16, Light);
                Tight(Name);
                lines.Add(Name);
                Price = Text(name + "-price", 13, Muted);
                Tight(Price);
                Price.style.marginTop = 4;
                lines.Add(Price);
                if (centered) { Price.style.display = DisplayStyle.None; }
                Selected = false;
            }

            public VisualElement Root { get; }

            private static void Tight(Label l)
            {
                l.style.marginTop = 0;
                l.style.marginBottom = 0;
                l.style.paddingTop = 0;
                l.style.paddingBottom = 0;
            }

            public Label Name { get; }

            public Label Price { get; }

            public bool Selected
            {
                get => _selected;
                set
                {
                    if (_selected == value) { return; }
                    _selected = value;
                    Root.style.backgroundColor = value ? CardOn : CardBg;
                    Frame(Root, value ? Accent : CardEdge, 2, 6);
                }
            }

            public bool Enabled
            {
                get => _enabled;
                set
                {
                    if (_enabled == value) { return; }
                    _enabled = value;
                    Name.style.color = value ? Light : Muted;
                }
            }

            public void SetIcon(Sprite sprite) => _icon.style.backgroundImage = new StyleBackground(sprite);
        }

        private sealed class Row
        {
            private readonly Label _cursor;
            private readonly Label _label;

            public Row(string name, int size)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                Root.style.minHeight = size + 14;
                _cursor = Text(name + "-cursor", size, Accent);
                _cursor.style.width = 48;
                Root.Add(_cursor);
                _label = Text(name + "-label", size, Light);
                _label.style.flexGrow = 1;
                Root.Add(_label);
            }

            public VisualElement Root { get; }

            public string Label => _label.text;

            public void Set(string label, bool selected)
            {
                _label.text = label;
                _cursor.text = selected ? "▶" : "";
                _label.style.color = selected ? Accent : Light;
            }
        }
    }
}
