#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（時間・建物の残り・ゴールド・戦績）、下の帯（レーン全体の帯・英雄の状態・Q/W/E の待ち時間・ボタン・出来事の欄）、
    /// 倒れている間の案内、強化の画面、タイトル・英雄選び・遊び方・一時停止・結果。
    /// ボタンは UI Toolkit のイベントを使わず、押した位置をパネルの座標で要素の <c>worldBound</c> と照合して読む（046）。
    /// </summary>
    public sealed class MobaHud
    {
        public const string Title = "双塔の小径";
        public const string Subtitle = "TWIN SPIRE LANE ― 1 本のレーンで、塔を越えて相手の基地を壊す";

        /// <summary>レーンの帯に描くミニオンの印の数（足りなければ描かない）。</summary>
        public const int StripMinions = 48;

        private const float StripLeft = 300f;
        private const float StripWidth = 1320f;

        private static readonly Color WindowBg = new(0.07f, 0.08f, 0.10f, 0.92f);
        private static readonly Color Border = new(0.70f, 0.74f, 0.86f, 1f);
        private static readonly Color Light = new(0.96f, 0.96f, 0.94f, 1f);
        private static readonly Color Muted = new(0.55f, 0.56f, 0.60f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.40f, 1f);
        private static readonly Color ButtonBg = new(0.20f, 0.22f, 0.30f, 1f);
        private static readonly Color ButtonOff = new(0.13f, 0.14f, 0.17f, 1f);

        private static readonly string[] _upgradeNames = { "攻撃", "体力", "速さ" };
        private static readonly string[] _keys = { "Q", "W", "E" };

        private readonly List<HudButton> _buttons = new();
        private readonly List<VisualElement> _blockers = new();
        private readonly StringBuilder _sb = new();
        private readonly VisualElement _top;
        private readonly Label _clock;
        private readonly Label _towers;
        private readonly Label _gold;
        private readonly Label _hint;
        private readonly VisualElement _bottom;
        private readonly VisualElement _strip;
        private readonly VisualElement _view;
        private readonly VisualElement[] _stripStructures = new VisualElement[MobaStage.StructureSlots];
        private readonly VisualElement[] _stripHeroes = new VisualElement[2];
        private readonly VisualElement[] _stripMinions = new VisualElement[StripMinions];
        private readonly Label _heroName;
        private readonly Label _heroStats;
        private readonly Label[] _skills = new Label[SkillBook.Slots];
        private readonly Label _shopButton;
        private readonly Label _log;
        private readonly Label _dead;
        private readonly VisualElement _shop;
        private readonly Label _shopGold;
        private readonly Label[] _shopRows = new Label[3];
        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[MobaFlow.TitleCount];
        private readonly VisualElement _select;
        private readonly Row[] _selectRows = new Row[MobaFlow.SelectCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[MobaFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultDetail;
        private readonly Row[] _resultRows = new Row[MobaFlow.ResultCount];
        private int _logChanges = -1;

        public MobaHud(VisualElement root, Font? font)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // 上の帯
            _top = Window("top");
            Place(_top, 8, 1912, 4, MobaLayout.TopBand - 4);
            _top.style.flexDirection = FlexDirection.Row;
            _top.style.alignItems = Align.Center;
            _top.style.justifyContent = Justify.SpaceBetween;
            _top.style.paddingTop = 0;
            _top.style.paddingBottom = 0;
            root.Add(_top);
            _blockers.Add(_top);
            _clock = Text("clock", 26, Light);
            _top.Add(_clock);
            _towers = Text("towers", 24, Light);
            _top.Add(_towers);
            _gold = Text("gold", 26, Accent);
            _top.Add(_gold);

            _hint = Text("hint", 28, Accent);
            _hint.style.position = Position.Absolute;
            _hint.style.left = 0;
            _hint.style.right = 0;
            _hint.style.top = MobaLayout.TopBand + 8;
            _hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            root.Add(_hint);

            // 下の帯
            var top = MobaLayout.ScreenHeight - MobaLayout.BottomBand;
            _bottom = Window("bottom");
            Place(_bottom, 8, 1912, top + 4, 1076);
            _bottom.style.paddingTop = 0;
            _bottom.style.paddingLeft = 0;
            _bottom.style.paddingRight = 0;
            root.Add(_bottom);
            _blockers.Add(_bottom);

            _strip = new VisualElement { name = "strip", pickingMode = PickingMode.Ignore };
            Place(_strip, StripLeft - 8, StripLeft - 8 + StripWidth, 6, 46);
            _strip.style.backgroundColor = new Color(0.20f, 0.28f, 0.18f, 1f);
            _bottom.Add(_strip);
            _view = new VisualElement { name = "strip-view", pickingMode = PickingMode.Ignore };
            _view.style.position = Position.Absolute;
            _view.style.top = 0;
            _view.style.bottom = 0;
            _view.style.borderLeftWidth = 2;
            _view.style.borderRightWidth = 2;
            _view.style.borderTopWidth = 2;
            _view.style.borderBottomWidth = 2;
            _view.style.borderLeftColor = Light;
            _view.style.borderRightColor = Light;
            _view.style.borderTopColor = Light;
            _view.style.borderBottomColor = Light;
            _strip.Add(_view);
            for (var i = 0; i < _stripMinions.Length; i++) { _stripMinions[i] = Marker(_strip, "strip-minion-" + i, 6, 6); }
            for (var i = 0; i < _stripStructures.Length; i++) { _stripStructures[i] = Marker(_strip, "strip-structure-" + i, i < 2 ? 18 : 12, i < 2 ? 18 : 12); }
            for (var i = 0; i < _stripHeroes.Length; i++)
            {
                _stripHeroes[i] = Marker(_strip, "strip-hero-" + i, 14, 14);
                _stripHeroes[i].style.borderTopLeftRadius = 7;
                _stripHeroes[i].style.borderTopRightRadius = 7;
                _stripHeroes[i].style.borderBottomLeftRadius = 7;
                _stripHeroes[i].style.borderBottomRightRadius = 7;
                _stripHeroes[i].style.borderTopWidth = 2;
                _stripHeroes[i].style.borderBottomWidth = 2;
                _stripHeroes[i].style.borderLeftWidth = 2;
                _stripHeroes[i].style.borderRightWidth = 2;
                _stripHeroes[i].style.borderTopColor = Light;
                _stripHeroes[i].style.borderBottomColor = Light;
                _stripHeroes[i].style.borderLeftColor = Light;
                _stripHeroes[i].style.borderRightColor = Light;
            }

            var heroBox = new VisualElement { name = "hero-box", pickingMode = PickingMode.Ignore };
            Place(heroBox, 12, 432, 56, 236);
            _bottom.Add(heroBox);
            _heroName = Text("hero-name", 28, Accent);
            heroBox.Add(_heroName);
            _heroStats = Text("hero-stats", 22, Light);
            _heroStats.style.whiteSpace = WhiteSpace.Normal;
            heroBox.Add(_heroStats);

            for (var i = 0; i < _skills.Length; i++)
            {
                var b = Text("skill-" + i, 22, Light);
                Place(b, 444 + (i * 200), 634 + (i * 200), 60, 230);
                b.style.backgroundColor = ButtonBg;
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.paddingLeft = 10;
                b.style.paddingTop = 6;
                Round(b, 8);
                _bottom.Add(b);
                _skills[i] = b;
            }

            _shopButton = Button(_bottom, "shop-button", "強化（B）", UiAction.Shop);
            Place(_shopButton, 1048, 1258, 60, 140);
            var pauseButton = Button(_bottom, "pause-button", "一時停止（Esc）", UiAction.Pause);
            Place(pauseButton, 1048, 1258, 150, 230);

            _log = Text("log", 21, Light);
            _log.style.whiteSpace = WhiteSpace.Normal;
            Place(_log, 1272, 1892, 58, 236);
            _bottom.Add(_log);

            _dead = Text("dead", 44, Light);
            _dead.style.position = Position.Absolute;
            _dead.style.left = 0;
            _dead.style.right = 0;
            _dead.style.top = 360;
            _dead.style.unityTextAlign = TextAnchor.MiddleCenter;
            _dead.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            root.Add(_dead);

            // 強化の画面
            _shop = Overlay("shop", 0.35f);
            root.Add(_shop);
            var shopBox = Window("shop-box");
            shopBox.style.width = 720;
            _shop.Add(shopBox);
            var shopTitle = Text("shop-title", 40, Accent);
            shopTitle.text = "強化（泉）";
            shopBox.Add(shopTitle);
            _shopGold = Text("shop-gold", 26, Light);
            _shopGold.style.marginBottom = 10;
            shopBox.Add(_shopGold);
            for (var i = 0; i < _shopRows.Length; i++)
            {
                _shopRows[i] = Button(shopBox, "shop-" + i, "", UiAction.Buy, i);
                _shopRows[i].style.width = 660;
                _shopRows[i].style.height = 56;
                _shopRows[i].style.fontSize = 26;
            }

            var close = Button(shopBox, "shop-close", "閉じる（B / Esc）", UiAction.Shop);
            close.style.width = 660;
            close.style.marginTop = 8;

            // タイトル
            _title = Overlay("title", 0.25f);
            root.Add(_title);
            var logo = Text("title-main", 104, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            logo.style.backgroundColor = WindowBg;
            logo.style.paddingLeft = 28;
            logo.style.paddingRight = 28;
            _title.Add(logo);
            var sub = Text("title-sub", 30, Light);
            sub.text = Subtitle;
            sub.style.backgroundColor = WindowBg;
            sub.style.paddingLeft = 16;
            sub.style.paddingRight = 16;
            sub.style.marginBottom = 28;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 520;
            _title.Add(menu);
            string[] titleItems = { "対戦を始める", "遊び方", "終了" };
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-" + i, 38);
                _titleRows[i].Set(titleItems[i], false);
                menu.Add(_titleRows[i].Root);
                _buttons.Add(new HudButton(_titleRows[i].Root, UiAction.Menu, i));
            }

            // 英雄選び
            _select = Overlay("select", 0.6f);
            root.Add(_select);
            var selectBox = Window("select-box");
            selectBox.style.width = 1100;
            _select.Add(selectBox);
            var selectTitle = Text("select-title", 44, Accent);
            selectTitle.text = "英雄を選ぶ（CPU はもう一方を使う）";
            selectBox.Add(selectTitle);
            string[] selectItems =
            {
                "剣士 ― 近接。突進斬り・構え（盾と回復）・断ち切り（気絶）",
                "術士 ― 遠隔。光弾・凍土（減速）・転移",
                "戻る",
            };
            for (var i = 0; i < _selectRows.Length; i++)
            {
                _selectRows[i] = new Row("select-" + i, 32);
                _selectRows[i].Set(selectItems[i], false);
                selectBox.Add(_selectRows[i].Root);
                _buttons.Add(new HudButton(_selectRows[i].Root, UiAction.Menu, i));
            }

            // 遊び方
            _howTo = Overlay("howto", 0.75f);
            root.Add(_howTo);
            var how = Window("howto-box");
            how.style.width = 1400;
            _howTo.Add(how);
            var howTitle = Text("howto-title", 40, Accent);
            howTitle.text = "遊び方";
            how.Add(howTitle);
            var howText = Text("howto-text", 25, Light);
            howText.style.whiteSpace = WhiteSpace.Normal;
            howText.text =
                "あなたは青（左）、相手の CPU は赤（右）。1 本のレーンの先にある相手の基地を壊せば勝ち、自分の基地を壊されたら負けです。\n\n" +
                "・右クリック：地面なら移動、敵（英雄・ミニオン・建物）なら追って攻撃。A を押してから左クリックで攻撃移動、S で止まる。\n" +
                "・Q / W / E：マウスの位置へスキル。使うと待ち時間があり、下の枠に残りの秒数が出ます。\n" +
                "・ミニオンは 30 秒ごとに両方の基地から出て、レーンを進みます。とどめを刺すとゴールドと経験値。\n" +
                "・塔は近くのミニオンを先に撃ちます。塔の近くで敵の英雄を攻撃すると、塔があなたを狙います。\n" +
                "・外塔 → 内塔 → 基地の順にしか壊せません（手前が残る間は無敵）。敵の塔を壊すと味方のミニオンが強くなります。\n" +
                "・倒されても泉（基地の後ろ）で復活します。泉で B を押すとゴールドで強化（攻撃・体力・速さ）を買えます。\n" +
                "・Esc：攻撃移動をやめる → 一時停止。15 分で決着しなければ、壊した塔の数で決めます。";
            how.Add(howText);
            var back = Text("howto-back", 26, Accent);
            back.text = "Enter / Esc / クリックで戻る";
            back.style.marginTop = 16;
            how.Add(back);
            _buttons.Add(new HudButton(how, UiAction.Menu, 0));

            // 一時停止
            _pause = Overlay("pause", 0.6f);
            root.Add(_pause);
            var pauseBox = Window("pause-box");
            pauseBox.style.width = 520;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 44, Accent);
            pauseTitle.text = "一時停止";
            pauseBox.Add(pauseTitle);
            string[] pauseItems = { "続ける", "タイトルへ" };
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-" + i, 36);
                _pauseRows[i].Set(pauseItems[i], false);
                pauseBox.Add(_pauseRows[i].Root);
                _buttons.Add(new HudButton(_pauseRows[i].Root, UiAction.Menu, i));
            }

            // 結果
            _result = Overlay("result", 0.6f);
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 820;
            _result.Add(resultBox);
            _outcome = Text("outcome", 64, Accent);
            _outcome.style.unityFontStyleAndWeight = FontStyle.Bold;
            resultBox.Add(_outcome);
            _resultDetail = Text("result-detail", 25, Light);
            _resultDetail.style.whiteSpace = WhiteSpace.Normal;
            _resultDetail.style.marginBottom = 16;
            resultBox.Add(_resultDetail);
            string[] resultItems = { "もう一度（新しい試合）", "タイトルへ" };
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-" + i, 36);
                _resultRows[i].Set(resultItems[i], false);
                resultBox.Add(_resultRows[i].Root);
                _buttons.Add(new HudButton(_resultRows[i].Root, UiAction.Menu, i));
            }
        }

        public VisualElement Root { get; }

        /// <summary>パネルの座標の点にある、見えているボタンの意図（無ければ null）。押した時点の画面の版を付ける。</summary>
        public Intent? HitTest(Vector2 panelPoint, MobaFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            for (var i = _buttons.Count - 1; i >= 0; i--)
            {
                var b = _buttons[i];
                if (!IsShown(b.Element) || !b.Element.worldBound.Contains(panelPoint)) { continue; }
                return Intent.Ui(b.Action, flow.Version, b.Index);
            }

            return null;
        }

        /// <summary>HUD の板・画面の上の点か（レーンのクリックにしない）。</summary>
        public bool Blocks(Vector2 panelPoint)
        {
            foreach (var e in _blockers)
            {
                if (IsShown(e) && e.worldBound.Contains(panelPoint)) { return true; }
            }

            return IsShown(_title) || IsShown(_select) || IsShown(_howTo) || IsShown(_pause) || IsShown(_result) || IsShown(_shop);
        }

        /// <summary>見えているボタンの中心（パネルの座標）。テストと撮影で押す場所を探す。</summary>
        public Vector2? ButtonCenter(string name)
        {
            var e = Root.Q(name);
            return e != null && IsShown(e) ? e.worldBound.center : (Vector2?)null;
        }

        public string TextOf(string name) => Root.Q<Label>(name)?.text ?? "";

        private static bool IsShown(VisualElement e)
        {
            for (var x = e; x != null; x = x.parent)
            {
                if (x.resolvedStyle.display == DisplayStyle.None || x.style.display == DisplayStyle.None) { return false; }
            }

            return true;
        }

        /// <summary>今の画面を描く。<paramref name="viewLeft"/>・<paramref name="viewRight"/> はカメラが見ているレーンの範囲（世界の x）。</summary>
        public void Render(MobaFlow flow, float viewLeft, float viewRight)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var match = flow.Match;
            var inMatch = match != null && screen is FlowScreen.Playing or FlowScreen.Paused or FlowScreen.Result;
            Show(_top, inMatch);
            Show(_bottom, inMatch);
            Show(_title, screen == FlowScreen.Title);
            Show(_select, screen == FlowScreen.HeroSelect);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_shop, screen == FlowScreen.Playing && flow.ShopOpen);
            for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Select(screen == FlowScreen.Title && flow.MenuCursor == i); }
            for (var i = 0; i < _selectRows.Length; i++) { _selectRows[i].Select(screen == FlowScreen.HeroSelect && flow.MenuCursor == i); }
            for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Select(screen == FlowScreen.Paused && flow.MenuCursor == i); }
            for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Select(screen == FlowScreen.Result && flow.MenuCursor == i); }
            var me = match?.Hero(MobaFlow.Human);
            Show(_dead, inMatch && screen == FlowScreen.Playing && me != null && me.Down);
            Show(_hint, inMatch && flow.AttackMoveArmed);
            if (!inMatch || me == null) { return; }
            var m = match!;
            SetText(_hint, "攻撃移動：行き先を左クリック（Esc でやめる）");
            SetText(_clock, $"時間 {Clock(m.Tick)} / {Clock(m.Rules.TimeLimitTicks)}");
            SetText(_towers, $"青 {Status(m, Team.Blue)}　｜　赤 {Status(m, Team.Red)}");
            SetText(_gold, $"ゴールド {me.Gold}　{me.Kills} / {me.Deaths} / {me.LastHits}");
            if (me.Down) { SetText(_dead, $"倒された ― 復活まで {Seconds(me.RespawnTick - m.Tick)} 秒"); }
            RenderHero(m, me);
            RenderSkills(m, me);
            RenderStrip(m, viewLeft, viewRight);
            if (flow.ShopOpen) { RenderShop(m, me); }
            if (_logChanges != flow.Changes)
            {
                _logChanges = flow.Changes;
                SetText(_log, string.Join("\n", flow.Log));
            }

            if (screen == FlowScreen.Result) { RenderResult(flow, m); }
        }

        private void RenderHero(Match m, Actor me)
        {
            SetText(_heroName, $"{HeroName(me.HeroKind)}　Lv {me.Level}");
            _sb.Clear();
            _sb.Append("体力 ").Append(me.Hp).Append(" / ").Append(me.MaxHp);
            var shield = me.ActiveShield(m.Tick);
            if (shield > 0) { _sb.Append("（盾 ").Append(shield).Append('）'); }
            _sb.Append('\n');
            if (me.Level < m.Rules.MaxLevel) { _sb.Append("経験値 ").Append(me.Xp).Append(" / ").Append(m.Rules.LevelXp(me.Level + 1)).Append('\n'); }
            else { _sb.Append("経験値 最大\n"); }
            _sb.Append("攻撃 ").Append(m.HeroDamage(me)).Append("　速さ ").Append(CellsPerSecond(m.SpeedOf(me)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            _sb.Append("強化 ");
            for (var k = 0; k < 3; k++) { _sb.Append(_upgradeNames[k]).Append(' ').Append(me.Tier((UpgradeKind)k)).Append(k < 2 ? "・" : ""); }
            SetText(_heroStats, _sb.ToString());
        }

        private void RenderSkills(Match m, Actor me)
        {
            for (var i = 0; i < _skills.Length; i++)
            {
                var s = m.Rules.Skill(me.HeroKind, i);
                var wait = me.SkillReady(i) - m.Tick;
                var ready = wait <= 0 && !me.Down && !me.Stunned(m.Tick);
                SetText(_skills[i], $"{_keys[i]}　{s.Name}\n{(wait > 0 ? $"あと {Seconds(wait)} 秒" : "使える")}\n{Describe(s)}");
                _skills[i].style.backgroundColor = ready ? ButtonBg : ButtonOff;
                _skills[i].style.color = ready ? Light : Muted;
            }

            var inFountain = !me.Down && m.InFountain(me);
            _shopButton.style.backgroundColor = inFountain ? ButtonBg : ButtonOff;
            _shopButton.style.color = inFountain ? Light : Muted;
        }

        private static string Describe(SkillDef s) => s.Targeting switch
        {
            Targeting.Self => "自分",
            Targeting.Point => $"位置（{s.Range / (Lane.Cell / 10) / 10f} マス）",
            Targeting.Direction => s.Speed > 0 ? "方向（弾）" : "方向（線）",
            _ => "単体",
        };

        private void RenderShop(Match m, Actor me)
        {
            SetText(_shopGold, $"ゴールド {me.Gold}");
            for (var k = 0; k < _shopRows.Length; k++)
            {
                var tier = me.Tier((UpgradeKind)k);
                var amount = k == 0 ? $"+{m.Rules.UpgradeAttack}" : k == 1 ? $"+{m.Rules.UpgradeHealth}" : $"+{CellsPerSecond(m.Rules.UpgradeSpeed).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture)} マス/秒";
                var label = tier >= m.Rules.UpgradeTiers
                    ? $"{k + 1}. {_upgradeNames[k]} {amount}　段 {tier}/{m.Rules.UpgradeTiers}　最大"
                    : $"{k + 1}. {_upgradeNames[k]} {amount}　段 {tier}/{m.Rules.UpgradeTiers}　{m.Rules.UpgradePrice(tier)} G";
                var ok = tier < m.Rules.UpgradeTiers && m.Rules.UpgradePrice(tier) <= me.Gold;
                SetText(_shopRows[k], label);
                _shopRows[k].style.color = ok ? Light : Muted;
                _shopRows[k].style.backgroundColor = ok ? ButtonBg : ButtonOff;
            }
        }

        private void RenderStrip(Match m, float viewLeft, float viewRight)
        {
            float X(int laneX) => laneX * StripWidth / Lane.Width;
            float Y(int laneY) => 40f * (1f - ((float)laneY / Lane.Height));
            for (var i = 0; i < _stripStructures.Length; i++)
            {
                var (t, k) = MobaStage.StructureSlot(i);
                var s = m.Structure(t, k);
                var e = _stripStructures[i];
                var size = i < 2 ? 18f : 12f;
                e.style.left = X(s.Position.X) - (size / 2f);
                e.style.top = Y(s.Position.Y) - (size / 2f);
                e.style.backgroundColor = s.Down ? new Color(0.3f, 0.3f, 0.3f, 1f) : MobaStage.TeamColors[(int)t];
            }

            for (var i = 0; i < _stripHeroes.Length; i++)
            {
                var h = m.Hero((Team)i);
                var e = _stripHeroes[i];
                Show(e, h != null && !h.Down);
                if (h == null) { continue; }
                e.style.left = X(h.Position.X) - 7f;
                e.style.top = Y(h.Position.Y) - 7f;
                e.style.backgroundColor = MobaStage.TeamColors[i];
            }

            var n = 0;
            var actors = m.Actors;
            for (var i = 0; i < actors.Count && n < _stripMinions.Length; i++)
            {
                var a = actors[i];
                if (!a.IsMinion || a.Down) { continue; }
                var e = _stripMinions[n++];
                Show(e, true);
                e.style.left = X(a.Position.X) - 3f;
                e.style.top = Y(a.Position.Y) - 3f;
                e.style.backgroundColor = Color.Lerp(MobaStage.TeamColors[(int)a.Team], Color.white, 0.3f);
            }

            for (var i = n; i < _stripMinions.Length; i++) { Show(_stripMinions[i], false); }
            _view.style.left = Mathf.Max(0f, viewLeft * StripWidth / MobaLayout.LaneWidth);
            _view.style.width = Mathf.Min(StripWidth, (viewRight - viewLeft) * StripWidth / MobaLayout.LaneWidth);
        }

        private void RenderResult(MobaFlow flow, Match m)
        {
            SetText(_outcome, flow.Outcome switch
            {
                Outcome.Win => "勝利！",
                Outcome.Loss => "敗北…",
                _ => "引き分け",
            });
            var me = m.Hero(MobaFlow.Human)!;
            var cpu = m.Hero(MobaFlow.Computer)!;
            var reason = m.EndReason == EndReason.TimeUp ? "（時間切れ：壊した塔の数と基地の残りで判定）" : "";
            SetText(
                _resultDetail,
                $"時間 {Clock(m.Tick)}{reason}\n" +
                $"英雄　あなた {HeroName(me.HeroKind)} Lv {me.Level}・相手 {HeroName(cpu.HeroKind)} Lv {cpu.Level}\n" +
                $"倒した / 倒された　あなた {me.Kills} / {me.Deaths}・相手 {cpu.Kills} / {cpu.Deaths}\n" +
                $"とどめ　あなた {me.LastHits}・相手 {cpu.LastHits}\n" +
                $"壊した塔　あなた {m.TowersDestroyedBy(MobaFlow.Human)}・相手 {m.TowersDestroyedBy(MobaFlow.Computer)}\n" +
                $"得たゴールド　あなた {me.GoldEarned}・相手 {cpu.GoldEarned}");
        }

        private static string Status(Match m, Team t)
        {
            var outer = m.Structure(t, ActorKind.OuterTower);
            var inner = m.Structure(t, ActorKind.InnerTower);
            var b = m.Base(t);
            return $"外塔 {(outer.Down ? "×" : outer.Hp.ToString())}・内塔 {(inner.Down ? "×" : inner.Hp.ToString())}・基地 {(b.Down ? "×" : b.Hp.ToString())}";
        }

        /// <summary>1 Tick の距離をマス/秒にする（表示だけ）。</summary>
        private static float CellsPerSecond(int perTick) => perTick * (float)Lane.TicksPerSecond / Lane.Cell;

        public static string HeroName(HeroKind k) => k == HeroKind.Blade ? "剣士" : "術士";

        public static string Clock(int ticks)
        {
            var s = ticks / Lane.TicksPerSecond;
            return $"{s / 60}:{s % 60:00}";
        }

        private static int Seconds(int ticks) => Math.Max(0, (ticks + Lane.TicksPerSecond - 1) / Lane.TicksPerSecond);

        private static void SetText(Label l, string text)
        {
            if (l.text != text) { l.text = text; }
        }

        // ---- 部品 ----

        private Label Button(VisualElement parent, string name, string text, UiAction action, int index = -1)
        {
            var b = Text(name, 24, Light);
            b.text = text;
            b.style.backgroundColor = ButtonBg;
            b.style.height = 46;
            b.style.marginBottom = 6;
            b.style.paddingLeft = 12;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            Round(b, 6);
            parent.Add(b);
            _buttons.Add(new HudButton(b, action, index));
            return b;
        }

        private static VisualElement Marker(VisualElement parent, string name, float w, float h)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.width = w;
            e.style.height = h;
            parent.Add(e);
            return e;
        }

        private static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r;
            e.style.borderBottomRightRadius = r;
        }

        private static VisualElement Overlay(string name, float dim)
        {
            var o = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Fill(o);
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            o.style.backgroundColor = new Color(0f, 0f, 0f, dim);
            return o;
        }

        private static void Place(VisualElement e, float left, float right, float top, float bottom)
        {
            e.style.position = Position.Absolute;
            e.style.left = left;
            e.style.width = right - left;
            e.style.top = top;
            e.style.height = bottom - top;
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
        }

        private static void Show(VisualElement e, bool visible)
        {
            var d = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) { e.style.display = d; }
        }

        private static Label Text(string name, int size, Color color)
        {
            var l = new Label { name = name, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.marginBottom = 0;
            l.style.marginTop = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        private static VisualElement Window(string name)
        {
            var w = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            w.style.backgroundColor = WindowBg;
            w.style.borderTopWidth = 2;
            w.style.borderBottomWidth = 2;
            w.style.borderLeftWidth = 2;
            w.style.borderRightWidth = 2;
            w.style.borderTopColor = Border;
            w.style.borderBottomColor = Border;
            w.style.borderLeftColor = Border;
            w.style.borderRightColor = Border;
            Round(w, 10);
            w.style.paddingLeft = 20;
            w.style.paddingRight = 20;
            w.style.paddingTop = 10;
            w.style.paddingBottom = 10;
            return w;
        }

        private readonly struct HudButton
        {
            public HudButton(VisualElement element, UiAction action, int index)
            {
                Element = element;
                Action = action;
                Index = index;
            }

            public VisualElement Element { get; }

            public UiAction Action { get; }

            public int Index { get; }
        }

        /// <summary>メニューの 1 行：選択の印と項目名の列を固定幅に分ける（032）。</summary>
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

            public void Set(string label, bool selected)
            {
                _label.text = label;
                Select(selected);
            }

            public void Select(bool selected)
            {
                var c = selected ? "▶" : "";
                if (_cursor.text != c) { _cursor.text = c; }
                _label.style.color = selected ? Accent : Light;
            }
        }
    }
}
