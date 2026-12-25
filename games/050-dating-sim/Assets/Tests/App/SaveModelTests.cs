using System;
using Game.Core.Play;
using Game.Core.Save;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 独立した参照モデルとの照合。モデルは、最後に見たファイル・信じてよいか・今の夏休みのセーブ・消し残し・確認の相手を別々に持ち、
    /// 製品の <c>SnapshotSave</c> を使わない。外の変化は操作の前だけでなく、1 回の操作の中の読み込みの間にも起こす。
    /// 操作のたびに、ファイル・画面・カーソル・「つづきから」・再開の案内・未保存の印・読んだ回数を全て比べる。
    /// </summary>
    public sealed class SaveModelTests
    {
        private enum Seen
        {
            Nothing,
            Good,
            Broken,
            Locked,
            Lost,
        }

        private sealed class Model
        {
            private Seen _seen;
            private bool _stranger;
            private string? _text;
            private string? _told;
            private string? _own;
            private string? _left;
            private bool _askLocked;
            private Seen _askSeen;
            private string? _askText;

            public Model(string? file) => File = file;

            public string? File { get; set; }

            public bool ReadFails { get; set; }

            public bool WriteFails { get; set; }

            public bool DeleteFails { get; set; }

            public FlowScreen Screen { get; private set; } = FlowScreen.Title;

            public int Cursor { get; private set; }

            public bool Unsaved { get; private set; }

            /// <summary>この操作で「読めるようになりました」と勧めた。</summary>
            public bool News { get; set; }

            public int Looks { get; private set; }

            /// <summary>読む直前に起こす外の変化。</summary>
            public Action? BeforeLook { get; set; }

            public bool CanContinue => _seen == Seen.Good && _text != _left;

            private bool Guarded => _stranger || _seen is Seen.Broken or Seen.Locked or Seen.Lost;

            /// <summary>読めているセーブを確かめた回数。</summary>
            public int KnownAsked { get; private set; }

            private int First => CanContinue ? 1 : 0;

            public void Boot()
            {
                Look();
                Cursor = First;
            }

            public void New(string first)
            {
                Remove();
                if (LookForNews())
                {
                    Cursor = 1;
                    return;
                }

                if (Guarded || CanContinue)
                {
                    KnownAsked += Guarded ? 0 : 1;
                    Screen = FlowScreen.OverwriteConfirm;
                    Cursor = 0;
                    (_askLocked, _askSeen, _askText) = (_seen == Seen.Locked, _seen, _text);
                    return;
                }

                Begin(null);
                Save(first);
            }

            public void Continue()
            {
                Cursor = 1;
                if (!CanContinue) { return; }
                if (!_stranger) { Look(); }
                if (_seen == Seen.Good && _stranger) { Look(); }
                if (_seen == Seen.Good)
                {
                    _stranger = false;
                    if (_text != _left)
                    {
                        Begin(_text);
                        return;
                    }

                    Remove();
                }

                LookForNews();
            }

            public void Answer(bool yes, string first)
            {
                if (!yes || _askLocked)
                {
                    Title();
                    return;
                }

                Look();
                if (_seen == _askSeen && _text == _askText && !WriteFails)
                {
                    Write(first);
                    Begin(first);
                    return;
                }

                Title();

                // 勧める案内より「始めていません」を優先する（カーソルは「つづきから」に合わせたまま）。
                News = false;
            }

            public void Title()
            {
                Screen = FlowScreen.Title;
                Unsaved = false;
                _own = null;
                Remove();
                LookForNews();
                Cursor = First;
            }

            public void Save(string text)
            {
                if (Guarded) { Remove(); }
                if (_seen != Seen.Good || _stranger) { Look(); }
                Unsaved = Guarded || WriteFails;
                if (!Unsaved)
                {
                    Write(text);
                    _own = text;
                }
            }

            public void End()
            {
                Screen = FlowScreen.Result;
                Unsaved = false;
                _left = _own ?? _left;
                _own = null;
                Remove();
            }

            private void Begin(string? own)
            {
                Screen = FlowScreen.Playing;
                Unsaved = false;
                _told = null;
                _own = own;
                if (own != null) { _left = null; }
            }

            private void Write(string text)
            {
                (File, _text, _seen, _stranger, _left) = (text, text, Seen.Good, false, null);
            }

            private void Look()
            {
                Looks++;
                BeforeLook?.Invoke();
                var trusted = _seen == Seen.Good && !_stranger;
                var hadTrouble = _seen is Seen.Broken or Seen.Locked or Seen.Lost;
                _text = ReadFails ? null : File;
                _seen = ReadFails ? Seen.Locked : File == null ? hadTrouble ? Seen.Lost : Seen.Nothing
                    : SummerSaveCodec.TryDecode(AppLab.Book, File, out _, out _, out _) ? Seen.Good : Seen.Broken;
                _stranger = _seen == Seen.Good && !trusted && _looked;
                _looked = true;
            }

            private bool _looked;

            private bool LookForNews()
            {
                Look();
                var found = CanContinue && (_stranger || _left != null) ? _text : null;
                News = found != null && found != _told;
                _told = found;
                return News;
            }

            private void Remove()
            {
                if (_left == null) { return; }
                Look();
                if (_seen == Seen.Locked) { return; }
                if (File == null) { _left = null; }
                else if (File != _left)
                {
                    _left = null;
                    _stranger = _seen == Seen.Good;
                }
                else if (DeleteFails) { _told = null; }
                else { (File, _text, _left, _seen, _stranger) = (null, null, null, Seen.Nothing, false); }
            }
        }

        [Test]
        public void RandomSessionsMatchTheModel()
        {
            var foreign = new[] { SaveSteps.Morning(4, 7), SaveSteps.Morning(6, 8), SaveSteps.Broken, SaveSteps.Broken + "2", null };
            var questions = 0;
            var starts = 0;
            var ends = 0;
            var held = 0;
            var midway = 0;
            var offered = 0;
            var known = 0;
            for (int session = 0; session < 1500; session++)
            {
                var rng = new SeededRandom(9000 + session);
                var world = new ProbeStore(foreign[rng.Next(foreign.Length)]);
                var model = new Model(world.Content);
                if (rng.Next(3) == 0) { world.ReadFailure = "ロック"; }
                model.ReadFails = world.ReadFailure != null;
                var f = SaveSteps.Open(world, session + 1);
                model.Boot();
                var log = "";
                string? ended = null;
                for (int step = 0; step < 25; step++)
                {
                    // 外の変化
                    switch (rng.Next(8))
                    {
                        case 0: world.ReadFailure = world.ReadFailure == null ? "ロック" : null; break;
                        case 1: world.WriteFailure = world.WriteFailure == null ? "容量" : null; break;
                        case 2: world.DeleteFailure = world.DeleteFailure == null ? "使用中" : null; break;
                        case 3:
                            world.Content = model.File = foreign[rng.Next(foreign.Length)];
                            break;
                        default: break;
                    }

                    (model.ReadFails, model.WriteFails, model.DeleteFails) = (world.ReadFailure != null, world.WriteFailure != null, world.DeleteFailure != null);
                    // 操作の中の、何回目かの読み込みの直前に起こす変化。製品とモデルが別々に数える。
                    if (rng.Next(3) == 0)
                    {
                        var at = 1 + rng.Next(3);
                        var pick = rng.Next(foreign.Length + 2);
                        var next = pick < foreign.Length ? foreign[pick] : ended;
                        var locked = rng.Next(3) == 0;
                        var (left, modelLeft) = (at, at);
                        void World()
                        {
                            if (--left > 0) { world.BeforeRead = World; }
                            else
                            {
                                (world.Content, world.ReadFailure) = (next, locked ? "ロック" : null);
                                midway++;
                            }
                        }

                        world.BeforeRead = World;
                        model.BeforeLook = () =>
                        {
                            if (--modelLeft == 0) { (model.File, model.ReadFails) = (next, locked); }
                        };
                    }

                    model.News = false;
                    var (reads, looks) = (world.ReadCalls, model.Looks);
                    var op = rng.Next(4);
                    log += $"\n{step}: {f.Screen} op={op} 読{model.ReadFails} 書{model.WriteFails} 消{model.DeleteFails} {Name(world.Content)}";
                    switch (f.Screen)
                    {
                        case FlowScreen.Title when op == 0:
                            AppLab.ClickNow(f, SummerFlow.TitleContinue);
                            model.Continue();
                            break;
                        case FlowScreen.Title when op == 1:
                            SaveSteps.HowToAndBack(f);
                            model.Title();
                            break;
                        case FlowScreen.Title:
                            SaveSteps.New(f);
                            model.New(First(f));
                            break;
                        case FlowScreen.OverwriteConfirm:
                            questions++;
                            var yes = op != 0;
                            AppLab.ClickNow(f, yes ? SaveSteps.Yes : SaveSteps.Cancel);
                            model.Answer(yes, First(f));
                            break;
                        case FlowScreen.Playing when op == 0:
                            SaveSteps.Leave(f);
                            model.Title();
                            break;
                        case FlowScreen.Playing when op == 1 || f.Day == AppLab.Book.Days:
                            // 途中の朝の保存は外の変化なしで続くので、最後まで 1 朝ずつ照合する
                            while (f.Day < AppLab.Book.Days) { Morning(f, model); }
                            ended = Text(f);
                            SaveSteps.Finish(f);
                            model.End();
                            ends++;
                            break;
                        case FlowScreen.Playing:
                            Morning(f, model);
                            break;
                        default:
                            AppLab.Tap(f, InputButton.Confirm);
                            model.Title();
                            break;
                    }

                    (world.BeforeRead, model.BeforeLook) = (null, null);
                    Assert.That(world.ReadCalls - reads, Is.EqualTo(model.Looks - looks), $"読んだ回数 {session}{log}");
                    if (model.News)
                    {
                        offered++;
                        Assert.That((f.Notice.StartsWith("セーブを読めるようになりました", StringComparison.Ordinal), SaveSteps.CanContinue(f)), Is.EqualTo((true, true)), $"案内 {session}{log}");
                    }

                    if (f.Screen == FlowScreen.Playing) { starts++; }
                    if (f.SaveProblem.Length > 0) { held++; }
                    var cursor = f.Screen == FlowScreen.Title || f.Screen == FlowScreen.OverwriteConfirm;
                    Assert.That((f.Screen, world.Content), Is.EqualTo((model.Screen, model.File)), $"{session}{log}");
                    Assert.That(f.SaveProblem.Length > 0, Is.EqualTo(model.Unsaved), $"未保存の印 {session}{log}");
                    if (cursor) { Assert.That((f.MenuCursor, SaveSteps.CanContinue(f)), Is.EqualTo((model.Cursor, model.CanContinue)), $"{session}{log}"); }
                }

                known += model.KnownAsked;
            }

            TestContext.WriteLine($"読めているセーブの確認 {known}・確認 {questions}・遊び {starts}・ED {ends}・未保存 {held}・途中の変化 {midway}・勧めた {offered}");
            foreach (var n in new[] { known, questions, starts, ends, held, midway, offered }) { Assert.That(n, Is.GreaterThan(500), "主な場面を通っている"); }
        }

        private static void Morning(SummerFlow f, Model model)
        {
            SaveSteps.NextMorning(f);
            model.Save(Text(f));
        }

        private static string Text(SummerFlow f) => SummerSaveCodec.Encode(AppLab.Book, f.Summer!.Snapshot(), 0);

        private static string First(SummerFlow f) => f.Summer == null ? "" : Text(f);

        private static string Name(string? text) => text == null ? "無" : text.Substring(text.Length - 6).Trim();
    }
}
