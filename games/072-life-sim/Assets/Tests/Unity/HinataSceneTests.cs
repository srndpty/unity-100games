#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、指示は住人と家具の画面の点をクリックする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。描画と HUD は Core の状態と照合する。
    /// シーンは実行ごとに別のシードで 1 日を作るので、偶然の出来事を待たず、必ず起きる場面と Core の状態との照合で確かめる。
    /// </summary>
    public sealed class HinataSceneTests
    {
        private const string SceneName = "Hinata";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private HinataSettings _settings = null!;
        private HinataGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HinataSettings>();
            HinataGame.SetOverridesForTests(_settings);
            _quits = 0;
            HinataGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HinataGame.SetOverridesForTests(null);
            HinataGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HinataGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private LifeFlow Flow => _game.Flow;

        private HinataStage View => _game.Stage;

        private HinataHud Hud => _game.Hud!;

        private HouseMap Map => Flow.Rules.Map;

        private int Bookshelf => CarePlan.First(Flow.Run!, FurnitureKind.Bookshelf);

        private bool Visible(string name) => Hud.Root.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator ClickScreen(Vector2 screen)
        {
            yield return _mouse.Move(screen);
            yield return _mouse.Click(screen);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return ClickScreen(_game.ScreenOfPanel(bounds.center)!.Value);
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, LifeFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
            Assert.That(Visible("side"), Is.True);
        }

        /// <summary>間取りに描かれた住人をクリックして選ぶ。</summary>
        private IEnumerator ClickResident(int id)
        {
            yield return ClickScreen(_game.ScreenOfCell(Flow.Run!.ResidentAt(id).Cell));
            Assert.That(Flow.Selected, Is.EqualTo(id));
        }

        /// <summary>描いている家具・席の予約・指示の点・夕暮れ・住人が Core と一致する（四角形の数・色と、住人の体の位置）。</summary>
        private void AssertStageMatches()
        {
            var run = Flow.Run!;
            var furniture = Map.FurnitureCount + Map.SeatCount;
            for (var s = 0; s < Map.SeatCount; s++)
            {
                if (!run.Reservations.IsFree(s)) { furniture++; }
            }

            for (var i = 0; i < run.ResidentCount; i++) { furniture += Mathf.Min(run.ResidentAt(i).Queue.Count, HinataStage.QueueDots); }
            Assert.That(View.FurnitureLayer.Count, Is.EqualTo(furniture), "家具・席・予約・指示");
            Assert.That(View.Shade.Count, Is.EqualTo(HinataStage.ShadeAt(run.Minute) > 0f ? 1 : 0), "夕暮れ");

            // 予約された席には、予約した住人の色の輪
            for (var s = 0; s < Map.SeatCount; s++)
            {
                var owner = run.Reservations.OwnerOf(s);
                if (owner < 0) { continue; }
                Vector2 at = HinataLayout.CellCenter(Map, Map.SeatCell(s));
                var ring = Enumerable.Range(0, View.FurnitureLayer.Count).Any(q => Vector2.Distance(View.FurnitureLayer.CenterOf(q), at) < 1e-4f
                    && View.FurnitureLayer.ColorOf(q).Equals(HinataStage.ResidentColors[owner]));
                Assert.That(ring, Is.True, $"席 {s} の予約の輪");
            }

            var residents = 0;
            for (var i = 0; i < run.ResidentCount; i++)
            {
                var r = run.ResidentAt(i);
                if (r.Away) { continue; }
                residents += 3 + (i == Flow.Selected ? 1 : 0) + (HinataStage.NeedsAlert(run.Rules, r) ? 1 : 0);
                if (r.Using && Actions.UsesFurniture(r.Action) && r.Action != ActionKind.Sleep) { residents += r.Progress > 0 ? 2 : 1; }

                // 体はちょうど Core の位置（補間しない）
                var at = HinataLayout.ResidentPosition(run, i);
                var found = Enumerable.Range(0, View.Residents.Count).Any(q => Vector2.Distance(View.Residents.CenterOf(q), at) < 1e-4f
                    && View.Residents.ColorOf(q).Equals(HinataStage.ResidentColors[i]));
                Assert.That(found, Is.True, $"{r.Name} の体");
            }

            Assert.That(View.Residents.Count, Is.EqualTo(residents), "住人");
        }

        /// <summary>住人の札が Core の欲求・目標・行動・根拠と一致する。</summary>
        private void AssertCardsMatch()
        {
            var run = Flow.Run!;
            var rules = run.Rules;
            for (var id = 0; id < run.ResidentCount; id++)
            {
                var r = run.ResidentAt(id);
                for (var n = 0; n < Kinds.NeedCount; n++)
                {
                    var need = (NeedKind)n;
                    Assert.That(Hud.NeedText(id, need), Is.EqualTo(Texts.Percent(rules, r.Need(need))), $"{r.Name} の{Texts.NeedName(need)}");
                    Assert.That(Hud.NeedFill(id, need), Is.EqualTo(r.Need(need) * 100f / rules.NeedMax).Within(1e-3f));
                }

                for (var g = 0; g < r.Goals.Count; g++) { Assert.That(Hud.GoalText(id, g), Does.EndWith(Texts.GoalProgress(r, r.Goals[g], run.Finished))); }
                Assert.That(Hud.DoingText(id), Is.EqualTo(Texts.DoingText(rules, r)));
                var start = r.Log.LastOrDefault(e => !e.IsEnd);
                if (start != null) { Assert.That(Hud.WhyText(id), Is.EqualTo("根拠：" + Texts.DecisionLine(rules, start))); }
                for (var k = 0; k < r.Queue.Count; k++) { Assert.That(Hud.QueueText(id, k), Does.Contain(Texts.FurnitureName(Map.Furniture[r.Queue[k].Furniture].Kind))); }
            }
        }

        // ---- 画面の流れ ----

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClickAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(View.FurnitureLayer.Count, Is.Zero);
            Assert.That(View.Residents.Count, Is.Zero);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, LifeFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped), "止まった状態で始まる");
            Assert.That(Hud.ClockText, Is.EqualTo(Texts.Clock(Flow.Rules.StartMinute)));
            AssertStageMatches();
            AssertCardsMatch();
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal));
            yield return Press(Key.F3);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Faster));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Stopped));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Assert.That(Flow.Selected, Is.EqualTo(0));
            yield return Press(Key.Tab);
            Assert.That(Flow.Selected, Is.EqualTo(1));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Resident, 0));
            Assert.That(Flow.Selected, Is.EqualTo(0), "札の見出しのクリックで選ぶ");
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, LifeFlow.TitleQuit));
            Assert.That(_quits, Is.EqualTo(1));
        }

        // ---- 指示 ----

        [UnityTest]
        public IEnumerator ClickingAResidentThenFurnitureQueuesAndTheCrossCancels()
        {
            yield return Start();
            yield return ClickResident(1);
            var yu = Flow.Run!.ResidentAt(1);
            var shelf = Bookshelf;

            // 本棚にマウスを重ねると、クリックで何が起きるかと緑の枠
            yield return _mouse.Move(_game.ScreenOfFurniture(shelf));
            yield return Frames(1);
            Assert.That(Hud.HintText, Is.EqualTo($"クリックで{yu.Name}に「{Texts.ActionName(ActionKind.Read)}」を指示"));
            Assert.That(View.Marks.Count, Is.EqualTo(2));
            Assert.That(View.Marks.ColorOf(1), Is.EqualTo(HinataStage.HoverOk));

            yield return ClickScreen(_game.ScreenOfFurniture(shelf));
            Assert.That(Flow.Executed, Is.EqualTo(1));
            Assert.That(Flow.Log[0].Command, Is.EqualTo(LifeCommand.Queue(1, shelf)));
            Assert.That(Flow.Log[0].Accepted, Is.True);
            Assert.That(yu.Queue.Count, Is.EqualTo(1));
            Assert.That(Hud.NoticeText, Does.StartWith($"{yu.Name}に「{Texts.ActionName(ActionKind.Read)}」を指示しました"));
            AssertStageMatches();
            AssertCardsMatch();

            // 席の上（床）のクリックも、その家具への指示になる
            var seat = Map.SeatCell(Map.Furniture[shelf].Seats[0]);
            yield return ClickScreen(_game.ScreenOfCell(seat));
            Assert.That(yu.Queue.Count, Is.EqualTo(2));

            // × は描いた行の番号で取り消す。Delete は最後の指示を取り消す
            var first = yu.Queue[0].Id;
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Dequeue, first));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(LifeCommand.Cancel(1, first)));
            Assert.That(yu.Queue.Count, Is.EqualTo(1));
            Assert.That(yu.Queue[0].Id, Is.Not.EqualTo(first));
            yield return Press(Key.Delete);
            Assert.That(yu.Queue.Count, Is.Zero);
            Assert.That(Hud.ButtonBounds(PickTarget.Dequeue, first).width, Is.Zero, "取り消した行の × は出さない");
            AssertStageMatches();
            AssertCardsMatch();
        }

        [UnityTest]
        public IEnumerator FullQueueAndNoSelectionAreRefusedWithReasons()
        {
            yield return Start();
            var shelf = Bookshelf;
            for (var i = 0; i < Flow.Rules.QueueCapacity; i++) { yield return ClickScreen(_game.ScreenOfFurniture(shelf)); }
            Assert.That(Flow.Run!.ResidentAt(0).Queue.Count, Is.EqualTo(Flow.Rules.QueueCapacity));
            yield return _mouse.Move(_game.ScreenOfFurniture(shelf));
            yield return Frames(1);
            Assert.That(Hud.HintText, Does.Contain(Texts.RejectText(Refusal.QueueFull)));
            Assert.That(View.Marks.ColorOf(1), Is.EqualTo(HinataStage.HoverNg));
            yield return ClickScreen(_game.ScreenOfFurniture(shelf));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Refusal, Is.EqualTo(Refusal.QueueFull));
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.RejectText(Refusal.QueueFull)));

            // 床のクリックで選択を外すと、家具のクリックは積まずに理由を出す
            yield return ClickScreen(_game.ScreenOfCell(Map.CellOf(3, 6)));
            Assert.That(Flow.Selected, Is.EqualTo(LifeFlow.NoResident));
            var executed = Flow.Executed;
            yield return ClickScreen(_game.ScreenOfFurniture(shelf));
            Assert.That(Flow.Executed, Is.EqualTo(executed));
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.RejectText(Refusal.NoResident)));
            Assert.That(Hud.CandidateText(0), Does.StartWith("住人をクリック"));
        }

        // ---- 住人の札と描画 ----

        [UnityTest]
        public IEnumerator CardsCandidatesAndLogFollowTheCore()
        {
            yield return Start();
            yield return Press(Key.Space);
            Flow.StepTicks(150);
            yield return Frames(2);
            AssertStageMatches();
            AssertCardsMatch();
            for (var id = 0; id < Flow.Run!.ResidentCount; id++)
            {
                if (Flow.Selected != id) { yield return ClickPanel(Hud.ButtonBounds(PickTarget.Resident, id)); }
                var r = Flow.Run.ResidentAt(id);
                var cands = r.LastCandidates;
                Assert.That(cands.Count, Is.GreaterThan(0));
                Assert.That(Hud.CandidateText(0), Does.EndWith(Texts.CandidateLine(cands[0])), "候補は効用の高い順");
                Assert.That(Hud.LogText(0), Is.EqualTo(Texts.DecisionLine(Flow.Rules, r.Log[r.Log.Count - 1])), "ログは新しい順");
                Assert.That(Hud.LogHead, Does.Contain($"/ {r.Log.Count} 件"));
            }
        }

        [UnityTest]
        public IEnumerator CaretakerDayReachesTheResultThenLogScrollsAndAgainStartsFresh()
        {
            yield return Start();
            var pilot = new Caretaker();
            var run = Flow.Run!;
            for (var i = 0; i < 3000 && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Act(Flow);
                Flow.StepTicks(1);
                if (i % 200 == 0)
                {
                    yield return Frames(1);
                    AssertStageMatches();
                    AssertCardsMatch();
                }
            }

            pilot.Finish(Flow);
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(Visible("result"), Is.True);
            Assert.That(Visible("side"), Is.True, "結果でも右の札でログを読める");
            Assert.That(Hud.ResultText, Does.StartWith(Texts.OutcomeText(run)));
            Assert.That(Hud.ResultText, Does.Contain(HinataHud.StarText(run.Stars)));

            // PageUp とホイールでログを古い方へ送る
            var r = run.ResidentAt(Flow.Selected);
            yield return Press(Key.PageUp);
            Assert.That(Flow.LogScroll, Is.EqualTo(LifeFlow.LogStep));
            Assert.That(Hud.LogText(0), Is.EqualTo(Texts.DecisionLine(Flow.Rules, r.Log[r.Log.Count - 1 - LifeFlow.LogStep])));
            var side = _game.ScreenOfPanel(Hud.Root.Q("side").worldBound.center)!.Value;
            yield return _mouse.Scroll(side, 1f);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.LogScroll, Is.EqualTo(LifeFlow.LogStep * 2));
            yield return _mouse.Scroll(side, -1f);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.LogScroll, Is.EqualTo(LifeFlow.LogStep));

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, LifeFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Run, Is.Not.SameAs(run));
            Assert.That(Flow.Run!.Tick, Is.Zero);
            Assert.That(Flow.LogScroll, Is.Zero);
            AssertStageMatches();
            AssertCardsMatch();
        }

        /// <summary>ベッドで眠っている住人はベッドの上に描くので、クリックもそこで当たる。選んでいた住人にベッドを指示しない。</summary>
        [UnityTest]
        public IEnumerator ClickingASleeperOnTheBedSelectsThemInsteadOfQueuingTheBed()
        {
            yield return Start();
            var run = Flow.Run!;
            var bed = CarePlan.First(run, FurnitureKind.Bed);
            yield return ClickResident(0);
            yield return ClickScreen(_game.ScreenOfFurniture(bed));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(LifeCommand.Queue(0, bed)));
            var sleeper = run.ResidentAt(0);
            for (var i = 0; i < 300 && !(sleeper.Using && sleeper.Action == ActionKind.Sleep && sleeper.ActionFurniture == bed); i++) { Flow.StepTicks(1); }
            Assert.That(sleeper.Using && sleeper.Action == ActionKind.Sleep && sleeper.ActionFurniture == bed, Is.True, "指示したベッドで眠る");
            yield return Frames(1);
            Assert.That(_game.CellAt(_game.ScreenOfFurniture(bed)), Is.Not.EqualTo(sleeper.Cell), "描く位置はいるマス（席）と違う");

            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Resident, 1));
            Assert.That(Flow.Selected, Is.EqualTo(1));
            var executed = Flow.Executed;
            var queued = run.ResidentAt(1).Queue.Count;
            yield return ClickScreen(_game.ScreenOfFurniture(bed));
            Assert.That(Flow.Selected, Is.EqualTo(0), "描かれている眠った住人を選ぶ");
            Assert.That(Flow.Executed, Is.EqualTo(executed), "ベッドへの指示にしない");
            Assert.That(run.ResidentAt(1).Queue.Count, Is.EqualTo(queued));
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.FurnitureLayer.Count, View.Shade.Count, View.Residents.Count, View.Marks.Count);
            yield return Start();
            yield return Press(Key.Space);
            Flow.StepTicks(800);
            yield return _mouse.Move(_game.ScreenOfFurniture(Bookshelf));
            yield return Frames(2);
            Assert.That(View.Residents.Count, Is.GreaterThan(0));
            Assert.That(View.Shade.Count, Is.EqualTo(1), "夕暮れも描いてから戻る");
            yield return Press(Key.Escape);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var tick = Flow.Run!.Tick;
            Flow.Step(100);
            Assert.That(Flow.Run.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, LifeFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.FurnitureLayer.Count, View.Shade.Count, View.Residents.Count, View.Marks.Count), Is.EqualTo(startup));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossPausesAndResumesByHand()
        {
            yield return Start();
            _game.SendMessage("OnApplicationFocus", false);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            Assert.That(Flow.AcceptsPointerAt(HinataGame.Now), Is.False, "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "戻ったら Esc で再開");
            Assert.That(Flow.Executed, Is.Zero);
        }

        /// <summary>操縦役が回している間の Tick と 1 フレームの描画（Stage・HUD）を計る。性能の記録用（README）。</summary>
        [UnityTest]
        public IEnumerator RenderCostDuringADay()
        {
            yield return Start();
            var pilot = new Caretaker();
            for (var i = 0; i < 120; i++)
            {
                pilot.Act(Flow);
                Flow.StepTicks(1);
            }

            var ticks = new List<double>();
            var frames = new List<double>();
            var sw = new Stopwatch();
            for (var i = 0; i < 300 && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Act(Flow);
                sw.Restart();
                Flow.StepTicks(1);
                ticks.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                _game.Render();
                frames.Add(sw.Elapsed.TotalMilliseconds);
                yield return null;
            }

            Assert.That(frames.Count, Is.EqualTo(300));
            ticks.Sort();
            frames.Sort();
            var tick95 = ticks[(int)(ticks.Count * 0.95)];
            var frame95 = frames[(int)(frames.Count * 0.95)];
            Debug.Log($"[HinataPerf] 家具 {View.FurnitureLayer.Count}・住人 {View.Residents.Count}：Tick p95 {tick95:0.0000} ms、描画（Stage・HUD）p95 {frame95:0.000} ms（{frames.Count} フレーム、{Texts.Clock(Flow.Run!.Minute)} まで）");
            Assert.That(frame95, Is.LessThan(8.0), "1 フレームの描画");
        }
    }
}
