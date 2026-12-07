using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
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

namespace Game.Unity.Tests
{
    /// <summary>実シーンを読み込み、キー入力と操縦役で遊んで、画面が Core の窓口（PlayerView）と一致するかを確かめる。</summary>
    public sealed class YoiyamiSceneTests
    {
        private const int TickLimit = 60 * 60 * 5;

        private TestKeyboard _keyboard;
        private YoiyamiGame _game;

        [UnitySetUp]
        public IEnumerator Load()
        {
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("Yoiyami");
            yield return null;
            _game = Object.FindAnyObjectByType<YoiyamiGame>();
            _game.QuitHandler = () => { };
            yield return WaitUntil(() => _game.Hud != null);
        }

        [UnityTearDown]
        public IEnumerator Unload()
        {
            Time.timeScale = 1;
            _keyboard.Dispose();
            yield return null;
        }

        private YoiyamiStage Stage => _game.Stage;

        private PlayerView View => _game.Flow.View;

        private Label Label(string name) => _game.Hud.Root.Q<Label>(name);

        private bool Shown(string name) => _game.Hud.Root.Q(name).style.display.value == DisplayStyle.Flex;

        // バッチ実行はフレームが極端に短いので、フレーム数ではなく実時間の上限で待つ（011）。
        private static IEnumerator WaitUntil(Func<bool> condition, float seconds = 5f)
        {
            var limit = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < limit) { yield return null; }
            Assert.That(condition(), Is.True, "時間内に条件を満たさなかった");
        }

