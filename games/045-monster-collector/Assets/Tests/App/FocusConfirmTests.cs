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
        private static readonly string[] _kinds = { "AdvValid", "AdvBroken", "AdvVanished", "RecTitle", "RecResult" };
        private static readonly string[] _pending = { "nothing", "escape", "direction", "directionNo", "decision", "heldDirection", "heldDecision" };

        /// <summary>確認ごとの、開き方・守る物・承認の結果。</summary>
        internal sealed class Case
        {
            public ProbeStore Store { get; } = new();
            public ProbeStore Other { get; } = new();
            public KeeperFlow Flow = null!;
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
                if (kind.StartsWith("Adv", StringComparison.Ordinal))
                {
                    var broken = kind == "AdvBroken";
                    c.Store.Content = broken ? SaveSteps.BrokenSave : SaveSteps.Adventure(5);
                    c.Store.ReadFailure = broken || title ? null : SaveSteps.Locked;
                    if (title) { c.Flow = SaveSteps.NewFlow(c.Store, c.Other); return c; }
                    c.Flow = SaveSteps.AtCenter(c.Store, c.Other);
                    c.Store.ReadFailure = null;
                    if (kind == "AdvVanished") { c.Store.Content = null; }
                }
                else
                {
                    c.Store.Content = SaveSteps.BrokenRecords;
                    c.Flow = SaveSteps.NewFlow(c.Other, c.Store);
                    if (kind == "RecResult") { SaveSteps.QuickClear(c.Flow); }
                }

                return c;
            }

            public void Ask()
            {
                if (Kind.StartsWith("Adv", StringComparison.Ordinal)) { SaveSteps.AskOverwrite(Flow); }
                else { SaveSteps.Choose(Flow, SaveSteps.Remake); }
            }

            public bool Asking => Flow.Screen is FlowScreen.RecordConfirm or FlowScreen.SaveOverwriteConfirm;
            public int Cursor => Flow.Cursor;
            public int Version => Flow.ConfirmationVersion;
            private string World() => $"{Flow.World?.Hash()}/{SaveSteps.Numbers(Flow.Records)}/{Flow.HasUnsavedRecords}";
            private void AssertResult()
            {
                if (Kind.StartsWith("Rec", StringComparison.Ordinal)) { Assert.That((SaveSteps.Decode(Store.Content).Clears, Flow.HasUnsavedRecords), Is.EqualTo((Kind == "RecResult" ? 1 : 0, false)), "二重に数えない"); }
                else { Assert.That(SaveSteps.NewFlow(Store).HasSave, Is.True); }
            }

            public void Down(char button, int device = 1) => Flow.Press(button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel }, device);

            public void Up(char button, int device = 1) => Flow.Release(button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel }, device);

            public void Apply() => Flow.FlushIntents();

            public void Frame() => Flow.StepTicks(1);

            public void Focus(bool on) => Flow.OnFocusChanged(on);

            public void Tap(char button, int device = 2)
            {
                Down(button, device);
                Up(button, device);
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
            c.Frames(early ? 18 : 20);
            c.Tap('E');
            if (early) { c.AssertStillAsking(); }
            else { c.AssertCancelled(); }
        }

        /// <summary>待ちを方向で解いた後にフォーカスを失っても、待ちは戻らない。</summary>
        [Test]
        public void AWaitEndedByADirectionStaysEnded([ValueSource(nameof(_kinds))] string kind, [Values] bool approve)
        {
            var c = Ask(kind, yes: true, rest: false);
            Assert.That(c.Flow.DecisionWaiting, Is.False);
            LoseAndRegain(c);
            c.Frame();
            Assert.That(c.Flow.DecisionWaiting, Is.False);
            if (approve) { c.Tap('D'); }
            c.Tap('E');
            if (approve) { c.AssertApproved(); }
            else { c.AssertCancelled(); }
        }

        /// <summary>見ていない間にセーブが替わったら、選び直した承認でも書かずに残す。</summary>
        [Test]
        public void AReplacedSaveIsNotOverwrittenAfterTheReturn()
        {
            var c = Ask("AdvValid");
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
            var c = Case.At("AdvValid", title: true);
            c.Frames(40);
            if (moved) { c.Tap('D'); }
            var before = (c.Flow.Screen, c.Cursor);
            c.Down('E');
            c.Up('E');
            LoseAndRegain(c, away);
            c.Frames(3);
            Assert.That((c.Flow.Screen, c.Cursor), Is.EqualTo(before));
        }

        /// <summary>未保存のクリアは、確認の途中でフォーカスを失ってやめても残り、後から 1 回だけ数える。</summary>
        [Test]
        public void TheUnsavedClearIsKeptForTheNextTry([Values] bool readable)
        {
            var c = Ask("RecResult");
            Assert.That(c.Flow.HasUnsavedRecords, Is.True);
            c.Down('X');
            c.Up('X');
            LoseAndRegain(c);
            c.Frame();
            c.Tap('E');
            c.AssertCancelled();
            Assert.That(c.Flow.HasUnsavedRecords, Is.True);
            if (readable)
            {
                // 見ていない間に元の記録が戻ったら、作り直さずに足す。
                c.Store.Content = Records(3);
            }

            c.Ask();
            if (c.Asking)
            {
                c.Frames(40);
                c.Tap('D');
                c.Tap('E');
            }

            Assert.That((SaveSteps.Decode(c.Store.Content).Clears, c.Flow.HasUnsavedRecords), Is.EqualTo((readable ? 4 : 1, false)));
        }

        private static string Records(int clears)
        {
            var store = new ProbeStore();
            var f = SaveSteps.NewFlow(records: store);
            for (var i = 0; i < clears; i++) { SaveSteps.QuickClear(f); }
            return store.Content!;
        }
    }
}
