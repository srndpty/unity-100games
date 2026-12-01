#nullable enable
using System.Collections;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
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

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ShopFlow.TitleQuit));
            yield return Frames(2);
            Assert.That(_quits, Is.EqualTo(1));
        }
    }
}
