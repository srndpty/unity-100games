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

        private static readonly string[] _kinds = { "AdvValid", "AdvBroken", "AdvVanished", "RecTitle", "RecResult" };

        private static InputButton Button(char button) => button switch { 'U' => InputButton.Up, 'D' => InputButton.Down, 'E' => InputButton.Confirm, _ => InputButton.Cancel };

        // 端末が違っても、割り当ての番号は同じ（Unity 層と同じ形）。
        private static void Key(Case c, char button, bool down, long device, double at, int slot) =>
            c.Flow.Enqueue(new Intent(Button(button), slot, down, device), at);

        private static double Now(Case c) => 100 + (c.Flow.TotalTicks / 60d);

        private static void Late(Case c, char button, double at) => c.Flow.Enqueue(new Intent(Button(button), 0, true, late: true), at);

        private static void Apply(Case c) => c.Flow.FlushIntents();

        private static void Draw(Case c) => c.Flow.MarkConfirmationDrawn(Now(c));

        private static void Frame(Case c)
        {
            c.Frame();
            Draw(c);
        }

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

        /// <summary>1 台目が押したままでも、2 台目の「やめる」への方向は 1 回で効く。続く決定は承認にならない。</summary>
        [Test]
        public void AnotherKeyboardMovesWhileTheFirstHolds([ValueSource(nameof(_kinds))] string kind, [Values('U', 'D')] char button)
        {
            var c = Ask(kind, yes: false);
            Hold(c, button, true);
            if (c.Cursor == 0) { Tap(c, 'D'); }
            Assert.That(c.Cursor, Is.EqualTo(1));
            Tap(c, button);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero, "2 台目の方向が効く");
            Tap(c, 'E');
            c.AssertCancelled();
        }

        /// <summary>片方を離しても、もう片方の保持は残る。残った端末の同じ押下は二度効かず、離した端末は押し直せる。</summary>
        [Test]
        public void ReleasingOneKeyboardKeepsTheOther([ValueSource(nameof(_kinds))] string kind, [Values] bool releaseFirst)
        {
            var c = Ask(kind, yes: false);
            Hold(c, 'D', true, A);
            Hold(c, 'D', true, B);
            Assert.That(c.Cursor, Is.Zero, "それぞれ 1 回ずつ動く");
            var left = releaseFirst ? B : A;
            Hold(c, 'D', false, releaseFirst ? A : B);
            Hold(c, 'D', true, left);
            Assert.That(c.Cursor, Is.Zero, "押したままの重複は効かない");
            Hold(c, 'D', true, releaseFirst ? A : B);
            Assert.That(c.Cursor, Is.EqualTo(1), "離した端末は押し直せる");
            Tap(c, 'X');
            c.AssertCancelled();
        }

        /// <summary>確認では、同じ端末の別の物理キー（矢印と WASD）も選び直しとして当てる。捨てると、続く決定が承認になる。</summary>
        [Test]
        public void AnAliasOfOneKeyboardAlsoMoves([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false);
            Hold(c, 'D', true);
            Hold(c, 'D', true, slot: 1);
            Assert.That(c.Cursor, Is.Zero);
            Tap(c, 'E');
            c.AssertCancelled();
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
            [Values("before", "otherTick", "sameUpdate", "reversed", "sameTime", "sameTimeReversed", "delivered", "olderAfter", "three", "up", "alias", "oneDevice", "held", "focus", "left", "right")] string how)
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
                    for (var i = 0; i < 3; i++) { c.Frame(); }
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
                case "left":
                case "right":
                    Doubt();
                    Apply(c);
                    c.Flow.Enqueue(new Intent(how == "left" ? InputButton.Left : InputButton.Right, 0, true, B), at);
                    c.Flow.Enqueue(new Intent(how == "left" ? InputButton.Left : InputButton.Right, 0, false, B), at);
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
            Tap(c, 'E');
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

        /// <summary>受付待ちの間に選択を戻したら、描き直す前の方向では待ちを解かない。描いた後の方向は解く。押している向きは覚える。</summary>
        [Test]
        public void ADirectionFromBeforeTheRedrawDoesNotEndTheWait([ValueSource(nameof(_kinds))] string kind, [Values] bool fresh)
        {
            var c = Ask(kind, yes: false, rest: false);
            Assert.That(c.Flow.DecisionWaiting, Is.True);
            Late(c, 'U', Now(c));
            Key(c, 'D', true, B, Now(c), 0);
            Apply(c);
            Assert.That((c.Cursor, c.Flow.DecisionWaiting, c.Flow.HeldDirection), Is.EqualTo((0, true, (Direction?)Direction.Down)));
            Hold(c, 'D', false, B);
            Assert.That(c.Flow.HeldDirection, Is.Null);
            Frame(c);
            if (fresh) { Tap(c, 'D'); }
            Tap(c, 'E');
            if (fresh)
            {
                c.AssertApproved();
                return;
            }

            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
        }

        /// <summary>使わなかった方向を、待ちを解いた方向とみなさない。それより古い決定が選び直しの後に届いたら、何を選んでいたか分からないので「やめる」へ戻す。</summary>
        [Test]
        public void AnIgnoredDirectionDoesNotHideAnOlderDecision([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false, rest: false);
            var now = Now(c);
            Late(c, 'U', now);
            Press(c, 'D', now + 0.002);
            Apply(c);
            Assert.That((c.Cursor, c.Flow.DecisionWaiting), Is.EqualTo((0, true)));
            for (var i = 0; i < 40; i++) { Frame(c); }
            Assert.That(c.Flow.DecisionWaiting, Is.False);
            Tap(c, 'D');
            Assert.That(c.Cursor, Is.EqualTo(1));
            Late(c, 'E', now + 0.001);
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
            ChooseAgainAndApprove(c);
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
            Hold(c, 'U', true);
            Tap(c, 'D');
            Press(c, 'E', Now(c));
            c.Flow.ResetInput();
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.Zero);
            ChooseAgainAndApprove(c);
        }

        /// <summary>確認を開く決定と同じ列に並んだ古い決定は、前のメニューのもの。開いた確認には効かせない。</summary>
        [Test]
        public void ALateDecisionQueuedBeforeTheQuestionIsStale([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind);
            var f = c.Flow;
            Tap(c, 'X');
            c.AssertCancelled();
            for (var i = 0; i < 40; i++) { Frame(c); }
            MoveToTheItem(c);
            f.Enqueue(new Intent(InputButton.Confirm, 0, true, B));
            Late(c, 'U', Now(c));
            f.FlushIntents();
            Assert.That((c.Asking, c.Cursor), Is.EqualTo((true, 0)));
            Tap(c, 'D');
            Tap(c, 'E');
            Assert.That(c.Asking, Is.False, "描き直しを待たせない");
        }

        private static void MoveToTheItem(Case c)
        {
            var label = c.Kind[0] == 'A' ? SaveSteps.SaveItem : SaveSteps.Remake;
            if (c.Flow.Cursor != SaveSteps.IndexOf(c.Flow, label)) { SaveSteps.MoveTo(c.Flow, label); }
        }

        /// <summary>受付待ちの間に押した決定は、待ちを解いた「下」の後に届いても、なかったことにする。続く承認を止めない。</summary>
        [Test]
        public void ALateDecisionFromTheWaitIsIgnored([ValueSource(nameof(_kinds))] string kind)
        {
            var c = Ask(kind, yes: false, rest: false);
            var waiting = Now(c);
            Frame(c);
            Assert.That(c.Flow.DecisionWaiting, Is.True);
            Tap(c, 'D');
            Late(c, 'E', waiting);
            Apply(c);
            c.AssertStillAsking();
            Assert.That(c.Cursor, Is.EqualTo(1));
            Tap(c, 'E');
            c.AssertApproved();
        }

        /// <summary>ふだんの移動とメニュー：1 台の同じ向きの別のキーは押し直しにしない。別の端末は 1 回ずつ動く。片方を離しても歩く向きは残る。</summary>
        [Test]
        public void OrdinaryMenusCountOneKeyboardOnce()
        {
            var c = Case.At("RecTitle");
            var f = c.Flow;
            var count = f.Items.Count;
            Assert.That(count, Is.GreaterThan(2));
            Hold(c, 'D', true);
            Hold(c, 'D', true, slot: 1);
            Assert.That(f.Cursor, Is.EqualTo(1), "1 台の別名キーは 1 回");
            Hold(c, 'D', true, B);
            Assert.That(f.Cursor, Is.EqualTo(2 % count), "別の端末は別の押下");
        }

        /// <summary>歩いている間に別の端末の同じ向きを離しても止まらず、全て離すと止まる。</summary>
        [Test]
        public void WalkingContinuesUntilEveryKeyboardReleases()
        {
            var f = SaveSteps.NewFlow();
            SaveSteps.StartNew(f);
            SaveSteps.Read(f);
            f.Enqueue(new Intent(InputButton.Left, 0, true, A));
            f.Enqueue(new Intent(InputButton.Left, 0, true, B));
            f.Enqueue(new Intent(InputButton.Left, 0, false, B));
            f.FlushIntents();
            Assert.That(f.HeldDirection, Is.EqualTo(Direction.Left), "1 台目の保持が残る");
            f.Enqueue(new Intent(InputButton.Left, 0, false, A));
            f.FlushIntents();
            Assert.That(f.HeldDirection, Is.Null, "全て離すと止まる");
        }
    }
}