        /// <summary>タイトル → 操作説明 → 試合をキーで進める。</summary>
        private IEnumerator EnterMatch()
        {
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Briefing));
            Assert.That(Label("body").text, Does.Contain("J / K / Space"), "操作説明にキーの割り当て");
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        /// <summary>時計を止め（timeScale 0）、操縦役を付けて試合を始める。</summary>
        private IEnumerator EnterPiloted(IPilot pilot)
        {
            Time.timeScale = 0;
            yield return EnterMatch();
            _game.Flow.Pilot = pilot;
        }

        /// <summary>Tick を 1 つ進め、出来事を画面に渡して描く。</summary>
        private void Step()
        {
            _game.Flow.StepTick();
            _game.ConsumeEvents();
            _game.Render();
        }

        [UnityTest]
        public IEnumerator Stage_MatchesTheMansion_AndTitleDrawsThePreview()
        {
            yield return null;
            Assert.That(Object.FindObjectsByType<YoiyamiStage>(FindObjectsInactive.Include), Has.Length.EqualTo(1), "Stage のインスタンスは 1 つ");
            Assert.That(Stage.Mismatch(Mansion.Manor()), Is.Null);
            Assert.That(Label("headline").text, Is.EqualTo(Texts.Title));
            Assert.That(Label("prompt").text, Is.EqualTo(Texts.TitlePrompt));
            Assert.That(Shown("stats"), Is.False, "タイトルでは試合の数を出さない");
            Assert.That(Stage.LightMesh.vertexCount, Is.EqualTo(_game.Settings.LightRays + 1), "タイトルでも明かりを描く");
            Assert.That(Stage.AmbientMesh.vertexCount, Is.EqualTo(_game.Settings.AmbientRays + 1));
            Assert.That(Stage.Player.localPosition, Is.EqualTo(StageMath.World(_game.Preview.Center)));
            foreach (var enemy in Stage.Enemies) { Assert.That(enemy.gameObject.activeSelf, Is.False, "開始位置から見える敵はいない"); }
        }

        [UnityTest]
        public IEnumerator StageMismatch_DetectsMovedItemsAndChangedKinds()
        {
            yield return null;
            var manor = Mansion.Manor();
            var rows = new List<string>(Mansion.ManorRows);
            Assert.That(Stage.Mismatch(Rebuild(rows, manor.Enemies)), Is.Null, "同じ地図とは一致する");

            // 地図は最初の行が最上段。行 2（下から）の回復の品 'h' を 1 マス右へ。
            var moved = Replace(rows, 2, 2, 'h', '.');
            moved = Replace(moved, 3, 2, '.', 'h');
            Assert.That(Stage.Mismatch(Rebuild(moved, manor.Enemies)), Does.Contain("品"), "品を 1 マス動かす");

            var changed = Replace(rows, 20, 19, 'a', 'h');
            Assert.That(Stage.Mismatch(Rebuild(changed, manor.Enemies)), Does.Contain("種類"), "弾を回復の品に変える");

            var fewer = new List<EnemyPlan>(manor.Enemies);
            fewer.RemoveAt(fewer.Count - 1);
            Assert.That(Stage.Mismatch(Rebuild(rows, fewer)), Does.Contain("敵の数"), "敵を減らす");
            var kinds = new List<EnemyPlan>(manor.Enemies);
            kinds[1] = new EnemyPlan("入れ替え", EnemyKind.Stalker, kinds[1].StartFacing, new List<Waypoint>(kinds[1].Route).ToArray());
            Assert.That(Stage.Mismatch(Rebuild(rows, kinds)), Does.Contain("敵 1"), "敵の種類を変える");
        }

        [UnityTest]
        public IEnumerator Keyboard_WalkAndShoot_ChangeCoreAndHud()
        {
            yield return EnterMatch();
            yield return WaitUntil(() => View.Ticks > 2);
            var start = View.Center;

            // 右へ歩く（キーを押し続けて状態の変化を待ち、離したら止まる。013）。
            _keyboard.Hold(Key.RightArrow);
            yield return WaitUntil(() => View.Center.X > start.X + 128);
            _keyboard.Hold();
            yield return null;
            yield return null;
            var stopped = View.Center;
            var stoppedAt = View.Ticks;
            yield return WaitUntil(() => View.Ticks > stoppedAt + 10);
            Assert.That(View.Center, Is.EqualTo(stopped), "離したら止まる");
            Assert.That(Stage.Player.localPosition, Is.EqualTo(StageMath.World(View.Center)), "描いた位置は Core と同じ");

            // すぐ撃てる（構えはない）。弾倉が 1 減り、HUD も同じ数を出す。
            var magazine = View.Magazine;
            _keyboard.Hold(Key.Space);
            yield return WaitUntil(() => View.Magazine == magazine - 1);
            yield return null;
            yield return null;
            Assert.That(Label("ammo").text, Is.EqualTo($"弾 {View.Magazine} / 予備 {View.Reserve}"));
            Assert.That(View.Ledger.ShotsFired, Is.EqualTo(1), "押し続けても 1 回だけ撃つ");
            _keyboard.Hold();
            yield return null;
            Assert.That(Label("time").text, Is.EqualTo("残り " + Texts.Clock(View.RemainingTicks)));
        }

        [UnityTest]
        public IEnumerator PilotedRun_DrawsOnlyWhatTheViewKnows()
        {
            yield return EnterPiloted(new Survivor(SurvivorStyle.Fight, _game.Settings.Rules, 1));
            var shown = 0;
            var hidden = 0;
            var opened = 0;
            var picked = 0;
            var visible = new bool[Stage.Enemies.Count];
            for (var i = 0; i < TickLimit && _game.Flow.Screen == AppScreen.Playing; i++)
            {
                var itemsBefore = View.Items.Count;
                Step();
                var view = View;
                Assert.That(Stage.Player.localPosition, Is.EqualTo(StageMath.World(view.Center)));
                var now = new bool[visible.Length];
                for (var k = 0; k < view.Enemies.Count; k++)
                {
                    var e = view.Enemies[k];
                    now[e.Id] = true;
                    Assert.That(Stage.Enemies[e.Id].localPosition, Is.EqualTo(StageMath.World(e.Position)), "見えている敵は Core の位置に描く");
                }

                for (var k = 0; k < visible.Length; k++)
                {
                    Assert.That(Stage.Enemies[k].gameObject.activeSelf, Is.EqualTo(now[k]), $"Tick {view.Ticks}：敵 {k} の表示は窓口と同じ");
                    if (now[k] && !visible[k]) { shown++; }
                    if (!now[k] && visible[k]) { hidden++; }
                    visible[k] = now[k];
                }

                var known = new bool[Stage.Items.Count];
                for (var k = 0; k < view.Items.Count; k++) { known[view.Items[k].Id] = true; }
                for (var k = 0; k < known.Length; k++) { Assert.That(Stage.Items[k].gameObject.activeSelf, Is.EqualTo(known[k]), $"Tick {view.Ticks}：品 {k}"); }
                if (view.Items.Count < itemsBefore) { picked++; }

                for (var d = 0; d < Stage.Doors.Count; d++)
                {
                    var open = view.KnownDoor(d) == DoorState.Open;
                    Assert.That(Stage.DoorPanels[d].enabled, Is.EqualTo(!open), $"Tick {view.Ticks}：扉 {d}");
                }

                if ((_game.LastEvents & FlowEvents.DoorOpened) != 0) { opened++; }
                Assert.That(Stage.LightMesh.vertexCount, Is.EqualTo(_game.Settings.LightRays + 1));
                var tip = StageMath.World(view.Center) + Ray(Vision.FanAngle(view.Facing, view.Light.HalfAngle, 0, _game.Settings.LightRays), view.LightReach(0, _game.Settings.LightRays));
                Assert.That(Vector3.Distance(Stage.LightMesh.vertices[1], tip), Is.LessThan(1e-4f), "明かりの端は視界の判定と同じ距離");
                Assert.That(Label("ammo").text, Does.StartWith($"弾 {view.Magazine} / 予備 {view.Reserve}"));
                Assert.That(Label("health").text.Split('■').Length - 1, Is.EqualTo(view.Health));
            }

            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(shown, Is.GreaterThan(0), "敵が見えた");
            Assert.That(hidden, Is.GreaterThan(0), "見えていた敵が見えなくなって消えた（038：一度出してから確かめる）");
            Assert.That(opened, Is.GreaterThan(0), "扉を開けた");
            Assert.That(picked, Is.GreaterThan(0), "品を拾って消えた");
            Assert.That(Shown("overlay"), Is.True);
            Assert.That(Label("headline").text, Is.EqualTo(Texts.ResultHeadline(View.Status)));
            Assert.That(Label("body").text, Is.EqualTo(string.Join("\n", Texts.LedgerLines(View))), "結果に資源の収支");

            // 結果から R で新しい試合。同じ押下で装填しない。
            var number = _game.Flow.MatchNumber;
            _game.Flow.Pilot = null;
            yield return _keyboard.Tap(Key.R);
            Assert.That(_game.Flow.MatchNumber, Is.EqualTo(number + 1));
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Playing));
            Step();
            Assert.That(View.ReloadLeft, Is.EqualTo(0));
            Assert.That(_game.Toast, Is.Empty, "新しい試合で「弾倉は満杯」を出さない");
        }

        [UnityTest]
        public IEnumerator BackToTitle_LooksLikeStartup()
        {
            yield return null;
            var startup = Snapshot();
            yield return EnterPiloted(new Survivor(SurvivorStyle.Fight, _game.Settings.Rules, 2));
            for (var i = 0; i < 900 && _game.Flow.Screen == AppScreen.Playing; i++) { Step(); }
            Assert.That(Snapshot(), Is.Not.EqualTo(startup), "遊んだ後は表示が変わっている");
            _game.Flow.Pilot = null;
            if (_game.Flow.Screen == AppScreen.Playing) { yield return _keyboard.Tap(Key.Escape); }
            Assert.That(_game.Flow.Screen == AppScreen.Paused || _game.Flow.Screen == AppScreen.Result, Is.True, "一時停止か結果");
            yield return _keyboard.Tap(Key.T);
            Assert.That(_game.Flow.Screen, Is.EqualTo(AppScreen.Title));
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startup), "タイトルへ戻った表示は起動直後と同じ（021）");
        }

        [UnityTest]
        public IEnumerator HeardMarkersKeepSoundsOfEarlierTicksInTheFrame()
        {
            // 2 Tick 進めてから描くフレームで、音が聞こえたのが 1 Tick 目だけでも印を出す（窓口の音は最後の Tick の分だけ）。
            yield return EnterPiloted(new Survivor(SurvivorStyle.Evade, _game.Settings.Rules, 3));
            var found = false;
            for (var i = 0; i < TickLimit && _game.Flow.Screen == AppScreen.Playing && !found; i++)
            {
                var quiet = AllMarkersHidden();
                _game.Flow.StepTick();
                var heardFirst = View.Heard.Count > 0;
                _game.Flow.StepTick();
                found = quiet && heardFirst && View.Heard.Count == 0 && _game.Flow.Screen == AppScreen.Playing;
                _game.ConsumeEvents();
                _game.Render();
                if (found) { Assert.That(AllMarkersHidden(), Is.False, "1 Tick 目に聞こえた音の印"); }
            }

            Assert.That(found, Is.True, "1 Tick 目だけに音が聞こえる 2 Tick が見つからなかった");
        }

        private bool AllMarkersHidden()
        {
            foreach (var marker in Stage.Markers)
            {
                if (marker.enabled) { return false; }
            }

            return true;
        }

        [UnityTest]
        public IEnumerator Performance_TickAndRenderStayCheap()
        {
            yield return EnterPiloted(new Survivor(SurvivorStyle.Fight, _game.Settings.Rules, 1));
            var ticks = new List<double>();
            var renders = new List<double>();
            var watch = new Stopwatch();
            for (var i = 0; i < TickLimit && _game.Flow.Screen == AppScreen.Playing; i++)
            {
                watch.Restart();
                _game.Flow.StepTick();
                watch.Stop();
                ticks.Add(watch.Elapsed.TotalMilliseconds);
                _game.ConsumeEvents();
                watch.Restart();
                _game.Render();
                watch.Stop();
                renders.Add(watch.Elapsed.TotalMilliseconds);
            }

            var tick95 = Percentile(ticks, 0.95);
            var render95 = Percentile(renders, 0.95);
            Debug.Log($"[Performance] {ticks.Count} Tick：Tick p95 {tick95:F3} ms 最大 {Percentile(ticks, 1):F3} ms／描画 p95 {render95:F3} ms 最大 {Percentile(renders, 1):F3} ms");
            Assert.That(ticks.Count, Is.GreaterThan(600), "計測したのは試合の Tick");
            Assert.That(tick95, Is.LessThan(2.0));
            Assert.That(render95, Is.LessThan(4.0));
        }

        private string Snapshot()
        {
            var parts = new List<string>
            {
                Stage.Player.localPosition.ToString("F4"),
                Stage.Player.localRotation.eulerAngles.ToString("F2"),
                Label("headline").text,
                Shown("stats").ToString(),
                Shown("overlay").ToString(),
                Stage.Shot.enabled.ToString(),
            };
            // 見えていない敵は描かない（表示するときに必ず位置を置き直す）ので、見えている敵の位置だけを比べる。
            foreach (var enemy in Stage.Enemies) { parts.Add(enemy.gameObject.activeSelf ? enemy.localPosition.ToString("F4") : "-"); }
            foreach (var item in Stage.Items) { parts.Add(item.gameObject.activeSelf.ToString()); }
            foreach (var panel in Stage.DoorPanels) { parts.Add(panel.enabled + panel.sharedMaterial.name); }
            foreach (var marker in Stage.Markers) { parts.Add(marker.enabled.ToString()); }
            foreach (var v in Stage.LightMesh.vertices) { parts.Add(v.ToString("F4")); }
            return string.Join("|", parts);
        }

        private static Vector3 Ray(int angle, int length)
        {
            var radians = IntGeometry.Trig.Normalize(angle) * (Mathf.PI * 2f / IntGeometry.Trig.FullTurn);
            var l = length / 256f;
            return new Vector3(Mathf.Cos(radians) * l, 0f, Mathf.Sin(radians) * l);
        }

        private static double Percentile(List<double> values, double p)
        {
            var sorted = new List<double>(values);
            sorted.Sort();
            return sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1)];
        }

        // 地図の最初の行が最上段。row は下から数えた行。
        private static List<string> Replace(List<string> rows, int column, int row, char from, char to)
        {
            var copy = new List<string>(rows);
            var index = copy.Count - 1 - row;
            var chars = copy[index].ToCharArray();
            Assert.That(chars[column], Is.EqualTo(from), $"({column}, {row}) は '{from}'");
            chars[column] = to;
            copy[index] = new string(chars);
            return copy;
        }

        private static Mansion Rebuild(List<string> rows, IReadOnlyList<EnemyPlan> enemies)
        {
            // 本番の洋館（Mansion.Manor）と同じ部屋の目印。
            var rooms = new List<(string, Cell)>
            {
                ("書斎", new Cell(1, 20)),
                ("回廊", new Cell(14, 20)),
                ("温室", new Cell(27, 20)),
                ("食堂", new Cell(1, 1)),
                ("玄関ホール", new Cell(14, 1)),
                ("通用口", new Cell(27, 1)),
            };
            return Mansion.Parse(rows, rooms, new List<EnemyPlan>(enemies), Mansion.AmmoPerBox);
        }
    }
}
