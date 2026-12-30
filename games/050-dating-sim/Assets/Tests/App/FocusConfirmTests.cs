using System;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 失う物のある確認で、フォーカスを失うと未適用の取消・方向が消え、復帰後の決定だけが承認になる不具合（3E10-05）。
    /// フォーカスを失ったら選択を「やめる」へ戻し、承認には復帰後の選び直しを求める。確認の画面・相手・進行はそのまま残す。
    /// </summary>
    public sealed class FocusConfirmTests
    {
        private static readonly string[] _kinds = { "NewValid", "NewRecovered", "NewBroken", "NewVanished" };
        private static readonly string[] _pending = { "nothing", "escape", "direction", "directionNo", "decision", "noClick", "yesClick" };

        /// <summary>確認ごとの、開き方・守る物・承認の結果。</summary>
        private sealed class Case
        {
            public ProbeStore Store { get; } = new();
            public ProbeStore Other { get; } = new();
            public SummerFlow Flow = null!;
            public string Kind = string.Empty;
            private string? _original;
            private string? _other;
            private string _world = string.Empty;
            private int _writes;
            private int _deletes;
            private int _otherWrites;

            public static Case At(string kind, bool title = false)
            {
                var c = new Case { Kind = kind };
                c.Store.Content = kind == "NewBroken" ? SaveSteps.Broken : SaveSteps.Morning(6, 7);
                c.Store.ReadFailure = !title && kind is "NewRecovered" or "NewVanished" ? "ロック" : null;
                c.Flow = SaveSteps.Open(c.Store);
                c.Store.ReadFailure = null;
                if (kind == "NewVanished") { c.Store.Content = null; }
                return c;
            }

            public void Ask()
            {
                SaveSteps.New(Flow);
                if (Flow.Screen == FlowScreen.Title) { SaveSteps.New(Flow); }
            }

            public bool Asking => Flow.Screen == FlowScreen.OverwriteConfirm;
            public int Cursor => Flow.MenuCursor;
            public int Version => Flow.Version;
            private string World() => $"{Flow.SummerHash}";
            private void AssertResult()
            {
                Assert.That((Flow.Screen, Flow.Day), Is.EqualTo((FlowScreen.Playing, 1)));
                var direct = At(Kind);
                direct.Ask();
                direct.Tap('D');
                direct.Tap('E');
                Assert.That(Store.Content, Is.EqualTo(direct.Store.Content), "見ていない間・やめた間にシードは進まない");
            }

            public void Down(char button) => Flow.Press(button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel });


            public void Apply() => Flow.FlushIntents();

            public void Frame() => Flow.StepTicks(1);

            public void Focus(bool on) => Flow.OnFocusChanged(on);

            public void Click(int item, int? version = null) => Flow.Enqueue(Intent.Click(item, version ?? Version));

            public void Tap(char button)
            {
                Down(button);
                Apply();
            }

            public void Frames(int count)
            {
                for (var i = 0; i < count; i++) { Frame(); }
            }

            /// <summary>確認を開いた時の、守る物を覚える。</summary>
            public void Begin()
            {
                (_original, _other, _world) = (Store.Content, Other.Content, World());
                (_writes, _deletes, _otherWrites) = (Store.WriteCalls, Store.DeleteCalls, Other.WriteCalls);
                Assert.That((Asking, Cursor), Is.EqualTo((true, 0)), "確認は「やめる」で開く");
            }

            public void AssertKept(string? message = null)
            {
                Assert.That((Store.WriteCalls - _writes, Store.DeleteCalls - _deletes, Store.Content), Is.EqualTo((0, 0, _original)), message);
                Assert.That((Other.WriteCalls - _otherWrites, Other.Content), Is.EqualTo((0, _other)), "別の保存領域");
            }

            public void AssertStillAsking()
            {
                Assert.That(Asking, Is.True, Flow.Screen.ToString());
                Assert.That(World(), Is.EqualTo(_world), "進行・通算");
                AssertKept();
            }

            public void AssertCancelled()
            {
                Assert.That(Asking, Is.False);
                Assert.That(World(), Is.EqualTo(_world), "進行・通算");
                AssertKept();
            }

            public void AssertApproved()
            {
                Assert.That(Asking, Is.False);
                Assert.That((Store.WriteCalls - _writes, Store.DeleteCalls - _deletes, Store.Content != _original), Is.EqualTo((1, 0, true)), "必要な保存は 1 回だけ");
                Assert.That((Other.WriteCalls - _otherWrites, Other.Content), Is.EqualTo((0, _other)), "別の保存領域");
                AssertResult();
            }
        }

        private static Case Ask(string kind, bool yes = true, bool rest = true)
        {
            var c = Case.At(kind);
            c.Ask();
            c.Begin();
            if (rest) { c.Frames(40); }
            if (yes)
            {
                c.Tap('D');
                Assert.That(c.Cursor, Is.EqualTo(1));
            }

            return c;
        }

        /// <summary><paramref name="away"/> フレームだけ離れる。0 なら、失ってから戻るまでに 1 回も更新がない。</summary>
        private static void LoseAndRegain(Case c, int away = 0)
        {
            c.Focus(false);
            c.Frames(away);
            c.Focus(true);
        }

        /// <summary>まだ当てていない操作が何であっても、何もなくても、復帰後の決定だけでは承認にならない。</summary>
        [Test]
        public void AnAnswerWithoutChoosingAgainDoesNotApprove(
            [ValueSource(nameof(_kinds))] string kind, [ValueSource(nameof(_pending))] string pending,
            [Values(0, 3)] int away, [Values(1, 2)] int losses, [Values(0, 40)] int wait)
        {
            var c = Ask(kind);
            var version = c.Version;
            switch (pending)
            {
                case "escape": c.Down('X'); break;
                case "direction": c.Down('U'); break;
                case "directionNo": c.Down('U'); c.Down('E'); break;
                case "decision": c.Down('E'); break;
                case "noClick": c.Click(0); break;
                case "yesClick": c.Click(1); break;
            }

            for (var i = 0; i < losses; i++) { LoseAndRegain(c, away); }
            c.Frames(1 + wait);
            c.AssertStillAsking();
            Assert.That((c.Cursor, c.Version), Is.EqualTo((0, version)), "選択だけを戻し、画面は作り直さない");
            c.Tap('E');
            c.AssertCancelled();
        }

        /// <summary>見ていない間に届いた押下は、選択にも承認にもならない。</summary>
        [Test]
        public void InputWhileAwayIsIgnored([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            c.Focus(false);
            c.Down('D');
            c.Down('E');
            c.Frames(3);
            c.Focus(true);
            c.Frame();
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
        }

        /// <summary>復帰後に選び直した決定・新しいクリックは 1 回で承認し、Esc は取り消す。</summary>
        [Test]
        public void AFreshAnswerAfterTheReturnWorks(
            [ValueSource(nameof(_kinds))] string kind, [Values("decision", "click", "escape", "changedMind")] string answer, [Values] bool cancelWasPending)
        {
            var c = Ask(kind);
            if (cancelWasPending) { c.Down('X'); }
            LoseAndRegain(c);
            c.Frames(1);
            switch (answer)
            {
                case "escape":
                    c.Tap('X');
                    c.AssertCancelled();
                    return;
                case "click":
                    c.Click(1);
                    c.Frame();
                    break;
                case "changedMind":
                    c.Tap('D');
                    c.Tap('U');
                    Assert.That(c.Cursor, Is.Zero);
                    c.Tap('E');
                    c.AssertCancelled();
                    return;
                default:
                    c.Tap('D');
                    Assert.That(c.Cursor, Is.EqualTo(1));
                    c.Tap('E');
                    break;
            }

            c.AssertApproved();
        }

        /// <summary>やめた後にもう一度開いた確認も、ふつうに承認できる。</summary>
        [Test]
        public void AskingAgainAfterCancellingWorks([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            LoseAndRegain(c);
            c.Frame();
            c.Tap('E');
            c.AssertCancelled();
            c.Frames(40);
            c.AssertKept();
            c.Ask();
            Assert.That((c.Asking, c.Cursor), Is.EqualTo((true, 0)));
            c.Frames(40);
            c.Tap('D');
            c.Tap('E');
            c.AssertApproved();
        }

        /// <summary>押したままの方向は、復帰後に選択を動かさない。離して押し直せば効く。</summary>
        [Test]
        public void AHeldDirectionDoesNotMoveAfterTheReturn([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            c.Down('D');
            c.Frame();
            Assert.That(c.Cursor, Is.EqualTo(1));
            LoseAndRegain(c, 1);
            c.Frames(90);
            Assert.That(c.Cursor, Is.Zero);
            c.Frame();
            Assert.That(c.Cursor, Is.Zero);
            c.Down('D');
            c.Frame();
            Assert.That(c.Cursor, Is.EqualTo(1));
            c.Tap('E');
            c.AssertApproved();
        }

        /// <summary>開き直した確認には、失う前の確認で押したクリックが効かない。</summary>
        [Test]
        public void AnOldClickDoesNotAnswerTheReopenedQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var version = c.Version;
            LoseAndRegain(c);
            c.Frame();
            c.Tap('X');
            c.Frames(40);
            c.Ask();
            c.Frames(40);
            c.Click(1, version);
            c.Frame();
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
        }

        /// <summary>見ていない間にセーブが替わったら、選び直した承認でも書かずに残す。</summary>
        [Test]
        public void AReplacedSaveIsNotOverwrittenAfterTheReturn()
        {
            var c = Ask("NewValid");
            c.Focus(false);
            const string other = "別の内容";
            c.Store.Content = other;
            c.Focus(true);
            c.Frame();
            var writes = c.Store.WriteCalls;
            c.Tap('D');
            c.Tap('E');
            Assert.That((c.Store.WriteCalls, c.Store.DeleteCalls, c.Store.Content), Is.EqualTo((writes, 0, other)));
        }

        /// <summary>確認以外の画面では選んでいる行を変えず、失う前に押した決定は、間に 1 回も更新がなくても効かない。</summary>
        [Test]
        public void TheTitleKeepsItsRowAndDropsTheOldDecision([Values(0, 3)] int away, [Values] bool moved)
        {
            var c = Case.At("NewValid", title: true);
            c.Frames(40);
            if (moved) { c.Tap('D'); }
            var before = (c.Flow.Screen, c.Cursor);
            c.Down('E');
            LoseAndRegain(c, away);
            c.Frames(3);
            Assert.That((c.Flow.Screen, c.Cursor), Is.EqualTo(before));
        }

        /// <summary>詳細を開いたまま離れると一時停止になり、戻って再開しても進行・保存・詳細は変わらない。</summary>
        [Test]
        public void LeavingWithTheDetailOpenKeepsTheDay()
        {
            var store = new ProbeStore();
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            AppLab.Tap(f, InputButton.Detail);
            Assert.That(f.DetailOpen, Is.True);
            var before = (f.SummerHash, f.Commands, store.WriteCalls, store.Content);
            f.Press(InputButton.Confirm);
            f.OnFocusChanged(false);
            f.OnFocusChanged(true);
            f.StepTicks(3);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            AppLab.Tap(f, InputButton.Cancel);
            Assert.That((f.Screen, f.DetailOpen), Is.EqualTo((FlowScreen.Playing, true)));
            Assert.That((f.SummerHash, f.Commands, store.WriteCalls, store.Content), Is.EqualTo(before));
        }

        /// <summary>はじめの保存に失敗したら、選び直した承認でも始まらず、次に始めた夏休みは失敗のない場合と同じになる。</summary>
        [Test]
        public void AFailedFirstSaveDoesNotStart([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            LoseAndRegain(c);
            c.Frame();
            var original = c.Store.Content;
            c.Store.WriteFailure = "容量が足りません";
            c.Tap('D');
            c.Tap('E');
            Assert.That((c.Flow.Screen, c.Store.Content), Is.EqualTo((FlowScreen.Title, original)));
            c.Store.WriteFailure = null;
            SaveSteps.WaitGuard(c.Flow);
            c.Ask();
            if (c.Asking) { c.Tap('D'); c.Tap('E'); }
            var direct = Ask(kind);
            direct.Tap('E');
            Assert.That(c.Store.Content, Is.EqualTo(direct.Store.Content));
        }
    }
}
