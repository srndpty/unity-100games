using System;
using Game.Core;
using NUnit.Framework;
using Case = Game.App.Tests.FocusConfirmTests.Case;

namespace Game.App.Tests
{
    /// <summary>
    /// 失う物のある確認で、1 台目のキーボードが方向・Esc・Enter を押したままだと、2 台目の同じキーの取消が失われて次の決定が承認になる不具合（3E10-07）と、
    /// 端末が採用しない古い方向・決定を黙って捨てると、続く決定が承認になる不具合（3E10-11）。
    /// </summary>
    public sealed class DeviceConfirmTests
    {
        private const long A = 1;
        private const long B = 2;

        private static readonly string[] _kinds = { "NewValid", "NewBroken", "NewFromResult", "SaveTitle", "Leave" };

        private static InputButton Button(char button) => button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel };

        // 端末が違っても、割り当ての番号は同じ（Unity 層と同じ形）。
        private static void Key(Case c, char button, bool down, long device, double at, int slot)
        {
            if (down) { c.Flow.Press(Button(button), slot, at, device); }
            else { c.Flow.Release(Button(button), slot, at, device); }
        }

        private static double Now(Case c) => c.Clock += 0.01;

        private static void Late(Case c, char button, double at) => c.Flow.Enqueue(Intent.LatePress(Button(button), at));

        private static void Apply(Case c)
        {
            c.Clock += 0.01;
            c.Apply();
        }

        private static void Draw(Case c) => c.Draw();

        private static void Frame(Case c) => c.Frame();

        private static void Press(Case c, char button, double at, long device = B)
        {
            Key(c, button, true, device, at, 0);
            Key(c, button, false, device, at, 0);
        }

        private static void Hold(Case c, char button, bool down, long device = A, int slot = 0)
        {
            Key(c, button, down, device, Now(c), slot);
            Apply(c);
        }

        private static void Tap(Case c, char button, long device = B)
        {
            Press(c, button, Now(c), device);
            Apply(c);
        }

        private static Case Ask(string kind, bool yes = true, bool rest = true)
        {
            var c = Case.At(kind);
            Open(c, rest);
            if (yes)
            {
                Tap(c, 'D');
                Assert.That(c.Cursor, Is.EqualTo(1));
                Frame(c);
            }

            return c;
        }

        private static void Open(Case c, bool rest = true)
        {
            c.Ask();
            c.Begin();
            Frame(c);
            for (var i = 0; rest && i < 40; i++) { Frame(c); }
        }

        private static void ChooseAgainAndApprove(Case c)
        {
            Frame(c);
            Tap(c, 'D');
            Assert.That(c.Cursor, Is.EqualTo(1));
            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>端末が採用しない古い方向は、届いた順に依らず承認を止めて「やめる」へ戻す。描き直した後に選び直した承認は 1 回で効く。</summary>
        [Test]
        public void ALateDirectionStopsTheApproval([ValueSource(nameof(_kinds))] string kind, [Values('U', 'D')] char button, [Values] bool registeredLast)
        {
            var c = Ask(kind);
            var now = Now(c);
            if (registeredLast) { Press(c, 'E', now + 0.002); }
            Late(c, button, now);
            if (!registeredLast) { Press(c, 'E', now + 0.002); }
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "「やめる」へ戻す");

            // 描き直す前の選び直しは、戻った選択を見て押したものではない。
            Tap(c, 'D');
            Assert.That(c.Cursor, Is.Zero);
            Tap(c, 'E');
            c.AssertStillAsking();
            ChooseAgainAndApprove(c);
        }

        /// <summary>描き直す前に押した選び直しと決定が、描いた後に届いても、戻った選択を見て押したものではない。</summary>
        [Test]
        public void AnAnswerFromBeforeTheRedrawDoesNotApprove([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            Late(c, 'U', Now(c));
            Apply(c);
            var before = Now(c);
            Frame(c);
            Press(c, 'D', before + 0.001);
            Press(c, 'E', before + 0.002);
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "描いた後の決定だけでは承認しない");
            ChooseAgainAndApprove(c);
        }

