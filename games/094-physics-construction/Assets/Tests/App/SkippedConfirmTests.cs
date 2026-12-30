using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 「最初から」「セーブ」「保存せずに戻る」などの確認で処理落ちし、飛ばした Tick の間の取消・方向が失われて、後の承認だけが効く不具合（3E10-03）。
    /// 守る物は確認ごとに違うので、やめた後に続けた進行と自動保存まで確かめる。
    /// </summary>
    public sealed class SkippedConfirmTests
    {
        private const int A = 1;
        private const int B = 101;
        private const int Limit = 8;

        /// <summary>1 秒の処理落ちで飛ばす区間の始めと終わり。</summary>
        private const double SkipFrom = 0;
        private const double SkipTo = 52 / 60d;

        /// <summary>飛ばした区間のすぐ後の決定を処理する Advance の終わり。</summary>
        private const double Drawn = 1.008;

        private static readonly string[] _kinds = { "NewValid", "OverValid", "OverBroken", "OverTitle", "Leave", "ResultLeave", "ResultRestart" };

        /// <summary>確認ごとの、開き方・守る物・承認の結果。</summary>
        internal sealed class Case
        {
            public ProbeStore Store { get; } = new();
            public ContraptionFlow Flow = null!;
            public string Kind = string.Empty;
            private string _item = string.Empty;
            private string? _original;
            private string _world = string.Empty;
            private FlowScreen _from;
            private int _writes;
            private int _deletes;

            public static Case Make(string kind)
            {
                var c = new Case { Kind = kind };
                var saved = SaveSteps.Saved(true, false, false);
                if (kind.StartsWith("Result", StringComparison.Ordinal))
                {
                    c.Flow = SaveSteps.FailedResult(c.Store);
                    c.Store.Memory.WriteFailure = null;
                    c._item = kind == "ResultLeave" ? Texts.ToTitle : Texts.PlayAgain;
                }
                else
                {
                    c.Store.Memory.Content = kind == "OverBroken" ? SaveSteps.Broken : saved;
                    c.Store.ReadFailure = kind is "OverValid" or "OverTitle" or "Leave" ? SaveSteps.Locked : null;
                    c.Flow = SaveSteps.NewFlow(c.Store);
                    c._item = Texts.NewRun;
                    if (kind != "NewValid")
                    {
                        SaveSteps.StartNew(c.Flow);
                        c.Store.ReadFailure = null;
                        SaveSteps.Place(c.Flow, 1, 5, Part.Wood);
                        SaveSteps.Tap(c.Flow, FlowKey.Back);
                        c._item = kind switch { "OverTitle" => Texts.SaveAndTitle, "Leave" => c.Flow.CurrentItems[^1], _ => Texts.Save };
                    }
                }

                c.Begin();
                return c;
            }

            public void Ask(bool rest = true)
            {
                SaveSteps.Pick(Flow, _item);
                SaveSteps.AssertAsking(Flow);
                if (rest) { SaveSteps.Wait(Flow); }
            }

            private string World() => Kind == "NewValid" ? string.Empty : SaveSteps.Encode(Flow);

            /// <summary>やめた後も、守った進行から続けられ、次の自動保存でその進行が残る。</summary>
            private void GoOn()
            {
                if (Kind.StartsWith("Result", StringComparison.Ordinal))
                {
                    Assert.That(Flow.SaveFailed, Is.True);
                    SaveSteps.Pick(Flow, Flow.CurrentItems[0]);
                    AssertStored(1);
                    return;
                }

                if (Kind == "NewValid")
                {
                    SaveSteps.Pick(Flow, Texts.Continue);
                    Assert.That((Flow.Screen, Flow.Challenge, Flow.IsCleared(0)), Is.EqualTo((FlowScreen.Edit, 1, true)));
                    AchieveAndSave(1);
                    return;
                }

                SaveSteps.Pick(Flow, Texts.Save);
                SaveSteps.Yes(Flow);
                AssertStored(1);
                SaveSteps.Pick(Flow, Flow.CurrentItems[0]);
                AchieveAndSave(2);
            }

            private void AssertStored(int writes) =>
                Assert.That((Writes, Deletes, Store.Memory.Content), Is.EqualTo((writes, 0, SaveSteps.Encode(Flow))));

            /// <summary>見本の機械で課題を達成し、自動保存の結果を確かめる。</summary>
            private void AchieveAndSave(int writes)
            {
                Achieve();
                AssertStored(writes);
            }

            private void Achieve()
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Edit));
                var design = SampleDesigns.For(Flow.Challenge);
                SaveSteps.Wait(Flow);
                for (var y = 0; y < Machine.Height; y++)
                {
                    for (var x = 0; x < Machine.Width; x++)
                    {
                        if (Flow.Machine.At(x, y) == design.At(x, y)) { continue; }
                        if (design.At(x, y) != Part.Empty) { SaveSteps.Place(Flow, x, y, design.At(x, y)); }
                        else { SaveSteps.Cell(Flow, x, y, erase: true); Flow.StepOneTick(); }
                    }
                }

                SaveSteps.Solve(Flow);
            }

            private void AssertNewRun() =>
                Assert.That((Flow.Screen, Flow.IsCleared(0), Writes, Store.Memory.Content), Is.EqualTo((FlowScreen.Edit, false, 0, _original)));

            public void AssertApproved()
            {
                Assert.That(Deletes, Is.Zero);
                switch (Kind)
                {
                    case "OverValid":
                    case "OverBroken":
                        Assert.That((Flow.Screen, World()), Is.EqualTo((FlowScreen.Paused, _world)));
                        AssertStored(1);
                        break;
                    case "OverTitle":
                        Assert.That((Flow.Screen, Writes, Store.Memory.Content), Is.EqualTo((FlowScreen.Title, 1, _world)));
                        break;
                    case "Leave":
                    case "ResultLeave":
                        Assert.That((Flow.Screen, Writes, Store.Memory.Content), Is.EqualTo((FlowScreen.Title, 0, _original)));
                        break;
                    case "ResultRestart":
                        // 捨てるのは未保存の進行だけ。元のセーブは、上書きを確かめるまで自動保存でも守る。
                        AssertNewRun();
                        Achieve();
                        Assert.That((Writes, Store.Memory.Content), Is.EqualTo((0, _original)));
                        break;
                    default:
                        // 新しく始めただけでは書かない。達成した時の自動保存で置き換える。
                        AssertNewRun();
                        AchieveAndSave(1);
                        break;
                }
            }

            private int Writes => Store.WriteCalls - _writes;

            private int Deletes => Store.DeleteCalls - _deletes;

            private void Begin()
            {
                _original = Store.Memory.Content;
                _writes = Store.WriteCalls;
                _deletes = Store.DeleteCalls;
                _from = Flow.Screen;
                _world = World();
            }

            private void AssertUntouched()
            {
                Assert.That((Writes, Deletes, Store.Memory.Content), Is.EqualTo((0, 0, _original)));
                Assert.That(World(), Is.EqualTo(_world));
            }

            public void AssertStillAsking()
            {
                var flow = Flow;
                Assert.That(flow.Screen == FlowScreen.Confirm, Is.True, flow.Screen.ToString());
                AssertUntouched();
            }

            public void AssertCancelled()
            {
                Assert.That(Flow.Screen, Is.EqualTo(_from));
                AssertUntouched();
                GoOn();
            }

            /// <summary>承認していない。確認が残っていれば、やめて続ける。</summary>
            public void AssertNotApproved()
            {
                var flow = Flow;
                if (flow.Screen == FlowScreen.Confirm)
                {
                    AssertStillAsking();
                    Tap(Flow, FlowKey.Back);
                }

                AssertCancelled();
            }
        }

        private static void Key(ContraptionFlow flow, double time, FlowKey key, bool down, int device = A) =>
            flow.Key(time, key, down, (int)key + device);

        private static void Press(ContraptionFlow flow, double time, FlowKey key, int device = A)
        {
            Key(flow, time, key, true, device);
            Key(flow, time, key, false, device);
        }

        /// <summary>クリックは押した時に成立する。</summary>
        private static void Click(ContraptionFlow flow, double completed, int version, int item, double pressed)
        {
            Assert.That(completed, Is.GreaterThanOrEqualTo(pressed));
            if (version == flow.ScreenVersion) { flow.MenuClick(pressed, item); }
        }

        private static double Now(ContraptionFlow flow) => flow.TimeOf(flow.Tick) + 0.001;

        private static void Tap(ContraptionFlow flow, FlowKey key, int device = B)
        {
            Press(flow, Now(flow), key, device);
            flow.StepOneTick();
        }

        private static void Wait(ContraptionFlow flow, int ticks)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        private static Case Ask(string kind, bool yes = true, bool rest = true)
        {
            var c = Case.Make(kind);
            c.Ask(rest);
            if (yes)
            {
                Tap(c.Flow, FlowKey.Down);
                Assert.That(c.Flow.Cursor, Is.EqualTo(1));
            }

            return c;
        }

        private static void Skip(ContraptionFlow flow, double now)
        {
            var before = flow.Tick;
            flow.Advance(now);
            Assert.That(flow.Tick - before, Is.EqualTo(Limit), "Tick を飛ばしている");
        }

        /// <summary>
        /// 飛ばした区間の取消・方向の後の承認は、1 Tick ずつ進めたときと同じく効かない。
        /// reversed は取消を承認より後に登録する。split は承認が次のフレームで届く。
        /// </summary>
        [Test]
        public void LaterApprovalDoesNotWin(
            [ValueSource(nameof(_kinds))] string kind,
            [Values("escape", "no", "noClick", "direction", "directionNo", "roundTrip", "twoWays")] string action,
            [Values] bool clickAnswer,
            [Values("same", "reversed", "split", "normal")] string advance)
        {
            var c = Ask(kind, yes: action is not ("no" or "noClick" or "roundTrip"));
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var version = flow.ScreenVersion;
            void Cancel()
            {
                switch (action)
                {
                    case "escape": Press(flow, start + 0.5, FlowKey.Back); break;
                    case "no": Press(flow, start + 0.5, FlowKey.Confirm); break;
                    case "noClick": Click(flow, start + 0.5, version, 0, start + 0.5); break;
                    case "roundTrip": Press(flow, start + 0.5, FlowKey.Down); break;
                    case "twoWays":
                        Press(flow, start + 0.5, FlowKey.Down);
                        Press(flow, start + 0.51, FlowKey.Up, B);
                        Press(flow, start + 0.52, FlowKey.Up);
                        Press(flow, start + 0.53, FlowKey.Confirm);
                        break;
                    default:
                        Press(flow, start + 0.5, FlowKey.Up);
                        if (action == "directionNo") { Press(flow, start + 0.5, FlowKey.Confirm); }
                        break;
                }
            }

            void Answer()
            {
                if (action == "roundTrip") { Press(flow, start + 1.002, FlowKey.Up); }
                if (clickAnswer) { Click(flow, start + 1.004, version, 1, start + 1.004); }
                else { Press(flow, start + 1.004, FlowKey.Confirm, B); }
            }

            if (advance == "reversed") { Answer(); }
            Cancel();
            if (advance is "same" or "normal") { Answer(); }
            if (advance != "normal") { Skip(flow, start + 1.008); }
            if (advance == "split") { Answer(); }
            Wait(flow, 70);
            if (clickAnswer && (action is "direction" or "roundTrip" or "side"))
            {
                // 方向では取り消していない。承認の項目を明示的にクリックしたので承認になる。
                c.AssertApproved();
                return;
            }

            if (advance == "normal" || action is "escape" or "no" or "noClick") { c.AssertCancelled(); }
            else { c.AssertNotApproved(); }
        }

        /// <summary>進む Tick が上限の前後でも、飛ばした区間の端でも、取消は失われない。</summary>
        [Test]
        public void CancelAtTheEdgeOfTheSkippedSpan(
            [Values(-1, 0, 1, 60)] int over, [Values("before", "start", "beforeEnd", "end", "afterEnd")] string place, [Values] bool clickAnswer)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var last = flow.TimeOf(flow.Tick + Limit + over);
            var from = start + SkipFrom;
            var to = flow.TimeOf(flow.Tick + Math.Max(over, 0));
            var time = Math.Min(last, Math.Max(start, place switch
            {
                "before" => from - 0.0005,
                "start" => from,
                "beforeEnd" => to - 0.0005,
                "end" => to,
                _ => to + 0.0005,
            }));
            Press(flow, time, FlowKey.Back);
            if (clickAnswer) { Click(flow, last + 0.0007, flow.ScreenVersion, 1, last + 0.0007); }
            else { Press(flow, last + 0.0007, FlowKey.Confirm, B); }
            var before = flow.Tick;
            flow.Advance(last + 0.001);
            Assert.That(flow.Tick - before, Is.EqualTo(Math.Min(Limit, Limit + over)));
            flow.Advance(last + 0.02);
            c.AssertCancelled();
        }

        /// <summary>
        /// 開いた直後の 30 Tick は、飛ばした区間の取消も受け付けず、連打として待ちを延ばす。
        /// remaining は残りの待ち。late は解禁の前に押し、解禁の後に飛ばした区間で届いた取消。
        /// </summary>
        [Test]
        public void GuardStillRefusesASkippedCancel(
            [Values(20, 1, 0)] int remaining, [Values("escape", "no", "noClick", "late")] string action)
        {
            var c = Ask("NewValid", yes: false, rest: false);
            var flow = c.Flow;
            SaveSteps.Wait(flow, ContraptionFlow.GuardTicks - 1 - remaining);
            var start = flow.TimeOf(flow.Tick);
            var time = action == "late" ? start - 0.01 : start + 0.2;
            if (action == "no") { Press(flow, time, FlowKey.Confirm); }
            else if (action == "noClick") { Click(flow, time, flow.ScreenVersion, 0, time); }
            else { Press(flow, time, FlowKey.Back); }
            Skip(flow, start + 0.5);
            if (remaining == 0 && action != "late")
            {
                c.AssertCancelled();
                return;
            }

            c.AssertStillAsking();
            if (remaining > 0)
            {
                Tap(flow, FlowKey.Down);
                Wait(flow, 15);
                Tap(flow, FlowKey.Confirm);
                c.AssertStillAsking();
            }

            SaveSteps.Wait(flow);
            if (flow.Cursor == 0) { Tap(flow, FlowKey.Down); }
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>「はい」を選んだまま待ちの間に飛ばした決定も、連打として待ちを延ばす。</summary>
        [Test]
        public void ASkippedYesStillExtendsTheGuard()
        {
            var c = Ask("NewValid", yes: false, rest: false);
            var flow = c.Flow;
            SaveSteps.Wait(flow, ContraptionFlow.GuardTicks - 21);
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.2, FlowKey.Confirm);
            Skip(flow, start + 0.5);
            Wait(flow, 13);
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            SaveSteps.Wait(flow);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>確認の間に飛ばしたセル・消去・部品・ホイールは、盤にも確認にも効かない。</summary>
        [Test]
        public void SkippedBoardInputsDoNotTouchTheMachine([Values("cell", "erase", "part", "wheel")] string what, [Values] bool cancel)
        {
            var c = Ask("OverValid");
            var flow = c.Flow;
            var selected = flow.Selected;
            var start = flow.TimeOf(flow.Tick);
            if (cancel) { Press(flow, start + 0.3, FlowKey.Back); }
            for (var i = 0; i < 4; i++)
            {
                var time = start + 0.29 + (i * 0.02);
                switch (what)
                {
                    case "cell": flow.CellClick(time, 2, 5, false); break;
                    case "erase": flow.CellClick(time, 1, 5, true); break;
                    case "part": flow.PartClick(time, Part.Wheel); break;
                    default: flow.Wheel(time, 1); break;
                }
            }

            Skip(flow, start + 0.6);
            Wait(flow, 5);
            Assert.That(flow.Selected, Is.EqualTo(selected));
            if (cancel) { c.AssertCancelled(); }
            else { c.AssertStillAsking(); }
        }

        /// <summary>飛ばした後に改めて選び直した承認は 1 回で効く。捨てるのは飛ばした区間の承認と、曖昧な選択への決定だけ。</summary>
        [Test]
        public void AFreshAnswerStillWorks(
            [Values("click", "reselect", "blind", "settled", "approve", "approveClick", "heldEscape", "release",
                "oldScreen", "reopen", "stillHeld", "clock", "focus")] string path)
        {
            var c = Case.Make("NewValid");
            var flow = c.Flow;
            if (path == "heldEscape") { Key(flow, Now(flow), FlowKey.Back, true); flow.StepOneTick(); }
            var titleVersion = flow.ScreenVersion;
            c.Ask();
            Tap(flow, FlowKey.Down);
            if (path == "release")
            {
                Key(flow, Now(flow), FlowKey.Up, true);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.Zero);
            }

            var start = flow.TimeOf(flow.Tick);
            var at = start + 0.3;
            switch (path)
            {
                case "approve": Press(flow, at, FlowKey.Confirm); break;
                case "approveClick": Click(flow, at, flow.ScreenVersion, 1, at); break;
                case "heldEscape": Key(flow, at, FlowKey.Back, true); break;
                case "release": Key(flow, at, FlowKey.Up, false); break;
                case "oldScreen": Click(flow, at, titleVersion, 0, at); break;
                case "reopen": Press(flow, at, FlowKey.Back); break;
                case "stillHeld": Key(flow, at, FlowKey.Back, true); break;
                default: Press(flow, at, FlowKey.Up); break;
            }

            Skip(flow, start + 0.6);
            if (path is "reopen" or "stillHeld")
            {
                Assert.That(flow.Screen == FlowScreen.Confirm, Is.False);
                c.Ask();
                if (path == "stillHeld")
                {
                    // 押したままの Esc は次の確認を取り消さない。離して押し直すと取り消す。
                    Key(flow, Now(flow), FlowKey.Back, true);
                    flow.StepOneTick();
                    c.AssertStillAsking();
                    Key(flow, Now(flow), FlowKey.Back, false);
                    flow.StepOneTick();
                    Press(flow, Now(flow), FlowKey.Back);
                    flow.StepOneTick();
                    c.AssertCancelled();
                    return;
                }

                Tap(flow, FlowKey.Down);
            }

            c.AssertStillAsking();
            switch (path)
            {
                case "click":
                    Click(flow, Now(flow), flow.ScreenVersion, 1, Now(flow));
                    flow.StepOneTick();
                    c.AssertApproved();
                    return;
                case "release":
                    Tap(flow, FlowKey.Down);
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Up, A);
                    Assert.That(flow.Cursor, Is.Zero, "離した後の押し直し");
                    Tap(flow, FlowKey.Down);
                    break;
                case "settled":
                case "clock":
                    // 選び直しは、間を空けるか、時計を合わせ直した後なら 1 回で済む。
                    if (path == "clock") { flow.Start(0); }
                    else { Wait(flow, 31); }
                    Tap(flow, FlowKey.Up);
                    Tap(flow, FlowKey.Down);
                    break;
                case "blind":
                case "reselect":
                case "focus":
                    if (path == "focus")
                    {
                        flow.FocusLost();
                        Assert.That(flow.Cursor, Is.Zero, "選択は「やめる」へ戻る");
                        Tap(flow, FlowKey.Down);
                    }

                    if (path == "blind") { Tap(flow, FlowKey.Up); Tap(flow, FlowKey.Down); }
                    Assert.That(flow.Cursor, Is.EqualTo(1));
                    Tap(flow, FlowKey.Confirm);
                    c.AssertStillAsking();
                    Assert.That(flow.Cursor, Is.Zero, "「やめる」へ戻す");
                    Tap(flow, FlowKey.Down);
                    break;
            }

            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>選び直しとみなすのは、飛ばした区間の終わりから 30 Tick 以後の方向。</summary>
        [Test]
        public void TheChoiceStaysUncertainForThirtyTicks([Values(-1, 0, 1)] int offset)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.5, FlowKey.Up);
            Skip(flow, start + 1.0001);
            var settled = flow.TimeOf(flow.Tick - Limit) + (30 / 60d) + (offset * 0.0002);
            Press(flow, settled - 0.1, FlowKey.Up);
            Press(flow, settled, FlowKey.Down, B);
            Press(flow, settled + 0.1, FlowKey.Confirm);
            while (flow.TimeOf(flow.Tick) < settled + 0.2) { flow.StepOneTick(); }
            if (offset < 0) { c.AssertStillAsking(); }
            else { c.AssertApproved(); }
        }

        /// <summary>1 つのキーの Esc を押したままでも、別のキーの Esc は飛ばした区間で取り消す。</summary>
        [Test]
        public void AnotherKeyCancelsInTheSkippedSpan()
        {
            var c = Case.Make("NewValid");
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Back, true);
            flow.StepOneTick();
            c.Ask();
            Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Back, B);
            Press(flow, start + 0.59, FlowKey.Confirm, 201);
            Skip(flow, start + 0.6);
            Wait(flow, 3);
            c.AssertCancelled();
        }

        /// <summary>方向を押したまま飛ばしても、曖昧な選択では承認にならない。離した後は選び直せる。</summary>
        [Test]
        public void AHeldDirectionIsUncertainUntilReleased([Values] bool releasedInTheSpan)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Key(flow, start + 0.3, FlowKey.Up, true);
            if (releasedInTheSpan) { Key(flow, start + 0.4, FlowKey.Up, false); }
            Skip(flow, start + 0.6);
            Wait(flow, 2);
            Tap(flow, FlowKey.Confirm);
            c.AssertStillAsking();
            if (!releasedInTheSpan) { Key(flow, Now(flow), FlowKey.Up, false); flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Up, A);
            Assert.That(flow.Cursor, Is.EqualTo(1), "離した後の押し直し");
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>飛ばした区間でも、同じ時刻の入力は登録した順に扱う。</summary>
        [Test]
        public void SameTimeKeepsTheRegisteredOrder([Values] bool directionFirst)
        {
            var c = Ask("NewValid", yes: false);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            if (directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            Press(flow, start + 0.3, FlowKey.Confirm, B);
            if (!directionFirst) { Press(flow, start + 0.3, FlowKey.Down); }
            Skip(flow, start + 0.6);
            if (directionFirst) { c.AssertStillAsking(); }
            else { c.AssertCancelled(); }
        }

        /// <summary>前の確認で残った曖昧さは、次の確認の取消も承認も妨げない。</summary>
        [Test]
        public void TheNextQuestionStartsClean([Values] bool approve)
        {
            var c = Ask("NewValid", yes: false);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Down);
            Skip(flow, start + 0.6);
            Tap(flow, FlowKey.Back);
            c.Ask(rest: true);
            if (approve)
            {
                Tap(flow, FlowKey.Down);
                Tap(flow, FlowKey.Confirm);
                c.AssertApproved();
                return;
            }

            start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Confirm);
            Skip(flow, start + 0.6);
            c.AssertCancelled();
        }

        /// <summary>前の確認の間に登録した入力は、開き直した確認を閉じも承認もしない。</summary>
        [Test]
        public void AnAnswerForTheOldQuestionDoesNotCount([Values("escape", "no", "noClick", "direction")] string action, [Values] bool inTheSpan)
        {
            var c = Ask("NewValid", yes: false);
            var flow = c.Flow;
            var time = flow.TimeOf(flow.Tick + 300) + (inTheSpan ? 0.3 : 0.001);
            if (action == "noClick") { Click(flow, time, flow.ScreenVersion, 0, time); }
            else { Press(flow, time, action switch { "escape" => FlowKey.Back, "direction" => FlowKey.Up, _ => FlowKey.Confirm }); }
            var reopened = flow.Tick + 300;
            Tap(flow, FlowKey.Back);
            c.Ask();
            Assert.That(flow.Tick, Is.LessThan(reopened));
            while (flow.Tick < reopened) { flow.StepOneTick(); }
            if (inTheSpan) { Skip(flow, flow.TimeOf(flow.Tick) + 0.6); }
            else { Wait(flow, 3); }
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>同じ入力を、どう分けて進めても承認にならない。</summary>
        [Test]
        public void NoSplitTurnsACancelIntoAnApproval(
            [Values("escape", "direction", "directionNo")] string action, [Values(1, 2, 3, 4, 5, 6)] int seed)
        {
            var random = new System.Random(seed);
            for (var round = 0; round < 10; round++)
            {
                var c = Ask("NewValid");
                var flow = c.Flow;
                var start = flow.TimeOf(flow.Tick);
                Press(flow, start + 0.3, action == "escape" ? FlowKey.Back : FlowKey.Up);
                if (action == "directionNo") { Press(flow, start + 0.31, FlowKey.Confirm); }
                Press(flow, start + 0.6, FlowKey.Confirm, B);
                for (var time = start; time < start + 0.7;)
                {
                    time += random.Next(1, 30) / 60d;
                    flow.Advance(time);
                }

                c.AssertNotApproved();
            }
        }

        /// <summary>
        /// 方向だけが飛ばされて、取消のつもりの決定が後の Tick で届いても、それより前に押し始めた承認のクリックは効かない。
        /// 「やめる」に戻った画面を描くまでに押した物も同じ。描いた後に押し直したクリック（fresh）は効く。
        /// </summary>
        [Test]
        public void AnOlderClickDoesNotOutliveTheAmbiguousNo(
            [Values("beforeEnd", "end", "afterEnd", "nextFrame")] string enter,
            [Values("sameTime", "unseen", "fresh")] string pressed,
            [Values("same", "reversed", "split", "normal")] string advance,
            [Values] bool otherKeyboard)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var version = flow.ScreenVersion;
            var end = start + SkipTo;
            var no = enter switch { "beforeEnd" => end - 0.0005, "end" => end, "afterEnd" => end + 0.0005, _ => start + 1.03 };
            var down = pressed switch { "sameTime" => no, "unseen" => no + 0.0005, _ => start + 1.2 };
            var up = start + (pressed == "fresh" || advance == "split" ? 1.25 : enter == "nextFrame" ? 1.05 : 1.0075);
            if (advance == "reversed") { Click(flow, up, version, 1, down); }
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, no, FlowKey.Confirm, otherKeyboard ? B : A);
            if (advance is "same" or "normal") { Click(flow, up, version, 1, down); }
            if (advance != "normal")
            {
                Skip(flow, start + 1.008);
                if (advance == "split") { Click(flow, up, version, 1, down); }
                flow.Advance(start + 1.1);
            }

            Wait(flow, 70);
            var approved = pressed == "fresh" && advance != "normal";
            // 同じ時刻でも先に登録したクリックは、取消のつもりの決定より先に成立する。飛ばした区間の承認は成り立たない。
            approved |= pressed == "sameTime" && advance == "reversed" && enter != "beforeEnd";
            if (approved) { c.AssertApproved(); }
            else { c.AssertNotApproved(); }
        }

        /// <summary>
        /// 曖昧な選択への決定で「やめる」へ戻したことを、まだ描いていない間に押した方向では、選び直したことにしない（3E10-02）。
        /// atDraw は描いた時刻とちょうど同じ時刻の方向。描いた後に選び直した方向（fresh）と、その後の押し直しは効く。
        /// </summary>
        [Test]
        public void AChoiceMadeBeforeTheRedrawDoesNotApprove(
            [Values("sameTime", "sameTick", "straddle", "atDraw", "fresh")] string when,
            [Values(FlowKey.Down, FlowKey.Up)] FlowKey key,
            [Values] bool otherKeyboard, [Values] bool held)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var first = start + SkipTo + 0.003;
            var drawn = start + Drawn;
            var direction = when switch { "sameTime" => first, "atDraw" => drawn, "fresh" => drawn + 0.02, "straddle" => first + 0.03, _ => first + 0.002 };
            var answer = when switch { "sameTime" => first, "sameTick" => first + 0.004, _ => drawn + 0.05 };
            var device = otherKeyboard ? B : A;
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, first, FlowKey.Confirm);
            Key(flow, direction, key, true, device);
            if (!held) { Key(flow, direction, key, false, device); }
            Press(flow, answer, FlowKey.Confirm, device);
            Skip(flow, start + 1.008);
            flow.Advance(start + 1.1);
            flow.Advance(start + 1.2);
            if (when != "fresh")
            {
                c.AssertStillAsking();
                if (!held) { Assert.That(flow.Cursor, Is.Zero); }
                Key(flow, start + 1.21, key, false, device);
                flow.Advance(start + 1.25);
                if (flow.Cursor == 1) { Press(flow, start + 1.26, FlowKey.Up, device); flow.Advance(start + 1.3); }
                Press(flow, start + 1.31, FlowKey.Down, device);
                flow.Advance(start + 1.35);
                Assert.That(flow.Cursor, Is.EqualTo(1));
                Press(flow, start + 1.36, FlowKey.Confirm, device);
                flow.Advance(start + 1.4);
            }

            c.AssertApproved();
        }

        /// <summary>
        /// 最後が同じ承認でも、成立させたのは古い決定ではなく、描いた後の選び直しであること。
        /// 選び直しの最後の入力だけを除くと（complete が false）、承認にならず進行も保存も残る。
        /// 停止と選び直しは、それぞれ 1 回の Advance で処理する。
        /// </summary>
        [Test]
        public void OnlyTheFreshAnswerApproves(
            [ValueSource(nameof(_kinds))] string kind, [Values("decision", "click")] string last,
            [Values("inSkip", "afterSkip")] string old, [Values] bool complete)
        {
            var c = Ask(kind);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, start + (old == "inSkip" ? 0.6 : SkipTo + 0.003), FlowKey.Confirm);
            Skip(flow, start + 1.008);
            flow.Advance(start + 1.1);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.EqualTo(old == "inSkip" ? 1 : 0), "古い決定は承認にも取消にもしない");
            if (flow.Cursor == 1) { Press(flow, start + 1.105, FlowKey.Confirm, B); flow.Advance(start + 1.15); c.AssertStillAsking(); }
            Assert.That(flow.Cursor, Is.Zero);

            var version = flow.ScreenVersion;
            if (last == "decision")
            {
                Press(flow, start + 1.2, FlowKey.Down);
                if (complete) { Press(flow, start + 1.21, FlowKey.Confirm); }
            }
            else if (complete)
            {
                Click(flow, start + 1.21, version, 1, start + 1.2);
            }

            flow.Advance(start + 1.25);
            if (complete) { c.AssertApproved(); }
            else { c.AssertNotApproved(); }
        }

        /// <summary>確認が始まる前の時刻の方向は、飛ばした区間で届いても選び直しを求めない。</summary>
        [Test]
        public void ADirectionFromBeforeTheQuestionLeavesNoDoubt()
        {
            var c = Ask("NewValid", yes: false);
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start - 1, FlowKey.Up);
            Skip(flow, start + 0.6);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>離さずに重ねて届いた方向の押下は、新しい操作として数えない。</summary>
        [Test]
        public void ARepeatedPressIsNotANewDirection()
        {
            var c = Ask("NewValid", yes: false);
            var flow = c.Flow;
            Key(flow, Now(flow), FlowKey.Down, true);
            flow.StepOneTick();
            var start = flow.TimeOf(flow.Tick);
            Key(flow, start + 0.3, FlowKey.Down, true);
            Key(flow, start + 0.31, FlowKey.Down, false);
            Skip(flow, start + 0.6);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>曖昧な決定を止めた後の承認クリックは、描いた時刻ちょうどに押した物までを捨てる。</summary>
        [Test]
        public void AClickPressedAsTheAnswerIsDrawnDoesNotApprove([Values] bool afterDraw)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            var drawn = start + 1.008;
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, start + 0.6, FlowKey.Confirm);
            Skip(flow, drawn);
            var pressed = afterDraw ? drawn + 0.0001 : drawn;
            Click(flow, pressed, flow.ScreenVersion, 1, pressed);
            flow.Advance(start + 1.1);
            if (afterDraw) { c.AssertApproved(); }
            else { c.AssertNotApproved(); }
        }

        /// <summary>時計を前の時刻から始め直したら、止めていたクリックの期限を持ち越さない。</summary>
        [Test]
        public void AnEarlierClockDropsTheClickLimit()
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, start + 0.6, FlowKey.Confirm);
            Skip(flow, start + 1.008);
            c.AssertStillAsking();
            flow.Start(start - 10);
            var now = Now(flow);
            Click(flow, now, flow.ScreenVersion, 1, now);
            flow.StepOneTick();
            c.AssertApproved();
        }

        /// <summary>止めた決定の後にもう一度 方向 → 決定 が続けて届いても、描く前なら承認にならない。</summary>
        [Test]
        public void RepeatedAnswersBeforeTheRedrawDoNotApprove([Values(1, 2, 3)] int repeats, [Values] bool split)
        {
            var c = Ask("NewValid");
            var flow = c.Flow;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.5, FlowKey.Up);
            Press(flow, start + SkipTo + 0.001, FlowKey.Confirm);
            if (split) { flow.Advance(start + 0.7); }
            for (var i = 0; i < repeats; i++)
            {
                Press(flow, start + SkipTo + 0.002 + (i * 0.002), FlowKey.Down);
                Press(flow, start + SkipTo + 0.003 + (i * 0.002), FlowKey.Confirm, B);
            }

            flow.Advance(start + 1.008);
            flow.Advance(start + 1.03);
            c.AssertStillAsking();
            Assert.That(flow.Cursor, Is.Zero);
            Wait(flow, 5);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            c.AssertApproved();
        }

        /// <summary>選び直して承認しても、書けなければ確かめた分は使い切る。もう一度確かめると 1 回だけ書く。</summary>
        [Test]
        public void ConsentAfterASkipIsStillUsedOnce()
        {
            var c = Ask("OverValid");
            var flow = c.Flow;
            var original = c.Store.Memory.Content;
            var start = flow.TimeOf(flow.Tick);
            Press(flow, start + 0.3, FlowKey.Up);
            Skip(flow, start + 0.6);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Down);
            var written = c.Store.SuccessfulWrites;
            c.Store.WriteFailure = "別のプログラムが使用中です。";
            Tap(flow, FlowKey.Confirm);
            c.Store.WriteFailure = null;
            Wait(flow, 70);
            Assert.That((c.Store.SuccessfulWrites - written, c.Store.DeleteCalls, c.Store.Memory.Content), Is.EqualTo((0, 0, original)));
            Assert.That(flow.Screen == FlowScreen.Confirm, Is.False);
            c.Ask();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That((c.Store.SuccessfulWrites - written, c.Store.DeleteCalls, c.Store.Memory.Content == original), Is.EqualTo((1, 0, false)));
        }
    }
}
