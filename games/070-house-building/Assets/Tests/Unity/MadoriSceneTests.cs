#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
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
    /// 実シーンの PlayMode テスト。入力は仮想キーボードと仮想マウスから送り（HUD の札・ボタン・メニューも押した位置で読む、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。描画は Core の状態と照合する。時間も乱数もない題材なので、通しは毎回同じになる。
    /// 保存先はメモリにし、シーンを読み直しても同じものを使う（再起動の代わり）。
    /// </summary>
    public sealed class MadoriSceneTests
    {
        private const string SceneName = "Madori";

        /// <summary>机（2 × 1、正面も壁付けもない）。回転で形が変わる。</summary>
        private const int Desk = 3;

        /// <summary>3 依頼の設計図の最終の家のハッシュ（App の PlayabilityTests と同じ値）。</summary>
        private static readonly uint[] BlueprintHashes = { 0x6A741FACu, 0x08F36D36u, 0xDA85AE9Cu };

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private MadoriSettings _settings = null!;
        private MemorySaveStore _store = null!;
        private MadoriGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<MadoriSettings>();
            _store = new MemorySaveStore();
            MadoriGame.SetOverridesForTests(_settings, _store);
            _quits = 0;
            MadoriGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            MadoriGame.SetOverridesForTests(null, null);
            MadoriGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private BuildFlow Flow => _game.Flow;

        private Builder B => Flow.Builder!;

        private MadoriStage View => _game.Stage;

        private MadoriHud Hud => _game.Hud!;

        private bool Visible(string name) => Hud.Root.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<MadoriGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            yield return Frames(2);
        }

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Press(params Key[] keys)
        {
            _keyboard.Hold(keys);
            yield return null;
            _keyboard.Hold();
            yield return null;
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator ClickPanel(System.Func<Rect> bounds)
        {
            yield return Frames(2);
            Assert.That(bounds().width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds().center)!.Value);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        /// <summary>敷地の点の画面の位置（その位置が HUD に覆われず、同じ敷地の点に戻ることも確かめる）。</summary>
        private Vector2 Screen(Vec2i lot)
        {
            var s = _game.ScreenOfLot(lot);
            var back = _game.LotPointAt(s);
            Assert.That(back.HasValue, Is.True, $"{lot} が HUD に覆われていない");
            Assert.That(System.Math.Abs(back!.Value.X - lot.X) <= 2 && System.Math.Abs(back.Value.Y - lot.Y) <= 2, Is.True, $"{lot} → {s} → {back}");
            return s;
        }

        /// <summary>仮想マウスで敷地の上を押して動かして離す。</summary>
        private IEnumerator Drag(Vec2i from, Vec2i to)
        {
            yield return _mouse.Down(Screen(from));
            Flow.FlushIntents();
            yield return _mouse.Move(Screen(to));
            yield return _mouse.Up(Screen(to));
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator StartBrief(int brief)
        {
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Title, BuildFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Briefs));
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Briefs, brief));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(B.BriefIndex, Is.EqualTo(brief));
            Assert.That(Visible("top") && Visible("side") && Visible("bottom"), Is.True);
        }

        /// <summary>板の床を矩形で張る（道具キー 1・ドラッグ）。</summary>
        private IEnumerator PaintFloor(Vec2i a, Vec2i b)
        {
            yield return Press(Key.Digit1);
            Assert.That(Flow.Tool, Is.EqualTo(BuildTool.Floor));
            yield return Drag(LotPoint.CellCenter(a), LotPoint.CellCenter(b));
        }

        /// <summary>Stage の床・家具・辺の層が Core の家と一致する（数・位置・色・絵）。</summary>
        private void AssertStageMatches(Builder b)
        {
            var house = b.House;
            var rooms = b.Rooms;
            var q = 0;
            for (var i = 0; i < Lot.CellCount; i++)
            {
                var cell = Lot.CellAt(i);
                if (house.FloorAt(cell) == FloorKind.None) { continue; }
                Assert.That((Vector2)View.Floors.CenterOf(q), Is.EqualTo(MadoriLayout.CellCenter(cell)), $"床 {cell}");
                var room = rooms.Rooms[rooms.RoomAt(cell)];
                var tint = !room.Closed ? MadoriStage.OpenRoom : !room.Reachable ? MadoriStage.Unreached : MadoriStage.White;
                Assert.That(View.Floors.ColorOf(q), Is.EqualTo(tint), $"床 {cell} の色");
                Assert.That(View.Floors.UvOf(q), Is.EqualTo(MadoriAtlas.Uv(MadoriAtlas.FloorTile(house.FloorAt(cell))).min), $"床 {cell} の絵");
                q++;
            }

            Assert.That(View.Floors.Count, Is.EqualTo(q), "床のマスの数");

            var f = 0;
            foreach (var piece in house.Pieces)
            {
                var type = b.Rules.Furniture[piece.Kind];
                var size = Footprint.Size(type, piece.Rotation);
                Assert.That((Vector2)View.Furniture.CenterOf(f), Is.EqualTo(new Vector2(piece.Origin.X + (size.X / 2f), piece.Origin.Y + (size.Y / 2f))), $"家具 {piece}");
                Assert.That(View.Furniture.ColorOf(f), Is.EqualTo(MadoriStage.BodyColor(piece.Kind)), $"家具 {piece} の色");
                f += type.HasFront ? MadoriStage.QuadsPerPiece : 2;
            }

            Assert.That(View.Furniture.Count, Is.EqualTo(f), "家具の四角形の数");

            var e = 0;
            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var fill = house.EdgeAt(Edge.FromIndex(i));
                e += fill == EdgeFill.None ? 0 : fill == EdgeFill.Wall ? 1 : MadoriStage.QuadsPerEdge;
            }

            Assert.That(View.Edges.Count, Is.EqualTo(e), "辺の四角形の数");
        }

        /// <summary>HUD の要件の一覧が Core の評価と一致する。</summary>
        private void AssertRequirementsMatch()
        {
            var evaluation = B.Evaluate();
            for (var i = 0; i < MadoriHud.RequirementRows; i++)
            {
                var text = Hud.RequirementText(i);
                if (i >= evaluation.Results.Count)
                {
                    Assert.That(text, Is.Empty, $"行 {i}");
                    continue;
                }

                var r = evaluation.Results[i];
                Assert.That(text, Is.EqualTo($"{(r.Passed ? "✔" : "✖")} {Texts.Requirement(r.Requirement)}（{Texts.Actual(r)}）"), $"行 {i}");
            }
        }

        [UnityTest]
        public IEnumerator TitleShowsTheBlueprintHouseAndHowTo()
        {
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            AssertStageMatches(_game.TitleView);
            Assert.That(_game.TitleView.HouseHash(), Is.EqualTo(BlueprintHashes[1]), "タイトルの家はふたり暮らしの設計図");

            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));

            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Title, BuildFlow.TitleQuit));
            Assert.That(_quits, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.Floors.Count, View.Furniture.Count, View.Edges.Count, View.Marks.Count);
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            Assert.That(B.Spent, Is.GreaterThan(0));
            Assert.That(View.Floors.Count, Is.EqualTo(12), "編集中は敷地の家を描く");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm), "保存していない家を捨てるか確かめる");
            Assert.That(Visible("confirm") && Visible("side") && !Visible("pause"), Is.True);
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.DiscardConfirm, BuildFlow.ConfirmYes));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.Floors.Count, View.Furniture.Count, View.Edges.Count, View.Marks.Count), Is.EqualTo(startup));
            AssertStageMatches(_game.TitleView);
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator WallDragPlacesOneLineAndRightClickCancels()
        {
            yield return StartBrief(0);
            yield return Press(Key.Digit2);
            Assert.That(Flow.Tool, Is.EqualTo(BuildTool.Wall));
            Assert.That(Hud.ToolSelected(BuildTool.Wall), Is.True);

            // 押した角から今の点まで幽霊（緑）が伸び、下に払う額が出る
            yield return _mouse.Down(Screen(LotPoint.CornerPoint(new Vec2i(2, 2))));
            Flow.FlushIntents();
            Assert.That(Flow.Dragging, Is.True);
            yield return _mouse.Move(Screen(LotPoint.CornerPoint(new Vec2i(6, 2))));
            yield return Frames(1);
            Assert.That(_game.Preview.HasValue, Is.True);
            Assert.That(_game.Preview!.Value.Command, Is.EqualTo(Command.BuildWalls(new Vec2i(2, 2), new Vec2i(6, 2))));
            Assert.That(Hud.HintText, Does.Contain("離すと：壁を建てる"));
            Assert.That(View.Marks.ColorOf(View.Marks.Count - 1), Is.EqualTo(MadoriStage.GhostOk));

            // 右クリックで取り消すと何も建たない
            yield return _mouse.Click(Screen(LotPoint.CornerPoint(new Vec2i(6, 2))), right: true);
            Flow.FlushIntents();
            Assert.That(Flow.Dragging, Is.False);
            yield return _mouse.Up(Screen(LotPoint.CornerPoint(new Vec2i(6, 2))));
            Flow.FlushIntents();
            Assert.That(B.UndoCount, Is.Zero);

            yield return Drag(LotPoint.CornerPoint(new Vec2i(2, 2)), LotPoint.CornerPoint(new Vec2i(6, 2)));
            Assert.That(B.UndoCount, Is.EqualTo(1), "1 本のドラッグは履歴 1 件");
            for (var x = 2; x < 6; x++) { Assert.That(B.House.EdgeAt(Edge.Horizontal(x, 2)), Is.EqualTo(EdgeFill.Wall), $"辺 {x}"); }
            Assert.That(B.House.EdgeAt(Edge.Horizontal(6, 2)), Is.EqualTo(EdgeFill.None));
            Assert.That(Flow.Cues.Place, Is.EqualTo(1));
            AssertStageMatches(B);
        }

        [UnityTest]
        public IEnumerator DoorOnEdgeWithoutWallIsRefusedAndShownRed()
        {
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            yield return Press(Key.Digit3);
            Assert.That(Flow.Tool, Is.EqualTo(BuildTool.Door));
            var edge = LotPoint.EdgePoint(Edge.Vertical(4, 3));
            var hash = B.StateHash();
            var spent = B.Spent;
            var undo = B.UndoCount;
            var rejects = Flow.Cues.Reject;

            // 指しただけで赤い幽霊と理由
            yield return _mouse.Move(Screen(edge));
            yield return Frames(1);
            Assert.That(_game.Preview!.Value.Plan.Refusal, Is.EqualTo(Refusal.NoWall));
            Assert.That(Hud.HintText, Is.EqualTo("できません：" + Texts.Refusal(Refusal.NoWall)));
            Assert.That(View.Marks.ColorOf(View.Marks.Count - 1), Is.EqualTo(MadoriStage.GhostNg));

            // クリックしても家・予算・履歴は変わらず、理由が下の帯に出る
            yield return _mouse.Click(Screen(edge));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.LastRefusal, Is.EqualTo(Refusal.NoWall));
            Assert.That(B.StateHash(), Is.EqualTo(hash));
            Assert.That((B.Spent, B.UndoCount), Is.EqualTo((spent, undo)));
            Assert.That(B.House.EdgeAt(Edge.Vertical(4, 3)), Is.EqualTo(EdgeFill.None));
            Assert.That(Flow.Cues.Reject, Is.EqualTo(rejects + 1));
            Assert.That(Hud.NoticeText, Does.Contain(Texts.Refusal(Refusal.NoWall)));

            // 壁を建てると同じ辺に付く
            yield return Press(Key.Digit2);
            yield return Drag(LotPoint.CornerPoint(new Vec2i(4, 3)), LotPoint.CornerPoint(new Vec2i(4, 4)));
            yield return Press(Key.Digit3);
            yield return _mouse.Click(Screen(edge));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(B.House.EdgeAt(Edge.Vertical(4, 3)), Is.EqualTo(EdgeFill.Door));
            AssertStageMatches(B);
        }

        [UnityTest]
        public IEnumerator RotateWithKeyAndWheelThenPlaceFurniture()
        {
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(6, 6));
            yield return ClickPanel(() => Hud.FurnitureBounds(Desk));
            Assert.That((Flow.Tool, Flow.FurnitureKind, Flow.Rotation), Is.EqualTo((BuildTool.Furniture, Desk, 0)));
            Assert.That(Hud.FurnitureSelected(Desk), Is.True);
            yield return Press(Key.R);
            Assert.That(Flow.Rotation, Is.EqualTo(1));
            Assert.That(Hud.ToolText, Does.Contain(MadoriHud.Arrow(1)));

            var at = LotPoint.CellCenter(new Vec2i(3, 3));
            yield return _mouse.Move(Screen(at));
            yield return Frames(1);
            Assert.That(_game.Preview!.Value.Plan.Accepted, Is.True);
            Assert.That(_game.Preview.Value.Command.Rotation, Is.EqualTo(1));
            yield return _mouse.Click(Screen(at));
            Flow.FlushIntents();
            yield return Frames(1);

            Assert.That(B.House.Pieces.Count, Is.EqualTo(1));
            var piece = B.House.Pieces[0];
            Assert.That((piece.Kind, piece.Rotation), Is.EqualTo((Desk, 1)));
            Assert.That(Footprint.Size(B.Rules.Furniture[Desk], 1), Is.EqualTo(new Vec2i(1, 2)), "回すと縦長");
            Assert.That(B.House.OccupantAt(piece.Origin), Is.EqualTo(piece.Id));
            Assert.That(B.House.OccupantAt(piece.Origin + new Vec2i(0, 1)), Is.EqualTo(piece.Id));
            AssertStageMatches(B);

            // 絵も 1 回まわっている：左下の頂点に絵の右下の角（時計回りに 90°）
            var uv = MadoriAtlas.Uv(MadoriAtlas.FurnitureTile(Desk));
            Assert.That(View.Furniture.UvOf(1), Is.EqualTo(new Vector2(uv.xMax, uv.yMin)));
            Assert.That(View.Furniture.SizeOf(0).y, Is.GreaterThan(View.Furniture.SizeOf(0).x), "体も縦長");

            // ホイールでも回り、4 回で戻る
            InputSystem.QueueDeltaStateEvent(Mouse.current.scroll, new Vector2(0f, 120f));
            yield return null;
            Flow.FlushIntents();
            Assert.That(Flow.Rotation, Is.EqualTo(2));
            yield return Press(Key.R);
            yield return Press(Key.R);
            Assert.That(Flow.Rotation, Is.Zero);
        }

        [UnityTest]
        public IEnumerator UndoAndRedoByKeysAndButtonsRestoreOccupancy()
        {
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(6, 6));
            var floored = (B.HouseHash(), B.Spent);
            yield return ClickPanel(() => Hud.FurnitureBounds(Desk));
            yield return _mouse.Click(Screen(LotPoint.CellCenter(new Vec2i(3, 3))));
            Flow.FlushIntents();
            yield return Frames(1);
            var placed = (B.HouseHash(), B.Spent);
            var occupancy = B.House.OccupancySnapshot();
            Assert.That(B.House.Pieces.Count, Is.EqualTo(1));

            yield return Press(Key.LeftCtrl, Key.Z);
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(floored), "Ctrl+Z");
            Assert.That(B.House.OccupantAt(new Vec2i(3, 3)), Is.Zero);
            Assert.That(View.Furniture.Count, Is.Zero);
            yield return Press(Key.LeftCtrl, Key.Y);
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(placed), "Ctrl+Y");
            Assert.That(B.House.OccupancySnapshot(), Is.EqualTo(occupancy));
            yield return Press(Key.LeftCtrl, Key.Z);
            yield return Press(Key.LeftCtrl, Key.LeftShift, Key.Z);
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(placed), "Ctrl+Shift+Z");

            yield return ClickPanel(() => Hud.ButtonBounds(PickTarget.Undo));
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(floored), "「戻す」");
            yield return ClickPanel(() => Hud.ButtonBounds(PickTarget.Redo));
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(placed), "「やり直す」");
            AssertStageMatches(B);
            AssertRequirementsMatch();

            // Ctrl なしの Z は何もしない
            yield return Press(Key.Z);
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo(placed));
        }

        [UnityTest]
        public IEnumerator HoverAndClickRequirementShowHelp()
        {
            yield return StartBrief(0);
            var pilot = new Architect(Blueprints.For(Flow.Rules, 0));
            for (var i = 0; i < pilot.Total - 3; i++) { pilot.Step(Flow); }
            Assert.That(pilot.Failures, Is.Empty);
            yield return Frames(2);
            var results = B.Evaluate().Results;
            var unmet = 0;
            while (unmet < results.Count && results[unmet].Passed) { unmet++; }
            Assert.That(unmet, Is.LessThan(results.Count), "満たしていない要件がある");

            // 仮想マウスで行を指すと、行が強調されて 2 行目に詳しい条件が出る
            var row = _game.ScreenOfPanel(Hud.RequirementBounds(unmet).center)!.Value;
            yield return _mouse.Move(row);
            yield return Frames(1);
            Assert.That(Hud.HoveredRequirement, Is.EqualTo(unmet));
            Assert.That(Hud.HintText, Is.EqualTo(Texts.Help(B, results[unmet])));
            Assert.That(Hud.HintText, Does.Contain("→ "));

            // クリックすると案内に残り、家は変わらない
            var hash = B.StateHash();
            yield return _mouse.Click(row);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.Help(B, results[unmet])));
            Assert.That(B.StateHash(), Is.EqualTo(hash));

            // 敷地へ離れると 2 行目は通常に戻る
            yield return _mouse.Move(Screen(LotPoint.CellCenter(new Vec2i(0, 0))));
            yield return Frames(1);
            Assert.That(Hud.HoveredRequirement, Is.EqualTo(-1));
            Assert.That(Hud.HintText, Does.Not.Contain("→ "));
        }

        [UnityTest]
        public IEnumerator SaveReloadSceneAndContinueGivesTheSameHouse()
        {
            yield return StartBrief(2);
            var pilot = new Architect(Blueprints.For(Flow.Rules, 2));
            for (var i = 0; i < pilot.Total / 2; i++) { pilot.Step(Flow); }
            Assert.That(pilot.Failures, Is.Empty);
            yield return Frames(1);
            var house = B.HouseHash();
            var spent = B.Spent;
            yield return Press(Key.Escape);
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSaveAndTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.SaveFailed, Is.False);

            // 再起動の代わりにシーンを読み直す（保存先は同じメモリ）
            yield return LoadScene();
            Assert.That(Flow.CanContinue, Is.True);
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Title, BuildFlow.TitleContinue));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(B.BriefIndex, Is.EqualTo(2));
            Assert.That((B.HouseHash(), B.Spent), Is.EqualTo((house, spent)));
            Assert.That(B.CanUndo, Is.False, "読み込んだら取り消しの履歴は空");
            yield return Frames(1);
            AssertStageMatches(B);
            AssertRequirementsMatch();
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            _store.Content = SavedHouse();
            yield return LoadScene();
            Assert.That(_game.Store, Is.SameAs(_store));
            Assert.That(Flow.CanContinue, Is.True, "Awake の読み込みが差し替えた保存先に届く");
            if (Application.isBatchMode)
            {
                MadoriGame.SetOverridesForTests(_settings, null);
                yield return LoadScene();
                Assert.That(_game.FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(MadoriGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            Assert.That(MadoriGame.CreateStore(isolated: false), Is.TypeOf<FileSaveStore>());
        }

        /// <summary>読めないセーブ → 書かない → 復旧 → 確かめる → やめる → 上書き、を画面のクリックだけで通す。長い理由でも行が画面に残る。</summary>
        [UnityTest]
        public IEnumerator RecoveredSaveIsOverwrittenOnlyByChoosingYes()
        {
            _store.Content = SavedHouse();
            _store.ReadFailure = LongReason;
            yield return LoadScene();
            AssertInsidePanel("title-box");
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            yield return Press(Key.Escape);
            var before = Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave);
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave));
            Assert.That((Flow.Screen, Flow.SaveFailed, _store.Writes), Is.EqualTo((FlowScreen.Paused, true, 0)));
            Assert.That(Hud.Root.Q<Label>("pause-note").text, Does.Contain("保存していません"));
            Assert.That(Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave).y, Is.EqualTo(before.y).Within(0.5f), "案内が出ても行は動かない");
            AssertInsidePanel("pause-box");

            _store.ReadFailure = null;
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(Visible("confirm") && !Visible("pause"), Is.True);
            Assert.That(Hud.Root.Q<Label>("confirm-text").text, Is.EqualTo(Flow.ConfirmMessage));
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.OverwriteConfirm, BuildFlow.ConfirmCancel));
            Assert.That((Flow.Screen, _store.Content), Is.EqualTo((FlowScreen.Paused, SavedHouse())));

            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave));
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.OverwriteConfirm, BuildFlow.ConfirmYes));
            Assert.That((Flow.Screen, _store.Writes), Is.EqualTo((FlowScreen.Paused, 1)));
            Assert.That(Hud.Root.Q<Label>("pause-note").text, Is.EqualTo("保存しました"));
            Assert.That(_store.Content, Is.EqualTo(HouseSaveCodec.Encode(B)));
        }

        /// <summary>同じ所のクリック・決定キーを続けても、確認を通り抜けない。「はい」は、開く前後のどの項目とも重ならない。</summary>
        [UnityTest]
        public IEnumerator RepeatedInputNeverPassesTheQuestion([Values(BuildFlow.PauseSave, BuildFlow.PauseSaveAndTitle, BuildFlow.PauseTitle)] int row)
        {
            _store.Content = "壊れたセーブ";
            yield return LoadScene();
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            yield return Press(Key.Escape);
            var pausedRows = new List<Rect>();
            for (var i = 0; i < BuildFlow.PauseCount; i++) { pausedRows.Add(Hud.MenuRowBounds(FlowScreen.Paused, i)); }
            var point = _game.ScreenOfPanel(pausedRows[row].center)!.Value;
            for (var i = 0; i < 5; i++)
            {
                yield return _mouse.Click(point);
                Flow.FlushIntents();
                yield return Frames(1);
                Assert.That((Flow.Builder != null, _store.Writes), Is.EqualTo((true, 0)), $"{i + 1} 回目");
            }

            if (Flow.Screen == FlowScreen.Paused) { yield return ClickPanel(() => pausedRows[row]); }
            Assert.That(Flow.Screen, Is.EqualTo(row == BuildFlow.PauseTitle ? FlowScreen.DiscardConfirm : FlowScreen.OverwriteConfirm));
            var yes = Hud.MenuRowBounds(Flow.Screen, BuildFlow.ConfirmYes);
            foreach (var r in pausedRows) { Assert.That(yes.Overlaps(r), Is.False, $"{yes} と {r}"); }
            AssertInsidePanel("confirm-box");

            // 決定キーの押しっぱなしは 1 回だけ、押し直しは「やめる」と「開く」の往復
            for (var i = 0; i < 4; i++)
            {
                _keyboard.Hold(Key.Enter);
                for (var f = 0; f < 20; f++) { yield return null; }
                _keyboard.Hold();
                yield return null;
                Assert.That(Flow.Screen == FlowScreen.Paused, Is.EqualTo(i % 2 == 0), "押している間に 2 回進まない");
                Assert.That((Flow.Builder != null, _store.Writes), Is.EqualTo((true, 0)));
            }

            yield return Press(Key.Escape);
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, row)));
            Assert.That(_store.Content, Is.EqualTo("壊れたセーブ"));
        }

        private static readonly string LongReason =
            "The process cannot access the file 'C:\\Users\\" + new string('あ', 400) + "' because it is being used by another process.";

        private static string SavedHouse()
        {
            var b = new Builder(HouseRules.Default, 1);
            foreach (var c in Blueprints.For(b.Rules, 1)) { Assert.That(b.Apply(c), Is.EqualTo(Refusal.None)); }
            return HouseSaveCodec.Encode(b);
        }

        private void AssertInsidePanel(string name)
        {
            var box = Hud.Root.Q(name).worldBound;
            var all = Hud.Root.worldBound;

            // バッチ実行の画面は 4:3 なので、幅は対応する中で最も狭い 16:10 で比べる
            Assert.That(box.width > 0f && box.width <= all.height * 1.6f && box.yMin >= all.yMin && box.yMax <= all.yMax, Is.True, $"{name} {box} が {all} に収まる");
        }

        [UnityTest]
        public IEnumerator PilotBuildsEveryBriefAndSubmitsByClick()
        {
            for (var brief = 0; brief < Blueprints.Count; brief++)
            {
                if (brief == 0) { yield return StartBrief(0); }
                else
                {
                    // 結果の「別の依頼へ」から再プレイ
                    yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Result, BuildFlow.ResultPrimary));
                    Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Briefs));
                    yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Briefs, brief));
                }

                Assert.That(B.House.TotalPrice(Flow.Rules), Is.Zero, "空の敷地から");
                var pilot = new Architect(Blueprints.For(Flow.Rules, brief));
                pilot.BuildAll(Flow);
                Assert.That(pilot.Failures, Is.Empty);
                Assert.That(pilot.Confirmed, Is.EqualTo(pilot.Total));
                Assert.That(B.HouseHash(), Is.EqualTo(BlueprintHashes[brief]), $"0x{B.HouseHash():X8}");
                yield return Frames(1);
                AssertStageMatches(B);
                AssertRequirementsMatch();
                for (var i = 0; i < B.Evaluate().Results.Count; i++) { Assert.That(Hud.RequirementText(i), Does.StartWith("✔")); }

                yield return ClickPanel(() => Hud.ButtonBounds(PickTarget.Submit));
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(Flow.LastEvaluation!.Passed, Is.True);
                Assert.That(Visible("result"), Is.True);
                Assert.That(Hud.ResultText, Does.Contain(Texts.Yen(B.Spent)));
            }
        }

        /// <summary>最も大きい家（4 人家族）で、マウスの下のプレビューの見積もりと Stage の描き直し・HUD の 1 フレームを計る。</summary>
        [UnityTest]
        public IEnumerator PreviewAndRedrawStayWithinAFrame()
        {
            yield return StartBrief(2);
            var pilot = new Architect(Blueprints.For(Flow.Rules, 2));
            pilot.BuildAll(Flow);
            Assert.That(pilot.Failures, Is.Empty);
            yield return Press(Key.Digit5);
            yield return Frames(1);

            var preview = new List<double>();
            var frame = new List<double>();
            var sw = new Stopwatch();
            for (var i = 0; i < 400; i++)
            {
                var point = LotPoint.CellCenter(new Vec2i(i % Lot.Width, (i / Lot.Width) % Lot.Height));
                if (i % 2 == 1) { Flow.Enqueue(Intent.KeyPress(InputKey.Rotate)); }
                Flow.FlushIntents();
                sw.Restart();
                var p = Flow.PreviewAt(point);
                sw.Stop();
                preview.Add(sw.Elapsed.TotalMilliseconds);
                Assert.That(p.HasValue && p.Value.Command.Kind == CommandKind.PlaceFurniture, Is.True, "家具の見積もりを計っている");
                _game.HoverOverride = point;
                sw.Restart();
                _game.Render();
                sw.Stop();
                frame.Add(sw.Elapsed.TotalMilliseconds);
                Assert.That(_game.Preview.HasValue, Is.True, "描き直しを計っている");
            }

            _game.HoverOverride = null;
            preview.Sort();
            frame.Sort();
            var p95 = preview[(int)(preview.Count * 0.95)];
            var f95 = frame[(int)(frame.Count * 0.95)];
            Debug.Log($"[MadoriPerf] 家具 {B.House.Pieces.Count}・床 {View.Floors.Count}・辺 {View.Edges.Count}・印 {View.Marks.Count}：プレビュー p95 {p95:0.000} ms、描き直し（見積もり・Stage・HUD）p95 {f95:0.000} ms（{frame.Count} 回）");
            Assert.That(p95, Is.LessThan(4.0), "プレビューの見積もり");
            Assert.That(f95, Is.LessThan(8.0), "1 フレームの描き直し");
        }

        /// <summary>F21：タイトルへ戻る途中の読み込みが例外でも、画面はタイトルになり、描画は止まらず、また始められる。</summary>
        [UnityTest]
        public IEnumerator ReadExceptionOnTheWayToTheTitle_LeavesAUsableTitle([Values] bool save)
        {
            var store = new ProbeStore();
            MadoriGame.SetOverridesForTests(_settings, store);
            yield return LoadScene();
            yield return StartBrief(0);
            if (save) { yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4)); }
            yield return Press(Key.Escape);
            if (save) { store.AfterWrite = () => store.ReadThrows = true; }
            else { store.ReadThrows = true; }
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException"));
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, save ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseTitle));
            yield return Frames(3);
            Assert.That((Flow.Screen, Flow.Builder == null, store.SuccessfulWrites), Is.EqualTo((FlowScreen.Title, true, save ? 1 : 0)));
            Assert.That(Visible("title") && !Visible("pause"), Is.True);

            (store.AfterWrite, store.ReadThrows) = (null, false);
            yield return StartBrief(1);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            yield return Frames(1);
            Assert.That(B.BriefIndex, Is.EqualTo(1));
            AssertStageMatches(B);
        }

        /// <summary>
        /// F27：保存・上書きの「はい」・保存してタイトルへの途中で書き込みが例外になっても、保存できていないことが画面に出て、家と画面が残る。
        /// 原因がなくなって保存できたら、失敗の案内は消える。
        /// </summary>
        [UnityTest]
        public IEnumerator SaveException_ShowsThatTheHouseIsNotSaved([Values("保存", "はい", "タイトルへ")] string operation)
        {
            var store = new ProbeStore(operation == "はい" ? "壊れたセーブ" : null);
            MadoriGame.SetOverridesForTests(_settings, store);
            yield return LoadScene();
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            yield return Press(Key.Escape);
            if (operation == "はい") { yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave)); }
            var (screen, before, house) = (Flow.Screen, store.Memory.Content, HouseSaveCodec.Encode(B));
            Assert.That(screen, Is.EqualTo(operation == "はい" ? FlowScreen.OverwriteConfirm : FlowScreen.Paused));
            store.WriteThrows = true;
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException"));
            yield return ClickPanel(() => Hud.MenuRowBounds(
                screen, operation switch { "はい" => BuildFlow.ConfirmYes, "保存" => BuildFlow.PauseSave, _ => BuildFlow.PauseSaveAndTitle }));
            yield return Frames(3);
            Assert.That((Flow.Screen, Flow.SaveFailed, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, true, before)));
            Assert.That(HouseSaveCodec.Encode(B), Is.EqualTo(house));
            Assert.That(Hud.Root.Q<Label>("pause-note").text, Is.EqualTo(Texts.SaveUnfinished));
            Assert.That(Visible("pause") && !Visible("confirm") && !Visible("title"), Is.True);
            AssertInsidePanel("pause-box");
            AssertStageMatches(B);

            store.WriteThrows = false;
            yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.Paused, BuildFlow.PauseSave));
            if (operation == "はい")
            {
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm), "上書きの同意は持ち越さない");
                yield return ClickPanel(() => Hud.MenuRowBounds(FlowScreen.OverwriteConfirm, BuildFlow.ConfirmYes));
            }

            Assert.That((Flow.Screen, Flow.SaveFailed, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, false, house)));
            Assert.That(Hud.Root.Q<Label>("pause-note").text, Is.EqualTo("保存しました"));
        }

        [UnityTest]
        public IEnumerator LateHouseDirectionCannotApprove([Values(BuildFlow.PauseSave, BuildFlow.PauseTitle)] int row)
        {
            _store.Content = "broken";
            yield return LoadScene();
            yield return StartBrief(0);
            yield return PaintFloor(new Vec2i(2, 2), new Vec2i(5, 4));
            var hash = B.StateHash();
            yield return Press(Key.Escape);
            for (var i = 0; i < row; i++) { yield return Press(Key.DownArrow); }
            var old = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
            yield return null;
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(row == BuildFlow.PauseSave ? FlowScreen.OverwriteConfirm : FlowScreen.DiscardConfirm));
            var delayed = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(delayed, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.DownArrow), old);
                yield return Frames(2);
                Assert.That(Flow.MenuCursor, Is.Zero);
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
                Assert.That(B.StateHash(), Is.EqualTo(hash));
                Assert.That(Flow.HasUnsaved, Is.True);
                Assert.That(_store.Writes, Is.Zero);
                Assert.That(_store.Content, Is.EqualTo("broken"));
            }
            finally { InputSystem.RemoveDevice(delayed); }
        }
    }
}
