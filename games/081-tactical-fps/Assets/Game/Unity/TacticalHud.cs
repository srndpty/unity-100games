#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer 上に描画するタクティカル FPS の HUD。
    /// 動的クロスヘア（拡散角に連動）、ヒットマーカー、被弾フラッシュ、購入オーバーレイ、各画面パネルを管理する。
    /// </summary>
    public sealed class TacticalHud
    {
        private readonly VisualElement _root;
        private readonly VisualElement _hudLayer;
        private readonly Label _scoreLabel;
        private readonly Label _timerLabel;
        private readonly Label _enemiesLabel;
        private readonly Label _creditsLabel;
        private readonly Label _hpLabel;
        private readonly Label _weaponLabel;
        private readonly Label _ammoLabel;
        private readonly Label _sightLabel;
        private readonly Label _noticeLabel;

        private readonly VisualElement _crosshairTop;
        private readonly VisualElement _crosshairBottom;
        private readonly VisualElement _crosshairLeft;
        private readonly VisualElement _crosshairRight;
        private readonly Label _hitMarkerLabel;
        private readonly VisualElement _damageFlash;

        private readonly VisualElement _buyPanel;
        private readonly Label _buyHeader;
        private readonly Button _buyPistolBtn;
        private readonly Button _buySmgBtn;
        private readonly Button _buyRifleBtn;
        private readonly Button _readyBtn;

        private readonly VisualElement _roundBanner;
        private readonly Label _roundBannerLabel;

        private readonly VisualElement _overlay;
        private readonly Label _overlayTitle;
        private readonly Label _overlaySubtitle;
        private readonly Label _overlayBody;
        private readonly VisualElement _overlayButtons;
        private readonly Button _primaryActionBtn;
        private readonly Button _secondaryActionBtn;

        private float _hitMarkerTimer;
        private bool _hitMarkerHeadshot;
        private float _damageFlashTimer;

        public TacticalHud(
            VisualElement root,
            Font? font,
            Action onStartOrResume,
            Action onSecondary,
            Action<WeaponId> onBuyWeapon,
            Action onFinishBuy)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.Clear();
            if (font != null)
            {
                _root.style.unityFont = font;
            }

            _root.style.position = Position.Absolute;
            _root.style.left = 0;
            _root.style.right = 0;
            _root.style.top = 0;
            _root.style.bottom = 0;
            _root.pickingMode = PickingMode.Ignore;

            // 1. 被弾フラッシュ（画面外周の赤い枠）
            _damageFlash = MakeBox(_root, "damage-flash");
            _damageFlash.style.position = Position.Absolute;
            _damageFlash.style.left = 0;
            _damageFlash.style.right = 0;
            _damageFlash.style.top = 0;
            _damageFlash.style.bottom = 0;
            _damageFlash.style.borderLeftWidth = 18;
            _damageFlash.style.borderRightWidth = 18;
            _damageFlash.style.borderTopWidth = 18;
            _damageFlash.style.borderBottomWidth = 18;
            _damageFlash.style.borderLeftColor = new Color(0.95f, 0.12f, 0.12f, 0f);
            _damageFlash.style.borderRightColor = new Color(0.95f, 0.12f, 0.12f, 0f);
            _damageFlash.style.borderTopColor = new Color(0.95f, 0.12f, 0.12f, 0f);
            _damageFlash.style.borderBottomColor = new Color(0.95f, 0.12f, 0.12f, 0f);
            _damageFlash.pickingMode = PickingMode.Ignore;

            // 2. 試合中 HUD レイヤー
            _hudLayer = MakeBox(_root, "hud-layer");
            _hudLayer.style.position = Position.Absolute;
            _hudLayer.style.left = 0;
            _hudLayer.style.right = 0;
            _hudLayer.style.top = 0;
            _hudLayer.style.bottom = 0;
            _hudLayer.pickingMode = PickingMode.Ignore;

            // 上部バー（スコア・タイマー・残り敵・クレジット）
            var topBar = MakeBox(_hudLayer, "top-bar");
            topBar.style.position = Position.Absolute;
            topBar.style.top = 18;
            topBar.style.left = 0;
            topBar.style.right = 0;
            topBar.style.flexDirection = FlexDirection.Row;
            topBar.style.justifyContent = Justify.Center;
            topBar.style.alignItems = Align.Center;
            topBar.pickingMode = PickingMode.Ignore;

            var topCard = MakeCard(topBar, "top-card", 18, 10);
            topCard.style.flexDirection = FlexDirection.Row;
            topCard.style.alignItems = Align.Center;
            _scoreLabel = MakeLabel(topCard, "score", 28, new Color(0.95f, 0.96f, 0.98f));
            _scoreLabel.style.marginRight = 28;
            _timerLabel = MakeLabel(topCard, "timer", 32, new Color(1f, 0.88f, 0.45f));
            _timerLabel.style.marginRight = 28;
            _enemiesLabel = MakeLabel(topCard, "enemies", 26, new Color(0.98f, 0.48f, 0.44f));
            _enemiesLabel.style.marginRight = 28;
            _creditsLabel = MakeLabel(topCard, "credits", 26, new Color(0.55f, 0.95f, 0.62f));

            // 左下（HP）
            var bottomLeft = MakeCard(_hudLayer, "bottom-left", 20, 14);
            bottomLeft.style.position = Position.Absolute;
            bottomLeft.style.left = 28;
            bottomLeft.style.bottom = 28;
            _hpLabel = MakeLabel(bottomLeft, "hp", 36, new Color(0.95f, 0.96f, 0.98f));

            // 右下（武器・残弾・視線情報）
            var bottomRight = MakeCard(_hudLayer, "bottom-right", 20, 14);
            bottomRight.style.position = Position.Absolute;
            bottomRight.style.right = 28;
            bottomRight.style.bottom = 28;
            bottomRight.style.alignItems = Align.FlexEnd;
            _weaponLabel = MakeLabel(bottomRight, "weapon", 26, new Color(0.82f, 0.90f, 1f));
            _ammoLabel = MakeLabel(bottomRight, "ammo", 38, new Color(1f, 0.96f, 0.85f));
            _sightLabel = MakeLabel(bottomRight, "sight", 18, new Color(0.75f, 0.82f, 0.88f));

            // 下部中央（通知メッセージ）
            _noticeLabel = MakeLabel(_hudLayer, "notice", 24, new Color(1f, 0.92f, 0.65f));
            _noticeLabel.style.position = Position.Absolute;
            _noticeLabel.style.bottom = 110;
            _noticeLabel.style.left = 0;
            _noticeLabel.style.right = 0;
            _noticeLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _noticeLabel.pickingMode = PickingMode.Ignore;

            // 動的クロスヘア（中央基準の 4 本線）
            var crossRoot = MakeBox(_hudLayer, "crosshair-root");
            crossRoot.style.position = Position.Absolute;
            crossRoot.style.left = new Length(50, LengthUnit.Percent);
            crossRoot.style.top = new Length(50, LengthUnit.Percent);
            crossRoot.style.width = 0;
            crossRoot.style.height = 0;
            crossRoot.pickingMode = PickingMode.Ignore;

            _crosshairTop = MakeCrossBar(crossRoot, "ch-top", 3, 14);
            _crosshairBottom = MakeCrossBar(crossRoot, "ch-bottom", 3, 14);
            _crosshairLeft = MakeCrossBar(crossRoot, "ch-left", 14, 3);
            _crosshairRight = MakeCrossBar(crossRoot, "ch-right", 14, 3);

            _hitMarkerLabel = MakeLabel(crossRoot, "hit-marker", 32, new Color(1f, 0.95f, 0.4f));
            _hitMarkerLabel.text = "×";
            _hitMarkerLabel.style.position = Position.Absolute;
            _hitMarkerLabel.style.left = -12;
            _hitMarkerLabel.style.top = -20;
            _hitMarkerLabel.style.display = DisplayStyle.None;
            _hitMarkerLabel.pickingMode = PickingMode.Ignore;

            // 購入フェーズパネル
            _buyPanel = MakeCard(_hudLayer, "buy-panel", 26, 20);
            _buyPanel.style.position = Position.Absolute;
            _buyPanel.style.left = new Length(50, LengthUnit.Percent);
            _buyPanel.style.top = new Length(50, LengthUnit.Percent);
            _buyPanel.style.width = 720;
            _buyPanel.style.marginLeft = -360;
            _buyPanel.style.marginTop = -210;
            _buyPanel.style.backgroundColor = new Color(0.08f, 0.11f, 0.16f, 0.92f);

            _buyHeader = MakeLabel(_buyPanel, "buy-header", 28, new Color(1f, 0.9f, 0.55f));
            _buyHeader.style.marginBottom = 14;
            _buyPistolBtn = MakeButton(_buyPanel, "buy-pistol", "[1] P-09 ピストル", () => onBuyWeapon(WeaponId.Pistol));
            _buySmgBtn = MakeButton(_buyPanel, "buy-smg", "[2] M-24 SMG", () => onBuyWeapon(WeaponId.Smg));
            _buyRifleBtn = MakeButton(_buyPanel, "buy-rifle", "[3] R-47 ライフル", () => onBuyWeapon(WeaponId.Rifle));
            _readyBtn = MakeButton(_buyPanel, "buy-ready", "[Enter / Space] 準備完了（戦闘開始）", onFinishBuy);
            _readyBtn.style.backgroundColor = new Color(0.18f, 0.52f, 0.32f, 0.95f);
            _readyBtn.style.marginTop = 10;

            // ラウンド終了バナー
            _roundBanner = MakeCard(_hudLayer, "round-banner", 32, 18);
            _roundBanner.style.position = Position.Absolute;
            _roundBanner.style.top = 120;
            _roundBanner.style.left = new Length(50, LengthUnit.Percent);
            _roundBanner.style.width = 640;
            _roundBanner.style.marginLeft = -320;
            _roundBanner.style.alignItems = Align.Center;
            _roundBannerLabel = MakeLabel(_roundBanner, "round-banner-text", 34, new Color(1f, 0.94f, 0.7f));

            // 3. タイトル / 操作説明 / 一時停止 / 試合結果 オーバーレイ
            _overlay = MakeBox(_root, "overlay");
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0;
            _overlay.style.right = 0;
            _overlay.style.top = 0;
            _overlay.style.bottom = 0;
            _overlay.style.backgroundColor = new Color(0.05f, 0.08f, 0.12f, 0.84f);
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;

            var card = MakeCard(_overlay, "overlay-card", 36, 30);
            card.style.width = 860;
            card.style.alignItems = Align.Center;
            card.style.backgroundColor = new Color(0.09f, 0.13f, 0.19f, 0.96f);

            _overlayTitle = MakeLabel(card, "overlay-title", 48, new Color(0.96f, 0.98f, 1f));
            _overlayTitle.style.marginBottom = 8;
            _overlaySubtitle = MakeLabel(card, "overlay-subtitle", 22, new Color(0.68f, 0.84f, 0.98f));
            _overlaySubtitle.style.marginBottom = 18;
            _overlayBody = MakeLabel(card, "overlay-body", 21, new Color(0.88f, 0.91f, 0.95f));
            _overlayBody.style.whiteSpace = WhiteSpace.Normal;
            _overlayBody.style.marginBottom = 24;
            _overlayBody.style.unityTextAlign = TextAnchor.UpperLeft;

            _overlayButtons = MakeBox(card, "overlay-buttons");
            _overlayButtons.style.flexDirection = FlexDirection.Row;
            _overlayButtons.style.justifyContent = Justify.Center;
            _primaryActionBtn = MakeButton(_overlayButtons, "btn-primary", "開始 [Enter]", onStartOrResume);
            _primaryActionBtn.style.width = 280;
            _primaryActionBtn.style.marginRight = 16;
            _primaryActionBtn.style.backgroundColor = new Color(0.20f, 0.48f, 0.78f, 0.96f);
            _secondaryActionBtn = MakeButton(_overlayButtons, "btn-secondary", "操作説明 [H]", onSecondary);
            _secondaryActionBtn.style.width = 280;
        }

        public string OverlayHeadline => _overlayTitle.text;

        public string AmmoText => _ammoLabel.text;

        public string HpText => _hpLabel.text;

        public bool IsOverlayVisible => _overlay.style.display == DisplayStyle.Flex;

        public void TriggerHitMarker(bool headshot)
        {
            _hitMarkerTimer = 0.16f;
            _hitMarkerHeadshot = headshot;
        }

        public void TriggerDamageFlash()
        {
            _damageFlashTimer = 0.28f;
        }

        public void Render(TacticalFlow flow, float deltaSeconds)
        {
            if (_hitMarkerTimer > 0f) { _hitMarkerTimer = Mathf.Max(0f, _hitMarkerTimer - deltaSeconds); }
            if (_damageFlashTimer > 0f) { _damageFlashTimer = Mathf.Max(0f, _damageFlashTimer - deltaSeconds); }

            var flashAlpha = _damageFlashTimer > 0f ? Mathf.Clamp01(_damageFlashTimer / 0.28f) * 0.65f : 0f;
            var flashCol = new Color(0.95f, 0.12f, 0.12f, flashAlpha);
            _damageFlash.style.borderLeftColor = flashCol;
            _damageFlash.style.borderRightColor = flashCol;
            _damageFlash.style.borderTopColor = flashCol;
            _damageFlash.style.borderBottomColor = flashCol;

            var screen = flow.Screen;
            var view = flow.CurrentView;
            var match = flow.CurrentMatch;

            if (screen == ScreenState.Playing && view != null && match != null)
            {
                _overlay.style.display = DisplayStyle.None;
                _hudLayer.style.display = DisplayStyle.Flex;
                RenderPlayingHud(flow, view, match);
                return;
            }

            _hudLayer.style.display = screen == ScreenState.Paused ? DisplayStyle.Flex : DisplayStyle.None;
            _overlay.style.display = DisplayStyle.Flex;

            if (screen == ScreenState.Title)
            {
                _overlayTitle.text = TacticalTexts.GameTitle;
                _overlaySubtitle.text = TacticalTexts.GameSubtitle;
                _overlayBody.text =
                    "小アリーナで CPU 3 体と戦うラウンド制（BO3）タクティカル FPS。\n" +
                    "純粋な「視線 Raycast」と「弾道（反動・移動拡散）」の分離を体験できます。\n\n" +
                    "WASD: 移動 / Shift: 静粛歩行 / マウス: 視点 / 左クリック: 射撃 / R: リロード";
                _primaryActionBtn.text = "試合開始 [Enter]";
                _secondaryActionBtn.text = "操作説明 [H]";
                _secondaryActionBtn.style.display = DisplayStyle.Flex;
            }
            else if (screen == ScreenState.HowToPlay)
            {
                _overlayTitle.text = "操作説明・ルール";
                _overlaySubtitle.text = TacticalTexts.GameSubtitle;
                _overlayBody.text = TacticalTexts.HowToPlayBody;
                _primaryActionBtn.text = "試合開始 [Enter]";
                _secondaryActionBtn.text = "タイトルへ戻る [Esc]";
                _secondaryActionBtn.style.display = DisplayStyle.Flex;
            }
            else if (screen == ScreenState.Paused)
            {
                if (view != null && match != null) { RenderPlayingHud(flow, view, match); }
                _overlayTitle.text = "一時停止";
                _overlaySubtitle.text = $"Round {view?.RoundNumber ?? 1} — {TacticalTexts.PhaseLabel(view?.Phase ?? RoundPhase.Combat)}";
                _overlayBody.text = "Esc / P で再開できます。タイトルへ戻ると現在の試合は終了します。";
                _primaryActionBtn.text = "再開 [Esc]";
                _secondaryActionBtn.text = "タイトルへ戻る [T]";
                _secondaryActionBtn.style.display = DisplayStyle.Flex;
            }
            else if (screen == ScreenState.MatchEnd && match != null)
            {
                var won = match.PlayerWonMatch;
                _overlayTitle.text = won ? "MATCH VICTORY" : "MATCH DEFEAT";
                _overlaySubtitle.text = $"最終スコア  YOU {match.PlayerRoundsWon} - {match.EnemyRoundsWon} CPU（全 {match.RoundNumber} ラウンド）";
                var acc = match.TotalShotsFired > 0 ? (match.TotalShotsHit * 100 / match.TotalShotsFired) : 0;
                _overlayBody.text =
                    $"撃破数: {match.TotalKills}（ヘッドショット: {match.TotalHeadshots}）\n" +
                    $"射撃数: {match.TotalShotsFired} / 命中数: {match.TotalShotsHit}（命中率 {acc}%）\n" +
                    $"最終所持クレジット: ${match.Credits}";
                _primaryActionBtn.text = "もう一度遊ぶ [Enter]";
                _secondaryActionBtn.text = "タイトルへ戻る [T]";
                _secondaryActionBtn.style.display = DisplayStyle.Flex;
            }
        }

        private void RenderPlayingHud(TacticalFlow flow, PlayerView view, TacticalMatch match)
        {
            var secs = Mathf.CeilToInt(view.PhaseTicksRemaining / (float)flow.Config.TicksPerSecond);
            _scoreLabel.text = $"R{view.RoundNumber}  YOU {view.PlayerRoundsWon} - {view.EnemyRoundsWon} CPU";
            _timerLabel.text = $"{TacticalTexts.PhaseLabel(view.Phase)} {secs:D2}s";
            _enemiesLabel.text = $"敵残存: {view.AliveEnemyCount}/{ArenaMap.EnemyCount}";
            _creditsLabel.text = $"${view.Credits}";

            _hpLabel.text = $"HP {view.Hp,3} / {view.MaxHp}";
            _hpLabel.style.color = view.Hp <= 35 ? new Color(1f, 0.35f, 0.32f) : new Color(0.95f, 0.96f, 0.98f);

            _weaponLabel.text = TacticalTexts.WeaponName(view.ActiveWeapon);
            if (view.IsReloading)
            {
                var pct = 100 - (view.ReloadTicksRemaining * 100 / Math.Max(1, view.ReloadTotalTicks));
                _ammoLabel.text = $"RELOAD {pct}%";
            }
            else
            {
                var reserve = view.InfiniteReserve ? "∞" : view.ReserveAmmo.ToString();
                _ammoLabel.text = $"{view.AmmoInMagazine,2} / {reserve}";
            }

            var distMeters = view.AimSightHit.DistanceUnits * ArenaStageView.UnitsToMeters;
            var sightZone = view.AimSightHit.Zone switch
            {
                HitZone.Head => "HEAD",
                HitZone.Body => "BODY",
                HitZone.Obstacle => "COVER",
                _ => "---",
            };
            _sightLabel.text = $"視線Raycast: {sightZone} ({distMeters:F1}m) | 拡散角: {view.CurrentSpreadAngle}";
            _noticeLabel.text = flow.NoticeMessage;

            // 動的クロスヘア：拡散角に比例して 4 本線のギャップを開閉
            var gap = Mathf.Clamp(6f + (view.CurrentSpreadAngle * 0.045f), 6f, 52f);
            var chColor = view.AimSightHit.HitEnemy
                ? new Color(1f, 0.28f, 0.26f, 0.95f)
                : new Color(0.32f, 1f, 0.62f, 0.90f);

            SetCrossBar(_crosshairTop, -1.5f, -(gap + 14f), chColor);
            SetCrossBar(_crosshairBottom, -1.5f, gap, chColor);
            SetCrossBar(_crosshairLeft, -(gap + 14f), -1.5f, chColor);
            SetCrossBar(_crosshairRight, gap, -1.5f, chColor);

            if (_hitMarkerTimer > 0f)
            {
                _hitMarkerLabel.style.display = DisplayStyle.Flex;
                _hitMarkerLabel.style.color = _hitMarkerHeadshot ? new Color(1f, 0.25f, 0.22f) : new Color(1f, 0.95f, 0.45f);
            }
            else
            {
                _hitMarkerLabel.style.display = DisplayStyle.None;
            }

            // 購入フェーズパネル
            var isBuy = view.Phase == RoundPhase.BuyPhase;
            _buyPanel.style.display = isBuy ? DisplayStyle.Flex : DisplayStyle.None;
            if (isBuy)
            {
                var rules = match.Rules;
                _buyHeader.text = $"購入フェーズ（残り {secs} 秒）— 所持クレジット: ${view.Credits}";
                _buyPistolBtn.text = $"[1] {TacticalTexts.WeaponName(WeaponId.Pistol)} — {TacticalTexts.WeaponSummary(WeaponId.Pistol, rules.GetWeapon(WeaponId.Pistol))}";
                _buySmgBtn.text = $"[2] {TacticalTexts.WeaponName(WeaponId.Smg)} — {TacticalTexts.WeaponSummary(WeaponId.Smg, rules.GetWeapon(WeaponId.Smg))}";
                _buyRifleBtn.text = $"[3] {TacticalTexts.WeaponName(WeaponId.Rifle)} — {TacticalTexts.WeaponSummary(WeaponId.Rifle, rules.GetWeapon(WeaponId.Rifle))}";
            }

            // ラウンド終了バナー
            var isRoundEnd = view.Phase == RoundPhase.RoundEnd;
            _roundBanner.style.display = isRoundEnd ? DisplayStyle.Flex : DisplayStyle.None;
            if (isRoundEnd)
            {
                _roundBannerLabel.text = TacticalTexts.RoundOutcomeLabel(view.LastRoundOutcome);
            }
        }

        private static void SetCrossBar(VisualElement bar, float x, float y, Color color)
        {
            bar.style.left = x;
            bar.style.top = y;
            bar.style.backgroundColor = color;
        }

        private static VisualElement MakeCrossBar(VisualElement parent, string name, float width, float height)
        {
            var el = MakeBox(parent, name);
            el.style.position = Position.Absolute;
            el.style.width = width;
            el.style.height = height;
            el.pickingMode = PickingMode.Ignore;
            return el;
        }

        private static VisualElement MakeBox(VisualElement parent, string name)
        {
            var el = new VisualElement { name = name };
            parent.Add(el);
            return el;
        }

        private static VisualElement MakeCard(VisualElement parent, string name, float padX, float padY)
        {
            var el = MakeBox(parent, name);
            el.style.paddingLeft = padX;
            el.style.paddingRight = padX;
            el.style.paddingTop = padY;
            el.style.paddingBottom = padY;
            el.style.backgroundColor = new Color(0.06f, 0.09f, 0.13f, 0.78f);
            el.style.borderTopLeftRadius = 8;
            el.style.borderTopRightRadius = 8;
            el.style.borderBottomLeftRadius = 8;
            el.style.borderBottomRightRadius = 8;
            return el;
        }

        private static Label MakeLabel(VisualElement parent, string name, float fontSize, Color color)
        {
            var label = new Label { name = name };
            label.style.fontSize = fontSize;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(label);
            return label;
        }

        private static Button MakeButton(VisualElement parent, string name, string text, Action onClick)
        {
            var btn = new Button(onClick) { name = name, text = text };
            btn.style.fontSize = 22;
            btn.style.color = new Color(0.96f, 0.98f, 1f);
            btn.style.backgroundColor = new Color(0.16f, 0.24f, 0.34f, 0.95f);
            btn.style.paddingTop = 10;
            btn.style.paddingBottom = 10;
            btn.style.paddingLeft = 16;
            btn.style.paddingRight = 16;
            btn.style.marginBottom = 8;
            btn.style.borderTopLeftRadius = 6;
            btn.style.borderTopRightRadius = 6;
            btn.style.borderBottomLeftRadius = 6;
            btn.style.borderBottomRightRadius = 6;
            parent.Add(btn);
            return btn;
        }
    }
}
