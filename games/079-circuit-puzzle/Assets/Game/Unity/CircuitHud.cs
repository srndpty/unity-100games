#nullable enable
using System;
using System.Globalization;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer 用の UI Toolkit HUD。
    /// タイトル・遊び方・問題一覧・作業台（TextField）・トレース（行リスト＋シークバー）・結果を描画する。
    /// </summary>
    public sealed class CircuitHud
    {
        private static readonly Color _bgDark = new(0.07f, 0.09f, 0.11f, 0.94f);
        private static readonly Color _overlayBg = new(0.05f, 0.07f, 0.09f, 0.92f);
        private static readonly Color _panelBg = new(0.11f, 0.14f, 0.17f, 0.95f);
        private static readonly Color _cardBg = new(0.14f, 0.18f, 0.22f, 1f);
        private static readonly Color _cardSolved = new(0.13f, 0.24f, 0.19f, 1f);
        private static readonly Color _cardLocked = new(0.10f, 0.11f, 0.13f, 0.72f);
        private static readonly Color _accent = new(0.35f, 0.85f, 0.72f, 1f);
        private static readonly Color _warn = new(0.98f, 0.45f, 0.42f, 1f);
        private static readonly Color _good = new(0.45f, 0.94f, 0.58f, 1f);
        private static readonly Color _highlight = new(0.28f, 0.26f, 0.12f, 1f);
        private static readonly Color _border = new(0.26f, 0.36f, 0.42f, 1f);
        private static readonly Color _textLight = new(0.94f, 0.96f, 0.97f, 1f);
        private static readonly Color _textMuted = new(0.64f, 0.72f, 0.76f, 1f);

        private readonly Action<CircuitIntent> _dispatch;
        private readonly Action _quit;
        private readonly Func<bool> _canClick;
        private readonly Font? _monoFont;

        private readonly VisualElement _benchLayer;
        private readonly Label _puzzleHeaderLabel;
        private readonly Label _puzzleDescLabel;
        private readonly Label _codeHeaderLabel;
        private readonly Button[] _caseButtons = new Button[PuzzleCatalog.CasesPerPuzzle];
        private readonly TextField _codeField;
        private readonly VisualElement _traceCodeBox;
        private readonly Label _errorLabel;
        private readonly VisualElement _traceControls;
        private readonly SliderInt _seekSlider;
        private readonly Label _seekLabel;
        private readonly Button _runBtn;
        private readonly Button _stepBtn;
        private readonly Button _backBtn;
        private readonly Button _stopBtn;
        private readonly Button _verifyBtn;
        private readonly Button _retrySaveBenchBtn;

        private readonly Label _regPcLabel;
        private readonly Label _regAccLabel;
        private readonly Label _regDatLabel;
        private readonly Label _regCyclesLabel;
        private readonly Label _haltBannerLabel;
        private readonly Label _in0Label;
        private readonly Label _in1Label;
        private readonly Label _expectedLabel;
        private readonly Label _actualLabel;

        private readonly VisualElement _titleOverlay;
        private readonly Label _titleNoticeLabel;
        private readonly Label _titleProgressLabel;
        private readonly VisualElement _titleRecoveryRow;
        private readonly Button _titleStartBtn;
        private readonly Button _reloadSaveBtn;
        private readonly Button _resetSaveBtn;
        private readonly Button _titleRetrySaveBtn;

        // 既存のセーブを捨ててよいかの確認
        private readonly VisualElement _saveConfirmOverlay;
        private readonly Label _saveConfirmTitleLabel;
        private readonly Label _saveConfirmBodyLabel;
        private readonly Button _saveCancelBtn;
        private readonly Button _saveUseFoundBtn;
        private readonly Button _saveReplaceBtn;
        private int _saveConfirmVersion;

        private readonly VisualElement _howToOverlay;
        private readonly Label _howToBodyLabel;
        private readonly Button _howToPrimaryBtn;
        private readonly Button _howToSecondaryBtn;

        private readonly Button _hintBenchBtn;
        private readonly VisualElement _hintOverlay;
        private readonly Label _hintTitleLabel;
        private readonly VisualElement[] _hintCards = new VisualElement[3];
        private readonly Label[] _hintCardTitles = new Label[3];
        private readonly Label[] _hintCardBodies = new Label[3];
        private readonly Button _hintNextBtn;

        private readonly VisualElement _selectOverlay;
        private readonly Label _selectSummaryLabel;
        private readonly Button[] _puzzleCards = new Button[PuzzleCatalog.PuzzleCount];
        private readonly Label[] _puzzleCardTitles = new Label[PuzzleCatalog.PuzzleCount];
        private readonly Label[] _puzzleCardStats = new Label[PuzzleCatalog.PuzzleCount];

        private readonly VisualElement _resultOverlay;
        private readonly Label _resultTitleLabel;
        private readonly Label _resultScoreLabel;
        private readonly Label _resultCasesLabel;
        private readonly Label _resultNoticeLabel;
        private readonly Button _resultRetrySaveBtn;
        private readonly Button _resultNextBtn;

        private bool _suppressCodeCallback;
        private bool _suppressSeekCallback;
        private int _lastTraceVersion = -1;
        private string _lastTraceSource = string.Empty;
        private Label[] _traceLineLabels = Array.Empty<Label>();
        private int _activeTraceVersion;

        public CircuitHud(
            VisualElement root,
            Font? uiFont,
            Font? monoFont,
            Action<CircuitIntent> dispatch,
            Action quit,
            Func<bool> canClick,
            Action? onPointerDown = null)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            _monoFont = monoFont;
            _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            _quit = quit ?? throw new ArgumentNullException(nameof(quit));
            _canClick = canClick ?? throw new ArgumentNullException(nameof(canClick));

            root.Clear();
            if (onPointerDown != null)
            {
                root.RegisterCallback<PointerDownEvent>(_ => onPointerDown(), TrickleDown.TrickleDown);
            }
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            if (uiFont != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromFont(uiFont);
            }

            // ===== 作業台・トレースレイヤー =====
            _benchLayer = new VisualElement();
            _benchLayer.style.flexGrow = 1;
            _benchLayer.style.flexDirection = FlexDirection.Column;
            _benchLayer.style.paddingLeft = 24;
            _benchLayer.style.paddingRight = 24;
            _benchLayer.style.paddingTop = 18;
            _benchLayer.style.paddingBottom = 18;
            root.Add(_benchLayer);

            var topBar = new VisualElement();
            topBar.style.flexDirection = FlexDirection.Row;
            topBar.style.justifyContent = Justify.SpaceBetween;
            topBar.style.alignItems = Align.Center;
            topBar.style.backgroundColor = _bgDark;
            topBar.style.paddingLeft = 18;
            topBar.style.paddingRight = 18;
            topBar.style.paddingTop = 12;
            topBar.style.paddingBottom = 12;
            SetBorder(topBar, _border, 2);
            topBar.style.marginBottom = 14;
            _benchLayer.Add(topBar);

            var titleCol = new VisualElement();
            titleCol.style.flexGrow = 1;
            _puzzleHeaderLabel = MakeLabel("P01 中継", 26, _accent, FontStyle.Bold);
            _puzzleDescLabel = MakeLabel("説明", 18, _textLight);
            _puzzleDescLabel.style.whiteSpace = WhiteSpace.Normal;
            titleCol.Add(_puzzleHeaderLabel);
            titleCol.Add(_puzzleDescLabel);
            topBar.Add(titleCol);

            var topActions = new VisualElement();
            topActions.style.flexDirection = FlexDirection.Row;
            topActions.style.alignItems = Align.Center;
            for (int c = 0; c < PuzzleCatalog.CasesPerPuzzle; c++)
            {
                var idx = c;
                var cb = MakeButton($"ケース {c + 1}", () => DispatchSafe(CircuitIntent.SelectCase(idx)), 110, 40);
                cb.style.marginRight = 8;
                _caseButtons[c] = cb;
                topActions.Add(cb);
            }

            _hintBenchBtn = MakeButton("ヒント (F2)", () => DispatchSafe(CircuitIntent.OpenHint()), 124, 40);
            _hintBenchBtn.style.marginRight = 8;
            topActions.Add(_hintBenchBtn);

            var howToBenchBtn = MakeButton("命令表 (F1)", () => DispatchSafe(CircuitIntent.OpenHowTo()), 124, 40);
            howToBenchBtn.style.marginRight = 8;
            topActions.Add(howToBenchBtn);

            var backListBtn = MakeButton("問題一覧 (Esc)", () => DispatchSafe(CircuitIntent.BackToSelect()), 150, 40);
            topActions.Add(backListBtn);
            topBar.Add(topActions);

            var columns = new VisualElement();
            columns.style.flexGrow = 1;
            columns.style.flexDirection = FlexDirection.Row;
            _benchLayer.Add(columns);

            // 左カラム：コードエディタ / トレース行リスト
            var leftCol = MakePanel();
            leftCol.style.width = Length.Percent(41);
            leftCol.style.marginRight = 14;
            columns.Add(leftCol);

            _codeHeaderLabel = MakeLabel("プログラム（最大 16 命令 / ASCII）", 18, _accent, FontStyle.Bold);
            leftCol.Add(_codeHeaderLabel);

            _codeField = new TextField
            {
                multiline = true,
                name = "code-editor",
            };
            _codeField.style.flexGrow = 1;
            _codeField.style.marginTop = 8;
            _codeField.style.fontSize = 20;
            _codeField.style.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 1f);
            _codeField.style.color = _textLight;
            if (monoFont != null)
            {
                _codeField.style.unityFontDefinition = FontDefinition.FromFont(monoFont);
            }

            var textInput = _codeField.Q(TextField.textInputUssName);
            if (textInput != null)
            {
                textInput.style.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 1f);
                textInput.style.color = _textLight;
                textInput.style.paddingLeft = 10;
                textInput.style.paddingRight = 10;
                textInput.style.paddingTop = 8;
                textInput.style.paddingBottom = 8;
                textInput.style.unityTextAlign = TextAnchor.UpperLeft;
                SetBorder(textInput, _border, 1);
            }

            _codeField.RegisterValueChangedCallback(evt =>
            {
                if (_suppressCodeCallback)
                {
                    return;
                }

                _dispatch(CircuitIntent.EditSource(evt.newValue));
            });
            leftCol.Add(_codeField);

            _traceCodeBox = new VisualElement();
            _traceCodeBox.style.flexGrow = 1;
            _traceCodeBox.style.marginTop = 8;
            _traceCodeBox.style.paddingLeft = 10;
            _traceCodeBox.style.paddingRight = 10;
            _traceCodeBox.style.paddingTop = 8;
            _traceCodeBox.style.paddingBottom = 8;
            _traceCodeBox.style.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 1f);
            SetBorder(_traceCodeBox, _border, 1);
            _traceCodeBox.style.display = DisplayStyle.None;
            leftCol.Add(_traceCodeBox);

            _traceControls = new VisualElement();
            _traceControls.style.marginTop = 8;
            _traceControls.style.display = DisplayStyle.None;
            _seekLabel = MakeLabel("ステップ 0 / 0", 16, _textMuted);
            _traceControls.Add(_seekLabel);
            _seekSlider = new SliderInt(0, 1);
            _seekSlider.RegisterValueChangedCallback(evt =>
            {
                if (_suppressSeekCallback)
                {
                    return;
                }

                _dispatch(CircuitIntent.SeekTo(evt.newValue, _activeTraceVersion));
            });
            _traceControls.Add(_seekSlider);

            var navRow = new VisualElement();
            navRow.style.flexDirection = FlexDirection.Row;
            navRow.style.marginTop = 4;
            navRow.Add(MakeButton("|<", () => DispatchSafe(CircuitIntent.SeekTo(0, _activeTraceVersion)), 58, 36));
            navRow.Add(MakeButton("< (F9)", () => DispatchSafe(CircuitIntent.StepBackward(_activeTraceVersion)), 90, 36));
            navRow.Add(MakeButton("> (F10)", () => DispatchSafe(CircuitIntent.StepForward(_activeTraceVersion)), 96, 36));
            navRow.Add(MakeButton(">|", () => DispatchSafe(CircuitIntent.SeekTo(int.MaxValue, _activeTraceVersion)), 58, 36));
            _traceControls.Add(navRow);
            leftCol.Add(_traceControls);

            _errorLabel = MakeLabel(string.Empty, 16, _warn);
            _errorLabel.style.whiteSpace = WhiteSpace.Normal;
            _errorLabel.style.marginTop = 8;
            _errorLabel.style.minHeight = 44;
            leftCol.Add(_errorLabel);

            // 中央カラム：チップレジスタと操作ボタン
            var midCol = MakePanel();
            midCol.style.width = Length.Percent(24);
            midCol.style.marginRight = 14;
            midCol.style.backgroundColor = new Color(0.08f, 0.11f, 0.14f, 0.82f);
            columns.Add(midCol);

            midCol.Add(MakeLabel("TINY-16 レジスタ", 20, _accent, FontStyle.Bold));
            _regPcLabel = MakeRegRow(midCol, "PC");
            _regAccLabel = MakeRegRow(midCol, "ACC");
            _regDatLabel = MakeRegRow(midCol, "DAT");
            _regCyclesLabel = MakeRegRow(midCol, "CYCLES");

            _haltBannerLabel = MakeLabel("待機中", 17, _textLight, FontStyle.Bold);
            _haltBannerLabel.style.whiteSpace = WhiteSpace.Normal;
            _haltBannerLabel.style.marginTop = 14;
            _haltBannerLabel.style.marginBottom = 14;
            _haltBannerLabel.style.paddingLeft = 10;
            _haltBannerLabel.style.paddingRight = 10;
            _haltBannerLabel.style.paddingTop = 8;
            _haltBannerLabel.style.paddingBottom = 8;
            _haltBannerLabel.style.backgroundColor = _cardBg;
            SetBorder(_haltBannerLabel, _border, 1);
            midCol.Add(_haltBannerLabel);

            _runBtn = MakeButton("実行 / 一時停止 (F5)", () => DispatchSafe(CircuitIntent.RunToggle(_activeTraceVersion)), 0, 44);
            _runBtn.style.marginBottom = 8;
            _stepBtn = MakeButton("1 ステップ進む (F10)", () => DispatchSafe(CircuitIntent.StepForward(_activeTraceVersion)), 0, 44);
            _stepBtn.style.marginBottom = 8;
            _backBtn = MakeButton("1 ステップ戻る (F9)", () => DispatchSafe(CircuitIntent.StepBackward(_activeTraceVersion)), 0, 44);
            _backBtn.style.marginBottom = 8;
            _stopBtn = MakeButton("編集へ戻る (Esc)", () => DispatchSafe(CircuitIntent.StopTrace(_activeTraceVersion)), 0, 44);
            _stopBtn.style.marginBottom = 14;
            _verifyBtn = MakeButton("3 ケース検証 (F6)", () => DispatchSafe(CircuitIntent.VerifyAll()), 0, 50);
            _verifyBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _retrySaveBenchBtn = MakeButton("セーブを再試行", () => DispatchSafe(CircuitIntent.RetrySave()), 0, 40);
            _retrySaveBenchBtn.style.marginTop = 10;
            _retrySaveBenchBtn.style.backgroundColor = new Color(0.55f, 0.25f, 0.22f, 1f);
            _retrySaveBenchBtn.style.display = DisplayStyle.None;

            midCol.Add(_runBtn);
            midCol.Add(_stepBtn);
            midCol.Add(_backBtn);
            midCol.Add(_stopBtn);
            midCol.Add(_verifyBtn);
            midCol.Add(_retrySaveBenchBtn);

            // 右カラム：入出力ポートと期待値・実際値
            var rightCol = MakePanel();
            rightCol.style.flexGrow = 1;
            columns.Add(rightCol);

            rightCol.Add(MakeLabel("入出力ポート（テストケース）", 20, _accent, FontStyle.Bold));
            var portRow = new VisualElement();
            portRow.style.flexDirection = FlexDirection.Row;
            portRow.style.flexGrow = 1;
            portRow.style.marginTop = 10;
            rightCol.Add(portRow);

            _in0Label = MakePortColumn(portRow, "IN0");
            _in1Label = MakePortColumn(portRow, "IN1");
            _expectedLabel = MakePortColumn(portRow, "期待 OUT");
            _actualLabel = MakePortColumn(portRow, "実際 OUT");

            // ===== タイトルオーバーレイ =====
            _titleOverlay = MakeOverlay(root);
            var titleBox = MakeModalBox(760);
            titleBox.Add(MakeLabel(Texts.GameTitle, 44, _accent, FontStyle.Bold));
            titleBox.Add(MakeLabel(Texts.GameSubtitle, 22, _textMuted));
            _titleProgressLabel = MakeLabel("クリア状況: 0 / 10", 20, _textLight);
            _titleProgressLabel.style.marginTop = 18;
            titleBox.Add(_titleProgressLabel);
            _titleNoticeLabel = MakeLabel(string.Empty, 17, _warn);
            _titleNoticeLabel.style.whiteSpace = WhiteSpace.Normal;
            _titleNoticeLabel.style.marginTop = 10;
            titleBox.Add(_titleNoticeLabel);

            _titleRecoveryRow = new VisualElement();
            _titleRecoveryRow.style.flexDirection = FlexDirection.Row;
            _titleRecoveryRow.style.marginTop = 14;
            _titleRecoveryRow.style.display = DisplayStyle.None;
            _reloadSaveBtn = MakeButton("セーブを再読み込み", () => DispatchSafe(CircuitIntent.ReloadSave()), 210, 42);
            _reloadSaveBtn.name = "save-reload";
            _reloadSaveBtn.style.marginRight = 12;
            _resetSaveBtn = MakeButton(string.Empty, () => DispatchSafe(CircuitIntent.AcknowledgeResetSave()), 260, 42);
            _resetSaveBtn.name = "save-reset";
            _resetSaveBtn.style.backgroundColor = new Color(0.55f, 0.25f, 0.22f, 1f);
            _titleRetrySaveBtn = MakeButton("セーブを再試行", () => DispatchSafe(CircuitIntent.RetrySave()), 210, 42);
            _titleRecoveryRow.Add(_reloadSaveBtn);
            _titleRecoveryRow.Add(_resetSaveBtn);
            _titleRecoveryRow.Add(_titleRetrySaveBtn);
            titleBox.Add(_titleRecoveryRow);

            var titleBtns = new VisualElement();
            titleBtns.style.flexDirection = FlexDirection.Row;
            titleBtns.style.marginTop = 28;
            _titleStartBtn = MakeButton("問題一覧へ", () => DispatchSafe(CircuitIntent.StartSelect()), 210, 54);
            _titleStartBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _titleStartBtn.style.marginRight = 14;
            var howToBtn = MakeButton("遊び方・命令表", () => DispatchSafe(CircuitIntent.OpenHowTo()), 210, 54);
            howToBtn.style.marginRight = 14;
            var quitBtn = MakeButton("終了", () => { if (_canClick()) { _quit(); } }, 140, 54);
            titleBtns.Add(_titleStartBtn);
            titleBtns.Add(howToBtn);
            titleBtns.Add(quitBtn);
            titleBox.Add(titleBtns);
            _titleOverlay.Add(titleBox);

            // ===== 遊び方オーバーレイ =====
            _howToOverlay = MakeOverlay(root);
            var howToBox = MakeModalBox(980);
            howToBox.Add(MakeLabel("遊び方・命令セットリファレンス", 30, _accent, FontStyle.Bold));
            _howToBodyLabel = MakeLabel(string.Empty, 18, _textLight);
            _howToBodyLabel.style.whiteSpace = WhiteSpace.Normal;
            _howToBodyLabel.style.marginTop = 16;
            if (monoFont != null)
            {
                _howToBodyLabel.style.unityFontDefinition = FontDefinition.FromFont(monoFont);
            }

            howToBox.Add(_howToBodyLabel);

            var howToBtns = new VisualElement();
            howToBtns.style.flexDirection = FlexDirection.Row;
            howToBtns.style.marginTop = 24;
            _howToPrimaryBtn = MakeButton("戻る (Esc / F1)", () => DispatchSafe(CircuitIntent.CloseHowTo()), 210, 48);
            _howToPrimaryBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _howToPrimaryBtn.style.marginRight = 14;
            _howToSecondaryBtn = MakeButton("問題一覧へ", () => DispatchSafe(CircuitIntent.StartSelect()), 180, 48);
            howToBtns.Add(_howToPrimaryBtn);
            howToBtns.Add(_howToSecondaryBtn);
            howToBox.Add(howToBtns);
            _howToOverlay.Add(howToBox);

            // ===== ヒントオーバーレイ =====
            _hintOverlay = MakeOverlay(root);
            var hintBox = MakeModalBox(860);
            _hintTitleLabel = MakeLabel("ヒント", 28, _accent, FontStyle.Bold);
            hintBox.Add(_hintTitleLabel);

            for (int h = 0; h < 3; h++)
            {
                var card = new VisualElement();
                card.style.marginTop = 14;
                card.style.paddingLeft = 16;
                card.style.paddingRight = 16;
                card.style.paddingTop = 12;
                card.style.paddingBottom = 12;
                card.style.backgroundColor = _cardBg;
                SetBorder(card, _border, 1);

                var hTitle = MakeLabel($"ヒント {h + 1}", 18, _accent, FontStyle.Bold);
                var hBody = MakeLabel(string.Empty, 18, _textLight);
                hBody.style.whiteSpace = WhiteSpace.Normal;
                hBody.style.marginTop = 6;
                card.Add(hTitle);
                card.Add(hBody);
                hintBox.Add(card);

                _hintCards[h] = card;
                _hintCardTitles[h] = hTitle;
                _hintCardBodies[h] = hBody;
            }

            var hintBtns = new VisualElement();
            hintBtns.style.flexDirection = FlexDirection.Row;
            hintBtns.style.marginTop = 22;
            _hintNextBtn = MakeButton("次のヒントを見る", () => DispatchSafe(CircuitIntent.RevealNextHint()), 210, 48);
            _hintNextBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _hintNextBtn.style.marginRight = 14;
            var hintCloseBtn = MakeButton("元の画面へ戻る (Esc / F2)", () => DispatchSafe(CircuitIntent.CloseHint()), 240, 48);
            hintBtns.Add(_hintNextBtn);
            hintBtns.Add(hintCloseBtn);
            hintBox.Add(hintBtns);
            _hintOverlay.Add(hintBox);

            // ===== 問題一覧オーバーレイ =====
            _selectOverlay = MakeOverlay(root);
            var selectBox = MakeModalBox(1180);
            var selectHeader = new VisualElement();
            selectHeader.style.flexDirection = FlexDirection.Row;
            selectHeader.style.justifyContent = Justify.SpaceBetween;
            selectHeader.style.alignItems = Align.Center;
            selectHeader.Add(MakeLabel("問題一覧（順番に解放）", 30, _accent, FontStyle.Bold));
            _selectSummaryLabel = MakeLabel("0 / 10 問クリア", 20, _textLight);
            selectHeader.Add(_selectSummaryLabel);
            selectBox.Add(selectHeader);

            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginTop = 16;
            selectBox.Add(grid);

            for (int i = 0; i < PuzzleCatalog.PuzzleCount; i++)
            {
                var idx = i;
                var card = new Button(() => DispatchSafe(CircuitIntent.OpenPuzzle(idx)));
                card.style.width = Length.Percent(48.5f);
                card.style.height = 92;
                card.style.marginBottom = 12;
                card.style.marginRight = i % 2 == 0 ? 18 : 0;
                card.style.paddingLeft = 16;
                card.style.paddingRight = 16;
                card.style.paddingTop = 10;
                card.style.paddingBottom = 10;
                card.style.flexDirection = FlexDirection.Column;
                card.style.alignItems = Align.FlexStart;
                card.style.justifyContent = Justify.SpaceBetween;
                SetBorder(card, _border, 2);

                var tLbl = MakeLabel(string.Empty, 20, _textLight, FontStyle.Bold);
                var sLbl = MakeLabel(string.Empty, 16, _textMuted);
                card.Add(tLbl);
                card.Add(sLbl);
                grid.Add(card);
                _puzzleCards[i] = card;
                _puzzleCardTitles[i] = tLbl;
                _puzzleCardStats[i] = sLbl;
            }

            var selectFooter = new VisualElement();
            selectFooter.style.flexDirection = FlexDirection.Row;
            selectFooter.style.marginTop = 14;
            var selHowTo = MakeButton("命令表を見る", () => DispatchSafe(CircuitIntent.OpenHowTo()), 180, 44);
            selHowTo.style.marginRight = 12;
            var selTitle = MakeButton("タイトルへ", () => DispatchSafe(CircuitIntent.BackToTitle()), 160, 44);
            selectFooter.Add(selHowTo);
            selectFooter.Add(selTitle);
            selectBox.Add(selectFooter);
            _selectOverlay.Add(selectBox);

            // ===== 結果オーバーレイ =====
            _resultOverlay = MakeOverlay(root);
            var resultBox = MakeModalBox(780);
            _resultTitleLabel = MakeLabel("結果", 36, _good, FontStyle.Bold);
            _resultScoreLabel = MakeLabel(string.Empty, 22, _textLight);
            _resultScoreLabel.style.marginTop = 12;
            _resultCasesLabel = MakeLabel(string.Empty, 18, _textLight);
            _resultCasesLabel.style.whiteSpace = WhiteSpace.Normal;
            _resultCasesLabel.style.marginTop = 16;
            _resultNoticeLabel = MakeLabel(string.Empty, 17, _warn);
            _resultNoticeLabel.style.whiteSpace = WhiteSpace.Normal;
            _resultNoticeLabel.style.marginTop = 12;

            resultBox.Add(_resultTitleLabel);
            resultBox.Add(_resultScoreLabel);
            resultBox.Add(_resultCasesLabel);
            resultBox.Add(_resultNoticeLabel);

            _resultRetrySaveBtn = MakeButton("セーブを再試行", () => DispatchSafe(CircuitIntent.RetrySave()), 200, 44);
            _resultRetrySaveBtn.style.marginTop = 12;
            _resultRetrySaveBtn.style.backgroundColor = new Color(0.55f, 0.25f, 0.22f, 1f);
            _resultRetrySaveBtn.style.display = DisplayStyle.None;
            resultBox.Add(_resultRetrySaveBtn);

            var resBtns = new VisualElement();
            resBtns.style.flexDirection = FlexDirection.Row;
            resBtns.style.marginTop = 24;
            var retryBtn = MakeButton("やり直す", () => DispatchSafe(CircuitIntent.RetryPuzzle()), 180, 48);
            retryBtn.style.marginRight = 12;
            _resultNextBtn = MakeButton("次の問題へ", () => DispatchSafe(CircuitIntent.NextPuzzle()), 200, 48);
            _resultNextBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _resultNextBtn.style.marginRight = 12;
            var resListBtn = MakeButton("問題一覧へ", () => DispatchSafe(CircuitIntent.BackToSelect()), 180, 48);
            resBtns.Add(retryBtn);
            resBtns.Add(_resultNextBtn);
            resBtns.Add(resListBtn);
            resultBox.Add(resBtns);
            _resultOverlay.Add(resultBox);

            // ===== セーブの確認オーバーレイ =====
            _saveConfirmOverlay = MakeOverlay(root);
            var saveBox = MakeModalBox(860);
            _saveConfirmTitleLabel = MakeLabel(string.Empty, 28, _warn, FontStyle.Bold);
            _saveConfirmBodyLabel = MakeLabel(string.Empty, 18, _textLight);
            _saveConfirmBodyLabel.style.whiteSpace = WhiteSpace.Normal;
            _saveConfirmBodyLabel.style.marginTop = 16;
            saveBox.Add(_saveConfirmTitleLabel);
            saveBox.Add(_saveConfirmBodyLabel);
            var saveBtns = new VisualElement();
            saveBtns.style.flexDirection = FlexDirection.Row;
            saveBtns.style.marginTop = 24;
            _saveCancelBtn = MakeButton("やめる (Esc)", () => DispatchSafe(CircuitIntent.CancelSaveConfirm(_saveConfirmVersion)), 180, 48);
            _saveCancelBtn.name = "save-cancel";
            _saveCancelBtn.style.backgroundColor = new Color(0.16f, 0.42f, 0.34f, 1f);
            _saveCancelBtn.style.marginRight = 14;
            _saveUseFoundBtn = MakeButton("見つかったセーブを使う", () =>
            {
                if (ConsumeAnswer(_saveUseFoundBtn)) { DispatchSafe(CircuitIntent.UseFoundSave(_saveConfirmVersion)); }
            }, 250, 48);
            _saveUseFoundBtn.name = "save-use-found";
            _saveUseFoundBtn.style.marginRight = 14;
            _saveReplaceBtn = MakeButton(string.Empty, () =>
            {
                if (ConsumeAnswer(_saveReplaceBtn)) { DispatchSafe(CircuitIntent.ReplaceSave(_saveConfirmVersion)); }
            }, 250, 48);
            _saveReplaceBtn.name = "save-replace";
            _saveReplaceBtn.style.backgroundColor = new Color(0.55f, 0.25f, 0.22f, 1f);
            saveBtns.Add(_saveCancelBtn);
            ConnectAnswer(_saveUseFoundBtn);
            saveBtns.Add(_saveUseFoundBtn);
            ConnectAnswer(_saveReplaceBtn);
            saveBtns.Add(_saveReplaceBtn);
            saveBox.Add(saveBtns);
            _saveConfirmOverlay.Add(saveBox);
        }

        public VisualElement Root { get; }
        public TextField CodeField => _codeField;
        public Label RegPcLabel => _regPcLabel;
        public Label RegAccLabel => _regAccLabel;
        public Label RegDatLabel => _regDatLabel;
        public Label HaltBannerLabel => _haltBannerLabel;
        public Label ErrorLabel => _errorLabel;
        public Label ResultTitleLabel => _resultTitleLabel;

        public bool IsEditorFocused =>
            Root.panel != null && Root.panel.focusController != null &&
            ReferenceEquals(Root.panel.focusController.focusedElement, _codeField);

        public void Render(CircuitFlow flow)
        {
            _activeTraceVersion = flow.TraceVersion;
            if (_codeField.maxLength != flow.Rules.MaxSourceLength)
            {
                _codeField.maxLength = flow.Rules.MaxSourceLength;
            }

            var inBenchContext = flow.Screen == ScreenId.Bench ||
                                 flow.Screen == ScreenId.Trace ||
                                 flow.Screen == ScreenId.Hint ||
                                 (flow.Screen == ScreenId.HowTo &&
                                  (flow.HowToReturnScreen == ScreenId.Bench || flow.HowToReturnScreen == ScreenId.Trace));

            _titleOverlay.style.display = flow.Screen == ScreenId.Title ? DisplayStyle.Flex : DisplayStyle.None;
            _howToOverlay.style.display = flow.Screen == ScreenId.HowTo ? DisplayStyle.Flex : DisplayStyle.None;
            _hintOverlay.style.display = flow.Screen == ScreenId.Hint ? DisplayStyle.Flex : DisplayStyle.None;
            _selectOverlay.style.display = flow.Screen == ScreenId.Select ? DisplayStyle.Flex : DisplayStyle.None;
            _resultOverlay.style.display = flow.Screen == ScreenId.Result ? DisplayStyle.Flex : DisplayStyle.None;
            _benchLayer.style.display = inBenchContext ? DisplayStyle.Flex : DisplayStyle.None;
            _saveConfirmOverlay.style.display = flow.Screen == ScreenId.SaveConfirm ? DisplayStyle.Flex : DisplayStyle.None;

            if (flow.Screen != ScreenId.SaveConfirm)
            {
                _saveConfirmVersion = 0; // 閉じた確認の版を残さない
            }

            switch (flow.Screen)
            {
                case ScreenId.Title:
                    var loadFailed = flow.LoadState == SaveLoadState.LoadFailed;
                    _titleProgressLabel.text = $"クリア状況: {flow.Progress.SolvedCount} / {flow.Catalog.Count} 問";
                    _titleNoticeLabel.text = flow.Notice;
                    _titleRecoveryRow.style.display = loadFailed || flow.HasSaveFailure ? DisplayStyle.Flex : DisplayStyle.None;
                    _reloadSaveBtn.style.display = loadFailed ? DisplayStyle.Flex : DisplayStyle.None;
                    _resetSaveBtn.style.display = loadFailed ? DisplayStyle.Flex : DisplayStyle.None;
                    _titleRetrySaveBtn.style.display = loadFailed ? DisplayStyle.None : DisplayStyle.Flex;
                    if (loadFailed)
                    {
                        _resetSaveBtn.text = Texts.ReplaceSaveLabel(flow) + "…";
                    }

                    _titleStartBtn.SetEnabled(flow.CanStart);
                    break;

                case ScreenId.SaveConfirm:
                    RenderSaveConfirm(flow);
                    break;

                case ScreenId.HowTo:
                    _howToBodyLabel.text = Texts.BuildInstructionReference(flow.Rules);
                    var fromTitle = flow.HowToReturnScreen == ScreenId.Title;
                    _howToPrimaryBtn.text = fromTitle ? "タイトルへ戻る (Esc)" : "元の画面へ戻る (Esc / F1)";
                    _howToSecondaryBtn.style.display = fromTitle ? DisplayStyle.Flex : DisplayStyle.None;
                    break;

                case ScreenId.Hint:
                    RenderHint(flow);
                    break;

                case ScreenId.Select:
                    RenderSelect(flow);
                    break;

                case ScreenId.Bench:
                case ScreenId.Trace:
                    RenderBenchOrTrace(flow);
                    break;

                case ScreenId.Result:
                    RenderResult(flow);
                    break;
            }
        }

        private void RenderSaveConfirm(CircuitFlow flow)
        {
            if (_saveConfirmVersion != flow.SaveConfirmVersion || !flow.CanDecideSave)
            {
                _readyAt = double.PositiveInfinity;
                _pressed = _answer = null;
                _submitAt = null;
            }

            if (flow.CanDecideSave && double.IsPositiveInfinity(_readyAt)) { _readyAt = InputState.currentTime; }
            _saveUseFoundBtn.SetEnabled(flow.CanDecideSave);
            _saveReplaceBtn.SetEnabled(flow.CanDecideSave);
            if (_saveConfirmVersion == flow.SaveConfirmVersion)
            {
                return;
            }

            // 開いたときに 1 回だけ、文を作って「やめる」を選んでおく（決定キーの既定をキャンセルにする）
            _saveConfirmVersion = flow.SaveConfirmVersion;
            _saveConfirmTitleLabel.text = Texts.SaveConfirmTitle(flow);
            _saveConfirmBodyLabel.text = Texts.SaveConfirmBody(flow);
            _saveUseFoundBtn.style.display = flow.FoundProgress != null ? DisplayStyle.Flex : DisplayStyle.None;
            _saveReplaceBtn.text = Texts.ReplaceSaveLabel(flow);
            _saveCancelBtn.Focus();
        }

        private void RenderHint(CircuitFlow flow)
        {
            var puzzle = flow.CurrentPuzzle;
            _hintTitleLabel.text = $"{puzzle.Code} {puzzle.Title} ― ヒント（{flow.RevealedHintCount} / {puzzle.HintCount}）";

            for (int h = 0; h < _hintCards.Length; h++)
            {
                if (h >= puzzle.HintCount)
                {
                    _hintCards[h].style.display = DisplayStyle.None;
                    continue;
                }

                _hintCards[h].style.display = DisplayStyle.Flex;
                var revealed = h < flow.RevealedHintCount;
                _hintCardTitles[h].text = $"ヒント {h + 1}";
                _hintCardTitles[h].style.color = revealed ? _accent : _textMuted;
                _hintCardBodies[h].text = revealed ? puzzle.GetHint(h) : "（未開封：「次のヒントを見る」で開きます）";
                _hintCardBodies[h].style.color = revealed ? _textLight : _textMuted;
                _hintCards[h].style.backgroundColor = revealed ? _cardBg : _cardLocked;
            }

            var hasMore = flow.RevealedHintCount < puzzle.HintCount;
            _hintNextBtn.SetEnabled(hasMore);
            _hintNextBtn.text = hasMore ? $"ヒント {flow.RevealedHintCount + 1} を見る" : "すべて開封済み";
        }

        private void RenderSelect(CircuitFlow flow)
        {
            _selectSummaryLabel.text = $"{flow.Progress.SolvedCount} / {flow.Catalog.Count} 問クリア";
            for (int i = 0; i < flow.Catalog.Count; i++)
            {
                var puzzle = flow.Catalog.GetPuzzle(i);
                var entry = flow.Progress.Get(i);
                var unlocked = flow.Progress.IsUnlocked(i);

                _puzzleCardTitles[i].text = $"{puzzle.Code}  {puzzle.Title}";
                if (entry.Solved)
                {
                    _puzzleCardStats[i].text = $"クリア済  最良: {entry.BestCycles} サイクル / {entry.BestSize} 命令";
                    _puzzleCardStats[i].style.color = _good;
                    _puzzleCards[i].style.backgroundColor = _cardSolved;
                }
                else if (unlocked)
                {
                    _puzzleCardStats[i].text = "挑戦可能";
                    _puzzleCardStats[i].style.color = _accent;
                    _puzzleCards[i].style.backgroundColor = _cardBg;
                }
                else
                {
                    _puzzleCardStats[i].text = "未解放（前の問題をクリアで解放）";
                    _puzzleCardStats[i].style.color = _textMuted;
                    _puzzleCards[i].style.backgroundColor = _cardLocked;
                }

                _puzzleCards[i].SetEnabled(unlocked);
            }
        }

        private void RenderBenchOrTrace(CircuitFlow flow)
        {
            var puzzle = flow.CurrentPuzzle;
            var isTrace = flow.Screen == ScreenId.Trace && flow.ActiveTrace != null;

            _puzzleHeaderLabel.text = $"{puzzle.Code}  {puzzle.Title}";
            _puzzleDescLabel.text = puzzle.Description;
            _codeHeaderLabel.text = $"プログラム（最大 {flow.Rules.MaxInstructions} 命令 / ASCII）";
            _hintBenchBtn.text = flow.RevealedHintCount > 0
                ? $"ヒント {flow.RevealedHintCount}/{puzzle.HintCount}"
                : "ヒント (F2)";

            for (int c = 0; c < _caseButtons.Length; c++)
            {
                var selected = c == flow.SelectedCaseIndex;
                _caseButtons[c].style.backgroundColor = selected
                    ? new Color(0.18f, 0.45f, 0.38f, 1f)
                    : _cardBg;
            }

            _codeField.style.display = isTrace ? DisplayStyle.None : DisplayStyle.Flex;
            _traceCodeBox.style.display = isTrace ? DisplayStyle.Flex : DisplayStyle.None;
            _traceControls.style.display = isTrace ? DisplayStyle.Flex : DisplayStyle.None;
            _backBtn.SetEnabled(isTrace && flow.TraceCursor > 0);
            _stopBtn.SetEnabled(isTrace);
            _retrySaveBenchBtn.style.display = flow.HasSaveFailure ? DisplayStyle.Flex : DisplayStyle.None;

            if (!isTrace)
            {
                if (!string.Equals(_codeField.value, flow.CurrentSource, StringComparison.Ordinal))
                {
                    _suppressCodeCallback = true;
                    _codeField.SetValueWithoutNotify(flow.CurrentSource);
                    _suppressCodeCallback = false;
                }

                _errorLabel.text = BuildErrorText(flow);
                _regPcLabel.text = "0";
                _regAccLabel.text = "0";
                _regDatLabel.text = "0";
                _regCyclesLabel.text = "0";
                _haltBannerLabel.text = "編集モード（F5 実行 / F10 ステップ / F6 検証）";
                _haltBannerLabel.style.color = _textLight;
                RenderPorts(puzzle, puzzle.GetCase(flow.SelectedCaseIndex), null, default);
            }
            else
            {
                var trace = flow.ActiveTrace!;
                var state = flow.CurrentTraceState;

                EnsureTraceLineLabels(flow.TraceVersion, flow.CurrentSource);
                var activeLine = ResolveHighlightLine(flow, trace, state);
                for (int i = 0; i < _traceLineLabels.Length; i++)
                {
                    var lineNo = i + 1;
                    _traceLineLabels[i].style.backgroundColor = lineNo == activeLine
                        ? _highlight
                        : Color.clear;
                }

                _suppressSeekCallback = true;
                _seekSlider.lowValue = 0;
                _seekSlider.highValue = Mathf.Max(1, trace.StepCount);
                _seekSlider.SetValueWithoutNotify(flow.TraceCursor);
                _suppressSeekCallback = false;
                _seekLabel.text = $"ステップ {flow.TraceCursor} / {trace.StepCount}  {(flow.IsAutoPlaying ? "[自動再生中]" : "[一時停止]")}";

                _errorLabel.text = flow.Notice;
                _regPcLabel.text = state.Pc.ToString(CultureInfo.InvariantCulture);
                _regAccLabel.text = state.Acc.ToString(CultureInfo.InvariantCulture);
                _regDatLabel.text = state.Dat.ToString(CultureInfo.InvariantCulture);
                _regCyclesLabel.text = state.Cycles.ToString(CultureInfo.InvariantCulture);

                _haltBannerLabel.text = Texts.FormatHalt(state);
                _haltBannerLabel.style.color = state.Halt switch
                {
                    HaltReason.Passed => _good,
                    HaltReason.None => _accent,
                    _ => _warn,
                };

                RenderPorts(puzzle, puzzle.GetCase(flow.SelectedCaseIndex), trace, state);
            }
        }

        private void RenderResult(CircuitFlow flow)
        {
            var ver = flow.LastVerification;
            var puzzle = flow.CurrentPuzzle;
            _resultTitleLabel.text = flow.LastPassed
                ? $"{puzzle.Code} {puzzle.Title}：合格！"
                : $"{puzzle.Code} {puzzle.Title}：不合格";
            _resultTitleLabel.style.color = flow.LastPassed ? _good : _warn;

            if (ver != null)
            {
                _resultScoreLabel.text = $"合計サイクル: {ver.TotalCycles}    命令数: {ver.InstructionCount}";
                var sb = new StringBuilder();
                for (int c = 0; c < ver.CaseCount; c++)
                {
                    var tr = ver.GetTrace(c);
                    sb.AppendLine($"ケース {c + 1}: {Texts.FormatHalt(tr.FinalState)}");
                }

                if (ver.HiddenCaseCount > 0)
                {
                    sb.AppendLine(ver.HiddenPassed
                        ? $"非表示テスト（{ver.HiddenCaseCount} 件・境界値含む）: 合格"
                        : $"非表示テスト（{ver.HiddenCaseCount} 件・境界値含む）: 不合格（境界または汎用入力で失敗）");
                }

                _resultCasesLabel.text = sb.ToString();
            }
            else
            {
                _resultScoreLabel.text = string.Empty;
                _resultCasesLabel.text = string.Empty;
            }

            _resultNoticeLabel.text = flow.Notice;
            _resultRetrySaveBtn.style.display = flow.HasSaveFailure ? DisplayStyle.Flex : DisplayStyle.None;

            var hasNext = flow.CurrentPuzzleIndex + 1 < flow.Catalog.Count &&
                          flow.Progress.IsUnlocked(flow.CurrentPuzzleIndex + 1);
            _resultNextBtn.SetEnabled(hasNext);
        }

        private void RenderPorts(PuzzleSpec puzzle, TestCase tc, ExecutionTrace? trace, MachineState state)
        {
            _in0Label.text = FormatInputColumn(tc.CopyIn0(), trace != null ? state.In0Index : 0);
            _in1Label.text = puzzle.UsesIn1
                ? FormatInputColumn(tc.CopyIn1(), trace != null ? state.In1Index : 0)
                : "(未使用)";
            _expectedLabel.text = FormatExpectedColumn(tc.CopyExpected(), trace != null ? state.OutputCount : 0);

            if (trace == null)
            {
                _actualLabel.text = "-";
            }
            else
            {
                var sb = new StringBuilder();
                var count = state.OutputCount;
                for (int i = 0; i < count && i < trace.OutputCount; i++)
                {
                    var val = trace.GetOutput(i);
                    var ok = i < tc.ExpectedCount && tc.GetExpected(i) == val;
                    sb.Append(ok ? "  " : "! ");
                    sb.AppendLine(val.ToString(CultureInfo.InvariantCulture));
                }

                _actualLabel.text = sb.Length == 0 ? "-" : sb.ToString();
            }
        }

        private static string FormatInputColumn(int[] values, int readIndex)
        {
            if (values.Length == 0)
            {
                return "-";
            }

            var sb = new StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                var prefix = i < readIndex ? "· " : (i == readIndex ? "> " : "  ");
                sb.Append(prefix);
                sb.AppendLine(values[i].ToString(CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        private static string FormatExpectedColumn(int[] values, int outputCount)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < values.Length; i++)
            {
                var prefix = i < outputCount ? "✓ " : (i == outputCount ? "> " : "  ");
                sb.Append(prefix);
                sb.AppendLine(values[i].ToString(CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        private static string BuildErrorText(CircuitFlow flow)
        {
            if (flow.DiagnosticCount == 0)
            {
                return flow.Notice;
            }

            var sb = new StringBuilder();
            var limit = Math.Min(flow.DiagnosticCount, 3);
            for (int i = 0; i < limit; i++)
            {
                sb.AppendLine(Texts.FormatDiagnostic(flow.GetDiagnostic(i)));
            }

            if (flow.DiagnosticCount > limit)
            {
                sb.Append($"他 {flow.DiagnosticCount - limit} 件のエラー");
            }

            return sb.ToString();
        }

        private void EnsureTraceLineLabels(int version, string source)
        {
            if (_lastTraceVersion == version && string.Equals(_lastTraceSource, source, StringComparison.Ordinal))
            {
                return;
            }

            _lastTraceVersion = version;
            _lastTraceSource = source;
            _traceCodeBox.Clear();

            var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            _traceLineLabels = new Label[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                var lbl = MakeLabel($"{i + 1,2}: {lines[i]}", 18, _textLight);
                if (_monoFont != null)
                {
                    lbl.style.unityFontDefinition = FontDefinition.FromFont(_monoFont);
                }

                lbl.style.paddingLeft = 4;
                lbl.style.paddingRight = 4;
                _traceCodeBox.Add(lbl);
                _traceLineLabels[i] = lbl;
            }
        }

        private static int ResolveHighlightLine(CircuitFlow flow, ExecutionTrace trace, MachineState state)
        {
            if (flow.TraceCursor > 0 && flow.TraceCursor <= trace.StepCount)
            {
                return trace.GetStep(flow.TraceCursor - 1).SourceLine;
            }

            if (flow.ActiveProgram != null && state.Pc >= 0 && state.Pc < flow.ActiveProgram.Count)
            {
                return flow.ActiveProgram[state.Pc].SourceLine;
            }

            return -1;
        }

        private void DispatchSafe(CircuitIntent intent)
        {
            if (!_canClick())
            {
                return;
            }

            _dispatch(intent);
        }

        private VisualElement MakePanel()
        {
            var panel = new VisualElement();
            panel.style.backgroundColor = _panelBg;
            panel.style.paddingLeft = 16;
            panel.style.paddingRight = 16;
            panel.style.paddingTop = 14;
            panel.style.paddingBottom = 14;
            SetBorder(panel, _border, 2);
            return panel;
        }

        private Label MakeRegRow(VisualElement parent, string name)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 10;
            row.style.paddingLeft = 12;
            row.style.paddingRight = 12;
            row.style.paddingTop = 8;
            row.style.paddingBottom = 8;
            row.style.backgroundColor = _cardBg;
            SetBorder(row, _border, 1);

            row.Add(MakeLabel(name, 18, _textMuted, FontStyle.Bold));
            var val = MakeLabel("0", 24, _textLight, FontStyle.Bold);
            if (_monoFont != null)
            {
                val.style.unityFontDefinition = FontDefinition.FromFont(_monoFont);
            }

            row.Add(val);
            parent.Add(row);
            return val;
        }

        private Label MakePortColumn(VisualElement parent, string header)
        {
            var col = new VisualElement();
            col.style.flexGrow = 1;
            col.style.marginRight = 8;
            col.style.paddingLeft = 8;
            col.style.paddingRight = 8;
            col.style.paddingTop = 8;
            col.style.paddingBottom = 8;
            col.style.backgroundColor = new Color(0.06f, 0.08f, 0.10f, 1f);
            SetBorder(col, _border, 1);

            col.Add(MakeLabel(header, 16, _accent, FontStyle.Bold));
            var body = MakeLabel("-", 18, _textLight);
            body.style.marginTop = 8;
            if (_monoFont != null)
            {
                body.style.unityFontDefinition = FontDefinition.FromFont(_monoFont);
            }

            col.Add(body);
            parent.Add(col);
            return body;
        }

        private static VisualElement MakeOverlay(VisualElement root)
        {
            var overlay = new VisualElement();
            overlay.style.position = Position.Absolute;
            overlay.style.left = 0;
            overlay.style.right = 0;
            overlay.style.top = 0;
            overlay.style.bottom = 0;
            overlay.style.backgroundColor = _overlayBg;
            overlay.style.alignItems = Align.Center;
            overlay.style.justifyContent = Justify.Center;
            root.Add(overlay);
            return overlay;
        }

        private static VisualElement MakeModalBox(float width)
        {
            var box = new VisualElement();
            box.style.width = width;
            box.style.backgroundColor = _panelBg;
            box.style.paddingLeft = 32;
            box.style.paddingRight = 32;
            box.style.paddingTop = 28;
            box.style.paddingBottom = 28;
            SetBorder(box, _accent, 2);
            return box;
        }

        private static Label MakeLabel(string text, int fontSize, Color color, FontStyle style = FontStyle.Normal)
        {
            var lbl = new Label(text);
            lbl.style.fontSize = fontSize;
            lbl.style.color = color;
            lbl.style.unityFontStyleAndWeight = style;
            return lbl;
        }

        private static Button MakeButton(string text, Action onClick, float width, float height)
        {
            var btn = new Button(onClick) { text = text };
            if (width > 0)
            {
                btn.style.width = width;
            }

            btn.style.height = height;
            btn.style.fontSize = 17;
            btn.style.color = _textLight;
            btn.style.backgroundColor = _cardBg;
            SetBorder(btn, _border, 1);
            return btn;
        }

        private static void SetBorder(VisualElement el, Color color, float width)
        {
            el.style.borderLeftColor = color;
            el.style.borderRightColor = color;
            el.style.borderTopColor = color;
            el.style.borderBottomColor = color;
            el.style.borderLeftWidth = width;
            el.style.borderRightWidth = width;
            el.style.borderTopWidth = width;
            el.style.borderBottomWidth = width;
        }

        private double _readyAt = double.PositiveInfinity;
        private double? _downAt;
        private double? _submitAt;
        private Button? _pressed;
        private Button? _answer;

        public void ClearAnswer()
        {
            _pressed = _answer = null;
            _downAt = _submitAt = null;
            _readyAt = double.PositiveInfinity;
        }

        public void ObservePress(double time)
        {
            // UI の配送フレームに依存しない。未消費の押下が混ざった場合は古い方で判定する。
            _downAt = Math.Min(_downAt ?? time, time);
        }

        public void ObserveSubmit(double time) => _submitAt = time;

        private void ConnectAnswer(Button button)
        {
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                // 直接送信された UI 操作では、この Down を発生点とする。
                if (e.button != 0) { return; }
                var at = _downAt ?? InputState.currentTime;
                _downAt = null;
                _answer = null;
                _pressed = at >= _readyAt && _canClick() ? button : null;
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerUpEvent>(e =>
            {
                _answer = e.button == 0 && _pressed == button && button.worldBound.Contains(e.position) ? button : null;
                _pressed = null;
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => _pressed = _answer = null, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => _pressed = null);
            button.RegisterCallback<NavigationSubmitEvent>(_ =>
            {
                _answer = _submitAt >= _readyAt ? button : null;
                _submitAt = null;
            }, TrickleDown.TrickleDown);
        }

        private bool ConsumeAnswer(Button? button)
        {
            var accepted = button != null && _answer == button;
            _answer = null;
            return accepted;
        }
    }
}
