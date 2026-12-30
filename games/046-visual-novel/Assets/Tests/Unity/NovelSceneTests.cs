#nullable enable
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using Game.App;
using Game.Core;
using Game.Core.Runtime;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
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
    /// 入力は仮想キーボードと仮想マウスから送り、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class NovelSceneTests
    {
        private const string SceneName = "LanternWake";

        private EventDevices? _events;
        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private string _dir = "";
        private FileSaveStore _quick = null!;
        private FileSaveStore _read = null!;
        private NovelGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "lantern_playmode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _quick = new FileSaveStore(Path.Combine(_dir, "quick.txt"));
            _read = new FileSaveStore(Path.Combine(_dir, "read.txt"));
            NovelGame.SetStoresForTests(_quick, _read);
            _quits = 0;
            NovelGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _unsubscribe?.Invoke();
            _unsubscribe = null;
            _events?.Dispose();
            Time.timeScale = 1f;
            NovelGame.SetStoresForTests(null, null);
            NovelGame.QuitHandler = Application.Quit;
            if (_game != null) { _game.enabled = false; }
            _mouse.Dispose();
            _keyboard.Dispose();
            if (Directory.Exists(_dir)) { Directory.Delete(_dir, true); }
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<NovelGame>();
            Assert.That(_game, Is.Not.Null);
            for (int i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private NovelFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        /// <summary>キーを 1 回押して離し、1 Tick 進める。</summary>
        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            _game.Render();
        }

        /// <summary>Enter で文を全文にして送る（キー入力だけで）。</summary>
        private IEnumerator Next()
        {
            if (!Flow.IsRevealed) { yield return Press(Key.Enter); }
            yield return Press(Key.Enter);
        }

        private IEnumerator ToChoice()
        {
            for (int i = 0; i < 400 && !Flow.IsChoice; i++) { yield return Next(); }
            Assert.That(Flow.IsChoice, Is.True);
            yield return null;
        }

        /// <summary>HUD の要素の中に入る画面の座標（左下が原点）を探す。</summary>
        private Vector2 ScreenPointIn(VisualElement element)
        {
            var bound = element.worldBound;
            for (int y = 2; y < Screen.height; y += 4)
            {
                for (int x = 2; x < Screen.width; x += 4)
                {
                    var p = _game.PanelPoint(new Vector2(x, y));
                    if (p != null && bound.Contains(p.Value)) { return new Vector2(x, y); }
                }
            }

            Assert.Fail($"{element.name} の上の画面の座標が見つからない（{bound}）");
            return default;
        }

        private IEnumerator Click(Vector2 screen)
        {
            _mouse.Press(screen);
            yield return null;
            _mouse.Release(screen);
            yield return null;
            Flow.StepTicks(1);
            _game.Render();
        }

        // ---- Prefab と素材 ----

        [UnityTest]
        public IEnumerator StageMatchesScenarioAssets_AndBrokenStageIsDetected()
        {
            yield return null;
            Assert.That(_game.Stage.Mismatch(), Is.Null);
            _game.Settings.Validate();
            var copy = Object.Instantiate(_game.Stage.gameObject).GetComponent<NovelStage>();
            try
            {
                copy.Slots[1].transform.localPosition += Vector3.right;
                Assert.That(copy.Mismatch(), Does.Contain("位置"));
                copy.Slots[1].transform.localPosition = NovelStage.SlotPositions[1];
                copy.Slots[2].sortingOrder = copy.Background.sortingOrder - 1;
                Assert.That(copy.Mismatch(), Does.Contain("背景より奥"));
            }
            finally
            {
                Object.Destroy(copy.gameObject);
            }
        }

        // ---- キー操作の通し ----

        [UnityTest]
        public IEnumerator KeysStartStoryRevealTextAndReachFirstChoice()
        {
            Assert.That(Visible("title"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading));
            Assert.That(Visible("window"), Is.True);
            var text = Hud.Q<Label>("text");
            Assert.That(text.text.Length, Is.LessThan(Flow.FullText.Length), "文字送りの途中");
            yield return Press(Key.Space);
            Assert.That(text.text, Is.EqualTo(Flow.FullText), "決定で全文");
            Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo("BG_lighthouse"));
            yield return ToChoice();
            Assert.That(Visible("choices"), Is.True);
            Assert.That(Visible("window"), Is.False);
            Assert.That(Hud.Q<Label>("option-row-1-label").text, Is.EqualTo("澪と宗助の部屋を調べる"));
            yield return Press(Key.DownArrow);
            Assert.That(Hud.Q<Label>("option-row-1-cursor").text, Is.EqualTo("▶"));
            yield return Press(Key.Enter);
            Assert.That(Flow.Runner!.Value("trust"), Is.EqualTo(1));
            Assert.That(Flow.Runner.Value("diary"), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SpeakerNameAndPortraitsFollowTheScript()
        {
            yield return Press(Key.Enter);
            for (int i = 0; i < 50 && Flow.SpeakerName.Length == 0; i++) { yield return Next(); }
            Assert.That(Visible("name-plate"), Is.True);
            Assert.That(Hud.Q<Label>("name").text, Is.EqualTo("宗助"));
            var center = _game.Stage.Slots[(int)StageSlot.Center];
            Assert.That(center.enabled, Is.True);
            Assert.That(center.sprite.name, Is.EqualTo("Portrait_sosuke_calm"));
            Assert.That(_game.Stage.Slots[(int)StageSlot.Left].enabled, Is.False);
        }

        // ---- マウス ----

        [UnityTest]
        public IEnumerator ClickOnTitleThenOnOptionChoosesIt()
        {
            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading), "はじめからをクリック");
            var before = Flow.ReadCount;
            yield return Click(ScreenPointIn(Hud.Q("window")));
            Assert.That(Flow.IsRevealed, Is.True, "表示途中のクリックで全文");
            yield return Click(ScreenPointIn(Hud.Q("window")));
            Assert.That(Flow.ReadCount, Is.EqualTo(before + 1), "次のクリックで送る");
            yield return ToChoice();
            yield return Click(ScreenPointIn(Hud.Q("option-2")));
            Assert.That(Flow.IsChoice, Is.False);
            Assert.That(Flow.Runner!.Value("clue"), Is.EqualTo(0), "3 つ目（蓮と広間に残る）を選んだ");
            Assert.That(Flow.Runner.Current.TextId, Does.StartWith("c1_stay#"));
        }

        [UnityTest]
        public IEnumerator ClickRightAfterFocusRestoreIsIgnored()
        {
            yield return Press(Key.Enter);
            Flow.StepTicks(300);
            var read = Flow.ReadCount;
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            yield return Click(ScreenPointIn(Hud.Q("window")));
            Assert.That(Flow.ReadCount, Is.EqualTo(read), "ウィンドウを選び直したクリックでは送らない");
            yield return Click(ScreenPointIn(Hud.Q("window")));
            Assert.That(Flow.ReadCount, Is.EqualTo(read + 1));
        }

        // ---- 題材固有：未読を既読スキップしない（実シーン） ----

        [UnityTest]
        public IEnumerator HeldCtrlSkipsReadTextAndStopsAtFirstUnread()
        {
            // 最初の 10 文だけ既読の記録を作って読み直す。
            var log = new ReadLog(_game.Script);
            for (int i = 0; i < 10; i++) { log.MarkRead(_game.Script.TextIds[i]); }
            Assert.That(_read.TryWrite(NovelSaveCodec.EncodeRead(log), out var failure), Is.True, failure);
            yield return LoadScene();
            yield return Press(Key.Enter);
            Assert.That(Flow.IsCurrentRead, Is.True, "最初の文は既読");
            _keyboard.Hold(Key.LeftCtrl);
            yield return null;
            Flow.StepTicks(2);
            _game.Render();
            yield return null;
            Assert.That(Visible("skip"), Is.True, "SKIP を出す");
            Flow.StepTicks(200);
            _game.Render();
            Assert.That(Flow.Runner!.Current.TextId, Is.EqualTo(_game.Script.TextIds[10]), "最初の未読で止まる");
            Assert.That(Flow.IsCurrentRead, Is.False);
            _keyboard.Hold();
            yield return null;
            Flow.StepTicks(1);
            _game.Render();
            yield return null;
            Assert.That(Visible("skip"), Is.False);
        }

        // ---- 題材固有：ロードで選択前の状態に戻る（実ファイル） ----

        [UnityTest]
        public IEnumerator F5AtChoiceThenF9ReturnsBeforeChoice_AndContinueAfterReload()
        {
            yield return Press(Key.Enter);
            yield return ToChoice();
            var saved = Flow.StoryHash;
            yield return Press(Key.F5);
            Assert.That(Visible("notice"), Is.True);
            Assert.That(File.Exists(Path.Combine(_dir, "quick.txt")), Is.True, "ファイルに書く");
            yield return Press(Key.Enter);
            yield return Next();
            Assert.That(Flow.Runner!.Value("clue"), Is.EqualTo(1));
            yield return Press(Key.F9);
            Assert.That(Flow.IsChoice, Is.True);
            Assert.That(Flow.StoryHash, Is.EqualTo(saved));
            Assert.That(Flow.Runner.Value("clue"), Is.EqualTo(0));

            // シーンを読み直して、タイトルの「つづきから」で同じ所から。
            yield return LoadScene();
            Assert.That(Flow.TitleItems[NovelFlow.TitleContinue].Enabled, Is.True);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading));
            Assert.That(Flow.StoryHash, Is.EqualTo(saved));
            Assert.That(Visible("choices"), Is.True);
        }

        [UnityTest]
        public IEnumerator BrokenQuickSaveShowsReasonOnTitle()
        {
            Assert.That(_quick.TryWrite("kind=quick\nversion=1\n", out _), Is.True);
            yield return LoadScene();
            Assert.That(Flow.TitleItems[NovelFlow.TitleContinue].Enabled, Is.False);
            Assert.That(Visible("title-detail"), Is.True);
            Assert.That(Hud.Q<Label>("title-detail").text, Does.StartWith("クイックセーブを読めませんでした"));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "選べない");
        }

        // ---- 既読の記録の保護（一時フォルダの実ファイルとキー・マウス入力） ----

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

        [UnityTest]
        public IEnumerator LockedReadLog_IsKept_AndMergedWhenTheLockIsReleased()
        {
            var path = Path.Combine(_dir, "read.txt");
            var old = new Game.Core.Save.ReadLog(_game.Script);
            foreach (var id in _game.Script.TextIds) { if (id.StartsWith("c1_stay#", StringComparison.Ordinal)) { old.MarkRead(id); } }
            old.MarkEnding(0);
            var before = Game.Core.Save.NovelSaveCodec.EncodeRead(old);
            Assert.That(_read.TryWrite(before, out _), Is.True);
            using (Lock("read.txt", FileShare.None))
            {
                yield return LoadScene();
                Assert.That(Visible("notice"), Is.True);
                yield return Press(Key.Enter);
                yield return ToChoice();
                yield return Press(Key.Enter);
                Flow.SaveReadLog();
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            using (Lock("read.txt", FileShare.Read))
            {
                Flow.SaveReadLog();
                Assert.That(Flow.Notice, Does.StartWith("既読の記録を保存できませんでした"));
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Game.Core.Save.NovelSaveCodec.TryDecodeRead(_game.Script, File.ReadAllText(path), out var after, out _), Is.True);
            Assert.That(after!.ReadCount, Is.EqualTo(Flow.ReadCount));
            foreach (var id in old.ReadIdsInOrder()) { Assert.That(after.IsRead(id), Is.True, id); }
            Assert.That(after.Reached(0), Is.True);
            Assert.That(after.ReadCount, Is.GreaterThan(old.ReadCount));
        }

        [UnityTest]
        public IEnumerator BrokenReadLog_IsRemadeOnlyAfterConfirming()
        {
            var path = Path.Combine(_dir, "read.txt");
            Assert.That(Visible("title-row-4"), Is.False, "ふだんは出さない");
            Assert.That(_read.TryWrite("壊れたデータ\n", out _), Is.True);
            yield return LoadScene();
            Assert.That(Visible("title-row-4"), Is.True);
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
            Assert.That(Visible("pause"), Is.True);
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "既定はやめる");
            Assert.That(File.ReadAllText(path), Is.EqualTo("壊れたデータ\n"));

            Flow.StepTicks(NovelFlow.GuardTicks); // 確認を閉じた・開いた直後の連打は捨てられる
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Flow.StepTicks(NovelFlow.GuardTicks);
            yield return Click(ScreenPointIn(Hud.Q("pause-row-1")));
            yield return null;
            Assert.That(Game.Core.Save.NovelSaveCodec.TryDecodeRead(_game.Script, File.ReadAllText(path), out _, out _), Is.True);
            Assert.That(Visible("title-row-4"), Is.False);
        }

        // ---- クイックセーブの保護（一時フォルダの実ファイルとキー・マウス入力） ----

        [UnityTest]
        public IEnumerator LockedQuickSave_IsOverwrittenOnlyByChoosingYes()
        {
            var path = Path.Combine(_dir, "quick.txt");
            yield return Press(Key.Enter);
            yield return ToChoice();
            yield return Press(Key.F5);
            var before = File.ReadAllText(path);
            using (Lock("quick.txt", FileShare.None))
            {
                yield return LoadScene();
                Assert.That(Flow.TitleItems[NovelFlow.TitleContinue].Enabled, Is.False);
                yield return Press(Key.Enter);
                yield return Press(Key.F5);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading));
                Assert.That(Flow.Notice, Does.StartWith("クイックセーブできませんでした"));
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            yield return Press(Key.Space);
            var story = Flow.StoryHash;
            yield return Press(Key.F5);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
            Assert.That(Hud.Q<Label>("pause-title").text, Is.EqualTo("クイックセーブを上書きしますか？"));
            Assert.That(Hud.Q<Label>("pause-body").text, Is.EqualTo(Flow.OverwriteMessage));
            Assert.That(Visible("window"), Is.True, "後ろの文は消えない");
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");

            // 開いた直後のクリックは「上書きする」の上でも効かない。Enter は既定の「やめる」
            var yes = ScreenPointIn(Hud.Q("pause-row-1"));
            yield return Click(yes);
            Assert.That((Flow.Screen, File.ReadAllText(path)), Is.EqualTo((FlowScreen.QuickOverwriteConfirm, before)));
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, Flow.StoryHash, File.ReadAllText(path)), Is.EqualTo((FlowScreen.Reading, story, before)));
            yield return Click(yes);
            Assert.That(Flow.StoryHash, Is.EqualTo(story), "同じ場所の続けてのクリックで送らない");

            Flow.StepTicks(NovelFlow.GuardTicks);
            yield return Press(Key.F5);
            Flow.StepTicks(NovelFlow.GuardTicks);
            _game.Render();
            yield return null;
            yield return Click(ScreenPointIn(Hud.Q("pause-row-1")));
            Assert.That((Flow.Screen, Flow.StoryHash, Flow.Notice), Is.EqualTo((FlowScreen.Reading, story, "クイックセーブしました")));
            Assert.That(File.ReadAllText(path), Is.EqualTo(NovelSaveCodec.EncodeQuick(Flow.Runner!)));
            Assert.That(Visible("pause"), Is.False);
        }

        /// <summary>1 行に収まらない理由でも、案内・確認・タイトルの項目が画面の中に残る。</summary>
        [UnityTest]
        public IEnumerator LongReasonsStayOnTheScreen()
        {
            var reason = string.Concat(System.Linq.Enumerable.Repeat("とても長い失敗の理由", 30));
            var quick = new MemorySaveStore { Content = "壊れたデータ\n", ReadFailure = reason };
            var read = new MemorySaveStore { Content = "壊れたデータ\n", ReadFailure = reason };
            NovelGame.SetStoresForTests(quick, read);
            yield return LoadScene();
            yield return null;
            AssertOnScreen("title-row-3");
            AssertOnScreen("title-detail");
            AssertOnScreen("title-endings");
            AssertOnScreen("notice");

            yield return Press(Key.Enter);
            yield return Next();
            yield return Press(Key.F5);
            Flow.SaveReadLog();
            _game.Render();
            yield return null;
            yield return null;
            Assert.That(Flow.Notice.Split('\n').Length, Is.EqualTo(2), "2 つの保存先の案内を並べる");
            AssertOnScreen("notice");
            Assert.That(Hud.Q("notice").worldBound.yMax, Is.LessThan(Hud.Q("window").worldBound.yMin), "本文に重ならない");

            // 理由の長い「つくりなおし」の確認
            quick.ReadFailure = null;
            yield return Press(Key.F5);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");
            AssertOnScreen("pause-menu");
        }

        private void AssertOnScreen(string name)
        {
            var e = Hud.Q(name);
            var all = Hud.panel.visualTree.worldBound;
            Assert.That(e.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), name);
            Assert.That(e.worldBound.height, Is.GreaterThan(10f), name);
            Assert.That(e.worldBound.xMin >= all.xMin && e.worldBound.xMax <= all.xMax && e.worldBound.yMin >= all.yMin && e.worldBound.yMax <= all.yMax, Is.True, $"{name}：{e.worldBound}");
        }

        /// <summary>最初の読み込みから 2 つとも隔離されている。本物のセーブには触れず、選んだ保存先の種類だけを見る。</summary>
        [UnityTest]
        public IEnumerator BothFirstReadsUseIsolatedStores()
        {
            Assert.That((_game.FirstStores.Quick, _game.FirstStores.Read), Is.EqualTo(((ISaveStore)_quick, (ISaveStore)_read)));
            if (Application.isBatchMode)
            {
                NovelGame.SetStoresForTests(null, null);
                yield return LoadScene();
                Assert.That(_game.FirstStores.Quick, Is.TypeOf<MemorySaveStore>());
                Assert.That(_game.FirstStores.Read, Is.TypeOf<MemorySaveStore>());
            }

            var memory = new MemorySaveStore();
            Assert.That(NovelStores.Create(isolated: true).Isolated, Is.True);
            var real = NovelStores.Create(isolated: false);
            Assert.That(real.Quick, Is.TypeOf<FileSaveStore>());
            Assert.That(real.Read, Is.TypeOf<FileSaveStore>());
            Assert.That(new NovelStores(memory, _read).Isolated, Is.False, "片方だけの隔離");
            Assert.That(new NovelStores(_quick, memory).Isolated, Is.False, "片方だけの隔離");
            Assert.Throws<ArgumentNullException>(() => NovelGame.SetStoresForTests(memory, null));
            Assert.Throws<ArgumentNullException>(() => NovelGame.SetStoresForTests(null, memory));
            yield return null;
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

        // ---- 結末・タイトルへ戻る・終了 ----

        [UnityTest]
        public IEnumerator EachEndingShowsResult_AndTitleAfterwardsMatchesFreshStart()
        {
            yield return null;
            var freshBg = _game.Stage.Background.sprite.name;
            foreach (var ending in new[] { "truth", "normal", "bad" })
            {
                new ChoicePilot(Scenario.RouteTo(_game.Compiled, ending)).RunToEnd(Flow);
                _game.Render();
                yield return null;
                Assert.That(Visible("result"), Is.True);
                Assert.That(Hud.Q<Label>("result-title").text, Is.EqualTo($"― {Flow.EndingName} ―"));
                yield return Press(Key.Enter);
                yield return null;
                Assert.That(Visible("title"), Is.True);

                // タイトルへ戻った表示は起動直後と同じ（021）。
                Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo(freshBg));
                foreach (var s in _game.Stage.Slots) { Assert.That(s.enabled, Is.False); }
                Assert.That(Visible("window"), Is.False);
                Assert.That(Visible("choices"), Is.False);
            }

            Assert.That(Hud.Q<Label>("title-endings").text, Does.Contain("3 / 3"));
            Assert.That(File.Exists(Path.Combine(_dir, "read.txt")), Is.True, "既読と到達を書く");
        }

        [UnityTest]
        public IEnumerator HideWindowAndPauseToTitle()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.H);
            Assert.That(Visible("window"), Is.False);
            yield return Press(Key.Enter);
            Assert.That(Visible("window"), Is.True);
            Assert.That(Flow.ReadCount, Is.EqualTo(0), "枠を戻す決定では送らない");
            yield return Press(Key.Escape);
            Assert.That(Visible("pause"), Is.True);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible("pause"), Is.False);
        }

        [UnityTest]
        public IEnumerator QuitFromTitleCallsQuitHandlerOnce()
        {
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            yield return null;
            Assert.That(_quits, Is.EqualTo(1));
        }

        // ---- 計測：シナリオのコンパイル（Mono） ----

        [UnityTest]
        public IEnumerator ScenarioCompileTime()
        {
            yield return null;
            var text = File.ReadAllText(Path.Combine(Application.dataPath, "Game", "Data", "Scenario.txt"));
            var times = new double[10];
            for (int i = 0; i < times.Length; i++)
            {
                var sw = Stopwatch.StartNew();
                var r = Scenario.Compile(text);
                sw.Stop();
                Assert.That(r.Ok, Is.True);
                times[i] = sw.Elapsed.TotalMilliseconds;
            }

            Array.Sort(times);
            Debug.Log($"[NovelSceneTests] シナリオのコンパイル（網羅探索を含む）：中央値 {times[5]:F2} ms・最大 {times[9]:F2} ms（10 回、Mono）");
            Assert.That(times[5], Is.LessThan(1000));
        }

        /// <summary>F24：1 フレームに続けて届いた決定で、操作説明を閉じると同時に物語を始めない。見てから押し直せばすぐ始まる。</summary>
        [UnityTest]
        public IEnumerator TwoConfirmsInOneFrame_CloseHowToOnly()
        {
            while (Flow.MenuCursor != NovelFlow.TitleHowTo) { yield return Press(Key.DownArrow); }
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            _keyboard.Hold(Key.Enter);
            _keyboard.Hold(Key.Enter, Key.Space);
            yield return null;
            _keyboard.Hold();
            yield return null;
            Assert.That((Flow.Screen, Flow.InStory), Is.EqualTo((FlowScreen.Title, false)));
            while (Flow.MenuCursor != NovelFlow.TitleNew) { yield return Press(Key.UpArrow); }
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading));
        }

        /// <summary>F23：クイックセーブの途中の例外は Unity のログに残り、画面には未保存と出る。次に書けたら成功に替わる。</summary>
        [UnityTest]
        public IEnumerator QuickSaveException_IsShownAsUnsaved()
        {
            var quick = new ProbeStore();
            NovelGame.SetStoresForTests(quick, new ProbeStore());
            yield return LoadScene();
            yield return Press(Key.Enter);
            yield return Press(Key.F5);
            Assert.That(Flow.Notice, Is.EqualTo("クイックセーブしました"));
            var saved = quick.Content;
            yield return Next();
            quick.WriteThrows = true;
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException"));
            yield return Press(Key.F5);
            yield return null;
            Assert.That(Hud.Q<Label>("notice").text, Does.StartWith("クイックセーブを終えられませんでした"));
            Assert.That((Flow.Screen, quick.Content), Is.EqualTo((FlowScreen.Reading, saved)));
            AssertOnScreen("notice");

            quick.WriteThrows = false;
            yield return Press(Key.F5);
            yield return null;
            Assert.That(Hud.Q<Label>("notice").text, Is.EqualTo("クイックセーブしました"));
            Assert.That(quick.Content, Is.EqualTo(NovelSaveCodec.EncodeQuick(Flow.Runner!)));
        }

        /// <summary>F5 が例外で終わったフレームに一緒に届いた F9・Esc は、次のフレームで古いクイックセーブへ戻さず、一時停止もしない。</summary>
        [UnityTest]
        public IEnumerator KeysHeldWithAFailedQuickSave_DoNotLoadTheOldSave()
        {
            var quick = new ProbeStore();
            NovelGame.SetStoresForTests(quick, new ProbeStore());
            yield return LoadScene();
            yield return Press(Key.Enter);
            yield return Press(Key.F5);
            yield return Next();
            var story = NovelSaveCodec.EncodeQuick(Flow.Runner!);
            Assert.That(story, Is.Not.EqualTo(quick.Content));
            quick.WriteThrows = true;
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("NotSupportedException"));
            _keyboard.Hold(Key.F5);
            _keyboard.Hold(Key.F5, Key.F9);
            _keyboard.Hold(Key.F5, Key.F9, Key.Escape);
            yield return null;
            quick.WriteThrows = false;
            _keyboard.Hold();
            yield return null;
            yield return null;
            Assert.That((Flow.Screen, NovelSaveCodec.EncodeQuick(Flow.Runner!)), Is.EqualTo((FlowScreen.Reading, story)));
            Assert.That(Hud.Q<Label>("notice").text, Does.StartWith("クイックセーブを終えられませんでした"));
            yield return Press(Key.F9);
            Assert.That(NovelSaveCodec.EncodeQuick(Flow.Runner!), Is.EqualTo(quick.Content), "押し直した F9 は効く");
        }

        [UnityTest]
        public IEnumerator LateConfirmation([Values(true, false)] bool direction, [Values(true, false)] bool restore)
        {
            var old = InputState.currentTime;
            var path = Path.Combine(_dir, "read.txt");
            var before = "壊れたデータ\n";
            Assert.That(_read.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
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
            Assert.That(Flow.Screen, Is.EqualTo(direction ? FlowScreen.Title : FlowScreen.ReadLogConfirm));
        }
        [UnityTest]
        public IEnumerator LateConfirmationClick()
        {
            var old = InputState.currentTime;
            var path = Path.Combine(_dir, "read.txt");
            var before = "壊れたデータ\n";
            Assert.That(_read.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            var position = ScreenPointIn(Hud.Q("pause-row-1"));
            events.Left(mouse, position, true, old);
            yield return null;
            Assert.That(mouse.leftButton.isPressed, Is.True);
            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
        }
        [UnityTest]
        public IEnumerator LateDecisionDuringGuard()
        {
            var path = Path.Combine(_dir, "read.txt");
            var before = "壊れたデータ\n";
            Assert.That(_read.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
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
        public IEnumerator ReviewPointer([Values("cancel", "outside", "yes", "release", "twice", "valid")] string pathKind)
        {
            var path = Path.Combine(_dir, "read.txt");
            var before = "壊れたデータ\n";
            Assert.That(_read.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            var yes = ScreenPointIn(Hud.Q("pause-row-1"));
            var cancel = ScreenPointIn(Hud.Q("pause-row-0"));
            var outside = new Vector2(2, 2);
            var accept = pathKind is "yes" or "valid";
            var start = accept ? yes : pathKind == "outside" ? outside : cancel;
            void Send(Vector2 pos, bool down) => events.Left(mouse, pos, down);

            Send(start, true);
            if (pathKind != "valid") { Send(pathKind == "yes" ? outside : yes, true); }
            if (pathKind is "release" or "twice") { Send(yes, false); }
            if (pathKind == "twice") { Send(yes, true); }
            yield return null;
            Assert.That(File.ReadAllText(path) != before, Is.EqualTo(accept));
        }
        [UnityTest]
        public IEnumerator ReviewAfterClose()
        {
            var path = Path.Combine(_dir, "read.txt");
            var before = "壊れたデータ\n";
            Assert.That(_read.TryWrite(before, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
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

        private Action? _unsubscribe;

        [UnityTest]
        public IEnumerator ControlProbeQuick([Values("cancel", "split", "yes", "outside", "other", "late", "closed", "version")] string path)
        {
            var file = Path.Combine(_dir, "quick.txt");
            yield return Press(Key.Enter);
            yield return ToChoice();
            yield return Press(Key.F5);
            var before = File.ReadAllText(file);
            using (Lock("quick.txt", FileShare.None))
            {
                yield return LoadScene();
                yield return Press(Key.Enter);
                yield return Press(Key.F5);
            }

            yield return Press(Key.Space);
            var initial = InputSystem.settings.disableRedundantEventsMerging;
            var oldVersion = Flow.Version;
            var old = InputState.currentTime;
            yield return Press(Key.F5);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
            Flow.StepTicks(NovelFlow.GuardTicks);
            yield return null;
            Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.True);
            var yes = ScreenPointIn(Hud.Q("pause-row-1"));
            var cancel = ScreenPointIn(Hud.Q("pause-row-0"));
            var accept = path == "yes";
            var start = path == "outside" ? new Vector2(2, 2) : accept || path == "late" ? yes : cancel;
            var end = accept ? cancel : yes;
            using var events = _events = new EventDevices();
            // 作品側で控えた旧版だけを差し替える対照。仮想 Mouse の到達検査とは分ける。
            if (path == "version")
            {
                Assert.That(oldVersion, Is.Not.EqualTo(Flow.Version));
                Flow.Enqueue(Intent.Click(1, oldVersion));
                yield return null;
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
                Assert.That(File.ReadAllText(file), Is.EqualTo(before));
                yield return Click(yes);
                Assert.That(File.ReadAllText(file), Is.EqualTo(NovelSaveCodec.EncodeQuick(Flow.Runner!)));
                yield break;
            }

            if (path == "closed")
            {
                yield return Press(Key.Escape);
                yield return null;
                var during = InputState.currentTime;
                var story = Flow.StoryHash;
                Flow.StepTicks(NovelFlow.GuardTicks);
                yield return null;
                var keyboard = events.AddKeyboard();
                foreach (var key in new[] { Key.F5, Key.F9, Key.S, Key.Enter })
                {
                    events.Stroke(keyboard, during, key);
                    yield return null;
                    Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading), key.ToString());
                    Assert.That(Flow.StoryHash, Is.EqualTo(story), key.ToString());
                    Assert.That(Flow.SkipToggled, Is.False);
                    Assert.That(File.ReadAllText(file), Is.EqualTo(before));
                }

                yield return Press(Key.F5);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
                yield break;
            }

            var mouse = events.AddMouse();
            var next = path == "other" ? events.AddMouse() : mouse;
            // 直前の更新から操作中の端末を使う。初回の wasPressedThisFrame は
            // 同じ更新内の短押しを観測できない場合がある（6b-2 の別調査）。
            events.Left(mouse, Vector2.one, false, old);
            yield return null;
            if (next != mouse)
            {
                Assert.That(Mouse.current, Is.SameAs(mouse));
                Assert.That(mouse.leftButton.wasPressedThisFrame, Is.False);
                events.Left(next, Vector2.one * 2, false, old);
                yield return null;
                Assert.That(Mouse.current, Is.SameAs(next));
                Assert.That(next.leftButton.wasPressedThisFrame, Is.False);
            }

            Vector2? first = null;
            void Observe(InputEventPtr e, InputDevice device)
            {
                if (device == mouse && mouse.leftButton.ReadValueFromEvent(e, out var value) && value >= 0.5f)
                {
                    first ??= mouse.position.ReadValueFromEvent(e);
                }
            }

            _unsubscribe = () => InputSystem.onEvent -= Observe;
            InputSystem.onEvent += Observe;
            try
            {
                events.Left(mouse, start, true, path == "late" ? old : -1);
                if (path == "split") { yield return null; }
                events.Left(next, end, true);
                events.Left(next, end, false);
                yield return null;
                if (next != mouse)
                {
                    Assert.That(Mouse.current, Is.SameAs(next));
                    Assert.That(next.leftButton.wasPressedThisFrame, Is.True);
                }

                Assert.That(first, Is.EqualTo(start));
                Assert.That(next.position.ReadValue(), Is.EqualTo(end));
                Assert.That(File.ReadAllText(file) != before, Is.EqualTo(accept));
                if (accept) { Assert.That(File.ReadAllText(file), Is.EqualTo(NovelSaveCodec.EncodeQuick(Flow.Runner!))); }
                if (path is "outside" or "other" or "late")
                {
                    Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.QuickOverwriteConfirm));
                    events.Click(next, yes);
                    yield return null;
                    Assert.That(File.ReadAllText(file), Is.EqualTo(NovelSaveCodec.EncodeQuick(Flow.Runner!)));
                }

                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Reading));
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(initial));
            }
            finally
            {
                _unsubscribe();
                _unsubscribe = null;
            }
        }

        /// <summary>
        /// 確認の間にフォーカスを失うと「やめる」へ戻り、復帰後の Enter だけでは承認しない（3E10-05）。描き直した後に選び直せば承認できる。
        /// undrawn は描き直す前に実際に届いた操作、beforeDraw は描き直す前の時刻のまま後から届いた操作。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("read", "quick")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "unprocessed", "inside", "heldDecision", "undrawn", "beforeDraw", "fresh", "yesClick", "freshClick")] string path)
        {
            var store = new MemorySaveStore { Content = "壊れたデータ\n" };
            if (question == "read") { NovelGame.SetStoresForTests(new MemorySaveStore(), store); }
            else { NovelGame.SetStoresForTests(store, new MemorySaveStore()); }
            yield return LoadScene();
            if (question == "quick") { yield return Press(Key.Enter); }
            var from = Flow.Screen;
            if (question == "quick") { yield return Press(Key.F5); }
            else { yield return Click(ScreenPointIn(Hud.Q("title-row-4"))); }
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(question == "read" ? FlowScreen.ReadLogConfirm : FlowScreen.QuickOverwriteConfirm));
            Flow.StepTicks(40);
            var (original, writes) = (store.Content, store.Writes);
            var asking = Flow.Screen;
            using var devices = _events = new EventDevices();
            var a = devices.AddKeyboard();
            var b = devices.AddKeyboard();
            var mouse = devices.AddMouse();
            var yes = ScreenPointIn(Hud.Q("pause-row-1"));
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
                Assert.That((store.Writes, store.Content != original), Is.EqualTo((writes + 1, true)));
            }
        }

        /// <summary>確認の間だけ変える入力の設定は、確認を開いたままシーンが終わっても元に戻る。</summary>
        [UnityTest]
        public IEnumerator UnloadingDuringTheConfirmationRestoresTheInputSettings([Values(false, true)] bool original, [Values(false, true)] bool away)
        {
            var saved = InputSystem.settings.disableRedundantEventsMerging;
            try
            {
                // 前のシーンの部品が残っている間に値を変えると、その部品が後で書き戻すので、読み込んでから変える
                NovelGame.SetStoresForTests(new MemorySaveStore(), new MemorySaveStore { Content = "壊れたデータ\n" });
                yield return LoadScene();
                InputSystem.settings.disableRedundantEventsMerging = original;
                yield return Click(ScreenPointIn(Hud.Q("title-row-4")));
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.ReadLogConfirm));
                yield return null;
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.True, "確認の間");
                if (away) { _game.SendMessage("OnApplicationFocus", false); }
                yield return null;

                var empty = SceneManager.CreateScene("Empty_" + Guid.NewGuid().ToString("N"));
                SceneManager.SetActiveScene(empty);
                yield return SceneManager.UnloadSceneAsync(SceneName);
                Assert.That(Object.FindAnyObjectByType<NovelGame>(), Is.Null);
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(original), "シーンの終了後");
            }
            finally
            {
                InputSystem.settings.disableRedundantEventsMerging = saved;
            }
        }
    }
}
