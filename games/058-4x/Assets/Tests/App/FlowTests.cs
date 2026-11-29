using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・盤のクリック・HUD のボタン・AI の手番・押した画面の版・フォーカス・結果と再戦。</summary>
    public sealed class FlowTests
    {
        private static int T(int col, int row) => (row * 16) + col;

        /// <summary>全て草原：人間（文明 0）の都市と開拓者・戦士、AI の都市と戦士。</summary>
        private static Match Field(int seed)
        {
            var t = new Terrain[160];
            for (var i = 0; i < t.Length; i++) { t[i] = Terrain.Grassland; }
            var m = Match.Custom(new GameConfig(), t, seed: seed);
            m.PlaceCity(0, T(2, 4), pop: 2);
            m.Place(0, Item.Settler, T(5, 4));
            m.Place(0, Item.Warrior, T(3, 6));
            m.PlaceCity(1, T(13, 5), pop: 2);
            m.Place(1, Item.Warrior, T(12, 3));
            m.Start();
            return m;
        }

        private static MatchFlow Started(FlowSettings? settings = null)
        {
            var flow = new MatchFlow(new GameConfig(), new AiSettings(), 99, settings ?? new FlowSettings { AiStepTicks = 0, FinishTicks = 5 }) { MatchFactory = Field };
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.IsHumanTurn, Is.True);
            return flow;
        }

        [Test]
        public void 手番の始めは動ける部隊を選び盤のクリックで選んで動かす()
        {
            var flow = Started();
            var m = flow.Match!;
            Assert.That(flow.SelectedUnit, Is.GreaterThanOrEqualTo(0), "手番の始めに動ける部隊を選ぶ");
            var warrior = m.UnitAt(T(3, 6))!;
            flow.ClickTile(warrior.Tile);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.EqualTo(warrior.Id));
            flow.ClickTile(T(4, 6));
            flow.FlushIntents();
            Assert.That(warrior.Tile, Is.EqualTo(T(4, 6)), "行ける所をクリックすると動く");
            Assert.That(flow.Cues.Move, Is.EqualTo(1));
            flow.ClickTile(T(15, 0));
            flow.FlushIntents();
            Assert.That(warrior.Tile, Is.EqualTo(T(4, 6)), "行けない所は選び直し（選択を外す）");
            flow.ClickTile(T(4, 6), right: true);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.EqualTo(-1));
        }

        [Test]
        public void 都市を選んで生産を研究を選び開拓者で都市を建てる()
        {
            var flow = Started();
            var m = flow.Match!;
            var city = m.CityAt(T(2, 4))!;
            flow.ClickTile(city.Tile);
            flow.FlushIntents();
            Assert.That(flow.SelectedCity, Is.EqualTo(city.Id));
            flow.Ui(UiAction.Produce, item: Item.Archer);
            flow.FlushIntents();
            Assert.That(city.Production, Is.EqualTo(Item.None), "研究前の技術は選べない");
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            StringAssert.Contains("研究していません", flow.Log[flow.Log.Count - 1]);
            flow.Ui(UiAction.Produce, item: Item.Warrior);
            flow.FlushIntents();

            // 命令が通ると版が進むので、その前に押したボタン（同じフレームの 2 つ目）は捨てる。次のフレームの押下は通る
            flow.Ui(UiAction.Research, tech: Tech.Archery);
            flow.FlushIntents();
            Assert.That(city.Production, Is.EqualTo(Item.Warrior));
            Assert.That(m.Civs[0].Research, Is.EqualTo(Tech.Archery));

            var settler = m.UnitAt(T(5, 4))!;
            flow.ClickTile(settler.Tile);
            flow.Press(InputButton.Found);
            flow.FlushIntents();
            Assert.That(m.CityAt(T(5, 4)), Is.Not.Null, "F で都市を建てる");
            Assert.That(flow.SelectedCity, Is.EqualTo(m.CityAt(T(5, 4))!.Id), "建てた都市を選ぶ");
            Assert.That(flow.Cues.Found, Is.EqualTo(1));
        }

        [Test]
        public void 手番を終えるとAIが手番を進めて人間の番に戻る()
        {
            var flow = Started(new FlowSettings { AiStepTicks = 3, FinishTicks = 5 });
            var m = flow.Match!;
            flow.Ui(UiAction.EndTurn);
            flow.StepTicks(1);
            Assert.That(flow.IsAiTurn, Is.True);
            var hash = m.Hash();

            // AI の手番の間の人間の盤の操作は捨てる
            flow.Press(InputButton.EndTurn);
            flow.ClickTile(T(3, 6));
            flow.FlushIntents();
            Assert.That(m.Active, Is.EqualTo(1));
            Assert.That(m.Hash(), Is.EqualTo(hash));
            for (var i = 0; i < 2000 && flow.IsAiTurn; i++) { flow.StepTicks(1); }
            Assert.That(flow.IsHumanTurn, Is.True);
            Assert.That(m.Turn, Is.EqualTo(2));
            Assert.That(flow.Cues.TurnStart, Is.GreaterThanOrEqualTo(2));
            StringAssert.Contains("ターン 2", string.Join("／", flow.Log));
        }

        [Test]
        public void 押した画面の版が違うクリックとボタンは捨てる()
        {
            var flow = Started();
            var m = flow.Match!;
            var old = flow.Version;
            flow.ClickTile(T(3, 6)); // 選択で版が進む
            flow.FlushIntents();
            Assert.That(flow.Version, Is.Not.EqualTo(old));
            var warrior = m.UnitAt(T(3, 6))!;
            flow.Enqueue(Intent.Click(T(4, 6), old));
            flow.Enqueue(Intent.Ui(UiAction.EndTurn, old));
            flow.FlushIntents();
            Assert.That(warrior.Tile, Is.EqualTo(T(3, 6)), "前の版のクリックで動かない");
            Assert.That(m.Active, Is.Zero, "前の版のボタンで手番を終えない");
        }

        [Test]
        public void フォーカス喪失で一時停止し戻った直後のクリックを捨てる()
        {
            var flow = Started(new FlowSettings { AiStepTicks = 3, FinishTicks = 5 });
            var m = flow.Match!;
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.OnFocusChanged(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            flow.Ui(UiAction.Menu, index: MatchFlow.PauseResume);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var warrior = m.UnitAt(T(3, 6))!;
            flow.ClickTile(warrior.Tile);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.Not.EqualTo(warrior.Id), "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            flow.ClickTile(warrior.Tile);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.EqualTo(warrior.Id));

            // 一時停止の間は AI の手番も進まない
            flow.Ui(UiAction.EndTurn);
            flow.FlushIntents();
            flow.Press(InputButton.Cancel); // 選択なし → 一時停止
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var hash = m.Hash();
            flow.StepTicks(50);
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void フォーカス復帰の後のマウスの押下はHUDのボタンでも1回だけ捨てる()
        {
            // 順序 1：復帰の通知 → HUD の「タイトルへ」を押す（窓を選び直す押下）→ 捨てる。次の押下は効く
            var flow = Started();
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Ui(UiAction.Menu, flow.Version, index: MatchFlow.PauseTitle).AsMouse());
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "選び直しの押下で対戦を捨てない");
            Assert.That(flow.Match, Is.Not.Null);
            flow.Enqueue(Intent.Ui(UiAction.Menu, flow.Version, index: MatchFlow.PauseResume).AsMouse());
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "2 回目の押下は効く");
            var warrior = flow.Match!.UnitAt(T(3, 6))!;
            flow.ClickTile(warrior.Tile);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.EqualTo(warrior.Id), "捨てるのは 1 回だけ（後の盤のクリックは効く）");

            // 順序 2：フォーカスの無い間に押下が届く → その場で捨て、復帰の後の押下は捨てない
            var other = Started();
            other.OnFocusChanged(false);
            other.Enqueue(Intent.Ui(UiAction.Menu, other.Version, index: MatchFlow.PauseTitle).AsMouse());
            other.OnFocusChanged(true);
            other.FlushIntents();
            Assert.That(other.Screen, Is.EqualTo(FlowScreen.Paused), "選び直しの押下は捨てる");
            other.Enqueue(Intent.Ui(UiAction.Menu, other.Version, index: MatchFlow.PauseResume).AsMouse());
            other.FlushIntents();
            Assert.That(other.Screen, Is.EqualTo(FlowScreen.Playing), "復帰の後の最初の押下は効く");

            // キーの操作（マウスでない HUD の意図）は捨てない
            var keys = Started();
            keys.OnFocusChanged(false);
            keys.OnFocusChanged(true);
            keys.Ui(UiAction.Menu, index: MatchFlow.PauseResume);
            keys.FlushIntents();
            Assert.That(keys.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void Escは選択を外してから一時停止しタイトルへ戻れる()
        {
            var flow = Started();
            Assert.That(flow.SelectedUnit, Is.GreaterThanOrEqualTo(0));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.SelectedUnit, Is.EqualTo(-1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Match, Is.Null);
            Assert.That(flow.Log, Is.Empty);
        }

        [Test]
        public void タイトルの遊び方と終了()
        {
            var flow = new MatchFlow(new GameConfig(), new AiSettings(), 1);
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Ui(UiAction.Menu, index: MatchFlow.TitleQuit);
            flow.FlushIntents();
            Assert.That(flow.QuitRequested, Is.True);
            Assert.Throws<ArgumentException>(() => new MatchFlow(new GameConfig { Turns = 0 }, new AiSettings(), 1));
            Assert.Throws<ArgumentException>(() => new MatchFlow(new GameConfig(), new AiSettings { CityTarget = 0 }, 1));
            Assert.Throws<ArgumentException>(() => new MatchFlow(new GameConfig(), new AiSettings(), 1, new FlowSettings { FinishTicks = 0 }));
        }

        [Test]
        public void 操縦役は実際の入力の経路で30ターンを結果まで遊び再戦は新しいシード()
        {
            var flow = new MatchFlow(new GameConfig(), new AiSettings(), 7, new FlowSettings { AiStepTicks = 0, FinishTicks = 5 });
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            var pilot = new Pilot(new AiSettings());
            var intents = new List<Intent>();
            for (var i = 0; i < 20000 && flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Drive(flow, intents.Add);
                foreach (var x in intents) { flow.Enqueue(x); }
                intents.Clear();
                flow.StepTicks(1);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            var m = flow.Match!;
            Assert.That(m.IsOver, Is.True);
            Assert.That(m.Turn, Is.EqualTo(30).Or.LessThan(30).And.Matches<int>(_ => m.ByElimination));
            Assert.That(flow.Outcome, Is.EqualTo(m.Winner == 0 ? Outcome.Win : m.Winner < 0 ? Outcome.Draw : Outcome.Loss));
            var mine = 0;
            foreach (var c in m.Cities) { mine += c.Owner == 0 ? 1 : 0; }
            Assert.That(mine, Is.GreaterThanOrEqualTo(2), "操縦役も都市を増やした");
            Assert.That(m.Civs[0].KnownCount, Is.GreaterThanOrEqualTo(3), "研究した");

            var seed = flow.MatchSeed;
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.MatchSeed, Is.Not.EqualTo(seed), "再戦は新しいシード");
            Assert.That(flow.Match!.Turn, Is.EqualTo(1));
        }

        [Test]
        public void 観戦は両方の文明をAIが進めて結果まで行き再戦も観戦()
        {
            var flow = new MatchFlow(new GameConfig { Turns = 6 }, new AiSettings(), 7, new FlowSettings { AiStepTicks = 1, FinishTicks = 5 });
            flow.Ui(UiAction.Menu, index: MatchFlow.TitleWatch);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Spectating, Is.True);
            Assert.That(flow.View!.Omniscient, Is.True, "画面は霧の無い窓口");
            Assert.That(flow.IsHumanTurn, Is.False);
            Assert.That(flow.IsAiTurn, Is.True, "文明 0 の手番も AI");
            Assert.That(flow.SelectedUnit, Is.EqualTo(-1));

            // 人間の操作は捨てる（手番を終える・盤のクリック）
            var m = flow.Match!;
            var hash = m.Hash();
            flow.Press(InputButton.EndTurn);
            flow.ClickTile(0);
            flow.FlushIntents();
            Assert.That(m.Hash(), Is.EqualTo(hash));

            // 等速：AI の命令は設定の間隔で 1 つずつ
            var before = flow.Changes;
            flow.StepTicks(1);
            Assert.That(flow.Changes, Is.GreaterThan(before));

            var guard = 0;
            while (flow.Screen != FlowScreen.Result && guard++ < 100_000) { flow.StepTicks(1); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(m.IsOver, Is.True);
            for (var civ = 0; civ < Match.CivCount; civ++)
            {
                var cities = 0;
                foreach (var c in m.Cities) { cities += c.Owner == civ ? 1 : 0; }
                Assert.That(cities, Is.GreaterThan(0), $"文明 {civ} の AI が都市を建てた");
            }
            Assert.That(flow.Log, Is.Not.Empty);
            Assert.That(string.Join("\n", flow.Log).Contains("あなた", StringComparison.Ordinal), Is.False, "観戦の文は文明の名前");

            var seed = flow.MatchSeed;
            flow.Ui(UiAction.Menu, index: MatchFlow.ResultAgain);
            flow.StepTicks(1);
            Assert.That(flow.Spectating, Is.True, "再戦も観戦");
            Assert.That(flow.MatchSeed, Is.Not.EqualTo(seed));

            // タイトルへ戻って対戦を始めると、人間の手番に戻る
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "観戦中も Esc で一時停止");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Spectating, Is.False);
            flow.Ui(UiAction.Menu, index: MatchFlow.TitleStart);
            flow.StepTicks(1);
            Assert.That(flow.Spectating, Is.False);
            Assert.That(flow.View!.Omniscient, Is.False);
            Assert.That(flow.IsHumanTurn, Is.True);
        }

        [Test]
        public void 時計でTickを進め1フレームの上限を超えた区間は飛ばす()
        {
            var flow = Started(new FlowSettings { AiStepTicks = 1, FinishTicks = 5, MaxTicksPerFrame = 4 });
            flow.Advance(0);
            flow.Ui(UiAction.EndTurn);
            flow.Advance(0);
            var m = flow.Match!;
            Assert.That(m.Active, Is.EqualTo(1));
            var hash = m.Hash();
            flow.Advance(0.001);
            Assert.That(m.Hash(), Is.EqualTo(hash), "1 Tick に届かなければ進まない");
            flow.Advance(10);
            var after = m.Hash();
            Assert.That(after, Is.Not.EqualTo(hash), "AI が進む");
        }
    }
}
