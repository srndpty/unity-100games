using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>既存のセーブの保護・確認・保存のやり直し・終わった試合の削除・誤操作の防止。</summary>
    public sealed class SaveProtectionTests
    {
        private const string Locked = "ロック中";
        private const string Full = "容量が足りません";
        private const string Broken = "壊れたセーブ";
        private const string Broken2 = "別の壊れたセーブ";
        private static readonly string _a = FlowLab.MorningSave(11);
        private static readonly string _b = FlowLab.MorningSave(12, day: 2);

        private static string? Text(string? name) => name == "A" ? _a : name == "B" ? _b : name;

        internal static ShopRun Read(string? content)
        {
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, content, out var s, out var error), Is.True, error?.ToString());
            return s!;
        }

        private static void Yes(ShopFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            FlowLab.Choose(flow, ShopFlow.ConfirmYes);
        }

        private static ShopFlow Playing(ProbeStore store)
        {
            var flow = FlowLab.NewFlow(store);
            FlowLab.Start(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            return flow;
        }

        private static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        // ---- 起動・新規開始 ----

        [TestCase(null, null, false, "")]
        [TestCase("A", null, true, "")]
        [TestCase("A", Locked, false, Locked)]
        [TestCase(Broken, null, false, "セーブを読めません")]
        public void Launch_ReportsTheSaveWithoutTouchingIt(string? content, string? failure, bool canContinue, string notice)
        {
            var store = new ProbeStore { Content = Text(content), ReadFailure = failure };
            var flow = FlowLab.NewFlow(store);
            Assert.That((flow.CanContinue, flow.SavedDay), Is.EqualTo((canContinue, canContinue ? 3 : 0)));
            Assert.That(notice.Length == 0 ? flow.Notice.Length == 0 : Has(flow.Notice, notice), Is.True, flow.Notice);
            Assert.That((store.ReadCalls, store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0, 0)));
        }

        /// <summary>起動の時の状態 → 新規開始を選ぶ時の状態。失うかもしれないセーブがあれば確かめ、やめれば何も変わらない。</summary>
        [TestCase("A", null, "A")]
        [TestCase("A", null, "B")]
        [TestCase("A", null, Broken)]
        [TestCase("A", Locked, "A")]
        [TestCase("A", Locked, null)]
        [TestCase(Broken, null, Broken)]
        [TestCase(Broken, null, "A")]
        [TestCase(Broken, null, null)]
        [TestCase(null, null, "A")]
        public void StartNew_AsksBeforeReplacingAnything(string? first, string? failure, string? now)
        {
            var store = new ProbeStore { Content = Text(first), ReadFailure = failure };
            var flow = FlowLab.NewFlow(store);
            (store.ReadFailure, store.Content) = (null, Text(now));
            foreach (var cancel in new[] { InputKey.Cancel, InputKey.Confirm })
            {
                FlowLab.Start(flow);
                Assert.That((flow.Screen, flow.Confirming, flow.MenuCursor, flow.Run), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.StartNew, ShopFlow.ConfirmNo, (ShopRun?)null)));
                FlowLab.Tap(flow, cancel);
                Assert.That((flow.Screen, store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, Text(now), 0, 0)));
            }

            FlowLab.Start(flow);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveProblem, flow.Standing, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Morning, "", SaveStanding.Current, 1, 0)), "書くのは 1 回だけ");
            Assert.That((Read(store.Content).Seed, Read(store.Content).Day), Is.EqualTo((7, 1)), "やめてもシードを使わない");
        }

        [TestCase("A", "B")]
        [TestCase("A", Broken)]
        [TestCase("A", null)]
        [TestCase("A", Locked)]
        [TestCase(Broken, "A")]
        [TestCase(Broken, Broken2)]
        [TestCase(Broken, null)]
        [TestCase(Broken, Locked)]
        public void SaveReplacedWhileConfirming_IsNotOverwritten_AndTheAnswerIsNotReused(string first, string? then)
        {
            var store = new ProbeStore { Content = Text(first) };
            var flow = FlowLab.NewFlow(store);
            FlowLab.Start(flow);
            var content = then == Locked ? store.Content : Text(then);
            store.BeforeRead = () => (store.Content, store.ReadFailure) = (content, then == Locked ? Locked : null);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, (ShopRun?)null, content, 0)));
            Assert.That(Has(flow.Notice, "始めませんでした"), Is.True, flow.Notice);
            store.ReadFailure = null;
            if (content == null) { return; }
            FlowLab.Start(flow);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.Confirm, content)), "もう一度確かめる");
        }

        [TestCase("A")]
        [TestCase(Broken)]
        public void ConfirmedStartThatCannotWrite_DoesNotStart_AndAsksAgain(string first)
        {
            var store = new ProbeStore { Content = Text(first), WriteFailure = Full };
            var flow = FlowLab.NewFlow(store);
            FlowLab.Start(flow);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run, store.Content, store.WriteCalls), Is.EqualTo((FlowScreen.Title, (ShopRun?)null, Text(first), 1)));
            Assert.That(Has(flow.Notice, Full), Is.True);
            store.WriteFailure = null;
            FlowLab.Start(flow);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo((FlowScreen.Morning, 7)));
        }

        public enum Place
        {
            HowTo,
            Morning,
            Business,
            Night,
            Paused,
            ConfirmFromTitle,
            ConfirmFromResult,
            ConfirmSaveMorning,
            ConfirmLeaveTitle,
        }

        private static ShopFlow GoTo(Place place, ProbeStore store)
        {
            if (place == Place.ConfirmFromTitle) { store.Content = _a; }
            if (place is Place.ConfirmSaveMorning or Place.ConfirmLeaveTitle) { (store.Content, store.ReadFailure) = (_a, Locked); }
            var flow = FlowLab.NewFlow(store);
            if (place == Place.HowTo)
            {
                FlowLab.Choose(flow, ShopFlow.TitleHowTo);
                return flow;
            }

            FlowLab.Start(flow);
            switch (place)
            {
                case Place.Business:
                    FlowLab.Tap(flow, InputKey.Buy);
                    FlowLab.Tap(flow, InputKey.Shelve);
                    FlowLab.Tap(flow, InputKey.Confirm);
                    break;
                case Place.Night:
                    FlowLab.PlayToNight(flow);
                    break;
                case Place.Paused:
                    FlowLab.Tap(flow, InputKey.Buy);
                    FlowLab.Tap(flow, InputKey.Cancel);
                    break;
                case Place.ConfirmFromResult:
                    FlowLab.PlayToResult(flow);
                    store.Content = _a;
                    FlowLab.Choose(flow, ShopFlow.ResultAgain);
                    break;
                case Place.ConfirmSaveMorning:
                case Place.ConfirmLeaveTitle:
                    store.ReadFailure = null;
                    FlowLab.Tap(flow, InputKey.Cancel);
                    FlowLab.Choose(flow, place == Place.ConfirmSaveMorning ? ShopFlow.PauseSave : ShopFlow.PauseTitle);
                    break;
                default:
                    break;
            }

            return flow;
        }

        private static string Describe(ShopFlow f, ProbeStore s) => string.Join(" / ",
            f.Screen, f.Confirming, f.ConfirmQuestion, f.MenuCursor, f.Version, f.PickVersion, f.Serial, f.Executed, f.Run?.Seed, f.Run?.Day, f.Run?.StateHash(),
            f.Visit, f.VisitTicks, f.OfferPrice, f.Standing, f.SavedDay, f.CanContinue, f.SaveProblem, f.Notice, f.NoticeTicks, s.Content, s.ReadCalls, s.WriteCalls, s.DeleteCalls);

        /// <summary>
        /// 新規開始はタイトルと結果からだけ。ほかの画面で呼んでも、呼ばなかった場合と同じ状態のまま。
        /// 見えない状態（確認の相手・戻り先・次のシード・消す権限）は、同じ操作を最後まで続けて比べる。
        /// </summary>
        [Test]
        public void StartNew_OutsideTheTitleAndResult_ChangesNothing([Values] Place place, [Values(false, true)] bool yes)
        {
            var (storeA, storeB) = (new ProbeStore(), new ProbeStore());
            var (a, b) = (GoTo(place, storeA), GoTo(place, storeB));
            void Same(string when) => Assert.That(Describe(a, storeA), Is.EqualTo(Describe(b, storeB)), when);
            void Both(Action<ShopFlow> act, string when)
            {
                act(a);
                act(b);
                Same(when);
            }

            Same("始め");
            a.StartNew();
            a.StartNew();
            Same("呼んだ直後");
            if (a.Screen == FlowScreen.Confirm) { Both(f => FlowLab.Choose(f, yes ? ShopFlow.ConfirmYes : ShopFlow.ConfirmNo), "確認に答えた"); }
            Assert.That((a.Screen == FlowScreen.Confirm, a.Confirming), Is.EqualTo((false, ConfirmKind.None)));
            if (a.Screen == FlowScreen.HowTo) { Both(f => FlowLab.Tap(f, InputKey.Cancel), "遊び方を閉じた"); }
            if (a.Screen == FlowScreen.Paused) { Both(f => FlowLab.Tap(f, InputKey.Cancel), "再開した"); }
            if (a.Screen is FlowScreen.Title or FlowScreen.Result)
            {
                Both(f =>
                {
                    FlowLab.Choose(f, 0);
                    if (f.Screen == FlowScreen.Confirm) { FlowLab.Choose(f, ShopFlow.ConfirmYes); }
                }, "次の店を始めた");
            }

            if (a.Screen == FlowScreen.Night) { Both(f => FlowLab.Tap(f, InputKey.Confirm), "次の朝"); }
            if (a.Screen == FlowScreen.Business)
            {
                Both(f =>
                {
                    while (f.Screen == FlowScreen.Business)
                    {
                        if (f.Visit == Visit.Haggling) { FlowLab.Tap(f, InputKey.Decline); }
                        else { f.StepTicks(1); }
                    }

                    FlowLab.Tap(f, InputKey.Confirm);
                }, "営業を終えた");
            }

            Both(FlowLab.PlayToResult, "結果");
            Both(f => FlowLab.Choose(f, ShopFlow.ResultTitle), "タイトル");
        }

        /// <summary>レビューの手順そのまま：確認を開いた後にもう一度呼んで、やめる。相手を失った確認の画面に閉じ込めない。</summary>
        [Test]
        public void StartNewTwice_ThenCancel_ReturnsToTheTitle()
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.StartNew();
            flow.StartNew();
            FlowLab.Tap(flow, InputKey.Cancel);
            Assert.That((flow.Screen, flow.Confirming, store.Content), Is.EqualTo((FlowScreen.Title, ConfirmKind.None, _a)));
        }

        /// <summary>結果で「消せません」と知らせた後、消し残しの問題がなくなってから確認をやめた。済んだ案内は残さない。</summary>
        [Test]
        public void ResultNotice_IsClearedOnceTheLeftoverIsSettled()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.Content = _a;
            FlowLab.Choose(flow, ShopFlow.ResultAgain);
            FlowLab.Tap(flow, InputKey.Cancel);
            Assert.That((flow.Screen, flow.Notice, store.Content), Is.EqualTo((FlowScreen.Result, "", _a)));
        }

        // ---- 続きから ----

        [Test]
        public void Continue_TakesTheSaveThatIsThereNow_AndOwnsIt()
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            store.Content = _b;
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Run!.Seed, flow.Run.Day, flow.SavedDay, flow.Standing), Is.EqualTo((12, 2, 2, SaveStanding.Current)));
            Assert.That((store.ReadCalls, store.WriteCalls), Is.EqualTo((2, 0)), "読んだ直後に同じ内容を書かない");
            FlowLab.PlayDay(flow);
            Assert.That((Read(store.Content).Seed, Read(store.Content).Day, store.ReadCalls, store.WriteCalls), Is.EqualTo((12, 3, 2, 1)));
            FlowLab.PlayToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo(((string?)null, 1)));
        }

        [Test]
        public void Continue_IsTheWayToReread_AndFailureStaysOnTheTitle()
        {
            var store = new ProbeStore { Content = _a, ReadFailure = Locked };
            var flow = FlowLab.NewFlow(store);
            store.ReadFailure = "まだ使用中です";
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, Has(flow.Notice, "まだ使用中です")), Is.EqualTo((FlowScreen.Title, true)), "今の理由に替わる");
            store.ReadFailure = null;
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, flow.Run!.Seed, flow.Notice), Is.EqualTo((FlowScreen.Morning, 11, "")));
        }

        // ---- 保存できていない店 ----

        /// <summary>A〜E の区別。別の試合のセーブは、日が進んでいても今の店の戻り先に数えない。</summary>
        [Test]
        public void Standing_TellsWhereThisShopCanReturnTo()
        {
            var store = new ProbeStore();
            var flow = Playing(store);
            Assert.That((flow.Standing, flow.SavedDay, flow.PauseItems), Is.EqualTo((SaveStanding.Current, 1, ShopFlow.PauseSave)), "A");
            FlowLab.Tap(flow, InputKey.Right);
            Assert.That(flow.Standing, Is.EqualTo(SaveStanding.DayInProgress), "B：値札を変えただけでも");
            FlowLab.PlayToNight(flow);
            Assert.That((flow.Standing, flow.SavedDay), Is.EqualTo((SaveStanding.DayInProgress, 1)), "B：夜");
            store.WriteFailure = Full;
            FlowLab.Tap(flow, InputKey.Confirm);
            Assert.That((flow.Standing, flow.SavedDay, flow.SaveBehind, flow.PauseItems), Is.EqualTo((SaveStanding.Behind, 1, true, ShopFlow.PauseCount)), "C");

            var never = Playing(new ProbeStore { WriteFailure = Full });
            Assert.That((never.Standing, never.SavedDay, never.SaveBehind), Is.EqualTo((SaveStanding.NeverSaved, 0, true)), "D");

            var held = new ProbeStore { Content = _a, ReadFailure = Locked };
            var other = Playing(held);
            Assert.That((other.Standing, other.SavedDay), Is.EqualTo((SaveStanding.Held, 0)), "E：読めない");
            held.ReadFailure = null;
            FlowLab.PlayDay(other);
            Assert.That((other.Standing, other.SavedDay, other.Run!.Day, held.Content), Is.EqualTo((SaveStanding.Held, 0, 2, _a)), "E：3 日目の別のセーブ");
            Assert.That(Has(other.SaveProblem, "保留") && Has(other.SaveProblem, "別のセーブ"), Is.True, other.SaveProblem);
        }

        /// <summary>営業の途中でやり直しても、書くのは今朝の始めの状態。今の営業は変わらない。</summary>
        [Test]
        public void Retry_DuringBusiness_WritesThisMorning_WithoutChangingTheDay()
        {
            var clean = new ProbeStore();
            FlowLab.PlayDay(Playing(clean));

            var store = new ProbeStore();
            var flow = Playing(store);
            store.WriteFailure = Full;
            FlowLab.PlayDay(flow);
            FlowLab.Tap(flow, InputKey.Buy);
            FlowLab.Tap(flow, InputKey.Shelve);
            FlowLab.Tap(flow, InputKey.Confirm);
            FlowLab.Tap(flow, InputKey.Cancel);
            var (hash, visit, ticks) = (flow.Run!.StateHash(), flow.Visit, flow.VisitTicks);
            FlowLab.Choose(flow, ShopFlow.PauseSave);
            Assert.That((flow.Screen, flow.Standing, flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, SaveStanding.Behind, ShopFlow.PauseSave)), "失敗したら、そのまま選び直せる");
            store.WriteFailure = null;
            FlowLab.Tap(flow, InputKey.Confirm);
            Assert.That((flow.Screen, flow.Standing, flow.SavedDay, flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, SaveStanding.DayInProgress, 2, ShopFlow.PauseResume)));
            Assert.That(store.Content, Is.EqualTo(clean.Content), "失敗のない時に朝に書くものと同じ");
            FlowLab.Tap(flow, InputKey.Cancel);
            Assert.That((flow.Screen, flow.Run.StateHash(), flow.Visit, flow.VisitTicks), Is.EqualTo((FlowScreen.Business, hash, visit, ticks)));
        }

        [TestCase("A")]
        [TestCase(Broken)]
        public void Retry_AsksBeforeReplacingARecoveredSave(string recovered)
        {
            var store = new ProbeStore { Content = Text(recovered), ReadFailure = Locked };
            var flow = Playing(store);
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Choose(flow, ShopFlow.PauseSave);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, 0)), "読めない間は確認も出さない");
            store.ReadFailure = null;
            FlowLab.Tap(flow, InputKey.Confirm);
            Assert.That((flow.Confirming, flow.MenuCursor), Is.EqualTo((ConfirmKind.SaveMorning, ShopFlow.ConfirmNo)));
            FlowLab.Tap(flow, InputKey.Cancel);
            Assert.That((flow.Screen, flow.MenuCursor, store.Content), Is.EqualTo((FlowScreen.Paused, ShopFlow.PauseSave, Text(recovered))));

            // 書けなければ、店も元のセーブも残り、許可は残らない
            store.WriteFailure = Full;
            FlowLab.Tap(flow, InputKey.Confirm);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run != null, store.Content, Has(flow.SaveProblem, Full)), Is.EqualTo((FlowScreen.Paused, true, Text(recovered), true)));
            store.WriteFailure = null;
            FlowLab.Tap(flow, InputKey.Confirm);
            Yes(flow);
            Assert.That((flow.Screen, flow.Standing, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, SaveStanding.Current, 2)));
            Assert.That(Read(store.Content).Seed, Is.EqualTo(7));
        }

        [Test]
        public void LeavingWithoutThisMorningsSave_AsksFirst()
        {
            var store = new ProbeStore();
            var flow = Playing(store);
            store.WriteFailure = Full;
            FlowLab.PlayDay(flow);
            var saved = store.Content;
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Choose(flow, ShopFlow.PauseTitle);
            Assert.That((flow.Confirming, flow.MenuCursor, Has(flow.ConfirmQuestion, "1 日目の朝より後")), Is.EqualTo((ConfirmKind.LeaveTitle, ShopFlow.ConfirmNo, true)));
            FlowLab.Tap(flow, InputKey.Confirm);
            Assert.That((flow.Screen, flow.Run!.Day, flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, 2, ShopFlow.PauseTitle)));
            FlowLab.Tap(flow, InputKey.Confirm);
            Yes(flow);
            Assert.That((flow.Screen, flow.CanContinue, flow.SavedDay, flow.SaveProblem, store.Content, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, true, 1, "", saved, 0)));
        }

        /// <summary>取引の案内と、保存できていない印は、互いに消さない。</summary>
        [Test]
        public void SaveProblemAndTradeNotice_AreSeparate()
        {
            var store = new ProbeStore { WriteFailure = Full };
            var flow = Playing(store);
            Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((true, "")));
            FlowLab.Tap(flow, InputKey.Buy);
            Assert.That((Has(flow.Notice, "仕入れました"), Has(flow.SaveProblem, Full)), Is.EqualTo((true, true)));
            FlowLab.PlayToNight(flow);
            store.WriteFailure = null;
            FlowLab.Tap(flow, InputKey.Confirm);
            Assert.That((flow.SaveProblem, flow.Notice, flow.Standing), Is.EqualTo(("", "", SaveStanding.Current)));
        }

        /// <summary>仕入れ → 一時停止 → 保存し直す。保存処理だけでは、まだ有効な取引の案内（文・色・残り時間）を消さず、上書きもしない。</summary>
        [TestCase("成功")]
        [TestCase("失敗")]
        [TestCase("やめる")]
        [TestCase("上書き")]
        [TestCase("上書き失敗")]
        [TestCase("離れるのをやめる")]
        public void Retry_KeepsTheTradeNotice(string how)
        {
            var asks = how is "やめる" or "上書き" or "上書き失敗";
            var store = new ProbeStore { WriteFailure = Full };
            if (asks) { (store.Content, store.ReadFailure) = (_a, Locked); }
            var flow = Playing(store);
            FlowLab.Tap(flow, InputKey.Buy);
            FlowLab.Tap(flow, InputKey.Cancel);
            var notice = (flow.Notice, flow.NoticeIsWarning, flow.NoticeTicks);
            Assert.That(Has(flow.Notice, "仕入れました"), Is.True);
            store.ReadFailure = null;
            if (how is "成功" or "上書き") { store.WriteFailure = null; }
            FlowLab.Choose(flow, how == "離れるのをやめる" ? ShopFlow.PauseTitle : ShopFlow.PauseSave);
            Assert.That(flow.Screen, Is.EqualTo(asks || how == "離れるのをやめる" ? FlowScreen.Confirm : FlowScreen.Paused));
            if (flow.Screen == FlowScreen.Confirm) { FlowLab.Choose(flow, asks && how != "やめる" ? ShopFlow.ConfirmYes : ShopFlow.ConfirmNo); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That((flow.Notice, flow.NoticeIsWarning, flow.NoticeTicks), Is.EqualTo(notice));
            Assert.That(flow.SaveFailed, Is.EqualTo(how is not ("成功" or "上書き")), "保存の結果は専用の欄に出る");

            // 再開すれば、残りの時間だけ出て消える
            FlowLab.Tap(flow, InputKey.Cancel);
            flow.StepTicks(notice.NoticeTicks);
            Assert.That(flow.Notice, Is.Empty);
        }

        /// <summary>前の試合の消し残しを片付けられないまま保存し直しても、その失敗で取引の案内を置き換えない。</summary>
        [Test]
        public void Retry_WithAnUndeletableLeftover_KeepsTheTradeNotice()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.ReadFailure = Locked;
            FlowLab.Choose(flow, ShopFlow.ResultAgain);
            Assert.That((flow.Screen, flow.Notice), Is.EqualTo((FlowScreen.Morning, "")), "前の試合の案内は持ち越さない");
            FlowLab.Tap(flow, InputKey.Buy);
            var notice = flow.Notice;
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Choose(flow, ShopFlow.PauseSave);
            Assert.That((flow.Notice, Has(flow.SaveProblem, Locked)), Is.EqualTo((notice, true)));
        }

        // ---- 終わった試合の削除 ----

        internal static ShopFlow FinishWithUndeletable(ProbeStore store)
        {
            var flow = Playing(store);
            while (flow.Run!.Day < 7) { FlowLab.PlayDay(flow); }
            store.DeleteFailure = "消せません";
            FlowLab.PlayToResult(flow);
            Assert.That(Has(flow.Notice, "消せません"), Is.True, "消せなかったことを結果の画面で知らせる");
            return flow;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedDelete_IsHiddenFromContinue_AndRetried(bool landed)
        {
            var store = new ProbeStore { DeleteLands = landed };
            var flow = FinishWithUndeletable(store);
            FlowLab.Choose(flow, ShopFlow.ResultTitle);
            if (landed)
            {
                Assert.That((store.Content, flow.CanContinue, flow.Notice, store.DeleteCalls), Is.EqualTo(((string?)null, false, "", 1)), "消えていたのに失敗と返っていた");
                return;
            }

            Assert.That((flow.CanContinue, flow.SavedDay, Has(flow.Notice, "消せません")), Is.EqualTo((false, 0, true)));
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, flow.Run), Is.EqualTo((FlowScreen.Title, (ShopRun?)null)));
            store.DeleteFailure = null;
            FlowLab.Choose(flow, ShopFlow.TitleContinue);
            Assert.That((flow.Screen, store.Content, Has(flow.Notice, "続きのセーブがありません")), Is.EqualTo((FlowScreen.Title, (string?)null, true)));
        }

        /// <summary>消せないまま次の試合を始めた。前の削除のやり直しは新しいセーブを消さない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void FailedDelete_ThenANewGame_KeepsTheNewSave(bool fromResult)
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            FlowLab.Choose(flow, fromResult ? ShopFlow.ResultAgain : ShopFlow.ResultTitle);
            if (!fromResult) { FlowLab.Start(flow); }
            Assert.That((flow.Screen, flow.SaveProblem), Is.EqualTo((FlowScreen.Morning, "")), "失うセーブは無いので確かめない");
            store.DeleteFailure = null;
            var deletes = store.DeleteCalls;
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Choose(flow, ShopFlow.PauseTitle);
            Assert.That((flow.CanContinue, flow.SavedDay, store.DeleteCalls), Is.EqualTo((true, 1, deletes)));
        }

        /// <summary>消し直しに失敗した直後、新規開始の読み直しまでの間に別のセーブへ替わった。消し残しとみなさずに確かめる。</summary>
        [Test]
        public void SaveReplacedBetweenTheRetryAndTheStart_IsAskedAbout()
        {
            var store = new ProbeStore();
            var flow = FinishWithUndeletable(store);
            store.BeforeRead = () => store.BeforeRead = () => store.Content = _a;
            FlowLab.Choose(flow, ShopFlow.ResultAgain);
            Assert.That((flow.Screen, flow.Confirming, store.Content), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.StartNew, _a)));
            FlowLab.Tap(flow, InputKey.Cancel);
            Assert.That((flow.Screen, flow.Run!.Finished), Is.EqualTo((FlowScreen.Result, true)));
        }

        /// <summary>最後の朝の保存の後に別のセーブへ差し替わった。消さずに残す。</summary>
        [TestCase("B")]
        [TestCase(Broken)]
        public void SaveReplacedBeforeFinishing_IsNotDeleted(string replacement)
        {
            var store = new ProbeStore();
            var flow = Playing(store);
            while (flow.Run!.Day < 7) { FlowLab.PlayDay(flow); }
            store.Content = Text(replacement);
            FlowLab.PlayToResult(flow);
            Assert.That((store.Content, store.DeleteCalls), Is.EqualTo((Text(replacement), 0)));
            FlowLab.Choose(flow, ShopFlow.ResultTitle);
            Assert.That(flow.CanContinue, Is.EqualTo(replacement == "B"));
        }

        // ---- 誤操作 ----

        private static void Click(ShopFlow flow, int item, double time)
        {
            flow.Enqueue(Intent.Pick(PickTarget.Menu, item, flow.PickVersion, time));
            flow.Advance(time);
        }

        /// <summary>確認を開いたクリックの連打が「はい」の上に当たり続けても、上書き・破棄しない。間を空ければ選べる。</summary>
        [TestCase(ConfirmKind.StartNew)]
        [TestCase(ConfirmKind.SaveMorning)]
        [TestCase(ConfirmKind.LeaveTitle)]
        public void ClickMashing_NeverConfirms(ConfirmKind kind)
        {
            var store = new ProbeStore { Content = _a, ReadFailure = kind == ConfirmKind.StartNew ? null : Locked };
            var flow = FlowLab.NewFlow(store);
            flow.Advance(100);
            Click(flow, ShopFlow.TitleStart, 101);
            if (kind != ConfirmKind.StartNew)
            {
                store.ReadFailure = null;
                FlowLab.Tap(flow, InputKey.Cancel);
                Click(flow, kind == ConfirmKind.SaveMorning ? ShopFlow.PauseSave : ShopFlow.PauseTitle, 102);
            }

            Assert.That(flow.Confirming, Is.EqualTo(kind));
            var time = kind == ConfirmKind.StartNew ? 101.0 : 102.0;
            for (var i = 0; i < 50; i++) { Click(flow, ShopFlow.ConfirmYes, time += 0.15); }
            Assert.That((flow.Confirming, store.Content), Is.EqualTo((kind, _a)));

            // 同じフレームに届いた古い版のクリックも効かない
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion - 1, time + 10));
            flow.Advance(time + 10);
            Assert.That(flow.Confirming, Is.EqualTo(kind));
            Click(flow, ShopFlow.ConfirmYes, time + 11);
            Assert.That(flow.Screen, Is.EqualTo(kind == ConfirmKind.StartNew ? FlowScreen.Morning : kind == ConfirmKind.SaveMorning ? FlowScreen.Paused : FlowScreen.Title));

            // 閉じた後も、同じ場所へのクリックの連打は次の画面で効かない
            var screen = flow.Screen;
            var executed = flow.Executed;
            flow.Enqueue(Intent.Pick(screen == FlowScreen.Morning ? PickTarget.Buy : PickTarget.Menu, 1, flow.PickVersion, time + 11.2));
            flow.Enqueue(Intent.Press(InputKey.Confirm, time + 11.3));
            flow.Enqueue(Intent.Press(InputKey.Cancel, time + 11.3));
            flow.Advance(time + 11.3);
            Assert.That((flow.Screen, flow.Executed), Is.EqualTo((screen, executed)));
        }

        [Test]
        public void KeyMashing_NeverOverwrites()
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            var opened = 0;
            for (var i = 0; i < 400; i++)
            {
                var now = 10 + (i * 0.03);
                flow.Enqueue(Intent.Press(InputKey.Confirm, now));
                flow.Enqueue(Intent.Press(InputKey.Confirm, now));
                flow.Advance(now + 0.02);
                if (flow.Screen == FlowScreen.Confirm) { opened++; }
            }

            Assert.That(opened, Is.GreaterThan(100));
            Assert.That((flow.Run, store.Content, store.WriteCalls), Is.EqualTo(((ShopRun?)null, _a, 0)));
        }

        /// <summary>同じフレームのキーとクリックの両方の順序。確認の先へ進まない。</summary>
        [Test]
        public void KeyAndClickOfOneFrame_StopAtTheConfirm([Values(false, true)] bool clickFirst)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Advance(10);
            var click = Intent.Pick(PickTarget.Menu, ShopFlow.TitleStart, flow.PickVersion, 10.01);
            var yes = Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion, 10.01);
            var key = Intent.Press(InputKey.Confirm, 10.01);
            var down = Intent.Press(InputKey.Down, 10.01);
            foreach (var i in clickFirst ? new[] { click, down, key, yes } : new[] { key, click, down, key, yes }) { flow.Enqueue(i); }
            flow.Advance(10.02);
            Assert.That((flow.Screen, flow.MenuCursor, store.Content), Is.EqualTo((FlowScreen.Confirm, ShopFlow.ConfirmNo, _a)));

            // フォーカスを失う前後の入力でも決まらない
            flow.Enqueue(Intent.Press(InputKey.Down, 11));
            flow.OnFocusChanged(false, 11);
            flow.Enqueue(Intent.Press(InputKey.Confirm, 11.1));
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion, 11.1));
            flow.Advance(11.2);
            flow.OnFocusChanged(true, 12);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion, 12.05));
            flow.Advance(12.1);
            Assert.That((flow.Screen, flow.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.Confirm, ShopFlow.ConfirmNo, 0)));
        }

        /// <summary>「今朝のセーブをやり直す」の二度押し。成功した直後の 2 回目で、営業を再開したりタイトルへ戻ったりしない。</summary>
        [Test]
        public void RetryPressedTwice_StaysPaused([Values(false, true)] bool click)
        {
            var store = new ProbeStore { WriteFailure = Full };
            var flow = Playing(store);
            store.WriteFailure = null;
            FlowLab.Tap(flow, InputKey.Cancel);
            FlowLab.Select(flow, ShopFlow.PauseSave);
            flow.Advance(20);
            for (var i = 0; i < 2; i++)
            {
                var time = 20.1 + (i * 0.1);
                flow.Enqueue(click ? Intent.Pick(PickTarget.Menu, i == 0 ? ShopFlow.PauseSave : ShopFlow.PauseTitle, flow.PickVersion, time) : Intent.Press(InputKey.Confirm, time));
                flow.Advance(time);
            }

            Assert.That((flow.Screen, flow.Standing, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, SaveStanding.Current, 2)));
            flow.Enqueue(Intent.Press(InputKey.Confirm, 21));
            flow.Advance(21);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning), "間を空ければ再開できる");
        }

        /// <summary>確認を閉じた後の受付停止は 0.5 秒だけ。朝の仕入れを続けて押しても延びない。</summary>
        [Test]
        public void AfterTheConfirm_TradeClicksWorkAgainWithinHalfASecond()
        {
            var flow = FlowLab.NewFlow(new ProbeStore { Content = _a });
            flow.Advance(10);
            Click(flow, ShopFlow.TitleStart, 10);
            Click(flow, ShopFlow.ConfirmYes, 11);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            for (var i = 1; i <= 7; i++)
            {
                var time = 11 + (i * 0.1);
                flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion, time));
                flow.Advance(time);
            }

            Assert.That(flow.Run!.Warehouse[0], Is.EqualTo(2).Or.EqualTo(3), "0.5 秒の後の分だけ仕入れる");
        }

        /// <summary>確認に関係しない操作には、受付の停止を挟まない。</summary>
        [Test]
        public void OrdinaryTrade_HasNoDelay()
        {
            var flow = FlowLab.NewFlow(new ProbeStore());
            flow.Advance(10);
            Click(flow, ShopFlow.TitleStart, 10);
            for (var i = 1; i <= 3; i++) { flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion, 10 + (i * 0.001))); }
            flow.Advance(10.01);
            Assert.That(flow.Run!.Warehouse[0], Is.EqualTo(3));
            flow.Enqueue(Intent.Press(InputKey.Cancel, 10.02));
            flow.Advance(10.02);
            flow.Enqueue(Intent.Press(InputKey.Cancel, 10.03));
            flow.Advance(10.03);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
        }

        // ---- 実ファイル ----

        [Test]
        public void RealFile_LockRecoverSaveDeleteAndRestart()
        {
            var folder = Path.Combine(Path.GetTempPath(), "game064-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                ShopFlow Launch() => FlowLab.NewFlow(new FileSaveStore(path, ShopSaveCodec.MaxFileBytes));
                File.WriteAllText(path, _a);
                var before = File.ReadAllBytes(path);
                ShopFlow flow;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    flow = Launch();
                    FlowLab.Start(flow);
                    FlowLab.PlayDay(flow);
                }

                // ロックが解けても、朝のセーブ・試合の終わりは元のファイルに触れない
                FlowLab.PlayToResult(flow);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));

                flow = Launch();
                FlowLab.Choose(flow, ShopFlow.TitleContinue);
                Assert.That((flow.Run!.Seed, flow.Run.Day), Is.EqualTo((11, 3)));
                while (flow.Run!.Day < 7) { FlowLab.PlayDay(flow); }
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { FlowLab.PlayToResult(flow); }
                if (File.Exists(path)) { Assert.That(flow.Notice, Is.Not.Empty); }
                FlowLab.Choose(flow, ShopFlow.ResultTitle);
                Assert.That((File.Exists(path), flow.CanContinue, Directory.GetFiles(folder).Length), Is.EqualTo((false, false, 0)));

                FlowLab.Start(flow);
                var seed = flow.Run!.Seed;
                flow = Launch();
                FlowLab.Choose(flow, ShopFlow.TitleContinue);
                Assert.That(flow.Run!.Seed, Is.EqualTo(seed));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void LateDirectionAndDecision([Values(0, 300)] int origin, [Values(30, 60, 120)] int fps,
            [Values("old", "new", "none", "up", "held")] string direction, [Values(false, true)] bool late)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Advance(origin);
            void Send(InputKey button, double at, double now)
            {
                flow.Enqueue(Intent.Press(button, origin + at));
                flow.Advance(origin + now);
            }

            Send(InputKey.Confirm, 10, 10);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            if (direction != "none")
            {
                Send(direction == "up" ? InputKey.Up : InputKey.Down, direction == "new" ? 10.01 : 1, 10.01);
            }

            for (var i = 1; i <= fps / 2; i++) { flow.Advance(origin + 10 + ((double)i / fps)); }
            var cursor = flow.MenuCursor;
            Send(InputKey.Confirm, late ? 1 : 10.6, 10.6);
            var approved = direction == "new" && !late;
            Assert.That(store.WriteCalls, Is.EqualTo(approved ? 1 : 0));
            Assert.That(cursor, Is.EqualTo(direction == "new" ? 1 : 0));
            Assert.That(flow.Screen, Is.EqualTo(late ? FlowScreen.Confirm : approved ? FlowScreen.Morning : FlowScreen.Title));
            if (!approved) { Assert.That(store.Content, Is.EqualTo(_a)); }

            flow = FlowLab.NewFlow(store);
            flow.Advance(origin + 20);
            Send(InputKey.Down, 21, 21);
            Send(InputKey.Confirm, 22, 22);
            Assert.That(flow.Run!.Day, Is.EqualTo(approved ? 1 : 3));
            Assert.That(flow.Run.Seed, Is.EqualTo(approved ? 7 : 11));
        }

        [Test]
        public void ReopenedQuestionTime([Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Advance(0);
            void Send(InputKey button, double at, double now)
            {
                flow.Enqueue(Intent.Press(button, at));
                flow.Advance(now);
            }

            Send(InputKey.Confirm, 10, 10);
            Send(InputKey.Cancel, 11, 11);
            Send(InputKey.Confirm, 12, 12);
            Send(InputKey.Down, 12 + (offset * 0.0001), 22);
            Assert.That(flow.MenuCursor, Is.EqualTo(offset < 0 ? 0 : 1));
            Send(InputKey.Cancel, 11, 22);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Send(InputKey.Cancel, 22, 22);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.Content, Is.EqualTo(_a));
        }

        [Test]
        public void OnlyValidClicksExtendTheDeadline([Values("old", "version", "row", "target", "valid", "reverse")] string path,
            [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Confirm, 10));
            flow.Advance(10);
            var version = flow.PickVersion;
            void Click(double at, int v, int row, PickTarget target)
            {
                flow.Enqueue(Intent.Pick(target, row, v, at));
                flow.Advance(Math.Max(10.05, at));
            }

            var extended = path is "valid" or "reverse";
            if (extended) { Click(10.05, version, 1, PickTarget.Menu); }
            Click(path == "old" ? 1 : path == "reverse" ? 10.01 : 10.05,
                path == "version" ? version - 1 : version, path == "row" ? 2 : 1,
                path == "target" ? (PickTarget)999 : PickTarget.Menu);
            Assert.That(store.WriteCalls, Is.Zero);
            Click((extended ? 10.55 : 10.5) + (offset * 0.0001), version, 1, PickTarget.Menu);
            Assert.That(store.WriteCalls, Is.EqualTo(offset < 0 ? 0 : 1));
        }

        [Test]
        public void LatePressBeforeHudOrFocus([Values(false, true)] bool restore)
        {
            var flow = FlowLab.NewFlow(new ProbeStore { Content = _a });
            void Tap(InputKey button, double time)
            {
                flow.Enqueue(Intent.Press(button, time));
                flow.Advance(Math.Max(10, time));
            }

            Tap(InputKey.Confirm, 10);
            flow.MarkConfirmationDrawn(11);
            if (restore)
            {
                flow.OnFocusChanged(false, 11.1);
                flow.OnFocusChanged(true, 12);
                flow.MarkConfirmationDrawn(12);
                flow.OnFocusChanged(true, 13);
            }

            flow.MarkConfirmationDrawn(14);
            var boundary = restore ? 12 : 11;
            Tap(InputKey.Down, boundary - 0.001);
            Assert.That(flow.MenuCursor, Is.Zero);
            Tap(InputKey.Down, boundary);
            Assert.That(flow.MenuCursor, Is.EqualTo(1));
        }

        [Test]
        public void LateManualConfirmAndCancel([Values(false, true)] bool cancel)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            void Tap(InputKey button, double time = double.NaN)
            {
                flow.Enqueue(Intent.Press(button, time));
                flow.FlushIntents();
            }

            Tap(InputKey.Confirm, 10);
            Tap(InputKey.Down, 10);
            Tap(cancel ? InputKey.Cancel : InputKey.Confirm, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(store.WriteCalls, Is.Zero);
            Tap(InputKey.Confirm);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void DuplicateRestoreKeepsClickBoundary([Values(11.99, 12, 12.05, 12.15, 12.151, 13.05)] double at)
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Enqueue(Intent.Press(InputKey.Confirm, 10));
            flow.Advance(10);
            flow.OnFocusChanged(false, 11);
            flow.OnFocusChanged(true, 12);
            flow.MarkConfirmationDrawn(12);
            flow.OnFocusChanged(true, 13);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion, at));
            flow.Advance(13.1);
            var accepted = at > 12.15;
            Assert.That(store.WriteCalls, Is.EqualTo(accepted ? 1 : 0));
            if (!accepted) { Assert.That(store.Content, Is.EqualTo(_a)); }
        }

        [Test]
        public void DuplicateRestoreDoesNotExtendConfirmation()
        {
            var store = new ProbeStore { Content = _a };
            var flow = FlowLab.NewFlow(store);
            flow.Enqueue(Intent.Press(InputKey.Confirm, 10));
            flow.Advance(10);
            flow.OnFocusChanged(false, 10.1);
            flow.OnFocusChanged(true, 10.2);
            flow.MarkConfirmationDrawn(10.2);
            flow.OnFocusChanged(true, 11);
            foreach (var at in new[] { 10.25, 10.5 })
            {
                flow.Enqueue(Intent.Pick(PickTarget.Menu, ShopFlow.ConfirmYes, flow.PickVersion, at));
                flow.Advance(11.1);
            }

            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }
    }
}