        /// <summary>
        /// 「やめる」へ戻した確認を描き直す前に押した方向は、戻った選択を見て押したものではない。届くのが描いた後でも使わない。
        /// 描いた後の決定だけでは承認にならず、「やめる」への答えになる。
        /// </summary>
        [Test]
        public void ADirectionFromBeforeTheRedrawDoesNotChooseAgain(
            [ValueSource(nameof(_kinds))] string kind, [Values] bool byDecision,
            [Values("before", "otherTick", "sameUpdate", "reversed", "sameTime", "sameTimeReversed", "delivered", "olderAfter", "three", "up", "alias", "oneDevice", "held", "focus", "use")] string how)
        {
            var c = Ask(kind);
            var t = Now(c);
            if (byDecision)
            {
                // 選び直しより古い決定が届くと、何を選んでいたか分からない。
                Press(c, 'U', t + 0.001);
                Press(c, 'D', t + 0.002);
                Apply(c);
                Assert.That(c.Cursor, Is.EqualTo(1));
            }

            var doubtAt = byDecision ? t : t + 0.003;
            var at = t + 0.004;
            void Doubt() => Late(c, byDecision ? 'E' : 'U', doubtAt);
            switch (how)
            {
                case "otherTick":
                    Doubt();
                    Apply(c);
                    for (var i = 0; i < 3; i++) { Apply(c); }
                    Press(c, 'D', Now(c));
                    Apply(c);
                    break;
                case "sameUpdate":
                    Doubt();
                    Press(c, 'D', at);
                    Apply(c);
                    break;
                case "reversed":
                    Press(c, 'D', at);
                    Doubt();
                    Apply(c);
                    break;
                case "sameTime":
                    Doubt();
                    Press(c, 'D', doubtAt);
                    Apply(c);
                    break;
                case "sameTimeReversed":
                    Press(c, 'D', doubtAt);
                    Doubt();
                    Apply(c);
                    break;
                case "delivered":
                    Doubt();
                    Apply(c);
                    Frame(c);
                    Press(c, 'D', at);
                    Apply(c);
                    break;
                default:
                    Doubt();
                    Apply(c);
                    if (how == "held") { Key(c, 'D', true, B, at, 0); }
                    else if (how == "alias")
                    {
                        Key(c, 'D', true, B, at, 1);
                        Key(c, 'D', false, B, at, 1);
                    }
                    else { Press(c, how == "up" ? 'U' : 'D', at, how == "oneDevice" ? A : B); }
                    if (how == "three")
                    {
                        Press(c, 'U', at + 0.001);
                        Press(c, 'D', at + 0.002);
                    }

                    Apply(c);
                    if (how == "olderAfter")
                    {
                        Late(c, 'U', t - 0.001);
                        Apply(c);
                    }
                    else if (how == "focus")
                    {
                        c.Focus(false);
                        c.Focus(true);
                    }

                    break;
            }

            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "描く前の方向で「はい」へ動かさない");
            Frame(c);
            if (how == "held")
            {
                Key(c, 'D', false, B, Now(c), 0);
                Apply(c);
            }

