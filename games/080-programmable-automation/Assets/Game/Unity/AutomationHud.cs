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
    /// タイトル・問題一覧・作業台（命令エディタ＋パレット＋トレース再生＋失敗理由バナー）・結果・遊び方・ヒントを描画する。
    /// </summary>
    public sealed class AutomationHud
    {
        private static readonly Color BgOverlay = new(0.05f, 0.07f, 0.10f, 0.93f);
        private static readonly Color PanelBg = new(0.10f, 0.13f, 0.17f, 0.95f);
        private static readonly Color CardBg = new(0.14f, 0.18f, 0.23f, 1f);
        private static readonly Color CardSolved = new(0.12f, 0.24f, 0.19f, 1f);
        private static readonly Color CardLocked = new(0.09f, 0.10f, 0.13f, 0.72f);
        private static readonly Color Accent = new(0.32f, 0.84f, 0.74f, 1f);
        private static readonly Color BotAColor = new(0.24f, 0.68f, 0.96f, 1f);
        private static readonly Color BotBColor = new(0.96f, 0.58f, 0.20f, 1f);
        private static readonly Color Warn = new(0.98f, 0.38f, 0.36f, 1f);
        private static readonly Color Good = new(0.42f, 0.92f, 0.58f, 1f);
        private static readonly Color Border = new(0.26f, 0.36f, 0.44f, 1f);
        private static readonly Color TextLight = new(0.94f, 0.96f, 0.98f, 1f);
        private static readonly Color TextMuted = new(0.65f, 0.73f, 0.78f, 1f);
        private static readonly Color LineActiveBg = new(0.30f, 0.28f, 0.12f, 1f);
        private static readonly Color LineErrorBg = new(0.42f, 0.14f, 0.14f, 1f);

        private readonly Action<AutomationIntent> _dispatch;
        private readonly Action _quit;
        private readonly Func<bool> _canClick;
        private readonly Font? _monoFont;

        // Workbench
        private readonly VisualElement _benchLayer;
        private readonly Label _benchTitleLabel;
        private readonly Label _benchDescLabel;
        private readonly Label _benchStatusLabel;
        private readonly Label _benchBotStateLabel;
        private readonly Label _legendLabel;
        private readonly VisualElement _failureBanner;
        private readonly Label _failureBannerLabel;
        private readonly VisualElement _benchSaveErrorRow;
        private readonly Label _benchSaveErrorLabel;

        private readonly Button[] _botTabs = new Button[2];
        private readonly Label _editorHeaderLabel;
        private readonly TextField _codeField;
        private readonly ScrollView _traceCodeView;
        private readonly Label _diagLabel;
        private readonly Button _loadBestBtn;
        private readonly Button _playBtn;
        private readonly Button _backStepBtn;
        private readonly Button _fwdStepBtn;
        private readonly Button _endBtn;
        private readonly Button _stopBtn;
        private readonly Button _speedBtn;
        private readonly SliderInt _seekSlider;
        private readonly Label _seekLabel;

        // Title
        private readonly VisualElement _titleOverlay;
        private readonly Label _titleProgressLabel;
        private readonly Label _titleErrorLabel;
        private readonly VisualElement _titleRecoveryRow;
        private readonly Button _titleStartBtn;
        private readonly Button _resetSaveBtn;
        private readonly Button _reloadSaveBtn;
        private readonly Button _titleRetrySaveBtn;

        // 既存のセーブを捨ててよいかの確認
        private readonly VisualElement _saveConfirmOverlay;
        private readonly Label _saveConfirmTitleLabel;
        private readonly Label _saveConfirmBodyLabel;
        private readonly Button _saveCancelBtn;
        private readonly Button _saveUseFoundBtn;
        private readonly Button _saveReplaceBtn;
        private int _saveConfirmVersion;

        // Select
        private readonly VisualElement _selectOverlay;
        private readonly Label _selectSummaryLabel;
        private readonly Button[] _puzzleCards;
        private readonly Label[] _puzzleCardTitles;
        private readonly Label[] _puzzleCardMeta;

        // Result
        private readonly VisualElement _resultOverlay;
        private readonly Label _resultTitleLabel;
        private readonly Label _resultStarsLabel;
        private readonly Label _resultScoreLabel;
        private readonly Label _resultSaveErrorLabel;
        private readonly Button _resultRetrySaveBtn;
        private readonly Button _resultNextBtn;

        // HowTo & Hint Modals
        private readonly VisualElement _howToOverlay;
        private readonly VisualElement _hintOverlay;
        private readonly Label _hintHeaderLabel;
        private readonly Label[] _hintLabels = new Label[3];
        private readonly Button _hintNextBtn;

        private bool _suppressCodeCallback;
        private bool _suppressSeekCallback;
        private int _currentBotIndex;
        private int _lastRenderedBotIndex = -1;
        private int _lastRenderedPuzzleIndex = -1;
        private int _savedCursorIndex = -1;
        private int _savedSelectIndex = -1;
        private int _pendingCursorPosition = -1;

        public AutomationHud(
            VisualElement root,
            Font? uiFont,
            Font? monoFont,
            Action<AutomationIntent> dispatch,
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
            root.style.flexGrow = 1;
            if (onPointerDown != null)
            {
                root.RegisterCallback<PointerDownEvent>(_ => onPointerDown(), TrickleDown.TrickleDown);
            }
            if (uiFont != null)
            {
                root.style.unityFont = uiFont;
                root.style.unityFontDefinition = FontDefinition.FromFont(uiFont);
            }

            // === 作業台レイヤー ===
            _benchLayer = new VisualElement();
            _benchLayer.style.position = Position.Absolute;
            _benchLayer.style.left = 0;
            _benchLayer.style.right = 0;
            _benchLayer.style.top = 0;
            _benchLayer.style.bottom = 0;
            _benchLayer.style.flexDirection = FlexDirection.Row;
            root.Add(_benchLayer);

            // 左エリア（盤面用スペース＋上部ヘッダー＋下部凡例/失敗バナー）
            var leftArea = new VisualElement();
            leftArea.style.width = Length.Percent(55f);
            leftArea.style.flexDirection = FlexDirection.Column;
            leftArea.style.justifyContent = Justify.SpaceBetween;
            leftArea.style.paddingLeft = 24;
            leftArea.style.paddingRight = 16;
            leftArea.style.paddingTop = 18;
            leftArea.style.paddingBottom = 18;
            _benchLayer.Add(leftArea);

            var topBar = CreateBox(PanelBg, 14, 12);
            leftArea.Add(topBar);

            var topRow = new VisualElement();
            topRow.style.flexDirection = FlexDirection.Row;
            topRow.style.justifyContent = Justify.SpaceBetween;
            topRow.style.alignItems = Align.Center;
            topBar.Add(topRow);

            _benchTitleLabel = CreateLabel("", 24, TextLight, true);
            topRow.Add(_benchTitleLabel);

            var topBtns = new VisualElement();
            topBtns.style.flexDirection = FlexDirection.Row;
            topRow.Add(topBtns);
            topBtns.Add(CreateSmallButton("一覧へ", () => _dispatch(AutomationIntent.BackToSelect())));
            topBtns.Add(CreateSmallButton("命令表", () => _dispatch(AutomationIntent.OpenHowTo())));
            topBtns.Add(CreateSmallButton("ヒント", () => _dispatch(AutomationIntent.OpenHint())));

            _benchDescLabel = CreateLabel("", 16, TextMuted, false);
            _benchDescLabel.style.marginTop = 6;
            _benchDescLabel.style.whiteSpace = WhiteSpace.Normal;
            topBar.Add(_benchDescLabel);

            _benchStatusLabel = CreateLabel("", 17, Accent, true);
            _benchStatusLabel.style.marginTop = 6;
            topBar.Add(_benchStatusLabel);

            _benchBotStateLabel = CreateLabel("", 16, TextLight, false);
            _benchBotStateLabel.style.marginTop = 4;
            topBar.Add(_benchBotStateLabel);

            var bottomLeft = new VisualElement();
            leftArea.Add(bottomLeft);

            _failureBanner = CreateBox(new Color(0.32f, 0.09f, 0.10f, 0.96f), 14, 10);
            _failureBanner.style.borderTopColor = Warn;
            _failureBanner.style.borderBottomColor = Warn;
            _failureBanner.style.borderLeftColor = Warn;
            _failureBanner.style.borderRightColor = Warn;
            _failureBanner.style.borderTopWidth = 2;
            _failureBanner.style.borderBottomWidth = 2;
            _failureBanner.style.borderLeftWidth = 2;
            _failureBanner.style.borderRightWidth = 2;
            _failureBanner.style.marginBottom = 10;
            _failureBannerLabel = CreateLabel("", 17, new Color(1f, 0.88f, 0.88f, 1f), true);
            _failureBannerLabel.style.whiteSpace = WhiteSpace.Normal;
            _failureBanner.Add(_failureBannerLabel);
            bottomLeft.Add(_failureBanner);

            _benchSaveErrorRow = CreateBox(new Color(0.32f, 0.09f, 0.10f, 0.96f), 14, 8);
            _benchSaveErrorRow.style.flexDirection = FlexDirection.Row;
            _benchSaveErrorRow.style.justifyContent = Justify.SpaceBetween;
            _benchSaveErrorRow.style.alignItems = Align.Center;
            _benchSaveErrorRow.style.marginBottom = 10;
            _benchSaveErrorLabel = CreateLabel("", 15, new Color(1f, 0.88f, 0.88f, 1f), true);
            _benchSaveErrorLabel.style.whiteSpace = WhiteSpace.Normal;
            _benchSaveErrorLabel.style.flexShrink = 1;
            _benchSaveErrorRow.Add(_benchSaveErrorLabel);
            _benchSaveErrorRow.Add(CreateSmallButton("再保存", () => _dispatch(AutomationIntent.RetrySave())));
            bottomLeft.Add(_benchSaveErrorRow);

            var legendBox = CreateBox(PanelBg, 14, 10);
            _legendLabel = CreateLabel("", 15, TextMuted, false);
            _legendLabel.style.whiteSpace = WhiteSpace.Normal;
            legendBox.Add(_legendLabel);
            bottomLeft.Add(legendBox);

            // 右エリア（命令エディタ＋パレット＋トレース再生）
            var rightPanel = CreateBox(PanelBg, 18, 16);
            rightPanel.style.width = Length.Percent(45f);
            rightPanel.style.marginTop = 18;
            rightPanel.style.marginBottom = 18;
            rightPanel.style.marginRight = 20;
            rightPanel.style.flexDirection = FlexDirection.Column;
            _benchLayer.Add(rightPanel);

            // ボット切替タブ
            var tabRow = new VisualElement();
            tabRow.style.flexDirection = FlexDirection.Row;
            tabRow.style.marginBottom = 8;
            rightPanel.Add(tabRow);

            for (int b = 0; b < 2; b++)
            {
                int botIdx = b;
                var tab = CreateSmallButton(b == 0 ? "Bot A" : "Bot B", () => _dispatch(AutomationIntent.SelectBot(botIdx)));
                tab.style.flexGrow = 1;
                tab.style.height = 38;
                tab.style.fontSize = 17;
                tabRow.Add(tab);
                _botTabs[b] = tab;
            }

            var edHeaderRow = new VisualElement();
            edHeaderRow.style.flexDirection = FlexDirection.Row;
            edHeaderRow.style.justifyContent = Justify.SpaceBetween;
            edHeaderRow.style.alignItems = Align.Center;
            edHeaderRow.style.marginBottom = 6;
            rightPanel.Add(edHeaderRow);

            _editorHeaderLabel = CreateLabel("命令列", 16, TextLight, true);
            edHeaderRow.Add(_editorHeaderLabel);

            var edUtilRow = new VisualElement();
            edUtilRow.style.flexDirection = FlexDirection.Row;
            edHeaderRow.Add(edUtilRow);
            _loadBestBtn = CreateSmallButton("最良解読込", () => _dispatch(AutomationIntent.LoadBestSource()));
            edUtilRow.Add(_loadBestBtn);
            edUtilRow.Add(CreateSmallButton("消去", () => _dispatch(AutomationIntent.ClearSource(_currentBotIndex))));

            // 命令テキストエディタ
            _codeField = new TextField { name = "code-editor", multiline = true };
            _codeField.selectAllOnFocus = false;
            _codeField.selectAllOnMouseUp = false;
            _codeField.style.flexGrow = 1;
            _codeField.style.minHeight = 220;
            _codeField.style.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 1f);
            _codeField.style.color = TextLight;
            _codeField.style.fontSize = 18;
            if (_monoFont != null)
            {
                _codeField.style.unityFont = _monoFont;
                _codeField.style.unityFontDefinition = FontDefinition.FromFont(_monoFont);
            }

            _codeField.RegisterValueChangedCallback(evt =>
            {
                if (_suppressCodeCallback) { return; }
                _pendingCursorPosition = -1;
                _savedCursorIndex = _codeField.cursorIndex;
                _savedSelectIndex = _codeField.selectIndex;
                _dispatch(AutomationIntent.EditSource(_currentBotIndex, evt.newValue));
            });
            _codeField.RegisterCallback<KeyDownEvent>(OnCodeFieldKeyDown, TrickleDown.TrickleDown);
            _codeField.RegisterCallback<KeyUpEvent>(_ => SaveCodeCursor());
            _codeField.RegisterCallback<PointerUpEvent>(_ => SaveCodeCursor());
            _codeField.RegisterCallback<FocusInEvent>(_ =>
            {
                if (_pendingCursorPosition >= 0)
                {
                    int pos = Mathf.Clamp(_pendingCursorPosition, 0, _codeField.value?.Length ?? 0);
                    _codeField.SelectRange(pos, pos);
                }
            });
            _codeField.RegisterCallback<FocusOutEvent>(_ =>
            {
                if (_pendingCursorPosition < 0) { SaveCodeCursor(); }
            });
            rightPanel.Add(_codeField);

            // トレース中のハイライト行リスト
            _traceCodeView = new ScrollView(ScrollViewMode.Vertical);
            _traceCodeView.style.flexGrow = 1;
            _traceCodeView.style.minHeight = 220;
            _traceCodeView.style.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 1f);
            _traceCodeView.style.borderTopWidth = 1;
            _traceCodeView.style.borderBottomWidth = 1;
            _traceCodeView.style.borderLeftWidth = 1;
            _traceCodeView.style.borderRightWidth = 1;
            _traceCodeView.style.borderTopColor = Border;
            _traceCodeView.style.borderBottomColor = Border;
            _traceCodeView.style.borderLeftColor = Border;
            _traceCodeView.style.borderRightColor = Border;
            _traceCodeView.style.paddingTop = 6;
            _traceCodeView.style.paddingBottom = 6;
            _traceCodeView.style.paddingLeft = 8;
            _traceCodeView.style.paddingRight = 8;
            rightPanel.Add(_traceCodeView);

            _diagLabel = CreateLabel("", 15, Warn, false);
            _diagLabel.style.whiteSpace = WhiteSpace.Normal;
            _diagLabel.style.marginTop = 6;
            rightPanel.Add(_diagLabel);

            // ワンクリック命令パレット
            var paletteTitle = CreateLabel("命令パレット（クリックでカーソル位置に挿入）", 14, TextMuted, false);
            paletteTitle.style.marginTop = 8;
            paletteTitle.style.marginBottom = 4;
            rightPanel.Add(paletteTitle);

            var palRow1 = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 4 } };
            var palRow2 = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 10 } };
            rightPanel.Add(palRow1);
            rightPanel.Add(palRow2);

            AddPaletteButton(palRow1, "UP", OpCode.Up);
            AddPaletteButton(palRow1, "DOWN", OpCode.Down);
            AddPaletteButton(palRow1, "LEFT", OpCode.Left);
            AddPaletteButton(palRow1, "RIGHT", OpCode.Right);
            AddPaletteButton(palRow2, "GRAB", OpCode.Grab);
            AddPaletteButton(palRow2, "DROP", OpCode.Drop);
            AddPaletteButton(palRow2, "WAIT", OpCode.Wait);
            AddPaletteButton(palRow2, "SYNC", OpCode.Sync);

            // トレース再生コントロール
            var ctrlRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 8 } };
            rightPanel.Add(ctrlRow);

            _playBtn = CreateActionButton("▶ 実行", Accent, () => _dispatch(AutomationIntent.TogglePlay()));
            _backStepBtn = CreateSmallButton("◀ 1歩戻", () => _dispatch(AutomationIntent.StepBackward()));
            _fwdStepBtn = CreateSmallButton("1歩進 ▶", () => _dispatch(AutomationIntent.StepForward()));
            _endBtn = CreateSmallButton("末尾へ ⏭", () => _dispatch(AutomationIntent.JumpToEnd()));
            _stopBtn = CreateSmallButton("■ 編集へ", () => _dispatch(AutomationIntent.StopTrace()));
            _speedBtn = CreateSmallButton("×1", () => _dispatch(AutomationIntent.CycleSpeed()));
            ctrlRow.Add(_playBtn);
            ctrlRow.Add(_backStepBtn);
            ctrlRow.Add(_fwdStepBtn);
            ctrlRow.Add(_endBtn);
            ctrlRow.Add(_stopBtn);
            ctrlRow.Add(_speedBtn);

            var seekRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            rightPanel.Add(seekRow);
            _seekLabel = CreateLabel("Cycle 0 / 0", 15, TextLight, true);
            _seekLabel.style.width = 130;
            seekRow.Add(_seekLabel);

            _seekSlider = new SliderInt(0, 1) { style = { flexGrow = 1 } };
            _seekSlider.RegisterValueChangedCallback(evt =>
            {
                if (_suppressSeekCallback) { return; }
                _dispatch(AutomationIntent.SeekTo(evt.newValue));
            });
            seekRow.Add(_seekSlider);

            // === タイトルオーバーレイ ===
            _titleOverlay = CreateFullOverlay();
            root.Add(_titleOverlay);

            var titleCard = CreateBox(PanelBg, 40, 36);
            titleCard.style.width = 680;
            titleCard.style.alignItems = Align.Center;
            _titleOverlay.Add(titleCard);

            titleCard.Add(CreateLabel(GameInfo.Title, 46, Accent, true));
            var sub = CreateLabel(Texts.Subtitle, 20, TextMuted, false);
            sub.style.marginTop = 8;
            titleCard.Add(sub);

            _titleProgressLabel = CreateLabel("", 18, TextLight, false);
            _titleProgressLabel.style.marginTop = 18;
            titleCard.Add(_titleProgressLabel);

            _titleErrorLabel = CreateLabel("", 16, Warn, true);
            _titleErrorLabel.style.whiteSpace = WhiteSpace.Normal;
            _titleErrorLabel.style.marginTop = 14;
            titleCard.Add(_titleErrorLabel);

            _titleRecoveryRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 12 } };
            _resetSaveBtn = CreateActionButton("", Warn, () => _dispatch(AutomationIntent.RecoverResetSave()));
            _resetSaveBtn.name = "save-reset";
            _reloadSaveBtn = CreateActionButton("再読込", Accent, () => _dispatch(AutomationIntent.RecoverReloadSave()));
            _reloadSaveBtn.name = "save-reload";
            _titleRetrySaveBtn = CreateActionButton("再保存", Warn, () => _dispatch(AutomationIntent.RetrySave()));
            _titleRecoveryRow.Add(_resetSaveBtn);
            _titleRecoveryRow.Add(_reloadSaveBtn);
            _titleRecoveryRow.Add(_titleRetrySaveBtn);
            titleCard.Add(_titleRecoveryRow);

            var titleBtnCol = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 26 } };
            _titleStartBtn = CreateActionButton("はじめる", Accent, () => _dispatch(AutomationIntent.OpenSelect()));
            _titleStartBtn.style.width = 180;
            _titleStartBtn.style.height = 48;
            titleBtnCol.Add(_titleStartBtn);

            var titleHowToBtn = CreateActionButton("遊び方・命令表", Border, () => _dispatch(AutomationIntent.OpenHowTo()));
            titleHowToBtn.style.width = 180;
            titleHowToBtn.style.height = 48;
            titleBtnCol.Add(titleHowToBtn);

            var quitBtn = CreateActionButton("終了", Border, () =>
            {
                if (_canClick()) { _quit(); }
            });
            quitBtn.style.width = 120;
            quitBtn.style.height = 48;
            titleBtnCol.Add(quitBtn);
            titleCard.Add(titleBtnCol);

            // === 問題一覧オーバーレイ ===
            _selectOverlay = CreateFullOverlay();
            root.Add(_selectOverlay);

            var selectCard = CreateBox(PanelBg, 32, 28);
            selectCard.style.width = 960;
            _selectOverlay.Add(selectCard);

            var selectHeader = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween, alignItems = Align.Center } };
            selectHeader.Add(CreateLabel("問題選択（全 5 問）", 32, Accent, true));
            var selectBtns = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            selectBtns.Add(CreateSmallButton("命令表", () => _dispatch(AutomationIntent.OpenHowTo())));
            selectBtns.Add(CreateSmallButton("タイトルへ", () => _dispatch(AutomationIntent.BackToTitle())));
            selectHeader.Add(selectBtns);
            selectCard.Add(selectHeader);

            _selectSummaryLabel = CreateLabel("", 18, TextMuted, false);
            _selectSummaryLabel.style.marginTop = 6;
            _selectSummaryLabel.style.marginBottom = 16;
            selectCard.Add(_selectSummaryLabel);

            _puzzleCards = new Button[PuzzleCatalog.Count];
            _puzzleCardTitles = new Label[PuzzleCatalog.Count];
            _puzzleCardMeta = new Label[PuzzleCatalog.Count];

            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                int idx = i;
                var card = new Button(() =>
                {
                    if (_canClick()) { _dispatch(AutomationIntent.OpenPuzzle(idx)); }
                });
                card.style.flexDirection = FlexDirection.Row;
                card.style.justifyContent = Justify.SpaceBetween;
                card.style.alignItems = Align.Center;
                card.style.height = 78;
                card.style.marginBottom = 10;
                card.style.paddingLeft = 20;
                card.style.paddingRight = 20;
                card.style.borderTopWidth = 1;
                card.style.borderBottomWidth = 1;
                card.style.borderLeftWidth = 1;
                card.style.borderRightWidth = 1;
                card.style.borderTopColor = Border;
                card.style.borderBottomColor = Border;
                card.style.borderLeftColor = Border;
                card.style.borderRightColor = Border;

                var tLbl = CreateLabel("", 20, TextLight, true);
                var mLbl = CreateLabel("", 17, TextMuted, false);
                card.Add(tLbl);
                card.Add(mLbl);
                selectCard.Add(card);

                _puzzleCards[i] = card;
                _puzzleCardTitles[i] = tLbl;
                _puzzleCardMeta[i] = mLbl;
            }

            // === 結果オーバーレイ ===
            _resultOverlay = CreateFullOverlay();
            root.Add(_resultOverlay);

            var resultCard = CreateBox(PanelBg, 36, 32);
            resultCard.style.width = 640;
            resultCard.style.alignItems = Align.Center;
            _resultOverlay.Add(resultCard);

            _resultTitleLabel = CreateLabel("", 32, Good, true);
            resultCard.Add(_resultTitleLabel);

            _resultStarsLabel = CreateLabel("", 44, new Color(1f, 0.86f, 0.25f, 1f), true);
            _resultStarsLabel.style.marginTop = 10;
            resultCard.Add(_resultStarsLabel);

            _resultScoreLabel = CreateLabel("", 20, TextLight, false);
            _resultScoreLabel.style.marginTop = 12;
            _resultScoreLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            resultCard.Add(_resultScoreLabel);

            _resultSaveErrorLabel = CreateLabel("", 15, Warn, true);
            _resultSaveErrorLabel.style.marginTop = 10;
            _resultSaveErrorLabel.style.whiteSpace = WhiteSpace.Normal;
            resultCard.Add(_resultSaveErrorLabel);

            _resultRetrySaveBtn = CreateActionButton("再保存", Warn, () => _dispatch(AutomationIntent.RetrySave()));
            _resultRetrySaveBtn.style.marginTop = 8;
            resultCard.Add(_resultRetrySaveBtn);

            var resBtns = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 24 } };
            _resultNextBtn = CreateActionButton("次の問題へ", Accent, () => _dispatch(AutomationIntent.NextPuzzle()));
            resBtns.Add(_resultNextBtn);
            resBtns.Add(CreateActionButton("もう一度", Border, () => _dispatch(AutomationIntent.RetryPuzzle())));
            resBtns.Add(CreateActionButton("問題一覧", Border, () => _dispatch(AutomationIntent.BackToSelect())));
            resultCard.Add(resBtns);

            // === 遊び方モーダル ===
            _howToOverlay = CreateFullOverlay();
            root.Add(_howToOverlay);
            var howToCard = CreateBox(PanelBg, 32, 28);
            howToCard.style.width = 860;
            _howToOverlay.Add(howToCard);

            howToCard.Add(CreateLabel("遊び方・命令セットリファレンス", 28, Accent, true));
            var howToBody = CreateLabel(Texts.HowToBody, 17, TextLight, false);
            howToBody.style.whiteSpace = WhiteSpace.Normal;
            howToBody.style.marginTop = 14;
            howToCard.Add(howToBody);

            var howToClose = CreateActionButton("戻る", Accent, () => _dispatch(AutomationIntent.CloseModal()));
            howToClose.style.marginTop = 20;
            howToClose.style.alignSelf = Align.FlexEnd;
            howToCard.Add(howToClose);

            // === ヒントモーダル ===
            _hintOverlay = CreateFullOverlay();
            root.Add(_hintOverlay);
            var hintCard = CreateBox(PanelBg, 32, 28);
            hintCard.style.width = 760;
            _hintOverlay.Add(hintCard);

            _hintHeaderLabel = CreateLabel("段階的ヒント", 28, Accent, true);
            hintCard.Add(_hintHeaderLabel);

            for (int h = 0; h < 3; h++)
            {
                var lbl = CreateLabel("", 17, TextLight, false);
                lbl.style.whiteSpace = WhiteSpace.Normal;
                lbl.style.marginTop = 12;
                lbl.style.paddingLeft = 12;
                lbl.style.paddingRight = 12;
                lbl.style.paddingTop = 10;
                lbl.style.paddingBottom = 10;
                lbl.style.backgroundColor = CardBg;
                hintCard.Add(lbl);
                _hintLabels[h] = lbl;
            }

            var hintBtns = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.FlexEnd, marginTop = 20 } };
            _hintNextBtn = CreateActionButton("次のヒントを表示", Accent, () => _dispatch(AutomationIntent.RevealNextHint()));
            hintBtns.Add(_hintNextBtn);
            hintBtns.Add(CreateActionButton("作業台へ戻る", Border, () => _dispatch(AutomationIntent.CloseModal())));
            hintCard.Add(hintBtns);

            // === セーブの確認モーダル ===
            _saveConfirmOverlay = CreateFullOverlay();
            root.Add(_saveConfirmOverlay);
            var saveCard = CreateBox(PanelBg, 36, 32);
            saveCard.style.width = 760;
            _saveConfirmOverlay.Add(saveCard);
            _saveConfirmTitleLabel = CreateLabel("", 28, Warn, true);
            saveCard.Add(_saveConfirmTitleLabel);
            _saveConfirmBodyLabel = CreateLabel("", 18, TextLight, false);
            _saveConfirmBodyLabel.style.whiteSpace = WhiteSpace.Normal;
            _saveConfirmBodyLabel.style.marginTop = 16;
            saveCard.Add(_saveConfirmBodyLabel);
            var saveBtns = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 24 } };
            _saveCancelBtn = CreateActionButton("やめる (Esc)", Accent, () => _dispatch(AutomationIntent.CancelSaveConfirm(_saveConfirmVersion)));
            _saveCancelBtn.name = "save-cancel";
            _saveUseFoundBtn = CreateActionButton("見つかったセーブを使う", Border, () =>
            {
                if (ConsumeAnswer(_saveUseFoundBtn)) { _dispatch(AutomationIntent.UseFoundSave(_saveConfirmVersion)); }
            });
            _saveUseFoundBtn.name = "save-use-found";
            _saveReplaceBtn = CreateActionButton("", Warn, () =>
            {
                if (ConsumeAnswer(_saveReplaceBtn)) { _dispatch(AutomationIntent.ReplaceSave(_saveConfirmVersion)); }
            });
            _saveReplaceBtn.name = "save-replace";
            saveBtns.Add(_saveCancelBtn);
            ConnectAnswer(_saveUseFoundBtn);
            saveBtns.Add(_saveUseFoundBtn);
            ConnectAnswer(_saveReplaceBtn);
            saveBtns.Add(_saveReplaceBtn);
            saveCard.Add(saveBtns);
        }

        public VisualElement Root { get; }

        public bool IsTextInputFocused
        {
            get
            {
                var focused = Root.panel?.focusController?.focusedElement as VisualElement;
                return focused != null && (focused == _codeField || _codeField.Contains(focused));
            }
        }

        public void Render(AutomationFlow flow)
        {
            _currentBotIndex = flow.SelectedBotIndex;

            bool showBench = flow.Screen == ScreenId.Workbench ||
                             flow.Screen == ScreenId.Result ||
                             (flow.Screen == ScreenId.HowTo && flow.ReturnScreen == ScreenId.Workbench) ||
                             (flow.Screen == ScreenId.Hint && flow.ReturnScreen == ScreenId.Workbench);

            SetVisible(_benchLayer, showBench);
            SetVisible(_titleOverlay, flow.Screen == ScreenId.Title);
            SetVisible(_selectOverlay, flow.Screen == ScreenId.Select);
            SetVisible(_resultOverlay, flow.Screen == ScreenId.Result);
            SetVisible(_howToOverlay, flow.Screen == ScreenId.HowTo);
            SetVisible(_hintOverlay, flow.Screen == ScreenId.Hint);
            SetVisible(_saveConfirmOverlay, flow.Screen == ScreenId.SaveConfirm);

            if (flow.Screen == ScreenId.Title) { RenderTitle(flow); }
            if (flow.Screen == ScreenId.Select) { RenderSelect(flow); }
            if (showBench) { RenderWorkbench(flow); }
            if (flow.Screen == ScreenId.Result) { RenderResult(flow); }
            if (flow.Screen == ScreenId.Hint) { RenderHint(flow); }
            if (flow.Screen == ScreenId.SaveConfirm) { RenderSaveConfirm(flow); }
            else { _saveConfirmVersion = 0; } // 閉じた確認の版を残さない
        }

        private void RenderTitle(AutomationFlow flow)
        {
            _titleProgressLabel.text = $"クリア済み: {flow.Progress.ClearedCount} / {PuzzleCatalog.Count} 問　獲得スター: ★ {flow.Progress.TotalStars} / {PuzzleCatalog.Count * 3}";
            var problem = flow.SaveLoadFailed || flow.SaveWriteFailed;
            SetVisible(_titleErrorLabel, problem);
            SetVisible(_titleRecoveryRow, problem);
            SetVisible(_resetSaveBtn, flow.SaveLoadFailed);
            SetVisible(_reloadSaveBtn, flow.SaveLoadFailed);
            SetVisible(_titleRetrySaveBtn, !flow.SaveLoadFailed);
            _titleErrorLabel.text = flow.SaveLoadFailed ? flow.SaveLoadError : flow.SaveWriteError;
            if (flow.SaveLoadFailed) { _resetSaveBtn.text = Texts.ReplaceSaveLabel(flow) + "…"; }
            _titleStartBtn.SetEnabled(flow.CanStart);
        }

        private void RenderSaveConfirm(AutomationFlow flow)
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
            if (_saveConfirmVersion == flow.SaveConfirmVersion) { return; }

            // 開いたときに 1 回だけ、文を作って「やめる」を選んでおく（決定キーの既定をキャンセルにする）
            _saveConfirmVersion = flow.SaveConfirmVersion;
            _saveConfirmTitleLabel.text = Texts.SaveConfirmTitle(flow);
            _saveConfirmBodyLabel.text = Texts.SaveConfirmBody(flow);
            SetVisible(_saveUseFoundBtn, flow.FoundProgress != null);
            _saveReplaceBtn.text = Texts.ReplaceSaveLabel(flow);
            _saveCancelBtn.Focus();
        }

        private void RenderSelect(AutomationFlow flow)
        {
            _selectSummaryLabel.text = $"進捗: {flow.Progress.ClearedCount} / {PuzzleCatalog.Count} 問クリア　合計スター: ★ {flow.Progress.TotalStars} / {PuzzleCatalog.Count * 3}";

            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                var spec = PuzzleCatalog.Get(i);
                var entry = flow.Progress.Entries[i];
                bool unlocked = flow.Progress.IsUnlocked(i);

                _puzzleCards[i].SetEnabled(unlocked);
                _puzzleCards[i].style.backgroundColor = entry.Cleared ? CardSolved : (unlocked ? CardBg : CardLocked);
                _puzzleCardTitles[i].text = unlocked
                    ? $"{spec.Code}  {spec.Title}（ボット {spec.Actuators.Count} 台）"
                    : $"{spec.Code}  {spec.Title}（未解放）";
                _puzzleCardTitles[i].style.color = unlocked ? TextLight : TextMuted;

                if (entry.Cleared)
                {
                    _puzzleCardMeta[i].text = $"{Texts.FormatStars(entry.BestStars)}  速度 {entry.BestCycles}c / 手数 {entry.BestOps}";
                    _puzzleCardMeta[i].style.color = Good;
                }
                else if (unlocked)
                {
                    _puzzleCardMeta[i].text = $"目標: {spec.ParCycles}c 以内 / {spec.ParOps} 手以内";
                    _puzzleCardMeta[i].style.color = TextMuted;
                }
                else
                {
                    _puzzleCardMeta[i].text = "前の問題をクリアすると解放";
                    _puzzleCardMeta[i].style.color = TextMuted;
                }
            }
        }

        private void RenderWorkbench(AutomationFlow flow)
        {
            var spec = flow.CurrentPuzzle;
            var frame = flow.CurrentFrame;
            int delivered = frame != null ? frame.TotalDelivered : 0;
            int cycle = frame != null ? frame.Cycle : 0;

            int totalOps = CountValidOps(flow);
            _benchTitleLabel.text = $"{spec.Code}: {spec.Title}";
            _benchDescLabel.text = spec.Description;
            _benchStatusLabel.text = $"納品: {delivered} / {spec.TotalRequiredDeliveries}　｜　Cycle: {cycle} (Par {spec.ParCycles})　｜　総手数: {totalOps} (Par {spec.ParOps})";

            var botIdx = flow.SelectedBotIndex;
            var botPos = frame != null ? frame.Actuators[botIdx].Pos : spec.Actuators[botIdx].Pos;
            var botHolding = frame != null ? frame.Actuators[botIdx].Holding : ItemKind.None;
            int botCellIdx = spec.CellIndex(botPos);
            var groundItem = frame != null
                ? frame.BoardItems[botCellIdx]
                : (spec.TileAt(botPos).Kind == TileKind.Input ? spec.TileAt(botPos).SupplyItem : ItemKind.None);
            string groundText = groundItem != ItemKind.None
                ? $"{Texts.ItemName(groundItem)}" + (botHolding == ItemKind.None ? " [GRAB可]" : "")
                : "なし";
            _benchBotStateLabel.text = $"{spec.Actuators[botIdx].Name} {botPos}　｜　足元: {groundText}　｜　保持: {Texts.ItemName(botHolding)}";
            _benchBotStateLabel.style.color = groundItem != ItemKind.None && botHolding == ItemKind.None ? Good : TextLight;

            _legendLabel.text = "凡例： [青枠] IN 供給　[橙枠] PROC 加工　[紫枠] COMB 組立　[緑枠] OUT 納品　｜　● Bot A(青) / Bot B(橙)　[黄輪] SYNC待機　[赤枠] 衝突/エラー";

            // 失敗理由トレースバナー
            if (flow.IsAtFailureFrame && flow.ActiveTrace?.Failure != null)
            {
                SetVisible(_failureBanner, true);
                _failureBannerLabel.text = Texts.FormatFailure(spec, flow.ActiveTrace.Failure);
            }
            else
            {
                SetVisible(_failureBanner, false);
            }

            SetVisible(_benchSaveErrorRow, flow.SaveWriteFailed);
            _benchSaveErrorLabel.text = flow.SaveWriteError;

            // ボット切替タブ
            for (int b = 0; b < 2; b++)
            {
                bool activeBot = b < spec.Actuators.Count;
                SetVisible(_botTabs[b], activeBot);
                if (!activeBot) { continue; }

                bool selected = b == flow.SelectedBotIndex;
                var botName = spec.Actuators[b].Name;
                string suffix = "";
                if (frame != null)
                {
                    var af = frame.Actuators[b];
                    suffix = af.WaitingSync ? " [SYNC待]" : $" (L{af.ExecutedLine})";
                }

                _botTabs[b].text = botName + suffix;
                _botTabs[b].style.backgroundColor = selected ? (b == 0 ? BotAColor : BotBColor) : CardBg;
                _botTabs[b].style.color = selected ? new Color(0.05f, 0.08f, 0.11f, 1f) : TextLight;
            }

            bool inTrace = flow.ActiveTrace != null;
            _editorHeaderLabel.text = inTrace
                ? $"{spec.Actuators[flow.SelectedBotIndex].Name} トレース実行中（編集するには「編集へ」）"
                : $"{spec.Actuators[flow.SelectedBotIndex].Name} 命令エディタ（1行1命令）";

            _loadBestBtn.SetEnabled(!inTrace && flow.Progress.Entries[flow.CurrentPuzzleIndex].Cleared);
            SetVisible(_codeField, !inTrace);
            SetVisible(_traceCodeView, inTrace);

            if (_lastRenderedPuzzleIndex != flow.CurrentPuzzleIndex || _lastRenderedBotIndex != flow.SelectedBotIndex)
            {
                _lastRenderedPuzzleIndex = flow.CurrentPuzzleIndex;
                _lastRenderedBotIndex = flow.SelectedBotIndex;
                _savedCursorIndex = -1;
                _savedSelectIndex = -1;
                _pendingCursorPosition = -1;
            }

            if (!inTrace)
            {
                _codeField.maxLength = flow.Rules.MaxSourceLength;
                var src = flow.WorkingSources[flow.SelectedBotIndex];
                if (_codeField.value != src)
                {
                    _suppressCodeCallback = true;
                    _codeField.SetValueWithoutNotify(src);
                    _suppressCodeCallback = false;
                }

                int insertedCursor = flow.ConsumeInsertedCursor();
                if (insertedCursor >= 0)
                {
                    int clamped = Mathf.Clamp(insertedCursor, 0, src.Length);
                    _savedCursorIndex = clamped;
                    _savedSelectIndex = clamped;
                    _pendingCursorPosition = clamped;
                    _codeField.SelectRange(clamped, clamped);
                }
            }
            else
            {
                RenderTraceLines(flow);
            }

            // パースエラー表示
            if (flow.Diagnostics.Count > 0)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < flow.Diagnostics.Count && i < 4; i++)
                {
                    var d = flow.Diagnostics[i];
                    if (i > 0) { sb.Append('\n'); }
                    sb.Append($"{Texts.BotName(spec, d.BotIndex)} {d.LineNumber}行目: {d.Message}");
                }

                _diagLabel.text = sb.ToString();
                SetVisible(_diagLabel, true);
            }
            else
            {
                SetVisible(_diagLabel, false);
            }

            _playBtn.text = flow.IsPlaying ? "⏸ 一時停止" : "▶ 実行";
            _speedBtn.text = $"×{flow.SpeedMultiplier}";
            _backStepBtn.SetEnabled(inTrace && flow.TraceCursor > 0);
            _stopBtn.SetEnabled(inTrace);

            int maxFrame = flow.ActiveTrace != null ? flow.ActiveTrace.Frames.Count - 1 : 0;
            _seekLabel.text = $"Cycle {cycle} / {maxFrame}";
            _suppressSeekCallback = true;
            _seekSlider.lowValue = 0;
            _seekSlider.highValue = Math.Max(1, maxFrame);
            _seekSlider.SetValueWithoutNotify(flow.TraceCursor);
            _seekSlider.SetEnabled(inTrace && maxFrame > 0);
            _suppressSeekCallback = false;
        }

        private void RenderTraceLines(AutomationFlow flow)
        {
            _traceCodeView.Clear();
            int bot = flow.SelectedBotIndex;
            var src = flow.WorkingSources[bot];
            var lines = src.Split('\n');
            var frame = flow.CurrentFrame;
            int execLine = frame != null ? frame.Actuators[bot].ExecutedLine : 0;

            int errLine = 0;
            if (flow.IsAtFailureFrame && flow.ActiveTrace?.Failure != null)
            {
                var f = flow.ActiveTrace.Failure;
                if (f.PrimaryBot == bot) { errLine = f.PrimaryLine; }
                else if (f.SecondaryBot == bot) { errLine = f.SecondaryLine; }
            }

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                var lbl = new Label(string.Format(CultureInfo.InvariantCulture, "{0,2}: {1}", lineNo, lines[i]));
                lbl.style.fontSize = 17;
                lbl.style.color = TextLight;
                lbl.style.paddingLeft = 6;
                lbl.style.paddingRight = 6;
                lbl.style.paddingTop = 2;
                lbl.style.paddingBottom = 2;
                if (_monoFont != null)
                {
                    lbl.style.unityFont = _monoFont;
                    lbl.style.unityFontDefinition = FontDefinition.FromFont(_monoFont);
                }

                if (lineNo == errLine)
                {
                    lbl.style.backgroundColor = LineErrorBg;
                    lbl.style.color = new Color(1f, 0.85f, 0.85f, 1f);
                }
                else if (lineNo == execLine)
                {
                    lbl.style.backgroundColor = LineActiveBg;
                    lbl.style.color = new Color(1f, 0.96f, 0.72f, 1f);
                }

                _traceCodeView.Add(lbl);
            }
        }

        private void RenderResult(AutomationFlow flow)
        {
            var spec = flow.CurrentPuzzle;
            var trace = flow.LastClearedTrace;
            _resultTitleLabel.text = $"{spec.Code} {spec.Title} クリア！";
            if (trace != null)
            {
                _resultStarsLabel.text = Texts.FormatStars(trace.Stars);
                _resultScoreLabel.text =
                    $"速度: {trace.Cycles} サイクル（目標 {spec.ParCycles} 以内 {(trace.Cycles <= spec.ParCycles ? "達成" : "未達")}）\n" +
                    $"手数: {trace.TotalOps} 命令（目標 {spec.ParOps} 以内 {(trace.TotalOps <= spec.ParOps ? "達成" : "未達")}）";
            }

            SetVisible(_resultSaveErrorLabel, flow.SaveWriteFailed);
            SetVisible(_resultRetrySaveBtn, flow.SaveWriteFailed);
            _resultSaveErrorLabel.text = flow.SaveWriteError;

            bool hasNext = flow.CurrentPuzzleIndex + 1 < PuzzleCatalog.Count;
            SetVisible(_resultNextBtn, hasNext);
        }

        private void RenderHint(AutomationFlow flow)
        {
            var spec = flow.CurrentPuzzle;
            _hintHeaderLabel.text = $"{spec.Code} {spec.Title} — ヒント（{flow.RevealedHintCount} / {spec.Hints.Count}）";

            for (int i = 0; i < 3; i++)
            {
                bool show = i < spec.Hints.Count && i < flow.RevealedHintCount;
                SetVisible(_hintLabels[i], show);
                if (show)
                {
                    _hintLabels[i].text = spec.Hints[i];
                }
            }

            _hintNextBtn.SetEnabled(flow.RevealedHintCount < spec.Hints.Count);
        }

        private int CountValidOps(AutomationFlow flow)
        {
            int sum = 0;
            for (int b = 0; b < flow.WorkingSources.Count; b++)
            {
                var p = ProgramParser.Parse(b, flow.WorkingSources[b], flow.Rules);
                sum += p.Instructions.Count;
            }

            return sum;
        }

        private void AddPaletteButton(VisualElement row, string label, OpCode op)
        {
            var btn = CreateSmallButton(label, () => InvokePaletteOp(op));
            btn.name = "palette-" + label.ToLowerInvariant();
            btn.focusable = false;
            btn.style.flexGrow = 1;
            row.Add(btn);
        }

        public void InvokePaletteOp(OpCode op)
        {
            int start;
            int end;
            if (_pendingCursorPosition >= 0)
            {
                start = _pendingCursorPosition;
                end = _pendingCursorPosition;
            }
            else if (IsTextInputFocused)
            {
                start = _codeField.cursorIndex;
                end = _codeField.selectIndex;
            }
            else if (_savedCursorIndex >= 0)
            {
                start = _savedCursorIndex;
                end = _savedSelectIndex >= 0 ? _savedSelectIndex : _savedCursorIndex;
            }
            else
            {
                int len = _codeField.value?.Length ?? 0;
                start = len;
                end = len;
            }

            _dispatch(AutomationIntent.AppendOp(_currentBotIndex, op, start, end));

            if (_pendingCursorPosition >= 0)
            {
                int target = _pendingCursorPosition;
                if (!IsTextInputFocused)
                {
                    _codeField.Focus();
                }

                _codeField.SelectRange(target, target);
                _codeField.schedule.Execute(() =>
                {
                    if (_pendingCursorPosition < 0) { return; }
                    int pos = Mathf.Clamp(_pendingCursorPosition, 0, _codeField.value?.Length ?? 0);
                    _codeField.SelectRange(pos, pos);
                    _savedCursorIndex = pos;
                    _savedSelectIndex = pos;
                    _pendingCursorPosition = -1;
                });
            }
        }

        private void SaveCodeCursor()
        {
            _pendingCursorPosition = -1;
            _savedCursorIndex = _codeField.cursorIndex;
            _savedSelectIndex = _codeField.selectIndex;
        }

        private void OnCodeFieldKeyDown(KeyDownEvent evt)
        {
            if (!(evt.ctrlKey || evt.commandKey)) { return; }

            if (evt.keyCode == KeyCode.Home)
            {
                int anchor = evt.shiftKey ? _codeField.selectIndex : 0;
                _codeField.SelectRange(anchor, 0);
                _savedCursorIndex = 0;
                _savedSelectIndex = anchor;
                evt.StopPropagation();
                evt.StopImmediatePropagation();
            }
            else if (evt.keyCode == KeyCode.End)
            {
                int endPos = _codeField.value?.Length ?? 0;
                int anchor = evt.shiftKey ? _codeField.selectIndex : endPos;
                _codeField.SelectRange(anchor, endPos);
                _savedCursorIndex = endPos;
                _savedSelectIndex = anchor;
                evt.StopPropagation();
                evt.StopImmediatePropagation();
            }
        }

        private Button CreateSmallButton(string text, Action onClick)
        {
            var btn = new Button(() =>
            {
                if (_canClick()) { onClick(); }
            })
            { text = text };
            btn.style.height = 34;
            btn.style.marginLeft = 3;
            btn.style.marginRight = 3;
            btn.style.paddingLeft = 10;
            btn.style.paddingRight = 10;
            btn.style.fontSize = 15;
            btn.style.backgroundColor = CardBg;
            btn.style.color = TextLight;
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            btn.style.borderTopColor = Border;
            btn.style.borderBottomColor = Border;
            btn.style.borderLeftColor = Border;
            btn.style.borderRightColor = Border;
            return btn;
        }

        private Button CreateActionButton(string text, Color bg, Action onClick)
        {
            var btn = new Button(() =>
            {
                if (_canClick()) { onClick(); }
            })
            { text = text };
            btn.style.height = 40;
            btn.style.marginLeft = 5;
            btn.style.marginRight = 5;
            btn.style.paddingLeft = 16;
            btn.style.paddingRight = 16;
            btn.style.fontSize = 17;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.backgroundColor = bg;
            btn.style.color = bg == Accent ? new Color(0.04f, 0.08f, 0.10f, 1f) : TextLight;
            return btn;
        }

        private static VisualElement CreateFullOverlay()
        {
            var el = new VisualElement();
            el.style.position = Position.Absolute;
            el.style.left = 0;
            el.style.right = 0;
            el.style.top = 0;
            el.style.bottom = 0;
            el.style.backgroundColor = BgOverlay;
            el.style.justifyContent = Justify.Center;
            el.style.alignItems = Align.Center;
            return el;
        }

        private static VisualElement CreateBox(Color bg, float padX, float padY)
        {
            var box = new VisualElement();
            box.style.backgroundColor = bg;
            box.style.paddingLeft = padX;
            box.style.paddingRight = padX;
            box.style.paddingTop = padY;
            box.style.paddingBottom = padY;
            box.style.borderTopWidth = 1;
            box.style.borderBottomWidth = 1;
            box.style.borderLeftWidth = 1;
            box.style.borderRightWidth = 1;
            box.style.borderTopColor = Border;
            box.style.borderBottomColor = Border;
            box.style.borderLeftColor = Border;
            box.style.borderRightColor = Border;
            return box;
        }

        private static Label CreateLabel(string text, float size, Color color, bool bold)
        {
            var lbl = new Label(text);
            lbl.style.fontSize = size;
            lbl.style.color = color;
            if (bold) { lbl.style.unityFontStyleAndWeight = FontStyle.Bold; }
            return lbl;
        }

        private static void SetVisible(VisualElement el, bool visible)
        {
            el.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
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
