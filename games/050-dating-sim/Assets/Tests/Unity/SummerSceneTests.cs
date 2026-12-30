#nullable enable
using System;
using System.Collections;
using System.IO;
using Game.App;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り、確かめたい処理をテスト側から呼ばない（013）。
    /// 最初のシードは固定にする（実行ごとのシードに依存させない）。
    /// </summary>
    public sealed class SummerSceneTests
    {
        private EventDevices? _events;
        private const string SceneName = "MeteorSummer";
        private const int Seed = 1;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private string _dir = "";
        private FileSaveStore _store = null!;
        private SummerGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "meteor_playmode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _store = new FileSaveStore(Path.Combine(_dir, "save.txt"), SummerFlow.MaxSaveFileBytes);
            SummerGame.SetOverridesForTests(_store, Seed);
            _quits = 0;
            SummerGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _events?.Dispose();
            Time.timeScale = 1f;
            SummerGame.SetOverridesForTests(null, null);
            SummerGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            if (Directory.Exists(_dir)) { Directory.Delete(_dir, true); }
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<SummerGame>();
            Assert.That(_game, Is.Not.Null);
            for (int i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            _game.Render();
            yield return null;
        }

        private SummerFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        /// <summary>キーを 1 回押して離し、1 Tick 進める。</summary>
        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.StepTicks(1);
            _game.Render();
            yield return null;
        }

        /// <summary>メニューのカーソルを index まで ↓ で動かして Enter（キー入力だけで）。</summary>
        private IEnumerator Choose(int index)
        {
            var count = Flow.MenuItems.Count;
            var steps = ((index - Flow.MenuCursor) % count + count) % count;
            for (int i = 0; i < steps; i++) { yield return Press(Key.DownArrow); }
            Assert.That(Flow.MenuCursor, Is.EqualTo(index));
            yield return Press(Key.Enter);
        }

        /// <summary>操縦役の判断をキー入力に変えて 1 手進める（会話は全文を出してから送る）。</summary>
        private IEnumerator PilotStep(Autopilot pilot)
        {
            if (Flow.View == PlayView.Morning)
            {
                var before = Flow.Commands;
                yield return Choose(pilot.ChooseAction(Flow.Summer!));
                Assert.That(Flow.Commands, Is.EqualTo(before + 1), "行動が実行された");
            }
            else if (Flow.IsChoice)
            {
                var before = Flow.Commands;
                yield return Choose(pilot.ChooseOption(Flow.Summer!));
                Assert.That(Flow.Commands, Is.EqualTo(before + 1), "選択肢が実行された");
            }
            else
            {
                if (Flow.InText && !Flow.IsRevealed) { yield return Press(Key.Space); }
                yield return Press(Key.Enter);
            }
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
            yield return null;
        }

        // ---- Prefab と素材 ----

        [UnityTest]
        public IEnumerator StageMatchesBookAssets_AndBrokenStageIsDetected()
        {
            yield return null;
            Assert.That(_game.Stage.Mismatch(_game.Book), Is.Null);
            _game.Settings.Validate();
            var copy = Object.Instantiate(_game.Stage.gameObject).GetComponent<SummerStage>();
            try
            {
                copy.Portrait.transform.localPosition += Vector3.right;
                Assert.That(copy.Mismatch(_game.Book), Does.Contain("位置"));
                copy.Portrait.transform.localPosition = SummerStage.PortraitPosition;
                copy.Portrait.sortingOrder = copy.Background.sortingOrder - 1;
                Assert.That(copy.Mismatch(_game.Book), Does.Contain("背景より奥"));
            }
            finally
            {
                Object.Destroy(copy.gameObject);
            }
        }

        // ---- キー操作 ----

        [UnityTest]
        public IEnumerator Keys_StartSummer_ChooseAction_AndShowReport()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("date"), Is.False);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("date"), Is.True);
            Assert.That(Visible("stats"), Is.True);
            Assert.That(Visible("actions"), Is.True);
            Assert.That(Hud.Q<Label>("day").text, Is.EqualTo("1 日目 / 30"));
            Assert.That(Hud.Q<Label>("action-row-0-label").text, Is.EqualTo("勉強"));
            Assert.That(Hud.Q<Label>("action-row-0-cursor").text, Is.EqualTo("▶"));
            Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo("BG_room"));
            Assert.That(File.Exists(_store.FilePath), Is.True, "朝の自動セーブ");

            yield return Choose(_game.Book.ActionIndex("exercise"));
            Assert.That(Flow.View, Is.EqualTo(PlayView.Report));
            Assert.That(Visible("report"), Is.True);
            Assert.That(Visible("actions"), Is.False);
            Assert.That(Hud.Q<Label>("report-title").text.StartsWith("運動 — ", StringComparison.Ordinal), Is.True);
            Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo("BG_town"));
        }

        [UnityTest]
        public IEnumerator TextReveal_Speaker_Portrait_AndChoiceByMouse()
        {
            yield return Press(Key.Enter);
            yield return Choose(_game.Book.ActionIndex("club"));
            yield return Press(Key.Enter);
            Assert.That(Flow.View, Is.EqualTo(PlayView.Scene));
            Assert.That(Flow.SceneIndex, Is.EqualTo(_game.Book.EventIndex("e_sumi_first")));
            Assert.That(Visible("window"), Is.True);
            Assert.That(Visible("name-plate"), Is.True);
            Assert.That(Hud.Q<Label>("name").text, Is.EqualTo("星野澄"));
            var text = Hud.Q<Label>("text");
            Assert.That(text.text.Length, Is.LessThan(Flow.FullText.Length), "文字送りの途中");
            Assert.That(_game.Stage.Portrait.enabled, Is.True);
            Assert.That(_game.Stage.Portrait.sprite.name, Is.EqualTo("Portrait_sumi_normal"));
            Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo("BG_club"));
            yield return Press(Key.Space);
            Assert.That(text.text, Is.EqualTo(Flow.FullText), "決定で全文");
            yield return Press(Key.Enter);
            yield return Press(Key.Space);
            Assert.That(_game.Stage.Portrait.sprite.name, Is.EqualTo("Portrait_sumi_smile"), "表情が行に合わせて変わる");
            yield return Press(Key.Enter);
            Assert.That(Flow.IsChoice, Is.True);
            Assert.That(Visible("choices"), Is.True);
            Assert.That(Visible("window"), Is.False);

            yield return Click(ScreenPointIn(Hud.Q("option-1")));
            Assert.That(Flow.IsChoice, Is.False, "選択肢をクリックで選んだ");
            Assert.That(Flow.Summer!.Flag(_game.Book.FlagIndex("met_sumi")), Is.True);
            var chosen = -1;
            foreach (var e in Flow.Summer.Log)
            {
                if (e.Kind == Game.Core.Play.LogKind.Choice) { chosen = e.Value; }
            }

            Assert.That(chosen, Is.EqualTo(1), "2 つ目を選んだ");
        }

        [UnityTest]
        public IEnumerator MouseClickOnActionRow_AndOnDisabledRow()
        {
            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "はじめからをクリック");
            yield return Click(ScreenPointIn(Hud.Q("action-row-1")));
            Assert.That(Flow.Commands, Is.EqualTo(1));
            Assert.That(Flow.ReportTitle.StartsWith("運動", StringComparison.Ordinal), Is.True);

            // 日曜まで進めて、閉まっている図書室の行をクリックしても進まない。
            var pilot = new Autopilot(_game.Book, PilotPolicy.Sumi, 3);
            for (int i = 0; i < 400 && !(Flow.Day == 7 && Flow.View == PlayView.Morning); i++) { yield return PilotStep(pilot); }
            Assert.That(Flow.Day, Is.EqualTo(7));
            var commands = Flow.Commands;
            yield return Click(ScreenPointIn(Hud.Q("action-row-" + _game.Book.ActionIndex("library"))));
            Assert.That(Flow.Commands, Is.EqualTo(commands));
            Assert.That(Visible("notice"), Is.True);
            Assert.That(Hud.Q<Label>("notice").text, Is.EqualTo("日曜日は選べない"));
            Assert.That(Hud.Q<Label>("action-row-" + _game.Book.ActionIndex("library") + "-detail").text, Is.EqualTo("日曜日は選べない"));
        }

        [UnityTest]
        public IEnumerator Detail_TogglesWithTab()
        {
            yield return Press(Key.Enter);
            Assert.That(Visible("detail"), Is.False);
            yield return Press(Key.Tab);
            Assert.That(Visible("detail"), Is.True);
            Assert.That(Hud.Q<Label>("detail-body").text.Contains("学力　10 / 100", StringComparison.Ordinal), Is.True);
            var hints = Hud.Q<Label>("detail-hints").text;
            Assert.That(hints.StartsWith("結末の目安", StringComparison.Ordinal), Is.True, hints);
            foreach (var h in _game.Book.Hints) { Assert.That(hints.Contains(h, StringComparison.Ordinal), Is.True, h); }
            yield return Press(Key.Tab);
            Assert.That(Visible("detail"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossWithDetailOpen_PauseMenuStillTakesClicks()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Tab);
            Assert.That(Visible("detail"), Is.True);
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            _game.Render();
            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            Assert.That(Visible("detail"), Is.False, "一時停止の間は詳細を出さない");
            yield return Click(ScreenPointIn(Hud.Q("pause-row-0")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "「つづける」をクリックで選べる");
            Assert.That(Flow.DetailOpen, Is.True, "詳細は開いたまま戻る");
            Assert.That(Visible("detail"), Is.True);
        }

        [UnityTest]
        public IEnumerator Detail_IsModal_ClicksAndKeysDoNotReachBehind()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Tab);
            Assert.That(Visible("detail"), Is.True);
            var hash = Flow.SummerHash;
            yield return Click(ScreenPointIn(Hud.Q("action-row-0")));
            yield return Press(Key.Enter);
            yield return Press(Key.DownArrow);
            Assert.That(Flow.Commands, Is.EqualTo(0));
            Assert.That(Flow.SummerHash, Is.EqualTo(hash));
            Assert.That(Flow.Day, Is.EqualTo(1));
            yield return Press(Key.Escape);
            Assert.That(Visible("detail"), Is.False);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "Esc は詳細を閉じるだけ");
            yield return Press(Key.Enter);
            Assert.That(Flow.Commands, Is.EqualTo(1), "閉じた後は選べる");
        }

        // ---- 通し ----

        [UnityTest]
        public IEnumerator KeysOnly_ThirtyDaysToTheEndingAndBackToTitle()
        {
            yield return Press(Key.Enter);
            var pilot = new Autopilot(_game.Book, PilotPolicy.Shiori, 5);
            for (int i = 0; i < 1500 && Flow.Screen != FlowScreen.Result; i++) { yield return PilotStep(pilot); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);
            Assert.That(_game.Book.Endings[Flow.EndingIndex].Id, Is.EqualTo("shiori"));
            Assert.That(Hud.Q<Label>("result-title").text, Is.EqualTo("― 栞のはさまった夏 ―"));
            Assert.That(File.Exists(_store.FilePath), Is.False, "ED に着いたらセーブを消す");
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.TitleItems[SummerFlow.TitleContinue].Enabled, Is.False);
        }

        // ---- セーブ ----

        [UnityTest]
        public IEnumerator AutoSave_SurvivesASceneReload_AndContinues()
        {
            yield return Press(Key.Enter);
            var pilot = new Autopilot(_game.Book, PilotPolicy.Sumi, 9);
            for (int i = 0; i < 400 && !(Flow.Day == 4 && Flow.View == PlayView.Morning); i++) { yield return PilotStep(pilot); }
            Assert.That(Flow.Day, Is.EqualTo(4));
            var hash = Flow.SummerHash;

            // 起動し直す（シーンを読み直す）。
            yield return LoadScene();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.TitleItems[SummerFlow.TitleContinue].Enabled, Is.True);
            Assert.That(Hud.Q<Label>("title-detail").text, Is.EqualTo("つづきから：4 日目の朝から"));
            yield return Choose(SummerFlow.TitleContinue);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Day, Is.EqualTo(4));
            Assert.That(Flow.SummerHash, Is.EqualTo(hash));
        }

        [UnityTest]
        public IEnumerator BrokenSave_IsExplainedOnTheTitle()
        {
            Assert.That(_store.TryWrite("kind=summer\nversion=1\nbroken", out _), Is.True);
            yield return LoadScene();
            Assert.That(Flow.TitleItems[SummerFlow.TitleContinue].Enabled, Is.False);
            Assert.That(Visible("title-detail"), Is.True);
            Assert.That(Hud.Q<Label>("title-detail").text.StartsWith("セーブを読めませんでした", StringComparison.Ordinal), Is.True);
        }

        // ---- 読めないセーブの保護（一時フォルダの実ファイルとキー・マウス入力） ----

        /// <summary>実ファイルを開いたままにする（<paramref name="share"/> が None なら読めず、Read なら読めるが置き換えられない）。</summary>
        private FileStream Lock(string name, FileShare share) => new(Path.Combine(_dir, name), FileMode.Open, FileAccess.Read, share);

        /// <summary>要素が枠（省略時は画面）の中に収まって見えている。</summary>
        private void AssertInside(string name, string? container = null)
        {
            var inner = Hud.Q(name).worldBound;
            var outer = container == null ? Hud.worldBound : Hud.Q(container).worldBound;
            Assert.That(inner.height, Is.GreaterThan(10f), name);
            Assert.That(inner.yMin, Is.GreaterThanOrEqualTo(outer.yMin), name);
            Assert.That(inner.yMax, Is.LessThanOrEqualTo(outer.yMax), name);
        }

        /// <summary>別のシードで始めた 1 日目のセーブを、実ファイルに置く。</summary>
        private string WriteOldSave()
        {
            var text = Game.Core.Save.SummerSaveCodec.Encode(_game.Book, new Game.Core.Play.Summer(_game.Book, 777).Snapshot(), 1234);
            Assert.That(_store.TryWrite(text, out _), Is.True);
            return text;
        }

        [UnityTest]
        public IEnumerator LockedSave_AsksBeforeOverwriting_AndComesBackWhenReleased()
        {
            var path = Path.Combine(_dir, "save.txt");
            var before = WriteOldSave();
            using (Lock("save.txt", FileShare.None))
            {
                yield return LoadScene();

                // 長押しは 1 回の押下。確認を開くだけで、始めない。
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
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                Assert.That(Visible("pause"), Is.True);
                Assert.That(Hud.Q<Label>("pause-title").text, Is.EqualTo("上書きしてはじめますか？"));
                AssertInside("pause-body", "pause-menu");
                AssertInside("pause-row-1", "pause-menu");
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title), "既定はやめる");

                // ロックされたままの上書きは失敗し、始めない。
                yield return Press(Key.Enter);
                yield return Press(Key.DownArrow);
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(Flow.Notice.StartsWith("セーブを上書きできなかった", StringComparison.Ordinal), Is.True, Flow.Notice);
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(File.ReadAllText(path), Is.EqualTo(before), "読めるようになったら上書きしない");

            // 見つけた直後の 0.5 秒は、続けて押した決定では再開しない
            Flow.StepTicks(SummerFlow.GuardTicks);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Summer!.Seed, Is.EqualTo(777), "つづきから");
        }

        [UnityTest]
        public IEnumerator BrokenSave_IsOverwrittenByClickingTheConfirmation()
        {
            var path = Path.Combine(_dir, "save.txt");
            const string broken = "kind=summer\nversion=1\nbroken";
            Assert.That(_store.TryWrite(broken, out _), Is.True);
            yield return LoadScene();
            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(File.ReadAllText(path), Is.EqualTo(broken));
            yield return Click(ScreenPointIn(Hud.Q("pause-row-1")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(File.ReadAllText(path), Is.Not.EqualTo(broken));
        }

        /// <summary>確認の間にロックが外れ、取り消してタイトルへ戻っても、復旧したセーブを確かめずに上書きしない。</summary>
        [UnityTest]
        public IEnumerator LockReleasedWhileAsking_ThenCancelled_StillProtectsTheSave([Values("Enter", "Esc", "マウス")] string how)
        {
            var path = Path.Combine(_dir, "save.txt");
            var before = WriteOldSave();
            using (Lock("save.txt", FileShare.None))
            {
                yield return LoadScene();
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            }

            if (how == "マウス") { yield return Click(ScreenPointIn(Hud.Q("pause-row-0"))); }
            else { yield return Press(how == "Esc" ? Key.Escape : Key.Enter); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.Notice.StartsWith("セーブを読めるようになりました", StringComparison.Ordinal), Is.True, Flow.Notice);

            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm), "「はじめから」は確かめる");
            yield return Press(Key.Escape);
            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That(Flow.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue), "遊べるセーブがあれば「つづきから」に合わせる");
            yield return Press(Key.UpArrow);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Summer!.Seed, Is.EqualTo(777), "つづきから");
        }

        /// <summary>最初に読む保存先から隔離されている。本物の保存先は、作り方だけを確かめて読まない。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesAnIsolatedStore()
        {
            Assert.That(_game.FirstStore, Is.SameAs(_store));
            if (Application.isBatchMode)
            {
                SummerGame.SetOverridesForTests(null, Seed);
                yield return LoadScene();
                Assert.That(_game.FirstStore, Is.TypeOf<MemorySaveStore>());
                Assert.That(_game.Store, Is.SameAs(_game.FirstStore));
            }

            Assert.That(SummerGame.CreateSaveStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var real = SummerGame.CreateSaveStore(isolated: false);
            Assert.That(real, Is.TypeOf<FileSaveStore>());
            Assert.That(Path.GetFullPath(((FileSaveStore)real).FilePath), Is.EqualTo(Path.GetFullPath(Path.Combine(Application.persistentDataPath, "meteor_summer_save.txt"))), "移す前と同じ場所");
        }

        /// <summary>同じフレームに届いた「Enter → ↓ → Enter」は、描く前の確認に答えない。描いた後ならすぐ答えられる。</summary>
        [UnityTest]
        public IEnumerator KeysInOneFrame_OpenTheQuestion_ButDoNotAnswerIt()
        {
            const string broken = "kind=summer\nversion=1\nbroken";
            File.WriteAllText(_store.FilePath, broken);
            yield return LoadScene();
            foreach (var key in new[] { Key.Enter, Key.DownArrow, Key.Enter })
            {
                _keyboard.Hold(key);
                _keyboard.Hold();
            }

            yield return null;
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Assert.That(Flow.MenuCursor, Is.EqualTo(SummerFlow.OverwriteCancel));
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(broken));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        /// <summary>同じフレームの Enter の 2 回押しで、開いた操作説明をすぐ閉じない。「Esc → ↓ → Enter」で、一時停止を描く前にタイトルへ戻らない。</summary>
        [UnityTest]
        public IEnumerator KeysInOneFrame_DoNotReachTheScreenTheyOpened()
        {
            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            yield return PressInOneFrame(Key.Enter, Key.Enter);
            Assert.That((Flow.Screen, Visible("howto")), Is.EqualTo((FlowScreen.HowTo, true)));
            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return PressInOneFrame(Key.Escape, Key.DownArrow, Key.Enter);
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((FlowScreen.Paused, SummerFlow.PauseResume)));
            yield return PressInOneFrame(Key.Enter, Key.Enter);
            Assert.That((Flow.Screen, Flow.View, Flow.Commands), Is.EqualTo((FlowScreen.Playing, PlayView.Morning, 0)));
        }

        private IEnumerator PressInOneFrame(params Key[] keys)
        {
            foreach (var key in keys)
            {
                _keyboard.Hold(key);
                _keyboard.Hold();
            }

            yield return null;
            yield return null;
        }

        /// <summary>
        /// タイトル・上書きの確認・一時停止（文あり・なし）の項目は、画面が替わる組どうしで重ならない。
        /// 同じ場所を続けてクリックしても、替わった後の画面の項目は選べない。
        /// </summary>
        [UnityTest]
        public IEnumerator ItemsNeverSitUnderTheClick_ThatOpenedTheirScreen()
        {
            var store = new MemorySaveStore();
            _game.Reinitialize(store, Seed);
            _game.Render();
            yield return null;
            var title = Bounds("title-row-", 4);
            yield return Press(Key.Enter);
            yield return Press(Key.Escape);
            var plain = Bounds("pause-row-", 2);
            foreach (var length in new[] { 1, 600 })
            {
                store = new MemorySaveStore { WriteFailure = new string('長', length) };
                _game.Reinitialize(store, Seed);
                yield return Press(Key.Enter);
                yield return Press(Key.Escape);
                yield return null;
                var pause = Bounds("pause-row-", 2);
                store = new MemorySaveStore { Content = "x", ReadFailure = length == 1 ? null : new string('長', length) };
                _game.Reinitialize(store, Seed);
                yield return Press(Key.Enter);
                yield return null;
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                var confirm = Bounds("pause-row-", 2);
                TestContext.WriteLine($"{length}: タイトル {string.Join(" ", title)} / 一時停止 {string.Join(" ", plain)} / 文あり {string.Join(" ", pause)} / 確認 {string.Join(" ", confirm)}");
                foreach (var t in title)
                {
                    foreach (var other in new[] { plain[SummerFlow.PauseTitle], pause[SummerFlow.PauseTitle], confirm[0], confirm[1] })
                    {
                        Assert.That(t.Overlaps(other), Is.False, $"{length}: {t} と {other}");
                    }
                }
            }
        }

        private Rect[] Bounds(string prefix, int count)
        {
            var list = new Rect[count];
            for (int i = 0; i < count; i++) { list[i] = Hud.Q(prefix + i).worldBound; }
            return list;
        }

        /// <summary>結果から戻る決定の連打で、残っているセーブを捨てて始めない（操作説明を閉じる連打も同じ経路）。</summary>
        [UnityTest]
        public IEnumerator MashingEnterOutOfHowTo_DoesNotStartOverTheSave()
        {
            var before = WriteOldSave();
            yield return LoadScene();
            Assert.That(Flow.MenuCursor, Is.EqualTo(SummerFlow.TitleContinue));
            yield return Press(Key.DownArrow);
            for (int i = 0; i < 10; i++) { yield return Press(Key.Enter); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(before));
        }

        // ---- 読めている「つづきから」のセーブ（F22） ----

        /// <summary>起動して Enter を 1 回押すと「つづきから」。既存のセーブは変わらない。</summary>
        [UnityTest]
        public IEnumerator KnownSave_FirstEnterContinuesIt()
        {
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, Flow.Summer!.Seed), Is.EqualTo((FlowScreen.Playing, 777)));
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(before));
        }

        /// <summary>「はじめから」は、押したままでも同じフレームの続きの入力でも、確認を開くだけ。描いた後に選んで初めて書き換わる。</summary>
        [UnityTest]
        public IEnumerator KnownSave_IsReplacedOnlyByAnswering_FromTheKeyboard()
        {
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.UpArrow);
            yield return PressInOneFrame(Key.Enter, Key.DownArrow, Key.Enter);
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((FlowScreen.OverwriteConfirm, SummerFlow.OverwriteCancel)));
            yield return Press(Key.Escape);
            yield return Press(Key.UpArrow);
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
            Assert.That((Flow.Screen, Flow.MenuCursor), Is.EqualTo((FlowScreen.OverwriteConfirm, SummerFlow.OverwriteCancel)));
            Assert.That(Hud.Q<Label>("pause-body").text.StartsWith("今のセーブ（1 日目の朝から）を上書きして", StringComparison.Ordinal), Is.True);
            Assert.That(Hud.Q<Label>("pause-row-1-label").text, Is.EqualTo("上書きしてはじめる"));
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(before));
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That((Flow.Screen, Flow.Day), Is.EqualTo((FlowScreen.Playing, 1)));
            Assert.That(File.ReadAllText(_store.FilePath), Is.Not.EqualTo(before));
        }

        /// <summary>「はじめから」の場所を続けてクリックしても、確認の答えにも、やめた後の「つづきから」にも当たらない。</summary>
        [UnityTest]
        public IEnumerator KnownSave_SurvivesRepeatedClicks()
        {
            var before = WriteOldSave();
            yield return LoadScene();
            var place = ScreenPointIn(Hud.Q("title-row-0"));
            for (int i = 0; i < 6; i++) { yield return Click(place); }
            Assert.That((Flow.Screen, File.ReadAllText(_store.FilePath)), Is.EqualTo((FlowScreen.OverwriteConfirm, before)));
            var cancel = ScreenPointIn(Hud.Q("pause-row-0"));
            for (int i = 0; i < 4; i++) { yield return Click(cancel); }
            Assert.That((Flow.Screen, File.ReadAllText(_store.FilePath)), Is.EqualTo((FlowScreen.Title, before)));
            yield return Click(ScreenPointIn(Hud.Q("title-row-0")));
            yield return Click(ScreenPointIn(Hud.Q("pause-row-1")));
            Assert.That((Flow.Screen, Flow.Day), Is.EqualTo((FlowScreen.Playing, 1)));
            Assert.That(File.ReadAllText(_store.FilePath), Is.Not.EqualTo(before));
        }

        /// <summary>長い理由でも、確認・一時停止・案内・タイトルの説明が枠に収まり、選択肢が見えている。</summary>
        [UnityTest]
        public IEnumerator LongReasons_FitInEveryWindow()
        {
            var store = new MemorySaveStore { Content = "x", ReadFailure = new string('長', 600) };
            _game.Reinitialize(store, Seed);
            _game.Render();
            yield return null;
            yield return null;
            AssertInside("title-detail");
            AssertInside("title-row-3");
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Visible("pause"), Is.True);
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");
            AssertInside("pause-menu");
            Assert.That(Hud.Q<Label>("pause-row-1-label").text, Is.EqualTo("もう一度読む"));

            store.ReadFailure = null;
            store.Content = null;
            store.WriteFailure = new string('長', 600);
            _game.Reinitialize(store, Seed);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Visible("notice"), Is.True);
            AssertInside("notice");
            Assert.That(Hud.Q("notice").worldBound.xMax, Is.LessThanOrEqualTo(Hud.worldBound.xMax));
            Assert.That(Hud.Q("notice").worldBound.xMin, Is.GreaterThanOrEqualTo(Hud.worldBound.xMin));
            yield return Press(Key.Escape);
            yield return null;
            Assert.That(Hud.Q<Label>("pause-body").text.Contains("一度もセーブできていません", StringComparison.Ordinal), Is.True);
            AssertInside("pause-body", "pause-menu");
            AssertInside("pause-row-1", "pause-menu");
            AssertInside("pause-menu");
        }

        /// <summary>ED の後に消せなかったセーブは「つづきから」に出さず、消せるようになったら片付ける（実ファイルのロックとキー操作）。</summary>
        [UnityTest]
        public IEnumerator FinishedSave_LockedAtTheEnd_IsNotOffered_AndIsRemovedLater()
        {
            yield return Press(Key.Enter);
            var pilot = new Autopilot(_game.Book, PilotPolicy.Shiori, 5);
            for (int i = 0; i < 1500 && Flow.View != PlayView.Ending; i++) { yield return PilotStep(pilot); }
            Assert.That(File.Exists(_store.FilePath), Is.True, "ED の途中では残す");
            using (Lock("save.txt", FileShare.Read))
            {
                for (int i = 0; i < 200 && Flow.Screen != FlowScreen.Result; i++) { yield return PilotStep(pilot); }
                Assert.That(Visible("result"), Is.True);
                Assert.That(Hud.Q<Label>("notice").text.StartsWith("セーブを消せませんでした", StringComparison.Ordinal), Is.True);
                yield return Press(Key.Enter);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(Flow.TitleItems[SummerFlow.TitleContinue].Enabled, Is.False);
                Assert.That(Hud.Q<Label>("title-detail").text.StartsWith("終わった夏休み", StringComparison.Ordinal), Is.True);
            }

            yield return Press(Key.DownArrow);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Press(Key.Escape);
            Assert.That(Directory.GetFiles(_dir), Is.Empty);
        }

        [UnityTest]
        public IEnumerator SaveStoreTellsMissingFromUnreadable()
        {
            var store = new FileSaveStore(Path.Combine(_dir, "none", "a.txt"), SummerFlow.MaxSaveFileBytes);
            Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing), "フォルダが無い");
            Directory.CreateDirectory(store.FilePath);
            Assert.That(File.Exists(store.FilePath), Is.False);
            Assert.That(store.TryRead(out _, out var failure), Is.EqualTo(SaveReadStatus.Failed), "読めないものを「無い」としない");
            Assert.That(failure, Is.Not.Empty);
            yield return null;
        }

        // ---- タイトルへ戻った表示・一時停止・終了 ----

        [UnityTest]
        public IEnumerator BackToTitle_LooksLikeAFreshStart()
        {
            yield return null;
            var bg = _game.Stage.Background.sprite.name;
            Assert.That(bg, Is.EqualTo("BG_roof"));
            Assert.That(_game.Stage.Portrait.enabled, Is.False);

            yield return Press(Key.Enter);
            yield return Choose(_game.Book.ActionIndex("club"));
            yield return Press(Key.Enter);
            Assert.That(_game.Stage.Portrait.enabled, Is.True);
            yield return Press(Key.Escape);
            Assert.That(Visible("pause"), Is.True);
            yield return Choose(SummerFlow.PauseTitle);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(_game.Stage.Background.sprite.name, Is.EqualTo(bg));
            Assert.That(_game.Stage.Portrait.enabled, Is.False);
            foreach (var name in new[] { "date", "stats", "actions", "report", "window", "choices", "detail", "pause", "result", "notice" })
            {
                Assert.That(Visible(name), Is.False, name);
            }

            Assert.That(Visible("title"), Is.True);
        }

        [UnityTest]
        public IEnumerator FocusLoss_Pauses_AndKeysAreIgnoredUntilResumed()
        {
            yield return Press(Key.Enter);
            _game.SendMessage("OnApplicationFocus", false);
            _game.Render();
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスのない間のキーは当てない");
            _game.SendMessage("OnApplicationFocus", true);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても一時停止のまま");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Commands, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator QuitFromTitle_CallsTheQuitHandlerOnce()
        {
            yield return Choose(SummerFlow.TitleQuit);
            yield return null;
            yield return null;
            Assert.That(_quits, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator LateConfirmation([Values(true, false)] bool direction, [Values(true, false)] bool restore)
        {
            var old = InputState.currentTime;
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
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
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(before));
            Assert.That(Flow.Screen, Is.EqualTo(direction ? FlowScreen.Title : FlowScreen.OverwriteConfirm));
        }
        [UnityTest]
        public IEnumerator LateConfirmationClick()
        {
            var old = InputState.currentTime;
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            var position = ScreenPointIn(Hud.Q("pause-row-1"));
            events.Left(mouse, position, true, old);
            yield return null;
            Assert.That(mouse.leftButton.isPressed, Is.True);
            Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo(before));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }
        [UnityTest]
        public IEnumerator ReviewPointer([Values("cancel", "outside", "yes", "release", "twice", "valid")] string pathKind)
        {
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            Flow.StepTicks(40);
            yield return null;
            using var events = _events = new EventDevices();
            var mouse = events.AddMouse();
            var yes = ScreenPointIn(Hud.Q("pause-row-1"));
            var cancel = ScreenPointIn(Hud.Q("pause-row-0"));
            var outside = new Vector2(2, 2);
            var accept = pathKind is "yes" or "valid";
            var start = accept ? yes : pathKind == "outside" ? outside : cancel;
            events.Left(mouse, start, true);
            if (pathKind != "valid") { events.Left(mouse, pathKind == "yes" ? outside : yes, true); }
            if (pathKind is "release" or "twice") { events.Left(mouse, yes, false); }
            if (pathKind == "twice") { events.Left(mouse, yes, true); }
            yield return null;
            Assert.That(File.ReadAllText(_store.FilePath) != before, Is.EqualTo(accept));
        }
        [UnityTest]
        public IEnumerator ReviewAfterClose()
        {
            var before = WriteOldSave();
            yield return LoadScene();
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            yield return null;
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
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

        /// <summary>
        /// 確認の間にフォーカスを失うと「やめる」へ戻り、復帰後の Enter だけでは承認しない（3E10-05）。描き直した後に選び直せば承認できる。
        /// undrawn は描き直す前に実際に届いた操作、beforeDraw は描き直す前の時刻のまま後から届いた操作。
        /// </summary>
        [UnityTest]
        public IEnumerator LosingFocusReturnsTheChoiceToNo(
            [Values("valid", "broken")] string question,
            [Values("nothing", "escape", "direction", "sameUpdate", "unprocessed", "inside", "heldDecision", "undrawn", "beforeDraw", "fresh", "yesClick", "freshClick")] string path)
        {
            var store = new MemorySaveStore { Content = question == "valid" ? WriteOldSave() : "壊れたデータ\n" };
            SummerGame.SetOverridesForTests(store, Seed);
            yield return LoadScene();
            var from = Flow.Screen;
            yield return Choose(SummerFlow.TitleNew);
            if (Flow.Screen == FlowScreen.Title) { yield return Choose(SummerFlow.TitleNew); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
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
                SummerGame.SetOverridesForTests(new MemorySaveStore { Content = "壊れたデータ\n" }, Seed);
                yield return LoadScene();
                InputSystem.settings.disableRedundantEventsMerging = original;
                yield return Choose(SummerFlow.TitleNew);
                if (Flow.Screen == FlowScreen.Title) { yield return Choose(SummerFlow.TitleNew); }
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
                yield return null;
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.True, "確認の間");
                if (away) { _game.SendMessage("OnApplicationFocus", false); }
                yield return null;

                var empty = SceneManager.CreateScene("Empty_" + Guid.NewGuid().ToString("N"));
                SceneManager.SetActiveScene(empty);
                yield return SceneManager.UnloadSceneAsync(SceneName);
                Assert.That(Object.FindAnyObjectByType<SummerGame>(), Is.Null);
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(original), "シーンの終了後");
            }
            finally
            {
                InputSystem.settings.disableRedundantEventsMerging = saved;
            }
        }
    }
}
