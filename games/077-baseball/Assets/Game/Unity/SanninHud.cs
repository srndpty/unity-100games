#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>知らせの色合い。</summary>
    public enum NoticeTone
    {
        Plain,
        Good,
        Bad,
    }

    /// <summary>
    /// UI Toolkit（<see cref="PanelRenderer"/>）の HUD：上の帯（回・攻守・得点・カウント・早送り）、右の欄（イニングごとの得点表・塁・打者・
    /// 人の投球の球種とコース・リリースのゲージ）、下の帯（知らせと操作の案内）、タイトル・遊び方・一時停止・結果の窓。
    /// 要素は作るときに 1 度だけ組み、描くときは文字と色・表示の有無だけを変える。操作はキーだけなので、要素はクリックを受けない。
    /// </summary>
    public sealed class SanninHud
    {
        public const int TopBand = 84;
        public const int BottomBand = 100;
        public const int SidePanel = 400;
        public const string Subtitle = "SANNIN YAKYU ― 3 イニング・打者 3 人。投げて、打って、自動で走る";

        private static readonly Color WindowBg = new(0.06f, 0.09f, 0.08f, 0.95f);
        private static readonly Color BandBg = new(0.07f, 0.10f, 0.09f, 0.94f);
        private static readonly Color Border = new(0.95f, 0.85f, 0.45f, 1f);
        private static readonly Color Light = new(0.95f, 0.96f, 0.94f, 1f);
        private static readonly Color Muted = new(0.60f, 0.66f, 0.62f, 1f);
        private static readonly Color Accent = new(1f, 0.84f, 0.38f, 1f);
        private static readonly Color Good = new(0.55f, 0.95f, 0.60f, 1f);
        private static readonly Color Alert = new(1f, 0.52f, 0.45f, 1f);
        private static readonly Color BoxBg = new(0.17f, 0.22f, 0.20f, 1f);
        private static readonly Color BoxZone = new(0.26f, 0.34f, 0.30f, 1f);
        /// <summary>選んでいる枠・走者のいる塁の色（テストが照合に使う）。</summary>
        public static readonly Color BoxOn = new(1f, 0.80f, 0.30f, 1f);
        private static readonly Color GaugeFill = new(0.45f, 0.85f, 1f, 1f);

        private readonly Label _inning;
        private readonly Label _score;
        private readonly Label _count;
        private readonly Label _fast;

        private readonly VisualElement _side;
        private readonly Label[,] _line = new Label[3, BallConfig.MaxInnings + 2];
        private readonly VisualElement[] _baseMarks = new VisualElement[3];
        private readonly Label _batter;
        private readonly VisualElement _pitchBox;
        private readonly Label[] _kinds = new Label[3];
        private readonly VisualElement[,] _courses = new VisualElement[5, 5];
        private readonly VisualElement _gaugeBox;
        private readonly VisualElement _gaugeFill;

        private readonly Label _notice;
        private readonly Label _hint;

        private readonly VisualElement _title;
        private readonly Row[] _titleRows = new Row[BallFlow.TitleItems];
        private readonly VisualElement _howTo;
        private readonly Label _howToText;
        private readonly VisualElement _pause;
        private readonly Row[] _pauseRows = new Row[BallFlow.PauseItems];
        private readonly VisualElement _result;
        private readonly Label _outcome;
        private readonly Label _resultLine;
        private readonly Row[] _resultRows = new Row[BallFlow.ResultItems];

        public SanninHud(VisualElement root, Font? font, BallConfig config)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            root.Clear();
            Fill(root);
            root.pickingMode = PickingMode.Ignore;
            if (font != null)
            {
                root.style.unityFont = font;
                root.style.unityFontDefinition = FontDefinition.FromFont(font);
            }

            // 上の帯
            var top = Band("top");
            top.style.top = 0;
            top.style.height = TopBand;
            root.Add(top);
            var logo = Text("logo", 30, Accent);
            logo.text = Texts.Title;
            logo.style.width = 230;
            top.Add(logo);
            _inning = Text("inning", 28, Light);
            _inning.style.width = 330;
            top.Add(_inning);
            _score = Text("score", 30, Light);
            _score.style.flexGrow = 1;
            _score.style.unityFontStyleAndWeight = FontStyle.Bold;
            top.Add(_score);
            _count = Text("count", 28, Light);
            _count.style.width = 420;
            top.Add(_count);
            _fast = Text("fast", 24, Accent);
            _fast.style.width = 150;
            _fast.style.unityTextAlign = TextAnchor.MiddleRight;
            top.Add(_fast);

            // 右の欄
            _side = new VisualElement { name = "side", pickingMode = PickingMode.Ignore };
            _side.style.position = Position.Absolute;
            _side.style.right = 0;
            _side.style.width = SidePanel;
            _side.style.top = TopBand;
            _side.style.bottom = BottomBand;
            _side.style.backgroundColor = WindowBg;
            _side.style.paddingLeft = 20;
            _side.style.paddingRight = 20;
            _side.style.paddingTop = 14;
            root.Add(_side);
            for (var r = 0; r < 3; r++)
            {
                var row = new VisualElement { name = "line-" + r, pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                _side.Add(row);
                for (var c = 0; c < BallConfig.MaxInnings + 2; c++)
                {
                    var cell = Text($"line-{r}-{c}", 22, r == 0 ? Muted : Light);
                    cell.style.width = c == 0 ? 110 : 34;
                    cell.style.unityTextAlign = c == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                    _line[r, c] = cell;
                    row.Add(cell);
                }
            }

            var diamond = new VisualElement { name = "bases", pickingMode = PickingMode.Ignore };
            diamond.style.height = 96;
            diamond.style.marginTop = 10;
            _side.Add(diamond);
            var spots = new[] { new Vector2(210, 48), new Vector2(170, 10), new Vector2(130, 48) };
            for (var b = 0; b < 3; b++)
            {
                var mark = new VisualElement { name = "base-" + (b + 1), pickingMode = PickingMode.Ignore };
                mark.style.position = Position.Absolute;
                mark.style.left = spots[b].x;
                mark.style.top = spots[b].y;
                mark.style.width = 30;
                mark.style.height = 30;
                mark.style.rotate = new Rotate(45f);
                Frame(mark, Light, 2, 2);
                diamond.Add(mark);
                _baseMarks[b] = mark;
            }

            _batter = Text("batter", 22, Light);
            _batter.style.marginTop = 6;
            _batter.style.whiteSpace = WhiteSpace.Normal;
            _side.Add(_batter);

            _pitchBox = new VisualElement { name = "pitch", pickingMode = PickingMode.Ignore };
            _pitchBox.style.marginTop = 12;
            _side.Add(_pitchBox);
            var pitchHead = Text("pitch-head", 22, Accent);
            pitchHead.text = "あなたの投球";
            _pitchBox.Add(pitchHead);
            for (var k = 0; k < 3; k++)
            {
                _kinds[k] = Text("kind-" + k, 22, Light);
                _kinds[k].text = $"{k + 1}  {Texts.KindName((PitchKind)k)}";
                _pitchBox.Add(_kinds[k]);
            }

            var grid = new VisualElement { name = "course-grid", pickingMode = PickingMode.Ignore };
            grid.style.marginTop = 8;
            grid.style.alignSelf = Align.Center;
            _pitchBox.Add(grid);
            for (var row = 0; row < 5; row++)
            {
                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.style.flexDirection = FlexDirection.Row;
                grid.Add(line);
                for (var col = 0; col < 5; col++)
                {
                    var cell = new VisualElement { name = $"course-{col - 2}-{2 - row}", pickingMode = PickingMode.Ignore };
                    cell.style.width = 34;
                    cell.style.height = 34;
                    cell.style.marginLeft = 2;
                    cell.style.marginTop = 2;
                    _courses[col, 4 - row] = cell;
                    line.Add(cell);
                }
            }

            _gaugeBox = new VisualElement { name = "gauge", pickingMode = PickingMode.Ignore };
            _gaugeBox.style.marginTop = 12;
            _gaugeBox.style.height = 30;
            _gaugeBox.style.backgroundColor = BoxBg;
            Frame(_gaugeBox, Light, 2, 4);
            _pitchBox.Add(_gaugeBox);
            _gaugeFill = new VisualElement { name = "gauge-fill", pickingMode = PickingMode.Ignore };
            _gaugeFill.style.height = Length.Percent(100);
            _gaugeFill.style.backgroundColor = GaugeFill;
            _gaugeBox.Add(_gaugeFill);

            // 下の帯
            var bottom = Band("bottom");
            bottom.style.bottom = 0;
            bottom.style.height = BottomBand;
            bottom.style.flexDirection = FlexDirection.Column;
            bottom.style.alignItems = Align.FlexStart;
            bottom.style.justifyContent = Justify.Center;
            root.Add(bottom);
            _notice = Text("notice", 34, Light);
            _notice.style.unityFontStyleAndWeight = FontStyle.Bold;
            bottom.Add(_notice);
            _hint = Text("hint", 22, Muted);
            bottom.Add(_hint);

            // 窓
            _title = Overlay("title");
            root.Add(_title);
            var titleWin = Window("title-window");
            titleWin.style.alignItems = Align.Center;
            _title.Add(titleWin);
            var bigTitle = Text("title-text", 72, Accent);
            bigTitle.text = Texts.Title;
            titleWin.Add(bigTitle);
            var sub = Text("title-sub", 24, Muted);
            sub.text = Subtitle;
            sub.style.marginBottom = 18;
            titleWin.Add(sub);
            for (var i = 0; i < _titleRows.Length; i++)
            {
                _titleRows[i] = new Row("title-row-" + i, 30);
                titleWin.Add(_titleRows[i].Root);
            }

            _howTo = Overlay("howto");
            root.Add(_howTo);
            var howWin = Window("howto-window");
            howWin.style.width = 1300;
            _howTo.Add(howWin);
            var howHead = Text("howto-head", 36, Accent);
            howHead.text = "遊び方";
            howWin.Add(howHead);
            _howToText = Text("howto-text", 25, Light);
            _howToText.style.whiteSpace = WhiteSpace.Normal;
            _howToText.text = Texts.HowTo(config);
            howWin.Add(_howToText);

            _pause = Overlay("pause");
            root.Add(_pause);
            var pauseWin = Window("pause-window");
            _pause.Add(pauseWin);
            var pauseHead = Text("pause-head", 36, Accent);
            pauseHead.text = "一時停止";
            pauseWin.Add(pauseHead);
            for (var i = 0; i < _pauseRows.Length; i++)
            {
                _pauseRows[i] = new Row("pause-row-" + i, 28);
                pauseWin.Add(_pauseRows[i].Root);
            }

            _result = Overlay("result");
            root.Add(_result);
            var resultWin = Window("result-window");
            resultWin.style.alignItems = Align.Center;
            _result.Add(resultWin);
            _outcome = Text("outcome", 56, Accent);
            resultWin.Add(_outcome);
            _resultLine = Text("result-line", 26, Light);
            _resultLine.style.marginTop = 8;
            _resultLine.style.marginBottom = 14;
            _resultLine.style.unityTextAlign = TextAnchor.MiddleCenter;
            resultWin.Add(_resultLine);
            for (var i = 0; i < _resultRows.Length; i++)
            {
                _resultRows[i] = new Row("result-row-" + i, 28);
                resultWin.Add(_resultRows[i].Root);
            }
        }

        public VisualElement Root { get; }

        public Label NoticeLabel => _notice;

        public Label ScoreLabel => _score;

        public Label CountLabel => _count;

        public Label OutcomeLabel => _outcome;

        public VisualElement Gauge => _gaugeBox;

        public VisualElement GaugeFillElement => _gaugeFill;

        public VisualElement BaseMark(int bag) => _baseMarks[bag - 1];

        public VisualElement CourseCell(Course course) => _courses[course.Column + 2, course.Row + 2];

        public VisualElement TitleWindow => _title;

        public VisualElement ResultWindow => _result;

        /// <summary>今の状態を描く。</summary>
        public void Render(BallFlow flow, string notice, NoticeTone tone)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var game = flow.Game;
            var screen = flow.Screen;
            Show(_title, screen == FlowScreen.Title);
            Show(_howTo, screen == FlowScreen.HowTo);
            Show(_pause, screen == FlowScreen.Paused);
            Show(_result, screen == FlowScreen.Result);
            Show(_side, game != null);

            _notice.text = notice;
            _notice.style.color = tone switch { NoticeTone.Good => Good, NoticeTone.Bad => Alert, _ => Light };
            _hint.text = Hint(flow);
            _fast.text = flow.Fast && screen == FlowScreen.Playing ? "早送り ▶▶" : "";

            if (game == null)
            {
                _inning.text = "";
                _score.text = "";
                _count.text = "";
                for (var i = 0; i < _titleRows.Length; i++) { _titleRows[i].Set(i == BallFlow.TitleStart ? "試合を始める" : "終わる", flow.MenuIndex == i); }
                return;
            }

            _inning.text = $"{Texts.InningLabel(game.Inning, game.Half)}　{(flow.HumanBats ? "あなたの攻撃" : "あなたの守備")}";
            _score.text = $"{game.Team(0).Name} {game.Runs(0)} - {game.Runs(1)} {game.Team(1).Name}";
            _count.text = $"B {Dots(game.Balls, 3)}  S {Dots(game.Strikes, 2)}  O {Dots(game.Outs, 2)}";

            // 得点表
            var innings = game.Innings;
            for (var c = 0; c < _line.GetLength(1); c++)
            {
                var shown = c <= innings + 1;
                for (var r = 0; r < 3; r++) { Show(_line[r, c], shown); }
            }

            _line[0, 0].text = "";
            for (var i = 0; i < innings; i++) { _line[0, i + 1].text = (i + 1).ToString(); }
            _line[0, innings + 1].text = "計";
            for (var t = 0; t < 2; t++)
            {
                _line[t + 1, 0].text = game.Team(t).Name;
                for (var i = 0; i < innings; i++)
                {
                    var played = i < game.Inning || (i == game.Inning && (t == 0 || game.Half == HalfInning.Bottom));
                    var skipped = game.IsFinished && t == 1 && i == innings - 1 && !played;
                    _line[t + 1, i + 1].text = skipped ? "×" : played ? game.RunsIn(t, i).ToString() : "";
                }

                _line[t + 1, innings + 1].text = game.Runs(t).ToString();
            }

            for (var b = 1; b <= 3; b++) { _baseMarks[b - 1].style.backgroundColor = game.Bases.Occupied(b) ? BoxOn : BoxBg; }
            var batter = game.Batter;
            _batter.text = $"打者 {game.BatterOrder + 1}番 {batter.Name}\nミート {batter.Meet}・パワー {batter.Power}・走力 {batter.Speed}";

            // 人の投球
            var pitching = flow.HumanPitches && (game.Phase == BallPhase.PitchSelect || game.Phase == BallPhase.Windup);
            Show(_pitchBox, pitching);
            if (pitching)
            {
                var kind = game.Phase == BallPhase.PitchSelect ? flow.SelectedKind : game.PitchKind;
                var course = game.Phase == BallPhase.PitchSelect ? flow.SelectedCourse : game.Course;
                for (var k = 0; k < _kinds.Length; k++) { _kinds[k].style.color = k == (int)kind ? Accent : Muted; }
                for (var c = -2; c <= 2; c++)
                {
                    for (var r = -2; r <= 2; r++)
                    {
                        var here = new Course(c, r);
                        _courses[c + 2, r + 2].style.backgroundColor = here == course ? BoxOn : here.IsZone ? BoxZone : BoxBg;
                    }
                }

                Show(_gaugeBox, game.Phase == BallPhase.Windup);
                _gaugeFill.style.width = Length.Percent(game.GaugeValue * 100f / Core.Gauge.Top);
            }

            if (screen == FlowScreen.Paused)
            {
                for (var i = 0; i < _pauseRows.Length; i++) { _pauseRows[i].Set(i == BallFlow.PauseResume ? "続ける" : "タイトルへ", flow.MenuIndex == i); }
            }

            if (screen == FlowScreen.Result)
            {
                _outcome.text = Texts.Outcome(game);
                _outcome.style.color = game.Winner == GameWinner.Visitors ? Good : game.Winner == GameWinner.Home ? Alert : Accent;
                _resultLine.text = LineText(game);
                for (var i = 0; i < _resultRows.Length; i++) { _resultRows[i].Set(i == BallFlow.ResultRematch ? "もう一度（新しい試合）　R" : "タイトルへ　T", flow.MenuIndex == i); }
            }
        }

        /// <summary>結果の窓の得点表（1 行目が回、2・3 行目がチーム）。</summary>
        public static string LineText(BallGame game)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }
            var head = "　　　　";
            var rows = new[] { game.Team(0).Name.PadRight(4, '　'), game.Team(1).Name.PadRight(4, '　') };
            for (var i = 0; i < game.Innings; i++)
            {
                head += $"  {i + 1}";
                for (var t = 0; t < 2; t++)
                {
                    var played = i < game.Inning || (i == game.Inning && (t == 0 || game.Half == HalfInning.Bottom));
                    rows[t] += played ? $"  {game.RunsIn(t, i)}" : "  ×";
                }
            }

            return $"{head}   計\n{rows[0]}   {game.Runs(0)}\n{rows[1]}   {game.Runs(1)}";
        }

        private static string Hint(BallFlow flow) => flow.Screen switch
        {
            FlowScreen.Title => "↑↓：選ぶ　Space：決定",
            FlowScreen.HowTo => "Space：試合を始める　Esc：タイトルへ",
            FlowScreen.Paused => "↑↓：選ぶ　Space：決定　Esc：続ける",
            FlowScreen.Result => "R：もう一度　T：タイトルへ",
            _ => Texts.Prompt(flow),
        };

        private static string Dots(int on, int max)
        {
            var s = "";
            for (var i = 0; i < max; i++) { s += i < on ? "●" : "○"; }
            return s;
        }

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
            var l = new Label { name = name, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.marginBottom = 0;
            l.style.marginTop = 0;
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        private static VisualElement Band(string name)
        {
            var b = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            b.style.position = Position.Absolute;
            b.style.left = 0;
            b.style.right = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 24;
            b.style.paddingRight = 24;
            b.style.backgroundColor = BandBg;
            return b;
        }

        private static VisualElement Overlay(string name)
        {
            var o = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Fill(o);
            o.style.top = TopBand;
            o.style.bottom = BottomBand;
            o.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            return o;
        }

        private static void Frame(VisualElement w, Color color, int width, int radius)
        {
            w.style.borderTopWidth = width;
            w.style.borderBottomWidth = width;
            w.style.borderLeftWidth = width;
            w.style.borderRightWidth = width;
            w.style.borderTopColor = color;
            w.style.borderBottomColor = color;
            w.style.borderLeftColor = color;
            w.style.borderRightColor = color;
            w.style.borderTopLeftRadius = radius;
            w.style.borderTopRightRadius = radius;
            w.style.borderBottomLeftRadius = radius;
            w.style.borderBottomRightRadius = radius;
        }

        private static VisualElement Window(string name)
        {
            var w = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            w.style.backgroundColor = WindowBg;
            Frame(w, Border, 2, 10);
            w.style.paddingLeft = 32;
            w.style.paddingRight = 32;
            w.style.paddingTop = 18;
            w.style.paddingBottom = 20;
            return w;
        }

        /// <summary>メニューの行。選択の印と項目名を固定幅の列に分ける（032）。</summary>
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
                _label.style.width = 420;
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
