#nullable enable
using System.Collections;
using System.Linq;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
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
    /// </summary>
    public sealed class KomaSceneTests
    {
        private const string SceneName = "Komanezumi";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private KomaSettings _settings = null!;
        private KomaGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<KomaSettings>();
            _settings.ClosingTicks = 5;
            KomaGame.SetOverridesForTests(5, _settings);
            _quits = 0;
            KomaGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            KomaGame.SetOverridesForTests(null, null);
            KomaGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<KomaGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private DinerFlow Flow => _game.Flow;

        private KomaStage Stage => _game.Stage;

        private KomaHud Hud => _game.Hud!;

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

        /// <summary>パネルの点を画面の点にする（KomaGame.PanelPoint の逆。拡縮と平行移動を 2 点から求める）。</summary>
        private Vector2 ScreenOfPanel(Vector2 panel)
        {
            var p = Hud.Root.panel;
            var o = RuntimePanelUtils.ScreenToPanel(p, Vector2.zero);
            var a = RuntimePanelUtils.ScreenToPanel(p, new Vector2(100f, 100f));
            var down = new Vector2((panel.x - o.x) * 100f / (a.x - o.x), (panel.y - o.y) * 100f / (a.y - o.y));
            return new Vector2(down.x, Screen.height - down.y);
        }

        /// <summary>マウスで HUD の範囲（メニューの行・予約の札）の中心をクリックして 1 Tick 進める。</summary>
        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(ScreenOfPanel(bounds.center));
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>店の点をマウスでクリックする（Tick は進めない）。</summary>
        private IEnumerator ClickShop(Vec2i p, bool right = false)
        {
            yield return _mouse.Click(_game.ScreenOf(p), right);
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator Open()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, DinerFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Service));
            Assert.That(Visible("top"), Is.True);
        }

        [UnityTest]
        public IEnumerator TitleHowToAndOpenWithMouseAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            yield return Press(Key.S);
            Assert.That(Flow.MenuCursor, Is.EqualTo(DinerFlow.TitleHowTo));
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return _mouse.Click(new Vector2(Screen.width / 2f, Screen.height / 2f));
            Flow.StepTicks(1);
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "クリックでタイトルへ");
            yield return Open();
            Assert.That(Visible("title"), Is.False);
            Assert.That(Flow.Day, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator ClickAreasMatchTheDrawnStage()
        {
            Assert.That(Stage.Mismatch(), Is.Null);
            var layout = KomaLayout.Layout;
            for (var t = 0; t < layout.Tables.Count; t++)
            {
                var c = layout.Tables[t].Center;
                Assert.That(_game.WorldPoint(_game.ScreenOf(c)).X, Is.EqualTo(c.X).Within(8), "画面と店の座標の往復");
                Assert.That(DinerFlow.Resolve(layout, _game.WorldPoint(_game.ScreenOf(c))).Index, Is.EqualTo(t));
                Assert.That((Vector2)KomaStage.TableCenter(t), Is.EqualTo((Vector2)KomaLayout.World(c)));
            }

            // 店の全体が画面に入る（上下の帯を除いても席と行列と料理口が見える）
            var cam = _game.ViewCamera;
            foreach (var p in layout.Tables.Select(t => t.Center).Concat(layout.QueueSlots).Concat(layout.PassSlots))
            {
                var v = cam.WorldToViewportPoint(KomaLayout.World(p));
                Assert.That(v.x, Is.InRange(0.02f, 0.98f));
                Assert.That(v.y, Is.InRange(0.1f, 0.85f));
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator QueueThenTableReservesAndCardsCancel()
        {
            yield return Open();
            yield return Ticks(2);
            var day = Flow.Day!;
            var layout = day.Layout;
            Assert.That(day.Queue.Count, Is.EqualTo(1));
            var party = day.Queue[0];
            Assert.That(Stage.QueuePeople.Count(r => r.enabled), Is.EqualTo(day.Parties[party].Size), "行列の人数");

            // 指している物の枠
            _mouse.Move(_game.ScreenOf(layout.Tables[0].Center));
            yield return Frames(3);
            Assert.That(Stage.Hover.enabled, Is.True);
            Assert.That((Vector2)Stage.Hover.transform.localPosition, Is.EqualTo((Vector2)KomaStage.TableCenter(0)));

            yield return ClickShop(layout.QueueSlots[0]);
            Assert.That(Flow.SelectedParty, Is.EqualTo(party));
            Assert.That(Stage.QueueRings[0].enabled, Is.True, "選んだ組の輪");
            yield return ClickShop(layout.Tables[0].Center);
            Assert.That(day.Tasks.Count, Is.EqualTo(1));
            Assert.That(day.Tasks[0].Request, Is.EqualTo(Day.Seat(party, 0)));
            yield return Frames(2);
            Assert.That(Hud.CardText(0), Is.EqualTo(KomaHud.TaskText(day, day.Tasks[0])));
            Assert.That(Stage.Markers[0].enabled, Is.True, "番号札 1");
            Assert.That(Stage.QueueRings[0].enabled, Is.False);

            // 札のクリックで取り消す
            yield return ClickPanel(Hud.CardBounds(0));
            Assert.That(day.Tasks, Is.Empty);
            Assert.That(Stage.Markers[0].enabled, Is.False);
            Assert.That(Hud.CardText(0), Is.Empty);

            // 予約して右クリックで取り消す
            yield return ClickShop(layout.QueueSlots[0]);
            yield return ClickShop(layout.Tables[0].Center);
            Assert.That(day.Tasks.Count, Is.EqualTo(1));
            yield return ClickShop(layout.Tables[0].Center, right: true);
            Assert.That(day.Tasks, Is.Empty);

            // 拒否の理由は下の帯に出る
            yield return ClickShop(layout.Tables[2].Center);
            yield return Frames(2);
            Assert.That(Hud.NoticeText, Is.EqualTo(DinerFlow.RefusalText(Refusal.NotDirty)));
        }

        [UnityTest]
        public IEnumerator HostessClicksThroughTheRealInputToTheResultAndAgain()
        {
            _settings.OpenTicks = 70 * 60;
            _game.Reinitialize(5);
            yield return Open();
            var day = Flow.Day!;
            var hostess = new Hostess();
            var clicks = 0;
            var escortSeen = false;
            var handSeen = false;
            while (Flow.Screen == FlowScreen.Service)
            {
                var intents = hostess.Next(Flow);
                foreach (var i in intents)
                {
                    clicks++;
                    if (i.Kind == IntentKind.Select) { yield return _mouse.Click(_game.ScreenOf(new Vec2i(i.X, i.Y))); }
                    else { yield return _mouse.Click(new Vector2(Screen.width / 2f, Screen.height / 2f), right: true); }
                }

                Flow.StepTicks(1);
                if (day.Parties.Any(p => p.State == PartyState.Escorted))
                {
                    _game.Render();
                    escortSeen |= Stage.Escort.Any(r => r.enabled);
                }

                if (day.Hand == HandKind.Dish)
                {
                    _game.Render();
                    handSeen |= Stage.Hand.enabled && Stage.Hand.sprite == Stage.DishSprite(day.Parties[day.HandParty].Kind);
                }
            }

            hostess.Verify(Flow);
            Assert.That(hostess.Pending, Is.False, "最後の予約も確かめた");
            Assert.That(hostess.Failures, Is.Empty, "仮想マウスのクリックが全て期待どおりの予約になる");
            Assert.That(hostess.Accepted, Is.EqualTo(hostess.Sent));
            Assert.That(clicks, Is.GreaterThan(20));
            Assert.That(escortSeen && handSeen, Is.True, "案内中の組と運ぶ料理を描く");
            Assert.That(day.PaidCount, Is.GreaterThan(0));
            yield return Frames(2);
            Assert.That(Visible("closing"), Is.True);
            yield return Ticks(_settings.ClosingTicks);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return Frames(2);
            Assert.That(Hud.ResultText, Does.Contain($"売上 ¥{day.Sales * 100:N0}（目標 ¥{day.TargetSales * 100:N0}）"));
            Assert.That(Hud.ResultText, Does.Contain($"お会計 {day.PaidCount} 組"));
            Assert.That(Hud.ResultText, Does.Contain($"怒って帰った {day.AngryCount} 組"));
            var paidByType = Enumerable.Range(0, DinerConfig.TypeCount).Sum(k => day.Parties.Where(p => (int)p.Kind == k && p.State == PartyState.Paid).Sum(p => p.Payment));
            Assert.That(paidByType, Is.EqualTo(day.Sales), "内訳の合計 ＝ 売上");

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, DinerFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Service));
            Assert.That(Flow.Serial, Is.EqualTo(2));
            Assert.That(Flow.Day!.Seed, Is.Not.EqualTo(day.Seed));
            Assert.That(Stage.Seats.Count(r => r.enabled), Is.Zero, "新しい 1 日の席は空");
        }

        [UnityTest]
        public IEnumerator AngryPartyDisappearsWithItsDish()
        {
            var config = _settings.ToConfig();
            var scripted = Day.Scripted(config, new[] { new Arrival(0, CustomerKind.Couple, 2) });
            yield return Open();
            Flow.StartScripted(scripted);
            var day = Flow.Day!;
            var layout = day.Layout;
            yield return Ticks(1);
            yield return ClickShop(layout.QueueSlots[0]);
            yield return ClickShop(layout.Tables[3].Center);
            for (var i = 0; i < 5000 && day.Parties[0].State != PartyState.WaitingOrder; i++) { Flow.StepTicks(1); }
            yield return ClickShop(layout.Tables[3].Center);
            for (var i = 0; i < 5000 && day.Parties[0].Dish != DishState.OnPass; i++) { Flow.StepTicks(1); }
            yield return ClickShop(layout.PassSlots[day.PassSlotOf(0)]);
            for (var i = 0; i < 5000 && day.Hand != HandKind.Dish; i++) { Flow.StepTicks(1); }
            yield return Frames(2);
            Assert.That(Stage.Hand.enabled, Is.True, "運んでいる料理");
            Assert.That(Stage.Seats.Count(r => r.enabled), Is.EqualTo(2));
            Assert.That(Stage.TableBubbles[3].enabled, Is.True);

            // 待ちきれずに帰る（満足度を直接作る）
            var p = day.Parties[0];
            p.Satisfaction = 1;
            p.WaitedTicks = day.TypeOf(p.Kind).GraceTicks;
            yield return Ticks(1);
            Assert.That(p.State, Is.EqualTo(PartyState.Angry));
            Assert.That(Stage.Hand.enabled, Is.False, "手の料理は捨てる");
            Assert.That(Stage.Seats.Count(r => r.enabled), Is.Zero);
            Assert.That(Stage.TableBubbles[3].enabled, Is.False);
            Assert.That(Stage.TableDirty[3].enabled, Is.True, "席は片付けが要る");
            Assert.That(Stage.Markers.Count(r => r.enabled), Is.Zero, "予約は消える");
            Assert.That(Hud.NoticeText, Does.Contain("帰りました"));
        }

        [UnityTest]
        public IEnumerator PauseStopsTheClockAndTheRefocusClickIsDropped()
        {
            yield return Open();
            yield return Ticks(10);
            var tick = Flow.Day!.Tick;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return Ticks(20);
            Assert.That(Flow.Day!.Tick, Is.EqualTo(tick));
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, DinerFlow.PauseResume));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "ウィンドウを選び直すクリックは捨てる");
            yield return new WaitForSecondsRealtime(0.3f);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, DinerFlow.PauseResume));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Service));
            yield return Ticks(5);
            Assert.That(Flow.Day!.Tick, Is.EqualTo(tick + 6), "再開のクリックの Tick と 5 Tick");
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            yield return Open();
            var hostess = new Hostess();
            for (var i = 0; i < 2400; i++)
            {
                foreach (var x in hostess.Next(Flow)) { Flow.Enqueue(x); }
                Flow.StepTicks(1);
            }

            yield return ClickShop(Flow.Day!.Layout.QueueSlots[0]);
            yield return Frames(2);
            Assert.That(Snapshot(), Is.Not.EqualTo(startup));
            yield return Press(Key.Escape);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, DinerFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            Assert.That(Snapshot(), Is.EqualTo(startup), "タイトルの店は起動直後と同じ");
            Assert.That(Visible("top"), Is.False);
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, DinerFlow.TitleQuit));
            yield return Frames(2);
            Assert.That(_quits, Is.EqualTo(1));
        }

        private string Snapshot()
        {
            var s = new System.Text.StringBuilder();
            foreach (var r in Stage.GetComponentsInChildren<SpriteRenderer>(true).Where(r => r.enabled))
            {
                s.Append(r.name).Append(r.transform.localPosition).Append(r.sprite != null ? r.sprite.name : "-").Append(r.flipX).Append(';');
            }

            return s.ToString();
        }
    }
}
