using System;
using Game.Core;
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
        private static readonly string[] _kinds = { "NewValid", "NewBroken", "NewFromResult", "SaveTitle", "Leave" };
        private static readonly string[] _pending = { "nothing", "escape", "direction", "directionNo", "decision", "heldDirection", "heldDecision" };

        /// <summary>確認ごとの、開き方・守る物・承認の結果。</summary>
        internal sealed class Case
        {
            public ProbeStore Store { get; } = new();
            public ProbeStore Other { get; } = new();
            public FarmFlow Flow = null!;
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
                var saved = _saved.Value;
                c.Store.Content = kind == "NewBroken" ? saved.Replace("day=3", "day=4", StringComparison.Ordinal) : kind == "NewFromResult" ? null : saved;
                c.Store.ReadFailure = kind is "SaveTitle" or "Leave" ? "ロック" : null;
                c.Flow = AppLab.NewFlow(store: c.Store);
                c.Flow.Advance(0);
                if (title || kind is "NewValid" or "NewBroken") { return c; }
                AppLab.StartFarm(c.Flow);
                if (kind == "NewFromResult")
                {
                    OverwriteRegressionTests.SleepToResult(c.Flow);
                    c.Store.Content = saved;
                    return c;
                }

                c.Store.ReadFailure = null;
                AppLab.Tap(c.Flow, InputButton.Cancel);
                Assert.That(c.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                return c;
            }

            private static readonly Lazy<string> _saved = new(() => OverwriteRegressionTests.ProgressedSave());

            public void Ask()
            {
                var item = Kind switch { "NewFromResult" => FarmFlow.ResultAgain, "SaveTitle" => FarmFlow.PauseSaveTitle, "Leave" => FarmFlow.PauseLeave, _ => FarmFlow.TitleStart };
                for (var i = 0; Flow.MenuCursor != item; i++)
                {
                    Assert.That(i, Is.LessThan(8));
                    AppLab.Tap(Flow, InputButton.Down);
                }

                AppLab.Tap(Flow, InputButton.Confirm);
            }

            /// <summary>やめた後に農場へ戻り、次の朝の自動保存まで進める。</summary>
            public void GoOn()
            {
                AppLab.Tap(Flow, InputButton.Cancel);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Farm));
                OverwriteRegressionTests.SleepToMorning(Flow);
            }

            public int Day => Flow.State!.Day;
            private string World() => $"{Flow.State?.Hash()}/{Flow.Serial}";
            public int Version => Flow.Version;
            public bool Asking => Flow.Screen == FlowScreen.Confirm;
            public int Cursor => Flow.MenuCursor;
            private bool Leaves => Kind == "Leave";
            private void AssertResult()
            {
                if (Leaves) { Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title)); }
                else { Assert.That(AppLab.NewFlow(store: Store).CanContinue, Is.True); }
            }

            public double Clock;

            public void Down(char button, int device = 1)
            {
                Clock += 0.001;
                Flow.Press(button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel }, device, Clock);
            }

            public void Up(char button, int device = 1)
            {
                Clock += 0.001;
                Flow.Release(button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel }, device, Clock);
            }

            /// <summary>届いた入力を当てるだけで、画面はまだ描かない。</summary>
            public void Apply() => Flow.Advance(Clock);

            public void Draw() => Flow.MarkConfirmationDrawn(Clock);

            public void Frame()
            {
                Clock += 1 / 60d;
                Apply();
                Draw();
            }

            public void Focus(bool on)
            {
                Clock += 0.001;
                Flow.OnFocusChanged(on, Clock);
            }

            /// <summary>描く前に起きた 2 つの押下を、描く前（<paramref name="late"/> なら描いた後）に届ける。</summary>
            public void Tap2(char first, char second, bool late)
            {
                var drawn = Clock + 0.1;
                if (late) { Flow.MarkConfirmationDrawn(drawn); }
                Down(first);
                Up(first);
                Down(second);
                Up(second);
                if (late) { Clock = drawn; }
                Apply();
                Draw();
            }

            public void Tap(char button, int device = 2)
            {
                Down(button, device);
                Up(button, device);
                Apply();
                Draw();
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
                Draw();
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
                Assert.That((Store.WriteCalls - _writes, Store.DeleteCalls - _deletes, Store.Content != _original), Is.EqualTo((Leaves ? 0 : 1, 0, !Leaves)), "必要な保存は 1 回だけ");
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
                case "escape": c.Down('X'); c.Up('X'); break;
                case "direction": c.Down('U'); c.Up('U'); break;
                case "directionNo": c.Down('U'); c.Up('U'); c.Down('E'); c.Up('E'); break;
                case "decision": c.Down('E'); c.Up('E'); break;
                case "heldDirection": c.Down('U'); break;
                case "heldDecision": c.Down('E'); break;
            }

            for (var i = 0; i < losses; i++) { LoseAndRegain(c, away); }
            c.Frames(1 + wait);
            c.AssertStillAsking();
            Assert.That((c.Cursor, c.Version), Is.EqualTo((0, version)), "選択だけを戻し、画面は作り直さない");
            if (pending == "heldDirection") { c.Up('U'); }
            if (pending == "heldDecision") { c.Up('E'); }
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
            c.Up('D');
            c.Down('E');
            c.Up('E');
            c.Frames(3);
            c.Focus(true);
            c.Frame();
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
        }

        /// <summary>復帰後に選び直した決定・新しいクリックは 1 回で承認し、Esc は取り消す。</summary>
        [Test]
        public void AFreshAnswerAfterTheReturnWorks(
            [ValueSource(nameof(_kinds))] string kind, [Values("decision", "escape", "changedMind")] string answer, [Values] bool cancelWasPending)
        {
            var c = Ask(kind);
            if (cancelWasPending) { c.Down('X'); c.Up('X'); }
            LoseAndRegain(c);
            c.Frames(1);
            switch (answer)
            {
                case "escape":
                    c.Tap('X');
                    c.AssertCancelled();
                    return;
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
            c.Up('D');
            c.Frame();
            Assert.That(c.Cursor, Is.Zero);
            c.Down('D');
            c.Up('D');
            c.Frame();
            Assert.That(c.Cursor, Is.EqualTo(1));
            c.Tap('E');
            c.AssertApproved();
        }

        /// <summary>開いた直後の待ちは、フォーカスを失っても延びも縮みもしない。</summary>
        [Test]
        public void TheWaitIsNeitherLongerNorShorter([ValueSource(nameof(_kinds))] string kind, [Values] bool early)
        {
            var c = Ask(kind, yes: false, rest: false);
            c.Frames(10);
            LoseAndRegain(c);
            c.Frames(early ? 18 : 21);
            c.Tap('D');
            c.Tap('E');
            if (early) { c.AssertStillAsking(); }
            else { c.AssertApproved(); }
        }

        /// <summary>復帰してから描き直すまでの押下は、承認にも選び直しにもならず、描いた後の操作も妨げない。</summary>
        [Test]
        public void PressesBeforeTheRedrawAreIgnored([ValueSource(nameof(_kinds))] string kind, [Values] bool late, [Values(1, 2)] int losses)
        {
            var c = Ask(kind);
            for (var i = 0; i < losses; i++) { LoseAndRegain(c); }
            var returned = c.Clock;
            c.Tap2('D', 'E', late);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "描き直す前の方向");
            Assert.That(c.Clock, Is.GreaterThan(returned));
            c.Tap('D');
            Assert.That(c.Cursor, Is.EqualTo(1), "描いた後の方向");
            c.Tap('E');
            c.AssertApproved();
        }

        /// <summary>やめた後の自動保存は、元のセーブを置き換えない。</summary>
        [Test]
        public void TheNextMorningKeepsTheOtherSave([Values("SaveTitle", "Leave")] string kind)
        {
            var c = Ask(kind);
            c.Down('X');
            c.Up('X');
            LoseAndRegain(c);
            c.Frame();
            c.Tap('E');
            c.AssertCancelled();
            c.GoOn();
            Assert.That(c.Day, Is.EqualTo(2));
            c.AssertKept("朝の自動保存");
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
            c.Up('E');
            LoseAndRegain(c, away);
            c.Frames(3);
            Assert.That((c.Flow.Screen, c.Cursor), Is.EqualTo(before));
        }

        /// <summary>農場で押したまま店に入り、店でも方向を押したままフォーカスを失って戻り、店を出る。入店で保持を消し、店の方向は保持にしない。</summary>
        [Test]
        public void ADirectionHeldIntoOrInsideTheShopDoesNotMoveOnTheFarm([Values(false, true)] bool away)
        {
            var flow = AppLab.NewFlow();
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, 16, 3, Dir.Right);
            flow.Press(InputButton.Right, 1);
            flow.Press(InputButton.Use);
            flow.FlushIntents();
            Assert.That((flow.Screen, flow.HeldDir), Is.EqualTo((FlowScreen.Farm, (int)Dir.Right)), "農場で押したまま");
            flow.StepTicks(1);
            Assert.That((flow.Screen, flow.HeldDir, flow.Pending.Count), Is.EqualTo((FlowScreen.Shop, Farmer.NoDir, 0)));

            flow.Press(InputButton.Left, 2);
            flow.Press(InputButton.Down, 3);
            flow.StepTicks(1);
            Assert.That((flow.ShopCursor, flow.HeldDir), Is.EqualTo((1, Farmer.NoDir)), "店の方向は選ぶだけ");
            if (away)
            {
                flow.OnFocusChanged(false);
                flow.StepTicks(3);
                flow.OnFocusChanged(true);
            }

            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            var farmer = flow.State!.Farmer;
            var before = (farmer.X, farmer.Y, farmer.Facing);
            flow.StepTicks(60);
            Assert.That((flow.Screen, flow.HeldDir, flow.Pending.Count), Is.EqualTo((FlowScreen.Farm, Farmer.NoDir, 0)));
            Assert.That((farmer.X, farmer.Y, farmer.Facing), Is.EqualTo(before), "押し直すまで歩かない");

            flow.Release(InputButton.Left, 2);
            flow.Press(InputButton.Left, 2);
            flow.StepTicks(60);
            Assert.That(farmer.X, Is.LessThan(before.X), "押し直せば歩く");
        }
    }
}
