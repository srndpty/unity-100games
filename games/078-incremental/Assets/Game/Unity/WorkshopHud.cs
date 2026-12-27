#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（PanelRenderer）の HUD。要素は生成時に 1 度だけ組み、状態に応じて表示を更新する。
    /// </summary>
    public sealed class WorkshopHud
    {
        public const string GameTitle = "ぜんまい工房";
        public const string Subtitle = "CLOCKWORK WORKSHOP ― 歯車を回して目標生産量を目指せ";

        private static readonly string[] _upgradeKeys = { "Q", "W", "E", "R", "T", "A", "S", "D", "F", "G" };

        private static readonly Color _panelBg = new(0.09f, 0.10f, 0.13f, 0.94f);
        private static readonly Color _overlayBg = new(0.05f, 0.06f, 0.09f, 0.86f);
        private static readonly Color _cardBg = new(0.15f, 0.16f, 0.21f, 1f);
        private static readonly Color _cardCanBuy = new(0.18f, 0.27f, 0.21f, 1f);
        private static readonly Color _cardOwned = new(0.13f, 0.19f, 0.28f, 1f);
        private static readonly Color _cardLocked = new(0.12f, 0.12f, 0.14f, 0.75f);
        private static readonly Color _border = new(0.88f, 0.69f, 0.35f, 1f);
        private static readonly Color _borderMuted = new(0.32f, 0.34f, 0.40f, 1f);
        private static readonly Color _textLight = new(0.96f, 0.95f, 0.92f, 1f);
        private static readonly Color _textMuted = new(0.68f, 0.70f, 0.74f, 1f);
        private static readonly Color _accent = new(1.00f, 0.80f, 0.38f, 1f);
        private static readonly Color _good = new(0.55f, 0.92f, 0.60f, 1f);
        private static readonly Color _warn = new(1.00f, 0.50f, 0.42f, 1f);

        private const string ContinueText = "つづきから（オフライン精算）";

        private readonly Action<Intent> _dispatch;

        private readonly VisualElement _playLayer;
        private readonly Label _balanceLabel;
        private readonly Label _rateLabel;
        private readonly Label _progressLabel;
        private readonly VisualElement _progressFill;
        private readonly VisualElement _bannerBar;
        private readonly Label _bannerLabel;
        private readonly Label _statusLabel;
        private readonly Button _produceButton;
        private readonly Button[] _facilityButtons = new Button[IncrementalConfig.FacilityCount];
        private readonly Label[] _facilityTitleLabels = new Label[IncrementalConfig.FacilityCount];
        private readonly Label[] _facilityInfoLabels = new Label[IncrementalConfig.FacilityCount];
        private readonly Button[] _upgradeButtons = new Button[IncrementalConfig.UpgradeCount];
        private readonly Label[] _upgradeTitleLabels = new Label[IncrementalConfig.UpgradeCount];
        private readonly Label[] _upgradeInfoLabels = new Label[IncrementalConfig.UpgradeCount];

        private readonly VisualElement _titleOverlay;
        private readonly Button _continueButton;
        private readonly Button _startNewButton;
        private readonly Label _titleNoticeLabel;

        private readonly VisualElement _howToOverlay;
        private readonly VisualElement _pauseOverlay;
        private readonly Label _pauseSummaryLabel;
        private readonly Label _pauseStatusLabel;

        private readonly VisualElement _confirmOverlay;
        private readonly Label _confirmLabel;
        private readonly Button _confirmNoButton;
        private readonly Button _confirmYesButton;

        private readonly VisualElement _resultOverlay;
        private readonly Label _resultSummaryLabel;
        private readonly Label _resultSaveStatusLabel;
        private readonly Button _resultRetrySaveButton;
        private readonly Button _resumeButton;
        private readonly Button _pauseSaveButton;
        private readonly Button _replayButton;
        private readonly Button _resultTitleButton;

        private bool _canContinue;
        private int _lastRunId = -1;
        private ScreenState _lastScreen = (ScreenState)(-1);

        public WorkshopHud(VisualElement root, Font? font, Action<Intent> dispatch, Action<Button, Action> connectAnswer)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            root.Clear();
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            if (font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // ===== プレイ中レイヤー =====
            _playLayer = new VisualElement();
            _playLayer.style.flexGrow = 1;
            _playLayer.style.flexDirection = FlexDirection.Column;
            root.Add(_playLayer);

            // 上部バー
            var topBar = new VisualElement();
            topBar.style.height = 84;
            topBar.style.backgroundColor = _panelBg;
            topBar.style.borderBottomWidth = 2;
            topBar.style.borderBottomColor = _border;
            topBar.style.flexDirection = FlexDirection.Row;
            topBar.style.alignItems = Align.Center;
            topBar.style.paddingLeft = 24;
            topBar.style.paddingRight = 24;
            _playLayer.Add(topBar);

            var statBox = new VisualElement();
            statBox.style.width = 470;
            statBox.style.flexDirection = FlexDirection.Column;
            topBar.Add(statBox);

            _balanceLabel = MakeLabel("歯車: 0", 30, _accent, FontStyle.Bold);
            _rateLabel = MakeLabel("生産: 0 /秒  |  手動: +1", 18, _textLight);
            statBox.Add(_balanceLabel);
            statBox.Add(_rateLabel);

            var progressBox = new VisualElement();
            progressBox.style.flexGrow = 1;
            progressBox.style.marginLeft = 20;
            progressBox.style.marginRight = 20;
            topBar.Add(progressBox);

            _progressLabel = MakeLabel("目標進捗: 0 / 1.00M (0%)", 18, _textLight, FontStyle.Bold);
            _progressLabel.style.marginBottom = 6;
            progressBox.Add(_progressLabel);

            var progressTrack = new VisualElement();
            progressTrack.style.height = 20;
            progressTrack.style.backgroundColor = new Color(0.18f, 0.20f, 0.25f, 1f);
            progressTrack.style.borderTopLeftRadius = 6;
            progressTrack.style.borderTopRightRadius = 6;
            progressTrack.style.borderBottomLeftRadius = 6;
            progressTrack.style.borderBottomRightRadius = 6;
            progressTrack.style.overflow = Overflow.Hidden;
            progressBox.Add(progressTrack);

            _progressFill = new VisualElement();
            _progressFill.style.height = Length.Percent(100);
            _progressFill.style.width = Length.Percent(0);
            _progressFill.style.backgroundColor = _border;
            progressTrack.Add(_progressFill);

            var topButtons = new VisualElement();
            topButtons.style.flexDirection = FlexDirection.Row;
            topBar.Add(topButtons);

            var saveBtn = MakeActionButton("セーブ (K)", 140, 44, () => _dispatch(Intent.ManualSave()));
            saveBtn.style.marginRight = 10;
            var pauseBtn = MakeActionButton("一時停止 (Esc)", 170, 44, () => _dispatch(Intent.Pause()));
            topButtons.Add(saveBtn);
            topButtons.Add(pauseBtn);

            // オフライン精算 / 警告バナー
            _bannerBar = new VisualElement();
            _bannerBar.style.minHeight = 48;
            _bannerBar.style.backgroundColor = new Color(0.15f, 0.24f, 0.34f, 0.96f);
            _bannerBar.style.borderBottomWidth = 2;
            _bannerBar.style.borderBottomColor = _accent;
            _bannerBar.style.flexDirection = FlexDirection.Row;
            _bannerBar.style.alignItems = Align.Center;
            _bannerBar.style.justifyContent = Justify.SpaceBetween;
            _bannerBar.style.paddingLeft = 24;
            _bannerBar.style.paddingRight = 24;
            _bannerBar.style.display = DisplayStyle.None;
            _playLayer.Add(_bannerBar);

            _bannerLabel = MakeLabel("", 20, _textLight, FontStyle.Bold);
            _bannerBar.Add(_bannerLabel);
            var dismissBtn = MakeActionButton("閉じる", 100, 32, () => _dispatch(Intent.DismissBanner()));
            _bannerBar.Add(dismissBtn);

            // 中央コンテンツ（左：2D ステージ透過域、右：ショップパネル）
            var body = new VisualElement();
            body.style.flexGrow = 1;
            body.style.flexDirection = FlexDirection.Row;
            _playLayer.Add(body);

            var leftArea = new VisualElement();
            leftArea.style.flexGrow = 1;
            leftArea.style.flexDirection = FlexDirection.Column;
            leftArea.style.justifyContent = Justify.FlexEnd;
            leftArea.style.alignItems = Align.Center;
            leftArea.style.paddingBottom = 26;
            leftArea.pickingMode = PickingMode.Ignore;
            body.Add(leftArea);

            _produceButton = MakeActionButton("歯車を回す (Space / クリック)", 380, 62, () => _dispatch(Intent.ClickProduce()));
            _produceButton.style.backgroundColor = new Color(0.28f, 0.22f, 0.12f, 0.95f);
            _produceButton.style.borderTopColor = _accent;
            _produceButton.style.borderBottomColor = _accent;
            _produceButton.style.borderLeftColor = _accent;
            _produceButton.style.borderRightColor = _accent;
            _produceButton.style.fontSize = 24;
            leftArea.Add(_produceButton);

            _statusLabel = MakeLabel("Space / クリックで生産、1〜5 で施設、Q〜G で強化を購入できます。", 18, _textLight);
            _statusLabel.style.marginTop = 10;
            _statusLabel.style.paddingLeft = 16;
            _statusLabel.style.paddingRight = 16;
            _statusLabel.style.paddingTop = 6;
            _statusLabel.style.paddingBottom = 6;
            _statusLabel.style.backgroundColor = new Color(0.08f, 0.09f, 0.12f, 0.85f);
            _statusLabel.style.borderTopLeftRadius = 6;
            _statusLabel.style.borderTopRightRadius = 6;
            _statusLabel.style.borderBottomLeftRadius = 6;
            _statusLabel.style.borderBottomRightRadius = 6;
            leftArea.Add(_statusLabel);

            // 右側ショップパネル
            var shopPanel = new VisualElement();
            shopPanel.style.width = 740;
            shopPanel.style.backgroundColor = _panelBg;
            shopPanel.style.borderLeftWidth = 2;
            shopPanel.style.borderLeftColor = _border;
            shopPanel.style.paddingLeft = 18;
            shopPanel.style.paddingRight = 18;
            shopPanel.style.paddingTop = 12;
            shopPanel.style.paddingBottom = 12;
            shopPanel.style.flexDirection = FlexDirection.Column;
            body.Add(shopPanel);

            var facHeader = MakeLabel("施設（自動生産） [キー 1〜5]", 20, _accent, FontStyle.Bold);
            facHeader.style.marginBottom = 6;
            shopPanel.Add(facHeader);

            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                var idx = i;
                var btn = MakeButton(() => _dispatch(Intent.BuyFacility(idx)));
                StyleCardButton(btn, 66);
                btn.style.marginBottom = 6;
                btn.style.flexDirection = FlexDirection.Row;
                btn.style.justifyContent = Justify.SpaceBetween;
                btn.style.alignItems = Align.Center;
                btn.style.paddingLeft = 14;
                btn.style.paddingRight = 14;

                var title = MakeLabel("", 20, _textLight, FontStyle.Bold);
                var info = MakeLabel("", 18, _textMuted);
                btn.Add(title);
                btn.Add(info);

                _facilityButtons[i] = btn;
                _facilityTitleLabels[i] = title;
                _facilityInfoLabels[i] = info;
                shopPanel.Add(btn);
            }

            var upgHeader = MakeLabel("強化（1回限り） [キー Q〜T / A〜G]", 20, _accent, FontStyle.Bold);
            upgHeader.style.marginTop = 8;
            upgHeader.style.marginBottom = 6;
            shopPanel.Add(upgHeader);

            var upgGrid = new VisualElement();
            upgGrid.style.flexDirection = FlexDirection.Row;
            upgGrid.style.flexWrap = Wrap.Wrap;
            upgGrid.style.justifyContent = Justify.SpaceBetween;
            shopPanel.Add(upgGrid);

            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                var idx = i;
                var btn = MakeButton(() => _dispatch(Intent.BuyUpgrade(idx)));
                StyleCardButton(btn, 76);
                btn.style.width = Length.Percent(49);
                btn.style.marginBottom = 6;
                btn.style.flexDirection = FlexDirection.Column;
                btn.style.justifyContent = Justify.Center;
                btn.style.alignItems = Align.FlexStart;
                btn.style.paddingLeft = 10;
                btn.style.paddingRight = 10;

                var title = MakeLabel("", 16, _textLight, FontStyle.Bold);
                var info = MakeLabel("", 14, _textMuted);
                btn.Add(title);
                btn.Add(info);

                _upgradeButtons[i] = btn;
                _upgradeTitleLabels[i] = title;
                _upgradeInfoLabels[i] = info;
                upgGrid.Add(btn);
            }

            // ===== タイトルオーバーレイ =====
            _titleOverlay = MakeOverlay(root);
            var titleCard = MakeModalCard(680);
            _titleOverlay.Add(titleCard);

            var h1 = MakeLabel(GameTitle, 52, _accent, FontStyle.Bold);
            h1.style.marginBottom = 8;
            var sub = MakeLabel(Subtitle, 18, _textMuted);
            sub.style.marginBottom = 28;
            titleCard.Add(h1);
            titleCard.Add(sub);

            // 読めないセーブがある間は、同じ場所のボタンが読み直しになる
            _continueButton = MakeActionButton(ContinueText, 420, 56, () => _dispatch(_canContinue ? Intent.ContinueSave() : Intent.RereadSave()));
            _continueButton.style.marginBottom = 14;
            _startNewButton = MakeActionButton("はじめる", 420, 56, () => _dispatch(Intent.StartNew()));
            _startNewButton.style.marginBottom = 14;
            var howToBtn = MakeActionButton("あそびかた", 420, 50, () => _dispatch(Intent.OpenHowToPlay()));
            howToBtn.style.marginBottom = 16;

            titleCard.Add(_continueButton);
            titleCard.Add(_startNewButton);
            titleCard.Add(howToBtn);

            _titleNoticeLabel = MakeLabel("", 16, _warn);
            _titleNoticeLabel.style.whiteSpace = WhiteSpace.Normal;
            _titleNoticeLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            titleCard.Add(_titleNoticeLabel);

            // ===== 遊び方オーバーレイ =====
            _howToOverlay = MakeOverlay(root);
            var howCard = MakeModalCard(760);
            _howToOverlay.Add(howCard);

            var howTitle = MakeLabel("あそびかた", 36, _accent, FontStyle.Bold);
            howTitle.style.marginBottom = 18;
            howCard.Add(howTitle);

            var howBody = MakeLabel(
                "・中央の歯車をクリック（または Space / Enter）で歯車を生産します。\n" +
                "・右のパネルから施設 5 種（キー 1〜5）を買うと、毎秒自動で生産されます。\n" +
                "・強化 10 種（キー Q〜T / A〜G）で手動・施設の生産効率を高められます。\n" +
                "・セーブされた時刻からの経過時間に応じて、次回起動時にオフライン進行が計上されます。\n" +
                "  （端末時刻の巻き戻しによる負の経過時間は拒否されます）\n" +
                "・累計生産量が目標（既定 1.00M）に到達するとクリアです。",
                20,
                _textLight);
            howBody.style.whiteSpace = WhiteSpace.Normal;
            howBody.style.marginBottom = 24;
            howCard.Add(howBody);

            var backBtn = MakeActionButton("タイトルへ戻る (Esc)", 300, 50, () => _dispatch(Intent.CloseHowToPlay()));
            howCard.Add(backBtn);

            // ===== 一時停止オーバーレイ =====
            _pauseOverlay = MakeOverlay(root);
            var pauseCard = MakeModalCard(560);
            _pauseOverlay.Add(pauseCard);

            var pauseTitle = MakeLabel("一時停止", 38, _accent, FontStyle.Bold);
            pauseTitle.style.marginBottom = 12;
            pauseCard.Add(pauseTitle);

            _pauseSummaryLabel = MakeLabel("", 18, _textLight);
            _pauseSummaryLabel.style.marginBottom = 20;
            pauseCard.Add(_pauseSummaryLabel);

            _resumeButton = MakeActionButton("再開 (Esc)", 360, 50, () => _dispatch(Intent.Resume()));
            _resumeButton.style.marginBottom = 10;
            _pauseSaveButton = MakeActionButton("今すぐセーブ (K)", 360, 48, () => _dispatch(Intent.ManualSave()));
            _pauseSaveButton.style.marginBottom = 10;
            var saveTitleBtn = MakeActionButton("保存してタイトルへ", 360, 48, () => _dispatch(Intent.SaveAndReturnToTitle()));
            saveTitleBtn.style.marginBottom = 10;
            var discardTitleBtn = MakeActionButton("保存せずタイトルへ", 360, 44, () => _dispatch(Intent.ReturnToTitle()));
            discardTitleBtn.style.marginBottom = 12;

            pauseCard.Add(_resumeButton);
            pauseCard.Add(_pauseSaveButton);
            pauseCard.Add(saveTitleBtn);
            pauseCard.Add(discardTitleBtn);

            _pauseStatusLabel = MakeLabel("", 16, _warn);
            _pauseStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            pauseCard.Add(_pauseStatusLabel);

            // ===== 上書きの確認オーバーレイ =====
            _confirmOverlay = MakeOverlay(root);
            var confirmCard = MakeModalCard(860);
            _confirmOverlay.Add(confirmCard);

            var confirmTitle = MakeLabel("上書きの確認", 36, _warn, FontStyle.Bold);
            confirmTitle.style.marginBottom = 18;
            confirmCard.Add(confirmTitle);

            _confirmLabel = MakeLabel("", 20, _textLight);
            _confirmLabel.style.whiteSpace = WhiteSpace.Normal;
            _confirmLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _confirmLabel.style.marginBottom = 26;
            confirmCard.Add(_confirmLabel);

            var confirmRow = new VisualElement();
            confirmRow.style.flexDirection = FlexDirection.Row;
            confirmCard.Add(confirmRow);
            _confirmNoButton = MakeActionButton("やめる (Space / Enter / Esc)", 400, 56, () => _dispatch(Intent.ConfirmNo()), connectAnswer);
            _confirmNoButton.style.marginRight = 24;
            SetCardBorder(_confirmNoButton, _accent);
            _confirmYesButton = MakeActionButton("上書きする (Y)", 300, 56, () => _dispatch(Intent.ConfirmYes()), connectAnswer);
            confirmRow.Add(_confirmNoButton);
            confirmRow.Add(_confirmYesButton);

            // ===== 結果オーバーレイ =====
            _resultOverlay = MakeOverlay(root);
            var resultCard = MakeModalCard(660);
            _resultOverlay.Add(resultCard);

            var resTitle = MakeLabel("目標生産量に到達！", 42, _good, FontStyle.Bold);
            resTitle.style.marginBottom = 16;
            resultCard.Add(resTitle);

            _resultSummaryLabel = MakeLabel("", 20, _textLight);
            _resultSummaryLabel.style.whiteSpace = WhiteSpace.Normal;
            _resultSummaryLabel.style.marginBottom = 16;
            resultCard.Add(_resultSummaryLabel);

            _resultSaveStatusLabel = MakeLabel("", 16, _warn);
            _resultSaveStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            _resultSaveStatusLabel.style.marginBottom = 10;
            _resultSaveStatusLabel.style.display = DisplayStyle.None;
            resultCard.Add(_resultSaveStatusLabel);

            _resultRetrySaveButton = MakeActionButton("結果を再保存 (K)", 360, 44, () => _dispatch(Intent.ManualSave()));
            _resultRetrySaveButton.style.marginBottom = 12;
            _resultRetrySaveButton.style.display = DisplayStyle.None;
            resultCard.Add(_resultRetrySaveButton);

            _replayButton = MakeActionButton("もう一度遊ぶ (Enter)", 360, 54, () => _dispatch(Intent.StartNew()));
            _replayButton.style.marginBottom = 12;
            _resultTitleButton = MakeActionButton("タイトルへ戻る", 360, 48, () => _dispatch(Intent.ReturnToTitle()));
            resultCard.Add(_replayButton);
            resultCard.Add(_resultTitleButton);
        }

        public VisualElement Root { get; }
        public string BalanceText => _balanceLabel.text;
        public string RateText => _rateLabel.text;
        public string ProgressText => _progressLabel.text;
        public string BannerText => _bannerLabel.text;
        public string StatusText => _statusLabel.text;
        public string ResultSummaryText => _resultSummaryLabel.text;
        /// <summary>結果画面の保存状態欄に見えている文。隠れていれば空。</summary>
        public string ResultSaveText => _resultSaveStatusLabel.resolvedStyle.display == DisplayStyle.None ? "" : _resultSaveStatusLabel.text;
        public Button ResultSaveButton => _resultRetrySaveButton;
        public Button ResumeButton => _resumeButton;
        public Button PauseSaveButton => _pauseSaveButton;
        public string TitleNoticeText => _titleNoticeLabel.text;
        public string ConfirmText => _confirmLabel.text;
        public Button TitlePrimaryButton => _continueButton;
        public Button StartNewButton => _startNewButton;
        public Button ConfirmNoButton => _confirmNoButton;
        public Button ConfirmYesButton => _confirmYesButton;

        public void Render(IncrementalFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            var screen = flow.Screen;
            if (_lastScreen != screen || _lastRunId != flow.RunId)
            {
                _lastScreen = screen;
                _lastRunId = flow.RunId;
            }

            _titleOverlay.style.display = screen == ScreenState.Title ? DisplayStyle.Flex : DisplayStyle.None;
            _howToOverlay.style.display = screen == ScreenState.HowToPlay ? DisplayStyle.Flex : DisplayStyle.None;
            _pauseOverlay.style.display = screen == ScreenState.Paused ? DisplayStyle.Flex : DisplayStyle.None;
            _resultOverlay.style.display = screen == ScreenState.Result ? DisplayStyle.Flex : DisplayStyle.None;

            _confirmOverlay.style.display = screen == ScreenState.Confirm ? DisplayStyle.Flex : DisplayStyle.None;

            if (screen == ScreenState.Confirm)
            {
                _confirmLabel.text = flow.ConfirmQuestion;
                _confirmNoButton.SetEnabled(flow.IsInputReady);
                _confirmYesButton.SetEnabled(flow.IsInputReady);
            }

            if (screen == ScreenState.Title)
            {
                _canContinue = flow.CanContinue;
                _continueButton.style.display = flow.CanContinue || flow.CanReread ? DisplayStyle.Flex : DisplayStyle.None;
                _continueButton.text = flow.CanContinue ? ContinueText : "セーブを読み直す";
                _continueButton.SetEnabled(flow.IsInputReady);
                _startNewButton.text = flow.SaveStatus switch
                {
                    SaveSlotStatus.Missing => "はじめる",
                    SaveSlotStatus.Valid => "さいしょから（上書き）",
                    SaveSlotStatus.IoFailed => "保存を保留してはじめる",
                    _ => "さいしょから（作り直し）",
                };
                _startNewButton.SetEnabled(flow.IsInputReady);
                _titleNoticeLabel.text = !string.IsNullOrEmpty(flow.StatusMessage) ? flow.StatusMessage : flow.SaveStatusDetail;
            }

            var game = flow.Game;
            if (game == null)
            {
                _balanceLabel.text = "歯車: 0";
                _rateLabel.text = $"生産: 0 /秒  |  手動: +{DecimalMath.FormatShort(flow.Rules.BaseClickPower)}";
                _progressLabel.text = $"目標進捗: 0 / {DecimalMath.FormatShort(flow.Rules.GoalAmount)} (0%)";
                _progressFill.style.width = Length.Percent(0);
                _bannerBar.style.display = DisplayStyle.None;
                _bannerLabel.text = "";
                _statusLabel.text = "Space / クリックで生産、1〜5 で施設、Q〜G で強化を購入できます。";
                return;
            }

            var rate = game.CurrentRatePerSecond();
            var clickPower = game.ClickPower();
            _balanceLabel.text = $"歯車: {DecimalMath.FormatShort(game.Balance)}";
            _rateLabel.text = $"生産: {DecimalMath.FormatShort(rate)} /秒  |  手動: +{DecimalMath.FormatShort(clickPower)}";

            var pct = game.Rules.GoalAmount > 0m
                ? (float)Math.Min(100m, decimal.Truncate(game.TotalProduced * 100m / game.Rules.GoalAmount))
                : 100f;
            _progressLabel.text = $"目標進捗: {DecimalMath.FormatShort(game.TotalProduced)} / {DecimalMath.FormatShort(game.Rules.GoalAmount)} ({pct:0}%)";
            _progressFill.style.width = Length.Percent(pct);

            if (!string.IsNullOrEmpty(flow.BannerMessage))
            {
                _bannerBar.style.display = DisplayStyle.Flex;
                _bannerLabel.text = flow.BannerMessage;
                var isWarn = flow.LastOfflineResult.HasValue && flow.LastOfflineResult.Value.Status == OfflineStatus.RejectedNegative;
                _bannerBar.style.backgroundColor = isWarn
                    ? new Color(0.38f, 0.14f, 0.14f, 0.96f)
                    : new Color(0.14f, 0.25f, 0.36f, 0.96f);
            }
            else
            {
                _bannerBar.style.display = DisplayStyle.None;
                _bannerLabel.text = "";
            }

            _statusLabel.text = string.IsNullOrEmpty(flow.StatusMessage)
                ? "Space / クリックで生産、1〜5 で施設、Q〜G で強化を購入できます。"
                : flow.StatusMessage;
            _statusLabel.text = WithHold(flow, _statusLabel.text);

            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                var def = game.Rules.FacilityAt(i);
                var owned = game.OwnedCount(i);
                var cost = game.FacilityCost(i);
                var unitRate = game.FacilityUnitRate(i);
                var canBuy = game.CanBuyFacility(i) == RefusalReason.None;

                _facilityTitleLabels[i].text = $"[{i + 1}] {def.Name}  ×{owned}";
                _facilityInfoLabels[i].text = $"+{DecimalMath.FormatShort(unitRate)}/s  |  価格: {DecimalMath.FormatShort(cost)}";
                _facilityInfoLabels[i].style.color = canBuy ? _good : _textMuted;
                _facilityButtons[i].style.backgroundColor = canBuy ? _cardCanBuy : _cardBg;
                _facilityButtons[i].style.borderTopColor = canBuy ? _good : _borderMuted;
                _facilityButtons[i].style.borderBottomColor = canBuy ? _good : _borderMuted;
                _facilityButtons[i].style.borderLeftColor = canBuy ? _good : _borderMuted;
                _facilityButtons[i].style.borderRightColor = canBuy ? _good : _borderMuted;
            }

            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                var def = game.Rules.UpgradeAt(i);
                var bought = game.IsUpgradePurchased(i);
                var unlocked = game.IsUpgradeUnlocked(i);
                var canBuy = game.CanBuyUpgrade(i) == RefusalReason.None;

                _upgradeTitleLabels[i].text = $"[{_upgradeKeys[i]}] {def.Name}";
                if (bought)
                {
                    _upgradeInfoLabels[i].text = $"{def.Description}  [購入済]";
                    _upgradeInfoLabels[i].style.color = _accent;
                    _upgradeButtons[i].style.backgroundColor = _cardOwned;
                    SetCardBorder(_upgradeButtons[i], _border);
                }
                else if (!unlocked)
                {
                    var reqName = game.Rules.FacilityAt(def.TargetFacilityIndex).Name;
                    _upgradeInfoLabels[i].text = $"要: {reqName}×{def.RequiredFacilityOwned}  |  {DecimalMath.FormatShort(def.Cost)}";
                    _upgradeInfoLabels[i].style.color = _textMuted;
                    _upgradeButtons[i].style.backgroundColor = _cardLocked;
                    SetCardBorder(_upgradeButtons[i], _borderMuted);
                }
                else
                {
                    _upgradeInfoLabels[i].text = $"{def.Description}  |  {DecimalMath.FormatShort(def.Cost)}";
                    _upgradeInfoLabels[i].style.color = canBuy ? _good : _textMuted;
                    _upgradeButtons[i].style.backgroundColor = canBuy ? _cardCanBuy : _cardBg;
                    SetCardBorder(_upgradeButtons[i], canBuy ? _good : _borderMuted);
                }
            }

            if (screen == ScreenState.Paused)
            {
                var onlineSec = game.OnlineTicks / IncrementalConfig.TickRate;
                _pauseSummaryLabel.text = $"累計: {DecimalMath.FormatShort(game.TotalProduced)} / {DecimalMath.FormatShort(game.Rules.GoalAmount)}  |  オンライン {Texts.FormatDuration(onlineSec)} / オフライン {Texts.FormatDuration(game.OfflineSeconds)}";
                _pauseStatusLabel.text = WithHold(flow, flow.StatusMessage);
            }

            if (screen == ScreenState.Result)
            {
                var ready = flow.IsResultInputReady;
                _replayButton.SetEnabled(ready);
                _resultTitleButton.SetEnabled(ready);
                var unsaved = !flow.IsResultSaved;
                _resultSaveStatusLabel.style.display = unsaved ? DisplayStyle.Flex : DisplayStyle.None;
                _resultRetrySaveButton.style.display = unsaved ? DisplayStyle.Flex : DisplayStyle.None;
                _resultRetrySaveButton.SetEnabled(flow.IsManualSaveReady);
                _resultSaveStatusLabel.text = flow.ResultSaveNotice;
                var onlineSec = game.OnlineTicks / IncrementalConfig.TickRate;
                var totalSec = onlineSec + game.OfflineSeconds;
                _resultSummaryLabel.text =
                    $"累計生産量: {DecimalMath.FormatShort(game.TotalProduced)} 歯車（目標 {DecimalMath.FormatShort(game.Rules.GoalAmount)}）\n" +
                    $"総経過時間: {Texts.FormatDuration(totalSec)}（オンライン {Texts.FormatDuration(onlineSec)} / オフライン {Texts.FormatDuration(game.OfflineSeconds)}）\n" +
                    $"手動クリック: {game.TotalClicks} 回  |  最終レート: {DecimalMath.FormatShort(rate)} /秒\n" +
                    $"所持施設: {game.TotalFacilitiesOwned()} 基  |  購入強化: {game.TotalUpgradesPurchased()} / {IncrementalConfig.UpgradeCount}";
            }
        }

        private static string WithHold(IncrementalFlow flow, string text) =>
            flow.SaveHoldNotice.Length == 0 ? text : text.Length == 0 ? flow.SaveHoldNotice : text + "\n" + flow.SaveHoldNotice;

        private static Label MakeLabel(string text, int fontSize, Color color, FontStyle style = FontStyle.Normal)
        {
            var label = new Label(text);
            label.style.fontSize = fontSize;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = style;
            return label;
        }

        /// <summary>
        /// HUD のボタンは全てここで作る。クリック専用で、キーボードのフォーカスは受けない：押したボタンにフォーカスが残ると、
        /// UI Toolkit が次の Enter をそのボタンの決定に変え、Input System の Enter（生産）と同時に購入などが起きる。
        /// </summary>
        private static Button MakeButton(Action onClick) => new(onClick) { focusable = false };

        private static Button MakeActionButton(string text, float width, float height, Action onClick,
            Action<Button, Action>? connectAnswer = null)
        {
            var btn = new Button { focusable = false };
            if (connectAnswer == null) { btn.clicked += onClick; }
            else { connectAnswer(btn, onClick); }
            btn.text = text;
            StyleCardButton(btn, height);
            btn.style.width = width;
            btn.style.fontSize = 20;
            btn.style.color = _textLight;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            return btn;
        }

        private static void StyleCardButton(Button btn, float height)
        {
            btn.style.height = height;
            btn.style.backgroundColor = _cardBg;
            btn.style.borderTopWidth = 2;
            btn.style.borderBottomWidth = 2;
            btn.style.borderLeftWidth = 2;
            btn.style.borderRightWidth = 2;
            SetCardBorder(btn, _borderMuted);
            btn.style.borderTopLeftRadius = 8;
            btn.style.borderTopRightRadius = 8;
            btn.style.borderBottomLeftRadius = 8;
            btn.style.borderBottomRightRadius = 8;
            btn.style.marginTop = 0;
            btn.style.marginBottom = 0;
            btn.style.marginLeft = 0;
            btn.style.marginRight = 0;
        }

        private static void SetCardBorder(VisualElement el, Color c)
        {
            el.style.borderTopColor = c;
            el.style.borderBottomColor = c;
            el.style.borderLeftColor = c;
            el.style.borderRightColor = c;
        }

        private static VisualElement MakeOverlay(VisualElement parent)
        {
            var ov = new VisualElement();
            ov.style.position = Position.Absolute;
            ov.style.left = 0;
            ov.style.right = 0;
            ov.style.top = 0;
            ov.style.bottom = 0;
            ov.style.backgroundColor = _overlayBg;
            ov.style.alignItems = Align.Center;
            ov.style.justifyContent = Justify.Center;
            parent.Add(ov);
            return ov;
        }

        private static VisualElement MakeModalCard(float width)
        {
            var card = new VisualElement();
            card.style.width = width;
            card.style.backgroundColor = _panelBg;
            card.style.borderTopWidth = 3;
            card.style.borderBottomWidth = 3;
            card.style.borderLeftWidth = 3;
            card.style.borderRightWidth = 3;
            SetCardBorder(card, _border);
            card.style.borderTopLeftRadius = 14;
            card.style.borderTopRightRadius = 14;
            card.style.borderBottomLeftRadius = 14;
            card.style.borderBottomRightRadius = 14;
            card.style.paddingTop = 32;
            card.style.paddingBottom = 32;
            card.style.paddingLeft = 36;
            card.style.paddingRight = 36;
            card.style.alignItems = Align.Center;
            return card;
        }
    }
}
