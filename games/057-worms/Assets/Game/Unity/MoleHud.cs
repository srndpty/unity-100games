#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：タイトル・遊び方・上の帯（両チームの残りと体力・ターンと残り時間・風）・
    /// 下の帯（武器・狙い・強さ・操作）・人物の頭の上の体力・一時停止・結果。要素は 1 度だけ組み、毎フレーム文字と表示の有無だけを変える（032）。
    /// </summary>
    public sealed class MoleHud
    {
        public const string Title = "モグラ砲兵隊";
        public const string Subtitle = "MOLE ARTILLERY ― 掘って撃って、最後まで残れ";

        public static readonly string[] TeamNames = { "あなた", "CPU" };
        public static readonly string[] WeaponNames = { "バズーカ", "手榴弾", "ショットガン", "ダイナマイト" };

        public static readonly Color[] TeamColors = { new(0.95f, 0.42f, 0.36f, 1f), new(0.40f, 0.62f, 0.98f, 1f) };

        private static readonly Color WindowBg = new(0.10f, 0.08f, 0.06f, 0.88f);
        private static readonly Color Border = new(0.92f, 0.76f, 0.45f, 1f);
        private static readonly Color Light = new(0.97f, 0.95f, 0.90f, 1f);
        private static readonly Color Muted = new(0.78f, 0.74f, 0.66f, 1f);
        private static readonly Color Accent = new(1f, 0.82f, 0.40f, 1f);

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[BattleFlow.TitleCount];
        private readonly VisualElement _howTo;
        private readonly VisualElement _top;
        private readonly Label[] _teams = new Label[2];
        private readonly Label _turn;
        private readonly Label _wind;
        private readonly VisualElement _bottom;
        private readonly Label[] _weapons = new Label[4];
        private readonly Label _aim;
        private readonly Label _hint;
        private readonly Label[] _hp = new Label[FieldLayout.WormSlots];
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[BattleFlow.PauseCount];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _detail;
        private readonly Row[] _resultRows = new Row[BattleFlow.ResultCount];

        public MoleHud(VisualElement root, Font? font)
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

            for (var i = 0; i < _hp.Length; i++)
            {
                _hp[i] = Text("hp-" + i, 24, Light);
                _hp[i].style.position = Position.Absolute;
                _hp[i].style.width = 60;
                _hp[i].style.unityTextAlign = TextAnchor.MiddleCenter;
                _hp[i].style.unityFontStyleAndWeight = FontStyle.Bold;
                root.Add(_hp[i]);
            }

            // 上の帯
            _top = Window("top");
            _top.style.position = Position.Absolute;
            _top.style.left = 20;
            _top.style.right = 20;
            _top.style.top = 14;
            _top.style.flexDirection = FlexDirection.Row;
            _top.style.justifyContent = Justify.SpaceBetween;
            _top.style.alignItems = Align.Center;
            root.Add(_top);
            _teams[0] = Text("team-0", 28, TeamColors[0]);
            _top.Add(_teams[0]);
            var center = new VisualElement { pickingMode = PickingMode.Ignore };
            center.style.alignItems = Align.Center;
            _turn = Text("turn", 30, Accent);
            center.Add(_turn);
            _wind = Text("wind", 24, Light);
            center.Add(_wind);
            _top.Add(center);
            _teams[1] = Text("team-1", 28, TeamColors[1]);
            _teams[1].style.unityTextAlign = TextAnchor.MiddleRight;
            _top.Add(_teams[1]);

            // 下の帯
            _bottom = Window("bottom");
            _bottom.style.position = Position.Absolute;
            _bottom.style.left = 20;
            _bottom.style.right = 20;
            _bottom.style.bottom = 14;
            root.Add(_bottom);
            var weaponRow = new VisualElement { pickingMode = PickingMode.Ignore };
            weaponRow.style.flexDirection = FlexDirection.Row;
            _bottom.Add(weaponRow);
            for (var i = 0; i < _weapons.Length; i++)
            {
                _weapons[i] = Text("weapon-" + i, 26, Muted);
                _weapons[i].style.marginRight = 36;
                weaponRow.Add(_weapons[i]);
            }

            _aim = Text("aim", 26, Light);
            weaponRow.Add(_aim);
            _hint = Text("hint", 22, Muted);
            _bottom.Add(_hint);

            // タイトル
            _title = new VisualElement { name = "title", pickingMode = PickingMode.Ignore };
            Fill(_title);
            _title.style.alignItems = Align.Center;
            _title.style.justifyContent = Justify.Center;
            root.Add(_title);
            var logo = Text("title-main", 110, Accent);
            logo.text = Title;
            logo.style.unityFontStyleAndWeight = FontStyle.Bold;
            logo.style.backgroundColor = WindowBg;
            logo.style.paddingLeft = 24;
            logo.style.paddingRight = 24;
            _title.Add(logo);
            var sub = Text("title-sub", 30, Light);
            sub.text = Subtitle;
            sub.style.marginBottom = 28;
            sub.style.backgroundColor = WindowBg;
            _title.Add(sub);
            var menu = Window("title-menu");
            menu.style.width = 560;
            _title.Add(menu);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 32);
                menu.Add(_titleRows[i].Root);
            }

            var titleHint = Text("title-hint", 22, Muted);
            titleHint.text = "↑↓：選ぶ ／ Enter・Space：決定";
            titleHint.style.marginTop = 14;
            titleHint.style.backgroundColor = WindowBg;
            _title.Add(titleHint);

            // 遊び方
            _howTo = Window("howto");
            _howTo.style.position = Position.Absolute;
            _howTo.style.left = 200;
            _howTo.style.right = 200;
            _howTo.style.top = 110;
            _howTo.style.backgroundColor = new Color(0.08f, 0.06f, 0.05f, 0.97f);
            root.Add(_howTo);
            var howTitle = Text("howto-title", 42, Accent);
            howTitle.text = "遊び方";
            howTitle.style.marginBottom = 12;
            _howTo.Add(howTitle);
            var how = Text("howto-body", 26, Light);
            how.style.whiteSpace = WhiteSpace.Normal;
            how.text =
                "赤のモグラ 3 匹（あなた）と青のモグラ 3 匹（CPU）が交代で撃ち合う。相手のチームを全員倒すか、水に落とせば勝ち。\n" +
                "・自分のターンは 30 秒。←→ で歩き、Enter で跳び、↑↓ で狙いの角度を変える。\n" +
                "・1〜4 か Tab で武器を選び、Space を押している長さで強さを溜めて、離すと撃つ。\n" +
                "・バズーカは風で流れる。手榴弾は跳ねて 3 秒で破裂。ショットガンはまっすぐ 2 発。ダイナマイトは足元に置いて 5 秒。\n" +
                "・撃った後の 3 秒は歩いて逃げられる。爆発は地面を削り、近いほど大きなダメージ。\n" +
                "・Backspace で撃たずにターンを終える。Esc で一時停止。\n\n" +
                "Enter / Space でタイトルへ";
            _howTo.Add(how);

            // 一時停止
            _pause = new VisualElement { name = "pause", pickingMode = PickingMode.Ignore };
            Fill(_pause);
            _pause.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _pause.style.alignItems = Align.Center;
            _pause.style.justifyContent = Justify.Center;
            root.Add(_pause);
            var pauseBox = Window("pause-menu");
            pauseBox.style.width = 520;
            _pause.Add(pauseBox);
            var pauseTitle = Text("pause-title", 40, Accent);
            pauseTitle.text = "一時停止";
            pauseTitle.style.marginBottom = 12;
            pauseBox.Add(pauseTitle);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 34);
                pauseBox.Add(_pauseRows[i].Root);
            }

            // 結果
            _result = new VisualElement { name = "result", pickingMode = PickingMode.Ignore };
            Fill(_result);
            _result.style.alignItems = Align.Center;
            _result.style.justifyContent = Justify.Center;
            root.Add(_result);
            var resultBox = Window("result-box");
            resultBox.style.width = 640;
            resultBox.style.alignItems = Align.Center;
            _result.Add(resultBox);
            _outcome = Text("outcome", 80, Accent);
            resultBox.Add(_outcome);
            _detail = Text("detail", 28, Light);
            _detail.style.unityTextAlign = TextAnchor.MiddleCenter;
            _detail.style.whiteSpace = WhiteSpace.Normal;
            _detail.style.marginBottom = 16;
            resultBox.Add(_detail);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 32);
                _resultRows[i].Root.style.width = 480;
                resultBox.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public static string Seconds(int ticks) => ((ticks + FlowSettings.TickRate - 1) / FlowSettings.TickRate).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static string WindText(int wind)
        {
            if (wind == 0) { return "風 なし"; }
            var arrows = new string(wind > 0 ? '→' : '←', Math.Min(5, (Math.Abs(wind) + 1) / 2));
            return $"風 {arrows} {Math.Abs(wind)}";
        }

        public void Render(BattleFlow flow, Camera camera)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var screen = flow.Screen;
            var battle = flow.Battle;
            var inMatch = battle != null && screen is FlowScreen.Playing or FlowScreen.Paused;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_top, inMatch);
            Show(_bottom, inMatch);

            if (screen == FlowScreen.Title)
            {
                _titleRows[BattleFlow.TitleStart].Set("対戦を始める", flow.MenuCursor == BattleFlow.TitleStart);
                _titleRows[BattleFlow.TitleHowTo].Set("遊び方", flow.MenuCursor == BattleFlow.TitleHowTo);
                _titleRows[BattleFlow.TitleQuit].Set("終了", flow.MenuCursor == BattleFlow.TitleQuit);
            }

            if (screen == FlowScreen.Paused)
            {
                _pauseRows[BattleFlow.PauseResume].Set("再開", flow.MenuCursor == BattleFlow.PauseResume);
                _pauseRows[BattleFlow.PauseTitle].Set("タイトルへ", flow.MenuCursor == BattleFlow.PauseTitle);
            }

            if (inMatch) { RenderBars(flow, battle!); }
            RenderHp(inMatch ? battle : null, camera);
            if (screen == FlowScreen.Result && battle != null) { RenderResult(flow, battle); }
        }

        private void RenderBars(BattleFlow flow, Battle battle)
        {
            for (var t = 0; t < 2; t++)
            {
                var marks = "";
                foreach (var w in battle.World.Worms)
                {
                    if (w.Team == t) { marks += battle.IsEliminated(w.Id) ? "○" : "●"; }
                }

                _teams[t].text = t == 0 ? $"{TeamNames[t]} {marks}  体力 {battle.TotalHp(t)}" : $"体力 {battle.TotalHp(t)}  {marks} {TeamNames[t]}";
            }

            var who = battle.ActiveTeam == BattleFlow.HumanTeam ? "あなた" : "CPU";
            _turn.text = battle.IsOver ? "決着！"
                : battle.Phase == TurnPhase.Aiming ? $"ターン {battle.Turn}　{who}の番　残り {Seconds(battle.PhaseTicks)} 秒" + (battle.ActiveTeam == BattleFlow.CpuTeam && flow.Cpu?.Planner is { Done: false } ? "（考え中…）" : "")
                : battle.Phase == TurnPhase.Retreat ? $"ターン {battle.Turn}　退避 {Seconds(battle.PhaseTicks)} 秒"
                : $"ターン {battle.Turn}　様子を見ています…";
            _turn.style.color = battle.ActiveTeam == BattleFlow.HumanTeam ? TeamColors[0] : TeamColors[1];
            _wind.text = WindText(battle.Wind);

            for (var i = 0; i < _weapons.Length; i++)
            {
                var selected = (int)battle.Weapon == i;
                _weapons[i].text = $"{i + 1} {WeaponNames[i]}" + (i == (int)Weapon.Shotgun && selected && battle.ShotsFired > 0 ? $"（残り {battle.ShotsLeft}）" : "");
                _weapons[i].style.color = selected ? Accent : Muted;
            }

            _aim.text = $"角度 {battle.Aim}°" + (flow.IsCharging ? $"　強さ {flow.ChargePower}" : "");
            _hint.text = flow.IsHumanTurn
                ? "←→：歩く ／ Enter：跳ぶ ／ ↑↓：狙う ／ 1〜4・Tab：武器 ／ Space：溜めて撃つ ／ Backspace：パス ／ Esc：一時停止"
                : "CPU の番です。Esc：一時停止";
        }

        private void RenderHp(Battle? battle, Camera camera)
        {
            var panel = Root.panel;
            for (var i = 0; i < _hp.Length; i++)
            {
                var show = battle != null && panel != null && i < battle.World.Worms.Count && !battle.World.Worms[i].Gone;
                Show(_hp[i], show);
                if (!show) { continue; }
                var w = battle!.World.Worms[i];
                _hp[i].text = w.Hp.ToString(System.Globalization.CultureInfo.InvariantCulture);
                _hp[i].style.color = TeamColors[w.Team];
                var p = RuntimePanelUtils.CameraTransformWorldToPanel(panel!, FieldLayout.World(w.X, w.Y) + new Vector3(0f, 13f, 0f), camera);
                _hp[i].style.left = p.x - 30;
                _hp[i].style.top = p.y - 16;
            }
        }

        private void RenderResult(BattleFlow flow, Battle battle)
        {
            _outcome.text = flow.Outcome switch
            {
                Outcome.Win => "勝利！",
                Outcome.Loss => "敗北",
                _ => "引き分け",
            };
            var reason = battle.Remaining(0) == 0 || battle.Remaining(1) == 0 ? "全滅で決着" : $"{battle.Turn} ターンの上限で、残りの体力の合計で決着";
            _detail.text = $"{reason}\nあなた：残り {battle.Remaining(0)} 匹・体力 {battle.TotalHp(0)}\nCPU：残り {battle.Remaining(1)} 匹・体力 {battle.TotalHp(1)}";
            _resultRows[BattleFlow.ResultAgain].Set("もう一度（新しい地形）", flow.MenuCursor == BattleFlow.ResultAgain);
            _resultRows[BattleFlow.ResultTitle].Set("タイトルへ", flow.MenuCursor == BattleFlow.ResultTitle);
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0;
            e.style.right = 0;
            e.style.top = 0;
            e.style.bottom = 0;
        }

        private static void Show(VisualElement e, bool visible) => e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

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
            w.style.borderTopLeftRadius = 10;
            w.style.borderTopRightRadius = 10;
            w.style.borderBottomLeftRadius = 10;
            w.style.borderBottomRightRadius = 10;
            w.style.paddingLeft = 22;
            w.style.paddingRight = 22;
            w.style.paddingTop = 10;
            w.style.paddingBottom = 10;
            return w;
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
                _cursor.text = selected ? "▶" : "";
                _label.style.color = selected ? Accent : Light;
            }
        }
    }
}
