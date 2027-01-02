#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボード（<see cref="TestKeyboard"/>）から送り、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class KeeperSceneTests
    {
        private const string SceneName = "Thornwild";

        private EventDevices? _events;
        private TestKeyboard _keyboard = null!;
        private string _dir = string.Empty;
        private FileSaveStore _save = null!;
        private FileSaveStore _records = null!;
        private KeeperGame _game = null!;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "thornwild_playmode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _save = new FileSaveStore(Path.Combine(_dir, "save.txt"));
            _records = new FileSaveStore(Path.Combine(_dir, "records.txt"));
            KeeperGame.SetStoresForTests(_save, _records);
            _keyboard = new TestKeyboard();
            yield return LoadScene();
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<KeeperGame>();
            Assert.That(_game, Is.Not.Null);
            for (int i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _events?.Dispose();
            Time.timeScale = 1f;
            KeeperGame.SetStoresForTests(null, null);
            _keyboard.Dispose();
            if (Directory.Exists(_dir)) { Directory.Delete(_dir, true); }
            yield return null;
        }

        private KeeperFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        /// <summary>キーを 1 回押して離し、1 Tick 進める。</summary>
        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            _game.Render();
        }

        private static string DataPath(string file) => Path.Combine(Application.dataPath, "Game", "Data", file);

        private static MonsterData ParseWithWorld(string world) => MonsterData.Parse(
            File.ReadAllText(DataPath("Types.txt")),
            File.ReadAllText(DataPath("Statuses.txt")),
            File.ReadAllText(DataPath("Moves.txt")),
            File.ReadAllText(DataPath("Species.txt")),
            world);

        private IEnumerator StartToField()
        {
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.StarterPick));
            yield return Press(Key.Enter);
            for (int i = 0; i < 5 && Flow.InDialogue; i++) { yield return Press(Key.Enter); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Field));
            Assert.That(Flow.InDialogue, Is.False);
        }

        [UnityTest]
        public IEnumerator RealDataAndPrefabsMatch_AndAMovedTrainerIsDetected()
        {
            yield return null;
            _game.Settings.Validate();
            Assert.That(MonsterDataValidator.Validate(_game.Data), Is.Empty);
            Assert.That(_game.MapStages.Count, Is.EqualTo(_game.Data.Maps.Count));
            foreach (var stage in _game.MapStages) { Assert.That(stage.Mismatch(_game.Data), Is.Null, stage.MapId); }
            Assert.That(_game.BattleStage.Mismatch(_game.Data.Species.Count), Is.Null);

            // トレーナーを 1 マス動かした地図・種類を変えた地図では Prefab と一致しない（023）。
            var world = File.ReadAllText(DataPath("World.txt"));
            var moved = ParseWithWorld(world.Replace("trainer saki 見習いのサキ route 12 7 left", "trainer saki 見習いのサキ route 12 8 left", StringComparison.Ordinal));
            var retiled = ParseWithWorld(world.Replace("row #...........#...~~~~......#....~~~~~....#**#", "row #...........#...~~~~......#....~~~~.....#**#", StringComparison.Ordinal));
            var route = FindStage("route");
            Assert.That(route.Mismatch(moved), Is.Not.Null);
            Assert.That(route.Mismatch(retiled), Is.Not.Null);
            Assert.That(route.Mismatch(_game.Data), Is.Null);
        }

        private KeeperMapStage FindStage(string id)
        {
            foreach (var s in _game.MapStages)
            {
                if (s.MapId == id) { return s; }
            }

            throw new InvalidOperationException(id);
        }

        [UnityTest]
        public IEnumerator TitleCursorKeepsLabelsInPlace_AndHowToOpens()
        {
            yield return null;
            yield return null;
            var row0 = Hud.Q<Label>("title-row-0-label");
            var row1 = Hud.Q<Label>("title-row-1-label");
            Assert.That(row0.text, Is.EqualTo("はじめから"));
            Assert.That(row1.text, Is.EqualTo("あそびかた"));
            var x0 = row0.worldBound.xMin;
            var x1 = row1.worldBound.xMin;
            yield return Press(Key.DownArrow);
            yield return null;
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            Assert.That(row0.worldBound.xMin, Is.EqualTo(x0).Within(0.5f), "選択の印で項目名が動かない（032）");
            Assert.That(row1.worldBound.xMin, Is.EqualTo(x1).Within(0.5f));
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Hud.Q("howto").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            yield return Press(Key.X);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator HoldingAnArrowWalks_ReleasingStops_AndXOpensTheMenu()
        {
            yield return StartToField();
            var w = Flow.World!;
            var x = w.Explorer.X;
            var hero = FindStage("town").Hero!;
            var heroX = hero.transform.position.x;
            _keyboard.Hold(Key.LeftArrow);
            yield return null;
            Flow.StepTicks(w.Data.Rules.StepTicks * 3);
            _game.Render();
            Assert.That(w.Explorer.X, Is.LessThan(x - 1), "押している間は歩き続ける");
            Assert.That(hero.transform.position.x, Is.LessThan(heroX), "主人公の絵も動く");
            _keyboard.Hold();
            yield return null;
            Flow.StepTicks(w.Data.Rules.StepTicks * 2);
            var stopped = w.Explorer.X;
            Flow.StepTicks(w.Data.Rules.StepTicks * 3);
            Assert.That(w.Explorer.X, Is.EqualTo(stopped), "離すと止まる");
            yield return Press(Key.X);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.FieldMenu));
            Assert.That(Hud.Q("menu").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
        }

        /// <summary>草むらを歩いて野生と出会い、キーで技を選ぶと相手の HP が減る（E2E）。</summary>
        [UnityTest]
        public IEnumerator WalkingInGrassMeetsAWildMonster_AndKeysChooseAMove()
        {
            yield return StartToField();
            var w = Flow.World!;
            w.WarpForTest("route", 3, 2, Direction.Right);
            for (int i = 0; i < 600 && Flow.Screen == FlowScreen.Field; i++)
            {
                if (!w.Explorer.IsMoving) { yield return _keyboard.Tap(w.Explorer.X % 2 == 0 ? Key.RightArrow : Key.LeftArrow); }
                Flow.StepTicks(1);
            }

            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Battle), "草むらで出会う");
            for (int i = 0; i < 2000 && Flow.BattleMenu == BattleMenu.Playing; i++) { Flow.StepTicks(1); }
            _game.Render();
            Assert.That(_game.BattleStage.Foe!.enabled, Is.True, "相手の絵が出ている");
            Assert.That(Hud.Q("battle-menu").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var foeHp = w.Battle!.FoeMonster.Hp;
            var log = w.Battle.Log.Count;
            yield return Press(Key.Enter);
            Assert.That(Flow.BattleMenu, Is.EqualTo(BattleMenu.Moves));
            var attack = -1;
            for (int i = 0; i < w.Battle.PlayerMonster.Moves.Count; i++)
            {
                if (w.Battle.PlayerMonster.Moves[i].Move.Power > 0) { attack = i; }
            }

            for (int i = 0; i < attack; i++) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            Assert.That(w.Battle?.Log.Count ?? int.MaxValue, Is.GreaterThan(log), "キーで選んだ技が解決された");
            Assert.That(w.Battle == null || w.Battle.FoeMonster.Hp < foeHp || Lab.HasMiss(w.Battle), Is.True, "外れなければ相手の HP が減る");
        }

        /// <summary>トレーナー戦では捕獲玉を押しても何も起きず、野生では押すと玉を投げる（013：起きる場合と対で）。</summary>
        [UnityTest]
        public IEnumerator BallIsRejectedAgainstTrainers_ButThrownAtWildOnes()
        {
            yield return StartToField();
            var w = Flow.World!;
            w.WarpForTest("route", 11, 7, Direction.Right);
            yield return Press(Key.Z);
            Assert.That(Flow.InDialogue, Is.True, "トレーナーが話しかけてくる");
            yield return Press(Key.Z);
            for (int i = 0; i < 2000 && Flow.BattleMenu == BattleMenu.Playing; i++) { Flow.StepTicks(1); }
            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.BattleMenu, Is.EqualTo(BattleMenu.Items));
            yield return Press(Key.DownArrow);
            var balls = w.Battle!.Balls;
            var hash = w.Battle.Hash();
            var rejects = Flow.Cues.Reject;
            yield return Press(Key.Enter);
            Assert.That(w.Battle.Balls, Is.EqualTo(balls));
            Assert.That(w.Battle.Hash(), Is.EqualTo(hash));
            Assert.That(Flow.Cues.Reject, Is.EqualTo(rejects + 1));
            Assert.That(Hud.Q<Label>("battle-notice").text.Contains("つかまえられない", StringComparison.Ordinal), Is.True);

            // 野生なら同じ操作で玉を投げる。
            var other = Flow.World!;
            other.AbortBattleForTest();
            other.StartWildForTest(Monster.Create(other.Data.SpeciesOf("brinecrab"), 3, other.Data.Rules));
            Flow.EnterBattleForTest();
            for (int i = 0; i < 2000 && Flow.BattleMenu == BattleMenu.Playing; i++) { Flow.StepTicks(1); }
            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Press(Key.DownArrow);
            var wildBalls = other.Battle!.Balls;
            yield return Press(Key.Enter);
            Assert.That(other.Battle.Balls, Is.EqualTo(wildBalls - 1));
        }

        /// <summary>回復所で記録 → シーンを読み直す → つづきからで同じ世界（実ファイル）。</summary>
        [UnityTest]
        public IEnumerator SaveAtTheCenterAndContinueAfterReload()
        {
            yield return StartToField();
            var w = Flow.World!;
            w.WarpForTest("town", 10, 4, Direction.Up);
            yield return Press(Key.Z);
            while (Flow.InDialogue) { yield return Press(Key.Z); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            yield return Press(Key.Z);
            Assert.That(File.Exists(Path.Combine(_dir, "save.txt")), Is.True, "記録のファイルができる");
            var hash = w.Hash();
            yield return LoadScene();
            Assert.That(Flow.HasSave, Is.True);
            Assert.That(Hud.Q<Label>("title-row-1-label").text, Is.EqualTo("つづきから"));
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Field));
            Assert.That(Flow.World!.Hash(), Is.EqualTo(hash));
        }

        [UnityTest]
        public IEnumerator BrokenSaveShowsANotice_AndNoContinue()
        {
            Assert.That(_save.TryWrite("THORNWILD-SAVE\nversion=1\n", out _), Is.True);
            yield return LoadScene();
            yield return null;
            Assert.That(Flow.HasSave, Is.False);
            Assert.That(Hud.Q<Label>("title-notice").text.Contains("読み込めません", StringComparison.Ordinal), Is.True);
            Assert.That(Hud.Q<Label>("title-row-1-label").text, Is.EqualTo("あそびかた"));
        }

        // ---- クリア記録の保護（一時フォルダの実ファイルとキー入力） ----

        /// <summary>実ファイルを開いたままにする（<paramref name="share"/> が None なら読めず、Read なら読めるが置き換えられない）。</summary>
        private FileStream Lock(string name, FileShare share) => new(Path.Combine(_dir, name), FileMode.Open, FileAccess.Read, share);

        /// <summary>要素が枠の中に収まって見えている。</summary>
        private void AssertInside(string name, string container)
        {
            var inner = Hud.Q(name).worldBound;
            var outer = Hud.Q(container).worldBound;
            Assert.That(inner.height, Is.GreaterThan(10f), name);
            Assert.That(inner.yMin, Is.GreaterThanOrEqualTo(outer.yMin), name);
            Assert.That(inner.yMax, Is.LessThanOrEqualTo(outer.yMax), name);
        }

        private IEnumerator ClearWithPilot()
        {
            var pilot = new Autopilot();
            for (int i = 0; Flow.Screen != FlowScreen.Result && i < 400_000; i++)
            {
                pilot.Step(Flow);
                Flow.StepTicks(1);
                if (i % 5000 == 0) { yield return null; }
            }

            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            _game.Render();
            yield return null;
        }

        [UnityTest]
        public IEnumerator LockedRecords_SurviveAClear_AndAreAddedOnceFromTheResult()
        {
            var path = Path.Combine(_dir, "records.txt");
            var before = Records.Empty.WithClear(900_000_000, 3).WithClear(800_000_000, 5).Encode();
            Assert.That(_records.TryWrite(before, out _), Is.True);
            using (Lock("records.txt", FileShare.None))
            {
                yield return LoadScene();
                yield return null;
                Assert.That(Hud.Q("title-record-notice").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                yield return ClearWithPilot();
                Assert.That(Hud.Q<Label>("result-row-0-label").text, Is.EqualTo("クリアの記録を 保存しなおす"));
                Assert.That(Hud.Q("result-row-0").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                AssertInside("result-row-1", "result");
                yield return Press(Key.Enter);
                Assert.That(Flow.HasUnsavedRecords, Is.True, "まだロックされている");
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            using (Lock("records.txt", FileShare.Read))
            {
                Flow.StepTicks(KeeperFlow.GuardTicks);
                yield return Press(Key.Enter);
                Assert.That(Flow.HasUnsavedRecords, Is.True, "読めるが置き換えられない");
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Flow.StepTicks(KeeperFlow.GuardTicks);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.HasUnsavedRecords, Is.False);
            Assert.That(Records.TryDecode(File.ReadAllText(path), _game.Data.Species.Count, out var r, out _), Is.True);
            Assert.That(r.Clears, Is.EqualTo(3));
            Assert.That(Hud.Q("result-row-0").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "項目が 1 つだけなら前と同じ表示");
            Flow.StepTicks(KeeperFlow.GuardTicks);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator BrokenRecords_AreRemadeOnlyAfterConfirmingWithKeys()
        {
            var path = Path.Combine(_dir, "records.txt");
            Assert.That(_records.TryWrite("こわれた記録\n", out _), Is.True);
            yield return LoadScene();
            yield return null;
            Assert.That(Hud.Q<Label>("title-row-1-label").text, Is.EqualTo("クリアの記録を つくりなおす"));
            yield return Press(Key.DownArrow);

            // 長押しは 1 回の押下。確認を開くだけで、作り直さない。
            _keyboard.Hold(Key.Enter);
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                Flow.StepTicks(4);
            }

            _keyboard.Hold();
            yield return null;
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Assert.That(Hud.Q("menu").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(Hud.Q<Label>("menu-row-0-label").text, Is.EqualTo("やめる"));
            AssertInside("menu-row-1", "menu");
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(File.ReadAllText(path), Is.EqualTo("こわれた記録\n"));

            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(File.ReadAllText(path), Is.EqualTo(Records.Empty.Encode()));
        }

        /// <summary>読めるが置き換えられない実ファイルで、タイトルから保存しなおしたときの理由と、その後の成功。</summary>
        [UnityTest]
        public IEnumerator TitleRetryShowsWhyTheRecordsCouldNotBeWritten()
        {
            Assert.That(_records.TryWrite(Records.Empty.WithClear(900_000_000, 3).Encode(), out _), Is.True);
            yield return LoadScene();
            using (Lock("records.txt", FileShare.Read))
            {
                yield return ClearWithPilot();
                yield return Press(Key.UpArrow);
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
                yield return Press(Key.DownArrow);
                Assert.That(Flow.Items[Flow.Cursor].Label, Is.EqualTo("クリアの記録を 保存しなおす"));
                yield return Press(Key.Enter);
                yield return null;
                var notice = Hud.Q<Label>("title-record-notice");
                Assert.That(notice.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(notice.text.Contains("保存に 失敗した（", StringComparison.Ordinal), Is.True, notice.text);
                Assert.That(notice.text.Contains("（）", StringComparison.Ordinal), Is.False, "理由が入っている：" + notice.text);
                Assert.That(notice.text.Contains("クリアが 1 回", StringComparison.Ordinal), Is.True, notice.text);
            }

            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.HasUnsavedRecords, Is.False);
            Assert.That(Hud.Q("title-record-notice").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "保存できたら古い理由は消える");
        }

        /// <summary>項目と理由が最も多い場合でも、項目と案内が画面に収まり、キーで選べる。</summary>
        [UnityTest]
        public IEnumerator LongestRecordNotices_FitOnTheScreen_AndTheRowsWork()
        {
            var save = new MemorySaveStore();
            var records = new MemorySaveStore();
            records.TryWrite("こわれた記録", out _);
            _game.Reinitialize(save, records, 1);
            var pilot = new Autopilot { SaveAtCenter = true };
            for (int i = 0; Flow.Screen != FlowScreen.Result && i < 400_000; i++)
            {
                pilot.Step(Flow);
                Flow.StepTicks(1);
                if (i % 5000 == 0) { yield return null; }
            }

            // 作り直しの書き込みも失敗し、読めない理由・書けない理由・未保存の数が全て出る。
            records.WriteFailure = new string('長', 400);
            _game.Render();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            AssertInside("result-row-2", "result");
            AssertOnScreen("result");

            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.Items.Count, Is.EqualTo(5), "タイトルの項目が全て出る場面");
            AssertInside("title-row-4", "title");
            AssertInside("title-record-notice", "title");
            AssertOnScreen("title");
            for (int i = 0; Flow.Cursor != 4 && i < 5; i++) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo), "一番下の項目を選べる");
        }

        /// <summary>最初の読み込みから 2 つとも隔離されている。本物のセーブには触れず、選んだ保存先の種類だけを見る。</summary>
        [UnityTest]
        public IEnumerator BothFirstReadsUseIsolatedStores()
        {
            Assert.That((_game.FirstStores.Save, _game.FirstStores.Records), Is.EqualTo(((ISaveStore)_save, (ISaveStore)_records)));
            if (Application.isBatchMode)
            {
                KeeperGame.SetStoresForTests(null, null);
                yield return LoadScene();
                Assert.That(_game.FirstStores.Save, Is.TypeOf<MemorySaveStore>());
                Assert.That(_game.FirstStores.Records, Is.TypeOf<MemorySaveStore>());
            }

            var memory = new MemorySaveStore();
            Assert.That(KeeperStores.Create(isolated: true).Isolated, Is.True);
            var real = KeeperStores.Create(isolated: false);
            Assert.That(real.Save, Is.TypeOf<FileSaveStore>());
            Assert.That(real.Records, Is.TypeOf<FileSaveStore>());
            Assert.That(new KeeperStores(memory, _records).Isolated, Is.False, "片方だけの隔離");
            Assert.That(new KeeperStores(_save, memory).Isolated, Is.False, "片方だけの隔離");
            Assert.Throws<ArgumentNullException>(() => KeeperGame.SetStoresForTests(memory, null));
            Assert.Throws<ArgumentNullException>(() => KeeperGame.SetStoresForTests(null, memory));
            yield return null;
        }

        /// <summary>
        /// 起動のときロックされていた冒険のセーブは、実ファイルとキー操作でも黙って置き換えない。
        /// 確認は地図の上に出て、閉じた後に押したままのキーで歩き出さない。
        /// </summary>
        [UnityTest]
        public IEnumerator LockedAdventureIsKept_AndOverwrittenOnlyAfterTheQuestion()
        {
            yield return StartToField();
            Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
            yield return SaveAtCenter();
            var old = File.ReadAllText(_save.FilePath);
            using (Lock("save.txt", FileShare.None))
            {
                yield return LoadScene();
                yield return StartToField();
                Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
                yield return SaveAtCenter();
                Assert.That(Flow.Cues.Save, Is.Zero);
            }

            Flow.World!.AddPlayTicks(12_345);
            yield return Press(Key.UpArrow);
            for (int i = 0; Flow.Cursor != 0 && i < 5; i++) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.SaveOverwriteConfirm));
            Assert.That(Hud.Q("menu").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(FindStage("town").gameObject.activeSelf, Is.True, "地図を出したまま確かめる");
            AssertInside("menu-row-1", "menu");
            AssertOnScreen("menu");
            Assert.That(File.ReadAllText(_save.FilePath), Is.EqualTo(old));

            Flow.StepTicks(KeeperFlow.GuardTicks);
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, File.ReadAllText(_save.FilePath)), Is.EqualTo((FlowScreen.CenterMenu, old)), "既定はやめる");
            Flow.StepTicks(KeeperFlow.GuardTicks);

            // 同じフレームに「決定 → 下 → 別のキーで決定」が届いても、確認を開くだけで上書きしない。
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold(Key.DownArrow);
            _keyboard.Hold(Key.DownArrow, Key.Z);
            _keyboard.Hold();
            yield return null;
            Flow.StepTicks(1);
            _game.Render();
            Assert.That((Flow.Screen, Flow.Cursor), Is.EqualTo((FlowScreen.SaveOverwriteConfirm, 0)));
            Assert.That(File.ReadAllText(_save.FilePath), Is.EqualTo(old));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Cues.Save, Is.EqualTo(1));
            Assert.That(SaveCodec.TryDecode(Flow.Data, File.ReadAllText(_save.FilePath), out var written, out _), Is.True);
            Assert.That((written!.Seed, written.PlayTicks > 12_345), Is.EqualTo((Flow.World!.Seed, true)), "今の冒険に替わった");
            Assert.That(Directory.GetFiles(_dir), Has.Length.EqualTo(1), "一時ファイルもクリア記録も作らない");
        }

        /// <summary>回復所の前から話しかけ、「記録する」を選んで、結果の文を読み終える。</summary>
        private IEnumerator SaveAtCenter()
        {
            yield return Press(Key.Enter);
            for (int i = 0; i < 5 && Flow.InDialogue; i++) { yield return Press(Key.Enter); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            yield return Press(Key.Enter);
            Assert.That(Flow.InDialogue, Is.True);
            for (int i = 0; i < 5 && Flow.InDialogue; i++) { yield return Press(Key.Enter); }
        }

        /// <summary>冒険のセーブの長い失敗理由も、タイトル・会話・確認の枠に収まる。</summary>
        [UnityTest]
        public IEnumerator LongAdventureReasonsStayOnTheScreen()
        {
            var save = new MemorySaveStore { ReadFailure = new string('長', 400) };
            _game.Reinitialize(save, new MemorySaveStore(), 1);
            _game.Render();
            yield return null;
            yield return null;
            AssertInside("title-row-1", "title");
            AssertInside("title-notice", "title");
            AssertOnScreen("title");
            yield return StartToField();
            Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
            yield return Press(Key.Enter);
            for (int i = 0; i < 5 && Flow.InDialogue; i++) { yield return Press(Key.Enter); }
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.InDialogue, Is.True);
            AssertInside("dialog-text", "dialog");
            AssertOnScreen("dialog");
        }

        private void AssertOnScreen(string name)
        {
            var b = Hud.Q(name).worldBound;
            var all = Hud.panel.visualTree.worldBound;
            Assert.That(b.yMin, Is.GreaterThanOrEqualTo(all.yMin), name);
            Assert.That(b.yMax, Is.LessThanOrEqualTo(all.yMax), name);
        }

        [UnityTest]
        public IEnumerator SaveStoreTellsMissingFromUnreadable()
        {
            var store = new FileSaveStore(Path.Combine(_dir, "none", "a.txt"));
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing), "フォルダが無い");
            Directory.CreateDirectory(store.FilePath);
            Assert.That(File.Exists(store.FilePath), Is.False);
            Assert.That(store.TryRead(out _, out var failure), Is.EqualTo(SaveReadStatus.Failed), "読めないものを「無い」としない");
            Assert.That(failure, Is.Not.Empty);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FocusLossPauses_AndShowsThePausePanel()
        {
            yield return StartToField();
            _keyboard.Hold(Key.RightArrow);
            yield return null;
            Flow.OnFocusChanged(false);
            _keyboard.Hold();
            yield return null;
            _game.Render();
            Assert.That(Flow.IsPaused, Is.True);
            Assert.That(Hud.Q("pause").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var x = Flow.World!.Explorer.X;
            Flow.OnFocusChanged(true);
            Flow.StepTicks(30);
            Assert.That(Flow.World.Explorer.X, Is.EqualTo(x), "復帰しても手で再開するまで止まる");
            yield return Press(Key.P);
            Assert.That(Flow.IsPaused, Is.False);
        }

        /// <summary>操縦役で通しを遊んで結果からタイトルへ戻ると、起動直後のタイトルと同じ姿（021）。</summary>
        [UnityTest]
        public IEnumerator AutopilotClearsAndTheTitleLooksLikeStartup()
        {
            yield return null;
            var town = FindStage("town");
            var heroStart = town.Hero!.transform.position;
            var pilot = new Autopilot();
            var guard = 0;
            while (Flow.Screen != FlowScreen.Result && guard++ < 400_000)
            {
                pilot.Step(Flow);
                Flow.StepTicks(1);
                if (guard % 5000 == 0) { yield return null; }
            }

            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "操縦役がクリアする");
            _game.Render();
            Assert.That(Hud.Q("result").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(town.gameObject.activeSelf, Is.True);
            Assert.That(FindStage("route").gameObject.activeSelf, Is.False);
            Assert.That(town.Hero.transform.position, Is.EqualTo(heroStart));
            foreach (var t in FindStage("route").Trainers) { Assert.That(t.enabled, Is.True, "トレーナーも初期の姿に戻る"); }
            Assert.That(Hud.Q<Label>("title-records").text.Contains("クリア 1 回", StringComparison.Ordinal), Is.True);
        }

        /// <summary>F9 で眺める自動プレイが始まり、人のキーは混ざらず、もう一度 F9 で止まる。</summary>
        [UnityTest]
        public IEnumerator F9StartsAndStopsTheWatchableAutoplay()
        {
            yield return null;
            var label = Hud.Q<Label>("autoplay");
            Assert.That(label.text.Contains("F9", StringComparison.Ordinal), Is.True, "タイトルに切り替えの案内");
            yield return _keyboard.Tap(Key.F9);
            Assert.That(_game.IsAutoplaying, Is.True);
            _game.Render();
            Assert.That(label.text.Contains("自動プレイ中", StringComparison.Ordinal), Is.True);

            // 人のキーは捨てる（タイトルで下を押してもカーソルは動かない）。
            _keyboard.Hold(Key.DownArrow);
            yield return null;
            _keyboard.Hold();
            yield return null;

            // 実時間 30 秒ぶん（4.5 倍）進めると、タイトル → 相棒選び → フィールドを歩くところまで進む。
            for (int i = 0; i < 30 * 60; i++) { _game.StepAutoplay(1.0 / 60.0); }
            Assert.That(Flow.World, Is.Not.Null);
            Assert.That(Flow.World!.Roster.Party.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(Flow.World.Explorer.TotalSteps, Is.GreaterThan(0), "自動で歩いている");
            Assert.That(Flow.World.PlayTicks, Is.InRange(30 * 60 * 4, 30 * 60 * 5), "人の 4〜5 倍の速さ");

            yield return _keyboard.Tap(Key.F9);
            Assert.That(_game.IsAutoplaying, Is.False);
            var ticks = Flow.World.PlayTicks;
            _game.StepAutoplay(1.0);
            Assert.That(Flow.World.PlayTicks, Is.EqualTo(ticks), "止めたら自動では進まない");
        }

        /// <summary>
        /// 自動プレイ中はフォーカスを失っても止まらない。P で止めると進まず、P か Enter で再開できる
        /// （試遊で「一時停止から P も Enter も効かない」とされた）。止まっていた状態から F9 で始めても進む。
        /// </summary>
        [UnityTest]
        public IEnumerator AutoplayIgnoresFocusLoss_AndPauseResumesWithPOrEnter()
        {
            yield return null;
            Flow.StartNewGame(5);
            Flow.World!.ChooseStarter(0);
            Flow.StepTicks(1);
            Flow.OnFocusChanged(false);
            Assert.That(Flow.IsPaused, Is.True, "手で遊んでいる間はフォーカス喪失で止まる");
            yield return _keyboard.Tap(Key.F9);
            Assert.That(Flow.IsPaused, Is.False, "自動プレイを始めたら再開する");

            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.IsPaused, Is.False, "自動プレイ中はフォーカスを失っても止めない");
            var t0 = Flow.World.PlayTicks;
            for (int i = 0; i < 60; i++) { _game.StepAutoplay(1.0 / 60.0); }
            Assert.That(Flow.World.PlayTicks, Is.GreaterThan(t0));

            foreach (var resume in new[] { Key.P, Key.Enter })
            {
                yield return _keyboard.Tap(Key.P);
                _game.StepAutoplay(1.0 / 60.0);
                Assert.That(Flow.IsPaused, Is.True, "P で止まる");
                var t1 = Flow.World.PlayTicks;
                for (int i = 0; i < 60; i++) { _game.StepAutoplay(1.0 / 60.0); }
                Assert.That(Flow.World.PlayTicks, Is.EqualTo(t1), "止めている間は進まない");
                yield return _keyboard.Tap(resume);
                _game.StepAutoplay(1.0 / 60.0);
                Assert.That(Flow.IsPaused, Is.False, $"{resume} で再開する");
                for (int i = 0; i < 60; i++) { _game.StepAutoplay(1.0 / 60.0); }
                Assert.That(Flow.World.PlayTicks, Is.GreaterThan(t1));
            }

            yield return _keyboard.Tap(Key.F9);
        }

        /// <summary>
        /// 自動プレイはクリアの結果画面で止まって人の操作に戻り（2 周目に入らない）、記録ファイルを変えない（レビュー P2-1）。
        /// 経験値のメーターも戦闘中に出ている。
        /// </summary>
        [UnityTest]
        public IEnumerator AutoplayStopsAtTheResult_AndLeavesTheRecordsAlone()
        {
            Assert.That(_records.TryWrite(Records.Empty.WithClear(123456, 2).Encode(), out _), Is.True);
            yield return LoadScene();
            var path = Path.Combine(_dir, "records.txt");
            var before = File.ReadAllText(path);
            yield return _keyboard.Tap(Key.F9);
            var sawExp = false;
            for (int i = 0; i < 40_000 && _game.IsAutoplaying; i++)
            {
                _game.StepAutoplay(1.0);
                if (!sawExp && Flow.Screen == FlowScreen.Battle && Flow.Presenter != null && Flow.Presenter.Player.Visible)
                {
                    _game.Render();
                    sawExp = Hud.Q("player-exp-row").resolvedStyle.display == DisplayStyle.Flex;
                }

                if (i % 500 == 0) { yield return null; }
            }

            Assert.That(_game.IsAutoplaying, Is.False, "クリアで自動プレイが止まる");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "結果画面で止まる（2 周目に入らない）");
            Flow.StepTicks(600);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), "人が決定するまで結果のまま");
            Assert.That(File.ReadAllText(path), Is.EqualTo(before), "記録ファイルは変わらない");
            Assert.That(sawExp, Is.True, "戦闘で経験値のメーターが出ていた");
            _game.Render();
            Assert.That(Hud.Q<Label>("result-body").text.Contains("記録しない", StringComparison.Ordinal), Is.True);
        }

        /// <summary>性能の記録：描画の更新と戦闘の 1 ターンの解決（この PC の CPU 時間）。</summary>
        [UnityTest]
        public IEnumerator RenderAndBattleResolveStayCheap()
        {
            yield return StartToField();
            var w = Flow.World!;
            for (int i = 0; i < 5; i++) { w.Roster.Receive(Monster.Create(w.Data.SpeciesOf("brinecrab"), 10, w.Data.Rules)); }
            var render = new List<double>();
            var sw = new Stopwatch();
            for (int i = 0; i < 300; i++)
            {
                Flow.StepTicks(1);
                sw.Restart();
                _game.Render();
                sw.Stop();
                render.Add(sw.Elapsed.TotalMilliseconds);
            }

            var resolve = new List<double>();
            for (int n = 0; n < 200; n++)
            {
                var b = Battle.Wild(w.Data, w.Roster.Party, Monster.Create(w.Data.SpeciesOf("wickmoth"), 12, w.Data.Rules), 5, 3, true, IntGeometry.RandomSeries.Derive(n + 1, 1, 2));
                sw.Restart();
                b.Submit(BattleCommand.Fight(0));
                sw.Stop();
                resolve.Add(sw.Elapsed.TotalMilliseconds);
            }

            var renderP95 = P95(render);
            var resolveP95 = P95(resolve);
            Debug.Log($"[Perf] 描画の更新 p95 {renderP95:F3} ms、戦闘 1 ターンの解決 p95 {resolveP95:F3} ms");
            Assert.That(renderP95, Is.LessThan(8.0), "描画の更新");
            Assert.That(resolveP95, Is.LessThan(2.0), "1 ターンの解決");
        }

        private static double P95(List<double> values)
        {
            values.Sort();
            return values[(int)Math.Floor(values.Count * 0.95)];
        }

        private static class Lab
        {
            public static bool HasMiss(Battle battle)
            {
                foreach (var e in battle.Log)
                {
                    if (e.Kind == BattleEventKind.Missed) { return true; }
                }

                return false;
            }
        }

        /// <summary>F24：1 フレームに続けて届いた決定で、最初の 1 匹を見ないまま選ばない。見てから押し直せばすぐ選べる。</summary>
        [UnityTest]
        public IEnumerator TwoConfirmsInOneFrame_StopAtTheStarterList()
        {
            yield return HoldBoth(Key.Enter, Key.Space);
            _game.Render();
            Assert.That((Flow.Screen, Flow.World!.Roster.Party.Count), Is.EqualTo((FlowScreen.StarterPick, 0)));
            yield return _keyboard.Tap(Key.DownArrow);
            yield return HoldBoth(Key.Enter, Key.X);
            Assert.That((Flow.Screen, Flow.World.Roster.Party.Count, Flow.InDialogue), Is.EqualTo((FlowScreen.Field, 1, true)));
            Assert.That(Flow.World.Roster.Party[0].Species.Index, Is.EqualTo(Flow.Data.Rules.Starters[1].Index));
            Assert.That(File.Exists(Path.Combine(_dir, "save.txt")), Is.False);
        }

        /// <summary>1 つのフレームに、2 つのキーの押下を順に届けて、離す。</summary>
        private IEnumerator HoldBoth(Key first, Key second)
        {
            _keyboard.Hold(first);
            _keyboard.Hold(first, second);
            yield return null;
            _keyboard.Hold();
            yield return null;
        }

        [UnityTest]
        public IEnumerator LateConfirmation([Values(true, false)] bool direction, [Values(true, false)] bool restore)
        {
            var old = InputState.currentTime;
            var path = Path.Combine(_dir, "records.txt");
            var before = "こわれた記録\n";
            Assert.That(_records.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Flow.StepTicks(40);
            if (!direction) { yield return Press(Key.DownArrow); }
            if (restore)
            {
                _game.SendMessage("OnApplicationFocus", false);
                old = InputState.currentTime;
                yield return null;
                _game.SendMessage("OnApplicationFocus", true);
                yield return null;
            }

            using var events = _events = new EventDevices();
            var device = events.AddKeyboard();
            var key = direction ? Key.DownArrow : Key.Enter;
            events.Stroke(device, old, key);
            yield return null;
            if (direction) { yield return Press(Key.Enter); }
            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That(Flow.Screen, Is.EqualTo(direction ? FlowScreen.Title : FlowScreen.RecordConfirm));
        }
        [UnityTest]
        public IEnumerator LateDecisionDuringGuard()
        {
            var path = Path.Combine(_dir, "records.txt");
            var before = "こわれた記録\n";
            Assert.That(_records.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Assert.That(Flow.DecisionWaiting, Is.True);
            var at = InputState.currentTime;
            yield return Press(Key.DownArrow);
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var device = events.AddKeyboard();
            events.Stroke(device, at, Key.Enter);
            yield return null;
            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            yield return Press(Key.Enter);
            Assert.That(File.ReadAllText(path), Is.Not.EqualTo(before));
        }
        [UnityTest]
        public IEnumerator ReviewAfterClose()
        {
            var path = Path.Combine(_dir, "records.txt");
            var before = "こわれた記録\n";
            Assert.That(_records.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Flow.StepTicks(40);
            yield return Press(Key.Escape);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            var at = InputState.currentTime;
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var device = events.AddKeyboard();
            events.Stroke(device, at, Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator ReviewDirectionRecord([Values(false, true)] bool fresh)
        {
            var path = Path.Combine(_dir, "records.txt");
            var old = "こわれた記録\n";
            Assert.That(_records.TryWrite(old, out _), Is.True);
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Assert.That(Flow.DecisionWaiting, Is.True);
            var earlier = InputState.currentTime;
            yield return null;
            var later = InputState.currentTime;
            using var events = _events = new EventDevices();
            var direction = events.AddKeyboard();
            var decision = events.AddKeyboard();
            events.Stroke(direction, fresh ? earlier : later, Key.DownArrow);
            events.Stroke(decision, fresh ? later : earlier, Key.Enter);
            yield return null;
            Assert.That(File.ReadAllText(path) != old, Is.EqualTo(fresh));
        }

        [UnityTest]
        public IEnumerator ReviewDirectionCenter([Values(false, true)] bool fresh)
        {
            yield return StartToField();
            Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
            yield return SaveAtCenter();
            var old = File.ReadAllText(_save.FilePath);
            using (Lock("save.txt", FileShare.None))
            {
                yield return LoadScene();
                yield return StartToField();
                Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
                yield return SaveAtCenter();
                Assert.That(Flow.Cues.Save, Is.Zero);
            }

            Flow.World!.AddPlayTicks(12_345);
            yield return Press(Key.UpArrow);
            for (int i = 0; Flow.Cursor != 0 && i < 5; i++) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.SaveOverwriteConfirm));
            var path = _save.FilePath;
            Assert.That(Flow.DecisionWaiting, Is.True);
            var earlier = InputState.currentTime;
            yield return null;
            var later = InputState.currentTime;
            using var events = _events = new EventDevices();
            var direction = events.AddKeyboard();
            var decision = events.AddKeyboard();
            events.Stroke(direction, fresh ? earlier : later, Key.DownArrow);
            events.Stroke(decision, fresh ? later : earlier, Key.Enter);
            yield return null;
            Assert.That(File.ReadAllText(path) != old, Is.EqualTo(fresh));
        }

        [UnityTest]
        public IEnumerator ControlProbeOrder([Values("equal", "oldDirection", "decisionFirst", "release")] string path)
        {
            var file = Path.Combine(_dir, "records.txt");
            const string original = "こわれた記録\n";
            Assert.That(_records.TryWrite(original, out _), Is.True);
            var old = InputState.currentTime;
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));
            Assert.That(Flow.DecisionWaiting, Is.True);

            using var events = _events = new EventDevices();
            var direction = events.AddKeyboard();
            var decision = events.AddKeyboard();
            var now = InputState.currentTime;
            if (path == "decisionFirst") { events.Stroke(decision, now, Key.Enter); }
            if (path == "release")
            {
                events.Keys(direction, old, Key.DownArrow);
                yield return null;
                Assert.That(Flow.Cursor, Is.Zero);
                events.Keys(direction, old);
            }

            events.Stroke(direction, path == "oldDirection" ? old : now, Key.DownArrow);
            if (path != "decisionFirst") { events.Stroke(decision, now, Key.Enter); }
            yield return null;
            var accepted = path is "equal" or "release";
            Assert.That(File.ReadAllText(file) != original, Is.EqualTo(accepted));
        }

        [UnityTest]
        public IEnumerator ControlProbeHeldReleaseAcrossRedraw()
        {
            const string original = "こわれた記録\n";
            Assert.That(_records.TryWrite(original, out _), Is.True);
            yield return LoadScene();
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.RecordConfirm));

            using var events = _events = new EventDevices();
            var keyboard = events.AddKeyboard();
            events.Keys(keyboard, InputState.currentTime, Key.DownArrow);
            yield return null;
            Assert.That(Flow.HeldDirection, Is.EqualTo(Direction.Down));
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            Assert.That(Flow.DecisionWaiting, Is.False);

            // 無効の間の解放・取消は届かないので、保持を忘れ、確認の選択を「やめる」へ戻す。
            var releasedAt = InputState.currentTime;
            _game.enabled = false;
            yield return null;
            _game.enabled = true;
            _game.Render();
            Assert.That(InputState.currentTime, Is.GreaterThan(releasedAt));
            Assert.That(Flow.HeldDirection, Is.Null);
            Assert.That(Flow.Cursor, Is.Zero);

            events.Keys(keyboard, releasedAt);
            yield return null;
            Assert.That(keyboard.downArrowKey.isPressed, Is.False);
            Assert.That(Flow.HeldDirection, Is.Null);
            events.Keys(keyboard, InputState.currentTime, Key.DownArrow);
            yield return null;
            Assert.That(Flow.HeldDirection, Is.EqualTo(Direction.Down));
            Assert.That(Flow.Cursor, Is.EqualTo(1));
            events.Keys(keyboard, InputState.currentTime);
            yield return null;
            Assert.That(Flow.HeldDirection, Is.Null);
            Assert.That(File.ReadAllText(Path.Combine(_dir, "records.txt")), Is.EqualTo(original));
        }

        /// <summary>
        /// 確認の間にフォーカスを失うと「やめる」へ戻り、復帰後の Enter だけでは承認しない（3E10-05）。描き直した後に選び直せば承認できる。
        /// undrawn は描き直す前に実際に届いた操作、beforeDraw は描き直す前の時刻のまま後から届いた操作。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("record", "save")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "unprocessed", "inside", "heldDecision", "undrawn", "beforeDraw", "fresh")] string path)
        {
            var store = new MemorySaveStore { Content = "こわれた記録\n" };
            if (question == "record") { KeeperGame.SetStoresForTests(new MemorySaveStore(), store); }
            else { KeeperGame.SetStoresForTests(store, new MemorySaveStore()); }
            yield return LoadScene();
            if (question == "record") { yield return Press(Key.DownArrow); }
            else
            {
                yield return StartToField();
                Flow.World!.WarpForTest("town", 10, 4, Direction.Up);
                yield return Press(Key.Enter);
                for (var i = 0; i < 5 && Flow.InDialogue; i++) { yield return Press(Key.Enter); }
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.CenterMenu));
            }

            var from = Flow.Screen;
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(question == "record" ? FlowScreen.RecordConfirm : FlowScreen.SaveOverwriteConfirm));
            Flow.StepTicks(40);
            var (original, writes) = (store.Content, store.Writes);
            var asking = Flow.Screen;
            using var devices = _events = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            static IEnumerator Settle()
            {
                for (var i = 0; i < 4; i++) { yield return null; }
            }

            devices.Stroke(b, InputState.currentTime, Key.DownArrow);
            yield return Settle();
            Assert.That(Flow.Cursor, Is.EqualTo(1));

            if (path is "escape" or "sameUpdate" or "unprocessed" or "fresh") { devices.Stroke(a, InputState.currentTime, Key.Escape); }
            if (path == "direction") { devices.Stroke(a, InputState.currentTime, Key.UpArrow); }
            if (path == "heldDecision") { devices.Keys(a, InputState.currentTime, Key.Enter); }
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
            Assert.That((Flow.Screen, Flow.Cursor), Is.EqualTo((asking, 0)));
            Assert.That((store.Writes, store.Content), Is.EqualTo((writes, original)));
            switch (path)
            {
                case "fresh":
                    devices.Stroke(b, InputState.currentTime, Key.DownArrow);
                    yield return Settle();
                    break;
                case "heldDecision":
                    devices.Keys(a, InputState.currentTime);
                    yield return Settle();
                    Assert.That((Flow.Screen, store.Writes), Is.EqualTo((asking, writes)), "失う前から押していた決定");
                    break;
                case "beforeDraw":
                    devices.Stroke(b, returned, Key.DownArrow);
                    yield return Settle();
                    Assert.That(Flow.Cursor, Is.Zero, "描き直す前の方向");
                    break;
            }

            devices.Stroke(b, InputState.currentTime, Key.Enter);
            yield return Settle();
            if (path == "fresh") { AssertApproved(); }
            else { Assert.That((Flow.Screen, store.Writes, store.Content), Is.EqualTo((from, writes, original))); }

            void AssertApproved()
            {
                Assert.That((store.Writes, store.Content != original), Is.EqualTo((writes + 1, true)));
            }
        }
    }
}
