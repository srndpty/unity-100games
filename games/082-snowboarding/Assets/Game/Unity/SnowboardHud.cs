#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// PanelRenderer 上に描画するスノーボードの HUD。
    /// 速度・タイム・進行度・確定スコア・空中保留スコア＆トリックコンボ・着地姿勢インジケーター・各オーバーレイを表示する。
    /// </summary>
    public sealed class SnowboardHud
    {
        private readonly VisualElement _hudLayer;
        private readonly Label _scoreLabel;
        private readonly Label _speedLabel;
        private readonly Label _timeLabel;
        private readonly Label _progressLabel;
        private readonly VisualElement _progressFill;

        private readonly VisualElement _trickBox;
        private readonly Label _trickNameLabel;
        private readonly Label _pendingScoreLabel;
        private readonly Label _landingStatusLabel;

        private readonly Label _bannerLabel;
        private readonly Label _controlsHintLabel;

        private readonly VisualElement _overlay;
        private readonly Label _overlayTitle;
        private readonly Label _overlaySubtitle;
        private readonly Label _overlayBody;
        private readonly Button _primaryBtn;
        private readonly Button _secondaryBtn;

        private string _bannerText = string.Empty;
        private Color _bannerColor = Color.white;
        private int _bannerTicksRemaining;
        private int _lastMatchId = -1;
        private AppScreen _lastScreen = (AppScreen)(-1);

        public SnowboardHud(
            VisualElement root,
            Font? font,
            Action onPrimary,
            Action onSecondary)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            root.Clear();
            if (font != null)
            {
                root.style.unityFont = font;
            }

            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            root.pickingMode = PickingMode.Ignore;

            // プレイ中 HUD レイヤー
            _hudLayer = new VisualElement { name = "hud-layer", pickingMode = PickingMode.Ignore };
            _hudLayer.style.position = Position.Absolute;
            _hudLayer.style.left = 0;
            _hudLayer.style.right = 0;
            _hudLayer.style.top = 0;
            _hudLayer.style.bottom = 0;
            root.Add(_hudLayer);

            // 左上：スコア・進行度
            var topLeft = MakePanel(_hudLayer, 28, 24, 340, 128);
            _scoreLabel = MakeLabel(topLeft, "SCORE 0", 34, Color.white, true);
            _progressLabel = MakeLabel(topLeft, "COURSE 0%", 18, new Color(0.82f, 0.92f, 1f), false);
            _progressLabel.style.marginTop = 8;

            var progressBg = new VisualElement { pickingMode = PickingMode.Ignore };
            progressBg.style.height = 12;
            progressBg.style.marginTop = 6;
            progressBg.style.backgroundColor = new Color(1f, 1f, 1f, 0.18f);
            progressBg.style.borderTopLeftRadius = 6;
            progressBg.style.borderTopRightRadius = 6;
            progressBg.style.borderBottomLeftRadius = 6;
            progressBg.style.borderBottomRightRadius = 6;
            topLeft.Add(progressBg);

            _progressFill = new VisualElement { pickingMode = PickingMode.Ignore };
            _progressFill.style.height = Length.Percent(100);
            _progressFill.style.width = Length.Percent(0);
            _progressFill.style.backgroundColor = new Color(0.24f, 0.80f, 1f, 1f);
            _progressFill.style.borderTopLeftRadius = 6;
            _progressFill.style.borderTopRightRadius = 6;
            _progressFill.style.borderBottomLeftRadius = 6;
            _progressFill.style.borderBottomRightRadius = 6;
            progressBg.Add(_progressFill);

            // 右上：速度・残り時間
            var topRight = MakePanel(_hudLayer, null, 24, 290, 112);
            topRight.style.right = 28;
            _speedLabel = MakeLabel(topRight, "0 km/h", 34, new Color(0.95f, 0.98f, 1f), true);
            _speedLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            _timeLabel = MakeLabel(topRight, "TIME 01:30.0", 22, new Color(0.85f, 0.92f, 1f), false);
            _timeLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            _timeLabel.style.marginTop = 6;

            // 中央上：空中トリック保留ボックス
            _trickBox = new VisualElement { name = "trick-box", pickingMode = PickingMode.Ignore };
            _trickBox.style.position = Position.Absolute;
            _trickBox.style.top = 28;
            _trickBox.style.left = Length.Percent(50);
            _trickBox.style.translate = new Translate(Length.Percent(-50), 0);
            _trickBox.style.minWidth = 360;
            _trickBox.style.paddingLeft = 22;
            _trickBox.style.paddingRight = 22;
            _trickBox.style.paddingTop = 12;
            _trickBox.style.paddingBottom = 12;
            _trickBox.style.backgroundColor = new Color(0.06f, 0.14f, 0.24f, 0.86f);
            _trickBox.style.borderTopWidth = 2;
            _trickBox.style.borderBottomWidth = 2;
            _trickBox.style.borderLeftWidth = 2;
            _trickBox.style.borderRightWidth = 2;
            _trickBox.style.borderTopColor = new Color(0.32f, 0.84f, 1f, 0.9f);
            _trickBox.style.borderBottomColor = new Color(0.32f, 0.84f, 1f, 0.9f);
            _trickBox.style.borderLeftColor = new Color(0.32f, 0.84f, 1f, 0.9f);
            _trickBox.style.borderRightColor = new Color(0.32f, 0.84f, 1f, 0.9f);
            _trickBox.style.borderTopLeftRadius = 10;
            _trickBox.style.borderTopRightRadius = 10;
            _trickBox.style.borderBottomLeftRadius = 10;
            _trickBox.style.borderBottomRightRadius = 10;
            _hudLayer.Add(_trickBox);

            _trickNameLabel = MakeLabel(_trickBox, string.Empty, 24, new Color(1f, 0.88f, 0.30f), true);
            _trickNameLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _pendingScoreLabel = MakeLabel(_trickBox, string.Empty, 32, Color.white, true);
            _pendingScoreLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _landingStatusLabel = MakeLabel(_trickBox, string.Empty, 18, new Color(0.45f, 1f, 0.62f), true);
            _landingStatusLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _landingStatusLabel.style.marginTop = 4;

            // 中央バナー（着地成功 / WIPEOUT / GATE）
            _bannerLabel = new Label { name = "event-banner", pickingMode = PickingMode.Ignore };
            _bannerLabel.style.position = Position.Absolute;
            _bannerLabel.style.top = 185;
            _bannerLabel.style.left = Length.Percent(50);
            _bannerLabel.style.translate = new Translate(Length.Percent(-50), 0);
            _bannerLabel.style.fontSize = 36;
            _bannerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _bannerLabel.style.color = Color.white;
            _bannerLabel.style.textShadow = new TextShadow { offset = new Vector2(2, 2), blurRadius = 4, color = new Color(0, 0, 0, 0.85f) };
            _hudLayer.Add(_bannerLabel);

            // 画面下部の操作ヒントバー
            var hintBar = new VisualElement { pickingMode = PickingMode.Ignore };
            hintBar.style.position = Position.Absolute;
            hintBar.style.left = 0;
            hintBar.style.right = 0;
            hintBar.style.bottom = 14;
            hintBar.style.alignItems = Align.Center;
            _hudLayer.Add(hintBar);

            _controlsHintLabel = new Label(SnowboardTexts.ControlsHint) { pickingMode = PickingMode.Ignore };
            _controlsHintLabel.style.fontSize = 18;
            _controlsHintLabel.style.color = new Color(0.92f, 0.96f, 1f, 0.95f);
            _controlsHintLabel.style.backgroundColor = new Color(0.05f, 0.09f, 0.16f, 0.72f);
            _controlsHintLabel.style.paddingLeft = 18;
            _controlsHintLabel.style.paddingRight = 18;
            _controlsHintLabel.style.paddingTop = 6;
            _controlsHintLabel.style.paddingBottom = 6;
            _controlsHintLabel.style.borderTopLeftRadius = 8;
            _controlsHintLabel.style.borderTopRightRadius = 8;
            _controlsHintLabel.style.borderBottomLeftRadius = 8;
            _controlsHintLabel.style.borderBottomRightRadius = 8;
            hintBar.Add(_controlsHintLabel);

            // タイトル / 一時停止 / 結果 オーバーレイ
            _overlay = new VisualElement { name = "overlay" };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0;
            _overlay.style.right = 0;
            _overlay.style.top = 0;
            _overlay.style.bottom = 0;
            _overlay.style.backgroundColor = new Color(0.04f, 0.08f, 0.15f, 0.76f);
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            root.Add(_overlay);

            var card = new VisualElement { name = "overlay-card" };
            card.style.width = 760;
            card.style.paddingLeft = 40;
            card.style.paddingRight = 40;
            card.style.paddingTop = 34;
            card.style.paddingBottom = 34;
            card.style.backgroundColor = new Color(0.07f, 0.13f, 0.22f, 0.95f);
            card.style.borderTopWidth = 2;
            card.style.borderBottomWidth = 2;
            card.style.borderLeftWidth = 2;
            card.style.borderRightWidth = 2;
            card.style.borderTopColor = new Color(0.35f, 0.80f, 1f, 0.85f);
            card.style.borderBottomColor = new Color(0.35f, 0.80f, 1f, 0.85f);
            card.style.borderLeftColor = new Color(0.35f, 0.80f, 1f, 0.85f);
            card.style.borderRightColor = new Color(0.35f, 0.80f, 1f, 0.85f);
            card.style.borderTopLeftRadius = 14;
            card.style.borderTopRightRadius = 14;
            card.style.borderBottomLeftRadius = 14;
            card.style.borderBottomRightRadius = 14;
            card.style.alignItems = Align.Center;
            _overlay.Add(card);

            _overlayTitle = MakeLabel(card, SnowboardTexts.GameTitle, 52, Color.white, true);
            _overlayTitle.style.unityTextAlign = TextAnchor.MiddleCenter;

            _overlaySubtitle = MakeLabel(card, string.Empty, 24, new Color(0.55f, 0.88f, 1f), true);
            _overlaySubtitle.style.unityTextAlign = TextAnchor.MiddleCenter;
            _overlaySubtitle.style.marginTop = 8;

            _overlayBody = MakeLabel(card, string.Empty, 21, new Color(0.90f, 0.94f, 1f), false);
            _overlayBody.style.unityTextAlign = TextAnchor.MiddleCenter;
            _overlayBody.style.whiteSpace = WhiteSpace.Normal;
            _overlayBody.style.marginTop = 20;

            var btnRow = new VisualElement();
            btnRow.style.flexDirection = FlexDirection.Row;
            btnRow.style.marginTop = 28;
            card.Add(btnRow);

            _primaryBtn = MakeButton("START", new Color(0.18f, 0.62f, 0.95f), onPrimary);
            _secondaryBtn = MakeButton("TITLE", new Color(0.26f, 0.34f, 0.44f), onSecondary);
            _secondaryBtn.style.marginLeft = 18;
            btnRow.Add(_primaryBtn);
            btnRow.Add(_secondaryBtn);
        }

        public string OverlayTitleText => _overlayTitle.text;

        public string ScoreText => _scoreLabel.text;

        public string PendingScoreText => _pendingScoreLabel.text;

        public string BannerText => _bannerLabel.text;

        public bool IsOverlayVisible => _overlay.style.display == DisplayStyle.Flex;

        public void ConsumeEvents(IReadOnlyList<RunEvent> events, int ticksElapsed)
        {
            if (_bannerTicksRemaining > 0 && ticksElapsed > 0)
            {
                _bannerTicksRemaining = Math.Max(0, _bannerTicksRemaining - ticksElapsed);
                if (_bannerTicksRemaining == 0)
                {
                    _bannerText = string.Empty;
                }
            }

            for (var i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                switch (ev.Kind)
                {
                    case RunEventKind.LandedClean when ev.Value > 0:
                        SetBanner($"CLEAN LANDING! +{ev.Value}", new Color(0.35f, 1f, 0.55f), 75);
                        break;
                    case RunEventKind.LandedCrash:
                        var lostPart = ev.Value > 0 ? $" (-{ev.Value} LOST)" : string.Empty;
                        SetBanner(SnowboardTexts.FormatFailureReason(ev.FailureReason) + lostPart, new Color(1f, 0.32f, 0.28f), 90);
                        break;
                    case RunEventKind.ObstacleCrash:
                        SetBanner(SnowboardTexts.FormatFailureReason(ev.FailureReason), new Color(1f, 0.32f, 0.28f), 90);
                        break;
                    case RunEventKind.GatePassed:
                        SetBanner($"GATE +{ev.Value}", new Color(0.40f, 0.92f, 1f), 50);
                        break;
                    case RunEventKind.TrickRejectedGrounded:
                        SetBanner("AIRBORNE ONLY!", new Color(1f, 0.72f, 0.28f), 35);
                        break;
                    default:
                        break;
                }
            }
        }

        public void Sync(SnowboardFlow flow)
        {
            var run = flow.Run;
            if (flow.MatchId != _lastMatchId || flow.Screen == AppScreen.Title)
            {
                _bannerText = string.Empty;
                _bannerTicksRemaining = 0;
            }

            // プレイ中 HUD の数値更新
            _scoreLabel.text = $"SCORE {run.TotalScore:N0}";
            var progressPct = run.ProgressPermille / 10;
            _progressLabel.text = $"COURSE {progressPct}%  |  GATES {run.PassedGateCount}/{run.Rules.Gates.Count}";
            _progressFill.style.width = Length.Percent(progressPct);

            _speedLabel.text = $"{run.SpeedKmh} km/h";
            _timeLabel.text = $"TIME {SnowboardTexts.FormatTime(run.RemainingTicks)}";

            // 空中トリックボックス
            if (flow.Screen == AppScreen.Playing && run.State == RiderState.Airborne)
            {
                _trickBox.style.display = DisplayStyle.Flex;
                var activeName = run.Trick.ActiveGrab != TrickKind.None
                    ? SnowboardTexts.FormatTrickName(run.Trick.ActiveGrab)
                    : run.Trick.LastTrickKind != TrickKind.None
                        ? SnowboardTexts.FormatTrickName(run.Trick.LastTrickKind)
                        : "AIRBORNE";
                var comboStr = run.Trick.TrickCountInAir > 1
                    ? $"  x{run.Trick.ComboMultiplierPercent / 100f:0.0}"
                    : string.Empty;
                _trickNameLabel.text = activeName + comboStr;
                _pendingScoreLabel.text = run.Trick.PendingScore > 0 ? $"+{run.Trick.PendingScore:N0}" : "TRICK READY";

                var failure = run.Trick.EvaluateLandingFailure(run.Rules);
                if (failure == LandingFailureReason.None)
                {
                    _landingStatusLabel.text = "LANDING: SAFE";
                    _landingStatusLabel.style.color = new Color(0.40f, 1f, 0.58f);
                }
                else
                {
                    _landingStatusLabel.text = $"DANGER: {SnowboardTexts.FormatFailureReason(failure)}";
                    _landingStatusLabel.style.color = new Color(1f, 0.36f, 0.30f);
                }
            }
            else
            {
                _trickBox.style.display = DisplayStyle.None;
            }

            _bannerLabel.text = _bannerText;
            _bannerLabel.style.color = _bannerColor;
            _bannerLabel.style.display = string.IsNullOrEmpty(_bannerText) ? DisplayStyle.None : DisplayStyle.Flex;

            // 画面種別または試合識別が変わったときオーバーレイを更新
            if (flow.Screen != _lastScreen || flow.MatchId != _lastMatchId)
            {
                _lastScreen = flow.Screen;
                _lastMatchId = flow.MatchId;
                UpdateOverlay(flow);
            }
        }

        private void UpdateOverlay(SnowboardFlow flow)
        {
            var run = flow.Run;
            switch (flow.Screen)
            {
                case AppScreen.Title:
                    _hudLayer.style.display = DisplayStyle.None;
                    _overlay.style.display = DisplayStyle.Flex;
                    _overlayTitle.text = SnowboardTexts.GameTitle;
                    _overlaySubtitle.text = "082 SNOWBOARDING — 4 TRICKS & SLOPE CARVING";
                    _overlayBody.text =
                        "斜面を滑走し、キッカーから 4 種のトリックを決めて 480m のコースを完走しよう！\n\n"
                        + "A / D：カービング（空中は Spin 360）　　W / S：前傾加速 / ブレーキ\n"
                        + "Space：ジャンプ　　J：Indy Grab　　K：Method Grab　　L：Backflip\n"
                        + "※着地失敗すると空中の保留得点はすべて消滅します。";
                    _primaryBtn.text = "START (Enter / Space)";
                    _secondaryBtn.style.display = DisplayStyle.None;
                    break;

                case AppScreen.Playing:
                    _hudLayer.style.display = DisplayStyle.Flex;
                    _overlay.style.display = DisplayStyle.None;
                    break;

                case AppScreen.Paused:
                    _hudLayer.style.display = DisplayStyle.Flex;
                    _overlay.style.display = DisplayStyle.Flex;
                    _overlayTitle.text = "PAUSED";
                    _overlaySubtitle.text = "一時停止中";
                    _overlayBody.text = SnowboardTexts.ControlsHint;
                    _primaryBtn.text = "RESUME (Esc)";
                    _secondaryBtn.text = "TITLE";
                    _secondaryBtn.style.display = DisplayStyle.Flex;
                    break;

                case AppScreen.Finished:
                    _hudLayer.style.display = DisplayStyle.Flex;
                    _overlay.style.display = DisplayStyle.Flex;
                    _overlayTitle.text = SnowboardTexts.FormatOutcomeTitle(run.Outcome);
                    _overlaySubtitle.text = run.Outcome == RunOutcome.Completed
                        ? $"RATING {SnowboardTexts.FormatStars(run.StarRating)}   |   TOTAL {run.TotalScore:N0}"
                        : "制限時間内にゴールへ到達できませんでした";
                    _overlayBody.text =
                        $"TIME：{SnowboardTexts.FormatTime(run.ElapsedTicks)}　　"
                        + $"TRICKS：{run.LandedTrickCount} 回（{run.TrickScoreTotal:N0} pts）\n"
                        + $"GATES：{run.PassedGateCount}/{run.Rules.Gates.Count}（+{run.GateScoreTotal:N0}）　　"
                        + $"TIME BONUS：+{run.TimeBonusScore:N0}　　"
                        + $"CRASHES：{run.CrashCount}";
                    _primaryBtn.text = "RETRY (Enter / Space)";
                    _secondaryBtn.text = "TITLE";
                    _secondaryBtn.style.display = DisplayStyle.Flex;
                    break;
            }
        }

        private void SetBanner(string text, Color color, int durationTicks)
        {
            _bannerText = text;
            _bannerColor = color;
            _bannerTicksRemaining = durationTicks;
        }

        private static VisualElement MakePanel(VisualElement parent, float? left, float top, float width, float height)
        {
            var panel = new VisualElement { pickingMode = PickingMode.Ignore };
            panel.style.position = Position.Absolute;
            if (left.HasValue)
            {
                panel.style.left = left.Value;
            }

            panel.style.top = top;
            panel.style.width = width;
            panel.style.minHeight = height;
            panel.style.paddingLeft = 18;
            panel.style.paddingRight = 18;
            panel.style.paddingTop = 12;
            panel.style.paddingBottom = 12;
            panel.style.backgroundColor = new Color(0.05f, 0.10f, 0.18f, 0.78f);
            panel.style.borderTopLeftRadius = 10;
            panel.style.borderTopRightRadius = 10;
            panel.style.borderBottomLeftRadius = 10;
            panel.style.borderBottomRightRadius = 10;
            parent.Add(panel);
            return panel;
        }

        private static Label MakeLabel(VisualElement parent, string text, int fontSize, Color color, bool bold)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = fontSize;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            parent.Add(label);
            return label;
        }

        private static Button MakeButton(string text, Color bgColor, Action onClick)
        {
            var btn = new Button(onClick) { text = text };
            btn.style.fontSize = 22;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.color = Color.white;
            btn.style.backgroundColor = bgColor;
            btn.style.paddingLeft = 28;
            btn.style.paddingRight = 28;
            btn.style.paddingTop = 12;
            btn.style.paddingBottom = 12;
            btn.style.borderTopLeftRadius = 8;
            btn.style.borderTopRightRadius = 8;
            btn.style.borderBottomLeftRadius = 8;
            btn.style.borderBottomRightRadius = 8;
            return btn;
        }
    }
}