            Assert.That(c.Cursor, Is.Zero);
            if (how == "use") { c.Flow.Press(InputButton.Use, 0, Now(c), B); }
            else { Press(c, 'E', Now(c)); }
            Apply(c);
            c.AssertCancelled();
        }

        /// <summary>描き直す前の方向を使わなくても、キーの保持と解放は覚える。描いた後の新しい方向と決定は 1 回で承認する。</summary>
        [Test]
        public void AFreshDirectionAfterTheRedrawApproves([ValueSource(nameof(_kinds))] string kind, [Values("released", "holding", "otherDevice", "otherKey")] string how)
        {
            var c = Ask(kind);
            var now = Now(c);
            Late(c, 'U', now);
            Key(c, 'D', true, B, now + 0.001, 0);
            if (how == "released") { Key(c, 'D', false, B, now + 0.002, 0); }
            Apply(c);
            Frame(c);
            Assert.That(c.Cursor, Is.Zero);
            if (how == "holding") { Hold(c, 'D', false, B); }
            Hold(c, 'D', true, how == "otherDevice" ? A : B, how == "otherKey" ? 1 : 0);
            Assert.That(c.Cursor, Is.EqualTo(1));
            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>描き直した時刻の直前の方向は当てず、ちょうど・直後の方向は当てる（隣り合う倍精度の値で区別する）。</summary>
        [Test]
        public void TheDrawDecidesWhichDirectionsCount([ValueSource(nameof(_kinds))] string kind, [Values(-1, 0, 1)] int step, [Values] bool doubted)
        {
            var c = Ask(kind, yes: doubted);
            if (doubted) { Late(c, 'U', Now(c)); }
            else
            {
                c.Focus(false);
                c.Focus(true);
            }

            Apply(c);
            Draw(c);
            var drawn = c.Clock;
            Press(c, 'D', BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(drawn) + step));
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.EqualTo(step < 0 ? 0 : 1));
        }

        /// <summary>選び直しより前の時刻の方向が遅れて届いても、選び直した承認を止めない。</summary>
        [Test]
        public void AFreshChoiceIsNotStoppedByAnOlderDirection([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var old = Now(c);
            Frame(c);
            Tap(c, 'D');
            Late(c, 'U', old);
            Apply(c);
            Assert.That(c.Cursor, Is.EqualTo(1));
            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>「やめる」を選んでいる間の古い決定は取消にする。捨てると、続く「下 → 決定」が承認になる。届いた順ではなく押した時刻の順に効かせる。</summary>
        [Test]
        public void ALateDecisionOnNoCancels([ValueSource(nameof(_kinds))] string kind, [Values] bool registeredLast)
        {
            var c = Ask(kind, yes: false);
            var now = Now(c);
            if (!registeredLast) { Late(c, 'E', now); }
            Press(c, 'D', now + 0.001);
            Press(c, 'E', now + 0.002);
            if (registeredLast) { Late(c, 'E', now); }
            Apply(c);
            c.AssertCancelled();
        }

        /// <summary>「はい」を選んでいる間の古い決定は、何度届いても承認にも取消にもしない。今の決定は 1 回で承認する。</summary>
        [Test]
        public void ALateDecisionOnYesDoesNothing([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            for (var i = 0; i < 3; i++)
            {
                Late(c, 'E', Now(c));
                Apply(c);
                Frame(c);
                c.AssertStillAsking();
                Assert.That(c.Cursor, Is.EqualTo(1));
            }

            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>押した時に何を選んでいたか分からない決定は、取消だったかもしれない。確認を残して「やめる」へ戻し、描き直す前の決定を止める。</summary>
        [Test]
        public void ALateDecisionWithAnUnknownChoiceStopsTheApproval(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("doubt", "doubtOnNo", "olderThanDirection", "lateDirectionAfter", "directionAfter", "decisionAfter", "olderDirectionAfter", "sameDirection")] string how)
        {
            var c = Ask(kind, yes: how is "doubt" or "lateDirectionAfter" or "directionAfter");
            var now = Now(c);
            switch (how)
            {
                case "olderThanDirection":
                    // 下を先に当てた後で、それより前に押した決定が届く。
                    Press(c, 'D', now + 0.001);
                    Apply(c);
                    Late(c, 'E', now);
                    break;
                case "decisionAfter":
                    // 遅れて届いたのは、端末にとっては今の決定（別の端末の順序の入れ替わり）。
                    Press(c, 'D', now + 0.001);
                    Apply(c);
                    Press(c, 'E', now, A);
                    break;
                case "olderDirectionAfter":
                    // 上 → 下 → 決定のうち、下・決定・上の順に届く。決定は「やめる」へのものだった。
                    Press(c, 'D', now + 0.001);
                    Apply(c);
                    Late(c, 'E', now + 0.002);
                    Apply(c);
                    Late(c, 'U', now);
                    break;
                case "sameDirection":
                    Press(c, 'D', now);
                    Apply(c);
                    Late(c, 'U', now);
                    break;
                case "lateDirectionAfter":
                case "directionAfter":
                    // 「はい」への決定とみなした後で、それより前の方向が届く。
                    Late(c, 'E', now + 0.002);
                    Apply(c);
                    if (how == "directionAfter") { Press(c, 'U', now); }
                    else { Late(c, 'U', now); }
                    break;
                default:
                    Late(c, 'U', now);
                    Late(c, 'E', now + 0.001);
                    break;
            }

            var at = Now(c) + 0.003;
            Press(c, 'D', at);
            Press(c, 'E', at + 0.001);
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
            ChooseAgainAndApprove(c);
        }

        /// <summary>同じ時刻の「古い方向と古い決定」「今の方向と古い決定」も、どちらが先か分からないので承認にしない。</summary>
        [Test]
        public void TheSameTimeIsAlsoUnknown([ValueSource(nameof(_kinds))] string kind, [Values] bool late)
        {
            var c = Ask(kind);
            var now = Now(c);
            Late(c, 'E', now);
            if (late) { Late(c, 'U', now); }
            else { Press(c, 'U', now); }
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "「やめる」へ戻す");
            ChooseAgainAndApprove(c);
        }

        /// <summary>選んでいた物が分からなくなっても、取消はすぐ効く。</summary>
        [Test]
        public void CancelWorksDuringTheDoubt([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            Late(c, 'U', Now(c));
            Apply(c);
            Tap(c, 'X');
            c.AssertCancelled();
        }

        /// <summary>遅れて届いた決定が同じフレームに 2 つあっても、取消は 1 回だけ。2 つ目を、戻った画面のメニューの決定にしない。</summary>
        [Test]
        public void ALateDecisionCancelsOnlyOnce([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            var now = Now(c);
            Late(c, 'E', now);
            Late(c, 'E', now + 0.001);
            Apply(c);
            c.AssertCancelled();
            for (var i = 0; i < 40; i++) { Frame(c); }
            Late(c, 'E', Now(c));
            Late(c, 'D', Now(c));
            var cursor = c.Cursor;
            Apply(c);
            Assert.That((c.Asking, c.Cursor), Is.EqualTo((false, cursor)), "確認の外では、古い入力を当てない");
            c.AssertKept();
        }

        /// <summary>前の確認で覚えた時刻と、確認を開く前・受付待ちの間に押した決定は、今の確認に効かせない。</summary>
        [Test]
        public void ALateDecisionBelongsToItsOwnQuestion([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            Late(c, 'E', Now(c) + 100);
            Late(c, 'U', Now(c) + 100);
            Apply(c);
            Tap(c, 'X');
            for (var i = 0; i < 40; i++) { Frame(c); }
            Open(c, rest: false);
            Late(c, 'E', Now(c));
            Apply(c);
            c.AssertStillAsking();
            for (var i = 0; i < 40; i++) { Frame(c); }
            Tap(c, 'D');
            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>入力の受け口が止まったら、当てていない入力と「はい」の選択を捨てる。確認の画面・守る物は変えず、選び直せば 1 回で承認する。</summary>
        [Test]
        public void ResettingTheInputReturnsToNo([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            Press(c, 'E', Now(c));
            c.Flow.ResetInput();
            Tap(c, 'D');
            Tap(c, 'E');
            Assert.That(c.Cursor, Is.Zero, "描き直すまで受け付けない");
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
            ChooseAgainAndApprove(c);
        }

        /// <summary>歩いている間に別の端末の同じ向きを離しても止まらず、全て離すと止まる。</summary>
        [Test]
        public void WalkingContinuesUntilEveryKeyboardReleases()
        {
            var f = AppLab.NewFlow();
            f.Advance(0);
            AppLab.StartFarm(f);
            f.Press(InputButton.Left, 1, 0.01, A);
            f.Press(InputButton.Left, 1, 0.02, B);
            f.Release(InputButton.Left, 1, 0.03, B);
            f.Advance(0.05);
            Assert.That(f.HeldDir, Is.EqualTo((int)Dir.Left), "1 台目の保持が残る");
            f.Release(InputButton.Left, 1, 0.06, A);
            f.Advance(0.1);
            Assert.That(f.HeldDir, Is.EqualTo(Farmer.NoDir), "全て離すと止まる");

            f.Press(InputButton.Left, 1, 0.11, A);
            f.Advance(0.12);
            f.ResetInput();
            Assert.That(f.HeldDir, Is.EqualTo(Farmer.NoDir), "無効の間の解放は届かないので、歩き続けない");
            f.Press(InputButton.Left, 1, 0.13, A);
            f.Advance(0.15);
            Assert.That(f.HeldDir, Is.EqualTo((int)Dir.Left));
        }
    }
}
