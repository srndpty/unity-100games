#nullable enable
using System.Collections;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// 保存領域はメモリ上に差し替え、遊んでいるセーブに触れない。
    /// </summary>
    public sealed class KoganeSceneTests
    {
        private const string SceneName = "Kogane";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private KoganeSettings _settings = null!;
        private MemorySaveStore _store = null!;
        private KoganeGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<KoganeSettings>();
            _settings.EnterTicks = 6;
            _settings.LeaveTicks = 4;
            _store = new MemorySaveStore();
            KoganeGame.SetOverridesForTests(5, _settings, _store);
            _quits = 0;
            KoganeGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            KoganeGame.SetOverridesForTests(null, null, null);
            KoganeGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<KoganeGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private ShopFlow Flow => _game.Flow;

        private KoganeStage Stage => _game.Stage;

        private KoganeHud Hud => _game.Hud!;

        private bool Visible(string name) => Hud.Root.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Ticks(int ticks)
        {
            Flow.StepTicks(ticks);
            yield return Frames(2);
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>マウスで HUD の範囲の中心をクリックして 1 Tick 進める。</summary>
        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        private IEnumerator ClickButton(PickTarget target, int value = 0)
        {
            yield return Frames(1);
            yield return ClickPanel(Hud.ButtonBounds(target, value));
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("morning"), Is.True);
        }

        /// <summary>操縦役のクリックを、HUD のボタンの位置を仮想マウスで押して送る（Pick 以外は送らない）。</summary>
        private IEnumerator Drive(Merchant merchant, System.Func<bool> done, int maxTicks)
        {
            for (var t = 0; t < maxTicks && !done(); t++)
            {
                foreach (var i in merchant.Next(Flow))
                {
                    Assert.That(i.Kind, Is.EqualTo(IntentKind.Pick));
                    yield return Frames(1);
                    var bounds = Hud.ButtonBounds(i.Target, i.Value);
                    Assert.That(bounds.width, Is.GreaterThan(0f), $"{i.Target}（{i.Value}）のボタンが見えている");
                    yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value);
                }

                Flow.StepTicks(1);
                _game.Render();
            }

            yield return Frames(1);
        }

        [UnityTest]
        public IEnumerator TitleHowToAndStartWithMouseAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Stage.CustomerVisible, Is.False);
            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            Assert.That(Flow.MenuCursor, Is.EqualTo(ShopFlow.TitleHowTo));
            yield return Press(Key.Enter);
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(_store.Writes, Is.EqualTo(1), "朝のセーブ");
            Assert.That(Hud.FundsText, Does.StartWith("資金 1,500 G"));
        }

        [UnityTest]
        public IEnumerator MorningButtonsWithMouseMatchCoreAndShelf()
        {
            yield return Start();
            var run = Flow.Run!;
            yield return ClickButton(PickTarget.Buy, 3);
            yield return ClickButton(PickTarget.Buy, 3);
            yield return ClickButton(PickTarget.Shelve, 3);
            yield return ClickButton(PickTarget.TagUp, 3);
            Assert.That(run.Warehouse[3], Is.EqualTo(1));
            Assert.That(run.Shelf[3], Is.EqualTo(1));
            Assert.That(run.Tags[3], Is.EqualTo(105));
            Assert.That(Flow.Row, Is.EqualTo(3), "押した行を選ぶ");
            Assert.That(Stage.SlotItem(0), Is.EqualTo(3), "棚の最初の枠にチーズ");
            Assert.That(Stage.SlotCount(0), Is.EqualTo(1));
            Assert.That(Stage.SlotItem(1), Is.EqualTo(-1));
            Assert.That(Hud.RowText(3), Does.Contain("105%"));
            Assert.That(Hud.FundsText, Does.Contain(KoganeHud.Money(run.Funds)));

            // 押せない操作は Core の理由を案内に出す
            yield return ClickButton(PickTarget.Unshelve, 5);
            Assert.That(Flow.LastOutcome.Reason, Is.EqualTo(Reject.NotOnShelf));
            Assert.That(Hud.NoticeText, Is.EqualTo(ShopFlow.RejectText(Reject.NotOnShelf)));

            // キーでも同じ操作ができる（押したボタンの行を選んでいるので、チーズの行へ戻す）
            Assert.That(Flow.Row, Is.EqualTo(5));
            yield return Press(Key.UpArrow);
            yield return Press(Key.W);
            Assert.That(Flow.Row, Is.EqualTo(3));
            yield return Press(Key.Z);
            Assert.That(run.Warehouse[3], Is.EqualTo(2), "選んでいる行（チーズ）を仕入れる");
            yield return Press(Key.X);
            yield return Press(Key.LeftArrow);
            Assert.That(run.Shelf[3], Is.EqualTo(2));
            Assert.That(run.Tags[3], Is.EqualTo(100));
            Assert.That(Stage.SlotCount(0), Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator HaggleWithKeysSellsAndStageShowsTheCustomer()
        {
            _settings.BrowseWeight = 0;
            yield return LoadScene();
            yield return Start();
            var run = Flow.Run!;
            yield return Press(Key.Z);
            yield return Press(Key.Z);
            yield return Press(Key.X);
            yield return Press(Key.X);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Business));
            Assert.That(Visible("deal"), Is.True);
            Assert.That(Stage.CustomerVisible, Is.True, "客が入ってくる");
            var door = Stage.CustomerPosition;
            yield return Ticks(1);
            Assert.That(Stage.CustomerPosition.x, Is.LessThan(door.x), "入口から店の中へ歩く");
            for (var i = 0; i < 100 && Flow.Visit != Visit.Haggling; i++) { yield return Ticks(1); }
            Assert.That(Flow.Visit, Is.EqualTo(Visit.Haggling));
            var d = run.Deal!;
            Assert.That(Stage.HandItem, Is.EqualTo(d.Item), "手に取った品を持っている");
            Assert.That(Stage.CustomerPosition, Is.EqualTo(KoganeLayout.Counter));
            Assert.That(Hud.OfferText, Is.EqualTo(KoganeHud.Money(d.TagPrice)));

            // 期待より高く出して言い返させ、Y で受け入れる
            for (var i = 0; i < 100 && Flow.OfferPrice <= d.Expect; i++) { yield return Press(Key.UpArrow); }
            yield return Press(Key.Enter);
            Assert.That(d.State, Is.EqualTo(DealState.Countered));
            Assert.That(Hud.SpeechText, Does.Contain(KoganeHud.Money(d.Counter)));
            var counter = d.Counter;
            var funds = run.Funds;
            yield return Press(Key.Y);
            Assert.That(d.State, Is.EqualTo(DealState.Sold));
            Assert.That(run.Funds, Is.EqualTo(funds + counter));
            Assert.That(run.Ledger.Entries[run.Ledger.Count - 1].Kind, Is.EqualTo(EntryKind.Sale));
            Assert.That(Hud.FundsText, Does.Contain(KoganeHud.Money(run.Funds)));
            Assert.That(Hud.NoticeText, Does.Contain("売れました"));
            Assert.That(Stage.HandItem, Is.EqualTo(d.Item), "買った品を持って帰る");
            Assert.That(Stage.SlotCount(0), Is.EqualTo(1), "棚は 1 個減った");

            // 次の客は断る：品は棚へ戻り、手に持たずに帰る
            for (var i = 0; i < 100 && Flow.Visit != Visit.Haggling; i++) { yield return Ticks(1); }
            Assert.That(Flow.Visit, Is.EqualTo(Visit.Haggling));
            yield return Press(Key.N);
            Assert.That(run.LastDeal!.State, Is.EqualTo(DealState.Walked));
            Assert.That(Stage.HandItem, Is.EqualTo(-1));
            Assert.That(Stage.SlotCount(0), Is.EqualTo(1), "品は棚へ戻る");
        }

        [UnityTest]
        public IEnumerator MerchantClicksThroughTwoDaysAndResultMatchesTheLedger()
        {
            _settings.Days = 2;
            yield return LoadScene();
            yield return Start();
            var run = Flow.Run!;
            var merchant = new Merchant();
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Night, 20_000);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Night));
            Assert.That(Visible("night"), Is.True);
            Assert.That(Hud.NightText, Does.Contain(KoganeHud.Money(run.Today.Revenue)));
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Result, 20_000);
            merchant.Verify(Flow);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(merchant.Failures, Is.Empty, string.Join("\n", merchant.Failures.Take(3)));
            Assert.That(merchant.Sent, Is.GreaterThan(10));
            Assert.That(merchant.Verified, Is.EqualTo(merchant.Sent), "送ったクリックは全て実行された");
            var t = run.Ledger.Totals(run.Rules.StartFunds);
            Assert.That(Hud.ResultText, Does.Contain(KoganeHud.Signed(run.Profit)));
            Assert.That(Hud.ResultText, Does.Contain("売上 " + KoganeHud.Money(t.Revenue)));
            Assert.That(Hud.ResultText, Does.Contain("仕入れ " + KoganeHud.Money(t.Purchases)));
            Assert.That(_store.Content, Is.Null, "終わった試合のセーブは消す");

            // もう一度
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, ShopFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(Flow.Run, Is.Not.SameAs(run));
            Assert.That(Flow.Run!.Seed, Is.Not.EqualTo(run.Seed));
        }

        [UnityTest]
        public IEnumerator PauseStopsVisitsAndFocusReturnClickIsDropped()
        {
            yield return Start();
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Business));
            var ticks = Flow.VisitTicks;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return Ticks(30);
            Assert.That(Flow.VisitTicks, Is.EqualTo(ticks), "一時停止の間は客が動かない");

            // フォーカスが戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる
            Flow.OnFocusChanged(false, KoganeGame.Now);
            Flow.OnFocusChanged(true, KoganeGame.Now);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ShopFlow.PauseResume));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return new WaitForSecondsRealtime(0.3f);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ShopFlow.PauseResume));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Business));
            Assert.That(Flow.VisitTicks, Is.EqualTo(ticks - 1), "再開してから進む");
        }

        [UnityTest]
        public IEnumerator ReturningToTitleLooksLikeStartupAndContinueRestoresTheMorning()
        {
            var startShelf = Enumerable.Range(0, ShopConfig.ShelfKinds).Select(Stage.SlotItem).ToArray();
            var startTop = Visible("top");
            yield return Start();
            var merchant = new Merchant();
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Morning && Flow.Run!.Day == 2, 20_000);
            Assert.That(Flow.Run!.Day, Is.EqualTo(2));
            var morning = Flow.Run.StateHash();

            // 少し並べて開店し、客が入ってきたところでタイトルへ
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Business, 2000);
            Assert.That(Stage.CustomerVisible, Is.True);
            yield return Press(Key.Escape);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ShopFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("top"), Is.EqualTo(startTop));
            Assert.That(Enumerable.Range(0, ShopConfig.ShelfKinds).Select(Stage.SlotItem).ToArray(), Is.EqualTo(startShelf), "棚は起動直後と同じ");
            Assert.That(Stage.CustomerVisible, Is.False);

            // シーンを読み直して、続きから（2 日目の朝のセーブ）
            yield return LoadScene();
            Assert.That(Flow.CanContinue, Is.True);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleContinue));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(Flow.Run!.Day, Is.EqualTo(2));
            Assert.That(Flow.Run.StateHash(), Is.EqualTo(morning));
        }

        private const string LongReason = "The process cannot access the file 'C:\\Users\\someone\\AppData\\LocalLow\\Games100\\064 Shopkeeper\\とても長い名前のフォルダ\\kogane_save.txt' because it is being used by another process. 別のプロセスがファイルを使っているため、このファイルを開けません。しばらく待ってからもう一度試してください。";

        /// <summary>シーンの試合と同じ規則で作った、2 日目の朝のセーブ。</summary>
        private string MorningSave()
        {
            var store = new MemorySaveStore();
            var flow = new ShopFlow(_settings.ToConfig(), store, 77, _settings.ToFlowSettings());
            flow.StartNew();
            var merchant = new Merchant();
            for (var i = 0; i < 20_000 && flow.Run!.Day < 2; i++)
            {
                foreach (var intent in merchant.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
            }

            Assert.That(flow.Run!.Day, Is.EqualTo(2));
            return store.Content!;
        }

        private void AssertInside(string name, string container)
        {
            Assert.That(Visible(name), Is.True, name);
            var inner = Hud.Root.Q(name).worldBound;
            var outer = Hud.Root.Q(container).worldBound;
            Assert.That(inner.width > 1f && inner.height > 1f, Is.True, $"{name} が潰れている {inner}");
            Assert.That(
                inner.xMin >= outer.xMin - 1f && inner.xMax <= outer.xMax + 1f && inner.yMin >= outer.yMin - 1f && inner.yMax <= outer.yMax + 1f,
                Is.True,
                $"{name} {inner} が {container} {outer} からはみ出す");
        }

        private string Text(string name) => Hud.Root.Q<Label>(name).text;

        /// <summary>製品と同じ時計で、実際のマウスの経路を通して 1 回クリックする（Tick をテストから進めない）。</summary>
        private IEnumerator RealClick(Vector2 panelPoint)
        {
            yield return _mouse.Click(_game.ScreenOfPanel(panelPoint)!.Value);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ExistingSaveIsNotOverwrittenByDoubleClicksOrHeldKeys()
        {
            var save = MorningSave();
            _store.Content = save;
            yield return LoadScene();
            Time.timeScale = 1f;
            var start = Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleStart).center;
            yield return RealClick(start);
            Assert.That(Flow.Confirming, Is.EqualTo(ConfirmKind.StartNew));
            Assert.That(Visible("confirm") && !Visible("title"), Is.True);
            Assert.That(Text("confirm-question"), Does.Contain("2 日目"));
            Assert.That((Text("confirm-row-0-cursor"), Text("confirm-row-0-label"), Text("confirm-row-1-label")), Is.EqualTo(("▶", "やめる", "置き換えて、はじめから")));
            AssertInside("confirm-box", "confirm");

            // 開いた直後から「はい」の上で 1 秒余り連打しても決まらない（実際のマウスの押下だけで試す）
            var yes = Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmYes).center;
            var until = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < until) { yield return RealClick(yes); }
            Assert.That((Flow.Confirming, _store.Content), Is.EqualTo((ConfirmKind.StartNew, save)));

            // 間を空けてから「やめる」。閉じた直後のクリックは、背後のタイトルの項目に効かない
            yield return new WaitForSecondsRealtime((float)ShopFlow.ConfirmGuardSeconds + 0.1f);
            yield return RealClick(Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmNo).center);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return RealClick(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleContinue).center);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));

            // Enter を押したままでも、確認の先へ進まない
            yield return new WaitForSecondsRealtime((float)ShopFlow.ConfirmGuardSeconds + 0.1f);
            yield return _keyboard.Tap(Key.UpArrow);
            while (Flow.MenuCursor != ShopFlow.TitleStart) { yield return _keyboard.Tap(Key.UpArrow); }
            _keyboard.Hold(Key.Enter);
            yield return new WaitForSecondsRealtime(1f);
            Assert.That((Flow.Confirming, Flow.MenuCursor), Is.EqualTo((ConfirmKind.StartNew, ShopFlow.ConfirmNo)));
            _keyboard.Hold();
            yield return null;
            Assert.That(_store.Content, Is.EqualTo(save));

            // 間を空けた「はい」のクリックで始まる。その直後のクリックで仕入れたり開店したりしない
            yield return RealClick(Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmYes).center);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Assert.That(_store.Content, Is.Not.EqualTo(save));
            yield return Frames(1);
            var executed = Flow.Executed;
            yield return RealClick(Hud.ButtonBounds(PickTarget.Buy, 0).center);
            yield return RealClick(Hud.ButtonBounds(PickTarget.Open, 0).center);
            Assert.That((Flow.Screen, Flow.Executed), Is.EqualTo((FlowScreen.Morning, executed)));
            yield return new WaitForSecondsRealtime((float)ShopFlow.ConfirmGuardSeconds + 0.1f);
            yield return RealClick(Hud.ButtonBounds(PickTarget.Buy, 0).center);
            Assert.That(Flow.Run!.Warehouse[0], Is.EqualTo(1), "間を空ければ、すぐ効く");
        }

        [UnityTest]
        public IEnumerator SaveProblemStaysVisibleWithLongReasonsAndCanBeRetried()
        {
            var save = MorningSave();
            _store.Content = save;
            _store.ReadFailure = LongReason;
            yield return LoadScene();
            Assert.That(Text("title-notice"), Does.Contain(LongReason));
            AssertInside("title-notice", "title");
            yield return Start();
            var warning = Hud.Root.Q("save-warning").worldBound;
            Assert.That(Visible("save-warning") && warning.xMax <= Hud.Root.worldBound.xMax, Is.True, warning.ToString());

            // バッチ実行の画面は 4:3 なので、対象で最も狭い 16:10（高さ 1080 のときの幅 1728）で品の表の右に収まる幅かを見る
            var right = Hud.Root.worldBound.xMax - warning.xMax;
            Assert.That(warning.width + right, Is.LessThan((Hud.Root.worldBound.height * 1.6f) - Hud.Root.Q("morning").worldBound.xMax), "品の表に重ならない");

            // 取引の案内が出ても、保存できていない印は残る
            yield return ClickButton(PickTarget.Buy, 0);
            Assert.That(Hud.NoticeText, Does.Contain("仕入れました"));
            Assert.That(Visible("save-warning"), Is.True);
            yield return ClickButton(PickTarget.Shelve, 0);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Business));
            Assert.That(Visible("save-warning"), Is.True);

            yield return Press(Key.Escape);
            Assert.That(Text("pause-problem"), Does.Contain(LongReason));
            foreach (var name in new[] { "pause-problem", "pause-row-0", "pause-row-1", "pause-row-2" }) { AssertInside(name, "pause-menu"); }
            AssertInside("pause-row-1-label", "pause-row-1");
            AssertInside("pause-menu", "pause");

            // 保存せずに離れるのは確かめる
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ShopFlow.PauseTitle));
            Assert.That((Flow.Confirming, Text("confirm-row-1-label")), Is.EqualTo((ConfirmKind.LeaveTitle, "セーブせずにタイトルへ")));
            Assert.That(Stage.CustomerVisible, Is.True, "確認の後ろの客は消えない");
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmNo));

            // 読めるようになったら、確かめて今朝の状態で置き換える
            _store.ReadFailure = null;
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ShopFlow.PauseSave));
            Assert.That((Flow.Confirming, Text("confirm-row-1-label"), _store.Content), Is.EqualTo((ConfirmKind.SaveMorning, "今朝のセーブで置き換える", save)));
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmYes));
            Assert.That((Flow.Screen, Flow.Standing), Is.EqualTo((FlowScreen.Paused, SaveStanding.DayInProgress)));
            Assert.That(_store.Content, Is.Not.EqualTo(save));
            Assert.That(Visible("pause-row-2") || Visible("pause-problem"), Is.False, "保存できていれば出ない");
            Assert.That(Text("pause-row-1-label"), Does.Contain("今日の進みは残りません"));
            AssertInside("pause-row-1-label", "pause-row-1");
            yield return Press(Key.Escape);
            Assert.That((Flow.Screen, Visible("save-warning")), Is.EqualTo((FlowScreen.Business, false)));
        }

        [UnityTest]
        public IEnumerator BrokenSaveWithALongReasonFitsTheConfirm()
        {
            _store.Content = "kind=" + LongReason + LongReason + "\nchecksum=00000000\n";
            yield return LoadScene();
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleStart));
            Assert.That(Flow.Confirming, Is.EqualTo(ConfirmKind.StartNew));
            foreach (var name in new[] { "confirm-question", "confirm-row-0", "confirm-row-1" }) { AssertInside(name, "confirm-box"); }
            AssertInside("confirm-box", "confirm");
        }

        [UnityTest]
        public IEnumerator UndeletableFinishedSaveIsShownOnTheResult()
        {
            _settings.Days = 1;
            yield return LoadScene();
            yield return Start();
            var merchant = new Merchant();
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Night, 20_000);
            _store.WriteFailure = LongReason;
            yield return Drive(merchant, () => Flow.Screen == FlowScreen.Result, 100);
            yield return Frames(2);
            Assert.That(Text("result-notice"), Does.Contain(LongReason));
            foreach (var name in new[] { "result-notice", "result-row-0", "result-row-1" }) { AssertInside(name, "result-box"); }
            AssertInside("result-box", "result");
            _store.WriteFailure = null;
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, ShopFlow.ResultTitle));
            Assert.That((Flow.Screen, Flow.CanContinue, _store.Content, Text("title-notice")), Is.EqualTo((FlowScreen.Title, false, (string?)null, "")));
        }

        /// <summary>差し替えがなくても、バッチ実行では本物の保存先を使わない。最初の読み込みから一時領域。</summary>
        [UnityTest]
        public IEnumerator WithoutOverridesTheBatchRunUsesOnlyTheTemporaryFolder()
        {
            KoganeGame.SetOverridesForTests(3, _settings, null);
            if (!Application.isBatchMode) { Assert.Ignore("GUI のエディタでは本物の保存先になるので、読み込まない"); }
            yield return LoadScene();
            var path = ((FileSaveStore)_game.FirstStore).FilePath;
            Assert.That(path, Does.StartWith(System.IO.Path.GetFullPath(Application.temporaryCachePath)));
            Assert.That(path, Does.Not.StartWith(System.IO.Path.GetFullPath(Application.persistentDataPath)));
            _game.Store.TryDelete(out _);
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleQuit));
            yield return Frames(2);
            Assert.That(_quits, Is.EqualTo(1));
        }

        /// <summary>隔離した保存先は、シーンを読み直しても同じ場所。前の実行が残したフォルダは使わず、消しもしない。</summary>
        [UnityTest]
        public IEnumerator IsolatedFolderIsStableAcrossReloadsAndOwnedByThisRun()
        {
            if (!Application.isBatchMode) { Assert.Ignore("GUI のエディタでは本物の保存先になるので、読み込まない"); }
            KoganeGame.SetOverridesForTests(3, _settings, null);
            yield return LoadScene();
            var first = ((FileSaveStore)_game.FirstStore).FilePath;
            Assert.That(_game.Store.TryWrite("前のシーンの記録", out _), Is.True);
            yield return LoadScene();
            Assert.That(((FileSaveStore)_game.FirstStore).FilePath, Is.EqualTo(first));
            _game.Store.TryRead(out var text, out _);
            Assert.That(text, Is.EqualTo("前のシーンの記録"));
            Assert.That(_game.Store.TryDelete(out _), Is.True);
            StringAssert.IsMatch("^kogane_isolated_[0-9a-f]{32}$", System.IO.Path.GetFileName(IsolatedSaveFolder.Current));
        }

        /// <summary>片付けの失敗（使用中・権限）は場所と理由を警告に残して続け、想定外の例外は隠さない。</summary>
        [Test]
        public void IsolatedFolderDeleteFailuresAreReportedAndUnexpectedOnesAreNotHidden()
        {
            var folder = System.IO.Path.Combine(Application.temporaryCachePath, "delete_test_" + System.Guid.NewGuid().ToString("N"));
            void Delete() => IsolatedSaveFolder.Delete(folder, path => System.IO.Directory.Delete(path, true));
            Assert.DoesNotThrow(Delete, "一度も保存していない");
            LogAssert.NoUnexpectedReceived();

            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, "save.txt");
            using (new System.IO.FileStream(file, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None))
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(System.IO.Path.GetFileName(folder) + ".*IOException"));
                Assert.DoesNotThrow(Delete);
            }

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(System.IO.Path.GetFileName(folder) + ".*UnauthorizedAccessException 権限"));
            Assert.DoesNotThrow(() => IsolatedSaveFolder.Delete(folder, _ => throw new System.UnauthorizedAccessException("権限")));
            Assert.Throws<System.InvalidOperationException>(() => IsolatedSaveFolder.Delete(folder, _ => throw new System.InvalidOperationException()));

            Delete();
            Assert.That(System.IO.Directory.Exists(folder), Is.False);
        }

        [UnityTest]
        public IEnumerator LateConfirmationInput([Values(true, false)] bool oldDirection,
            [Values(true, false)] bool oldDecision)
        {
            var original = MorningSave();
            _store.Content = original;
            yield return LoadScene();
            Time.timeScale = 1f;
            var direction = InputSystem.AddDevice<Keyboard>();
            var decision = InputSystem.AddDevice<Keyboard>();
            try
            {
                yield return new WaitForSecondsRealtime(0.2f);
                var old = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
                yield return null;
                yield return _keyboard.Tap(Key.Enter);
                yield return new WaitForSecondsRealtime(0.7f);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));

                // 各端末で最初のイベントにし、直前の通常入力より古いために機器側で落ちる列を避ける。
                void Send(Keyboard device, Key key, bool delayed)
                {
                    var at = delayed ? old : UnityEngine.InputSystem.LowLevel.InputState.currentTime;
                    InputSystem.QueueStateEvent(device, new UnityEngine.InputSystem.LowLevel.KeyboardState(key), at);
                    InputSystem.QueueStateEvent(device, new UnityEngine.InputSystem.LowLevel.KeyboardState(), at);
                }

                Send(direction, Key.DownArrow, oldDirection);
                yield return null;
                yield return null;
                var selected = Flow.MenuCursor;
                Send(decision, Key.Enter, oldDecision);
                yield return null;
                yield return null;
                var approved = !oldDirection && !oldDecision;
                Assert.That(_store.Writes, Is.EqualTo(approved ? 1 : 0));
                Assert.That(selected, Is.EqualTo(oldDirection ? 0 : 1));
                Assert.That(Flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.Confirm : approved ? FlowScreen.Morning : FlowScreen.Title));
                if (!approved) { Assert.That(_store.Content, Is.EqualTo(original)); }
            }
            finally
            {
                InputSystem.RemoveDevice(direction);
                InputSystem.RemoveDevice(decision);
            }
        }

        [UnityTest]
        public IEnumerator LateMouseKeepsDeadline()
        {
            var original = MorningSave();
            _store.Content = original;
            yield return LoadScene();
            Time.timeScale = 1f;
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                var old = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
                yield return new WaitForSecondsRealtime(0.7f);
                yield return _keyboard.Tap(Key.Enter);
                yield return null;
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                var point = Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmYes).center;
                var at = _game.ScreenOfPanel(point)!.Value;
                double Deadline() => (double)typeof(ShopFlow)
                    .GetField("_guardUntil", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(Flow)!;
                var deadline = Deadline();
                InputSystem.QueueStateEvent(mouse,
                    new UnityEngine.InputSystem.LowLevel.MouseState { position = at }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left), old);
                InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = at }, old);
                yield return null;
                yield return null;
                Assert.That(Deadline(), Is.EqualTo(deadline));
                Assert.That(_store.Content, Is.EqualTo(original));
                yield return new WaitForSecondsRealtime(0.7f);
                yield return RealClick(point);
                Assert.That(_store.Writes, Is.EqualTo(1));
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        /// <summary>
        /// 確認の間にフォーカスを失うと「やめる」へ戻り、復帰後の Enter だけでは承認しない（3E10-05）。描き直した後に選び直せば承認できる。
        /// undrawn は描き直す前に実際に届いた操作、beforeDraw は描き直す前の時刻のまま後から届いた操作。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("start", "leave")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "unprocessed", "inside", "heldDecision", "undrawn", "beforeDraw", "fresh", "yesClick", "freshClick")] string path)
        {
            var store = new MemorySaveStore { Content = MorningSave(), ReadFailure = question == "leave" ? "使用中です" : null };
            KoganeGame.SetOverridesForTests(5, _settings, store);
            yield return LoadScene();
            yield return Pick(ShopFlow.TitleStart);
            if (question == "leave")
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Morning));
                store.ReadFailure = null;
                yield return Press(Key.Escape);
                yield return Pick(ShopFlow.PauseTitle);
            }

            var from = question == "leave" ? FlowScreen.Paused : FlowScreen.Title;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Time.timeScale = 1f;
            yield return new WaitForSecondsRealtime(0.6f);
            var (original, writes) = (store.Content, store.Writes);
            var asking = Flow.Screen;
            using var devices = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var mouse = devices.AddMouse();
            var yes = _game.ScreenOfPanel(Hud.MenuRowBounds(FlowScreen.Confirm, ShopFlow.ConfirmYes).center)!.Value;
            static IEnumerator Settle()
            {
                for (var i = 0; i < 4; i++) { yield return null; }
            }

            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Settle();
            Assert.That(Flow.MenuCursor, Is.EqualTo(1));

            if (path is "escape" or "sameUpdate" or "unprocessed" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
            if (path == "heldDecision") { devices.Keys(a, InputState.currentTime, Key.Enter); }
            if (path == "yesClick") { devices.Left(mouse, yes, true, InputState.currentTime); }
            if (path != "unprocessed") { InputSystem.Update(); }
            _game.SendMessage("OnApplicationFocus", false);
            if (path is not ("sameUpdate" or "unprocessed" or "heldDecision"))
            {
                if (path == "inside")
                {
                    devices.Stroke(a, InputState.currentTime, Key.DownArrow);
                    devices.Stroke(a, InputState.currentTime, Key.Enter);
                }

                yield return null;
            }

            _game.SendMessage("OnApplicationFocus", true);
            var returned = InputState.currentTime;
            if (path == "undrawn")
            {
                devices.Stroke(b, returned, Key.DownArrow);
                devices.Stroke(b, returned, Key.Enter);
                InputSystem.Update();
            }

            yield return Settle();
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((asking, 0)));
            Assert.That((store.Writes, store.Content), Is.EqualTo((writes, original)));
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return Settle();
                    break;
                case "yesClick":
                    devices.Left(mouse, yes, false, InputState.currentTime);
                    yield return Settle();
                    Assert.That((Flow.Screen, store.Writes), Is.EqualTo((asking, writes)), "失う前に押したボタン");
                    break;
                case "freshClick":
                    yield return new WaitForSecondsRealtime(0.3f);
                    devices.Left(mouse, yes, true, InputState.currentTime);
                    yield return Settle();
                    devices.Left(mouse, yes, false, InputState.currentTime);
                    AssertApproved();
                    yield break;
                case "heldDecision":
                    devices.Keys(a, InputState.currentTime);
                    yield return Settle();
                    Assert.That((Flow.Screen, store.Writes), Is.EqualTo((asking, writes)), "失う前から押していた決定");
                    break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return Settle();
                    Assert.That(Flow.MenuCursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Settle();
            if (path == "fresh") { AssertApproved(); }
            else { Assert.That((Flow.Screen, store.Writes, store.Content), Is.EqualTo((from, writes, original))); }

            void AssertApproved()
            {
                if (question == "leave") { Assert.That((Flow.Screen, store.Writes, store.Content), Is.EqualTo((FlowScreen.Title, writes, original))); }
                else { Assert.That((store.Writes, store.Content != original), Is.EqualTo((writes + 1, true))); }
            }
        }

        /// <summary>メニューの行を選んで決定する。</summary>
        private IEnumerator Pick(int item)
        {
            for (var i = 0; i < 8 && Flow.MenuCursor != item; i++) { yield return Press(Key.DownArrow); }
            Assert.That(Flow.MenuCursor, Is.EqualTo(item));
            yield return Press(Key.Enter);
        }
    }
}
