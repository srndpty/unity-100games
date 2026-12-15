using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンを読み、仮想キーボードと実際の DSP 時計で遊ぶ。DSP の時刻・フレームの間隔は実行ごとに違うので、
    /// 判定は「良か可」、位置の照合はバッファの大きさの範囲で確かめる。曲の途中・終わりを見るテストは操縦役で時刻を直接進める。
    /// </summary>
    public sealed class RhythmPlayModeTests
    {
        private TestKeyboard _keyboard;
        private RhythmGame _game;
        private int _previousOffset;
        private int _previousTapSound;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousOffset = PlayerPrefs.GetInt(RhythmGame.OffsetKey, int.MinValue);
            PlayerPrefs.SetInt(RhythmGame.OffsetKey, 0);
            _previousTapSound = PlayerPrefs.GetInt(RhythmGame.TapSoundKey, int.MinValue);
            PlayerPrefs.SetInt(RhythmGame.TapSoundKey, 0);
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("BeatPocket", LoadSceneMode.Single);
            _game = UnityEngine.Object.FindAnyObjectByType<RhythmGame>();
            Assert.That(_game, Is.Not.Null);
            yield return WaitUntil(() => _game.IsHudReady, 5f, "HUD がつながる");
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            _keyboard?.Dispose();
            _keyboard = null;
            if (_previousOffset == int.MinValue) { PlayerPrefs.DeleteKey(RhythmGame.OffsetKey); }
            else { PlayerPrefs.SetInt(RhythmGame.OffsetKey, _previousOffset); }
            if (_previousTapSound == int.MinValue) { PlayerPrefs.DeleteKey(RhythmGame.TapSoundKey); }
            else { PlayerPrefs.SetInt(RhythmGame.TapSoundKey, _previousTapSound); }
        }

        private RhythmFlow Flow => _game.Flow;

        [UnityTest]
        public IEnumerator RealKeysPlayOnTheDspClock_PauseStopsMusic_AndTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            Assert.That(_game.Hud.OverlayTitle, Is.EqualTo(Texts.Title));
            Assert.That(_game.Hud.TopBarVisible, Is.False);

            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Select));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Intro));
            Assert.That(Flow.Chart.Kind, Is.EqualTo(GameKind.Mimic));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(_game.Audio.SongChart, Is.SameAs(Flow.Chart), "演奏を始めると、その譜面の伴奏を予約する");
            Assert.That(_game.Audio.MusicPlaying, Is.True);
            Assert.That(Flow.Latency, Is.EqualTo(DspClock.OutputLatency), "出力のバッファの遅れを足す");

            // 最初の対象が聞こえる DSP 時刻の少し前に、実際のキーで押す。
            var chart = Flow.Chart;
            var target = chart.Targets[0];
            var heard = Flow.StartDsp + Flow.Latency + (target.Sample / (double)Clock.SampleRate);
            yield return WaitForDsp(heard - 0.02);
            yield return _keyboard.Tap(Key.Space);
            yield return WaitForDsp(heard + ((RhythmFlow.HoldMs + 150) / 1000.0));
            var grade = Flow.Performance.Score.GradeOf(0);
            Assert.That(grade == Grade.Good || grade == Grade.Fair, Is.True, $"実際のキーで最初の対象を取る（{grade}）");
            Assert.That(Flow.Records.Count(r => r.Down && r.Result == InputResult.Judged), Is.EqualTo(1));
            Assert.That(Flow.Position, Is.GreaterThan(target.Sample));
            yield return null;
            Assert.That(_game.Hud.JudgementText, Is.Not.Empty, "判定の文字が出る");
            Assert.That(_game.Stage.Shown, Is.EqualTo(GameKind.Mimic));
            Assert.That(_game.Stage.LitLamp, Is.InRange(-1, RhythmStageView.Lamps - 1));

            // 鳴っている伴奏の位置と、Flow の位置（補正前）が出力のバッファの範囲で合う。
            yield return AssertMusicFollowsFlow();

            yield return VerifyPause();
            yield return WaitSeconds(0.3f);
            yield return AssertMusicFollowsFlow();

            yield return _keyboard.Tap(Key.Escape);
            yield return _keyboard.Tap(Key.T);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(_game.Audio.MusicPlaying, Is.False, "一覧へ戻ると伴奏を止める");
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return null;
            Assert.That(Snapshot(), Is.EqualTo(startup), "遊んだ後のタイトルの描画が起動直後と同じ");
        }

        [UnityTest]
        public IEnumerator FocusLossPauses_AndOnlyAManualResumeContinues()
        {
            yield return StartGameWithKeys(0);
            yield return WaitUntil(() => Flow.Position > 0, 5f, "曲が始まる");
            _keyboard.Hold(Key.Space);
            yield return null;
            _game.SendMessage("OnApplicationFocus", false);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(_game.Audio.MusicPlaying, Is.False, "フォーカスを失うと伴奏を止める");
            var position = Flow.Position;
            _keyboard.Hold();
            _game.SendMessage("OnApplicationFocus", true);
            yield return WaitSeconds(0.3f);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても自動では再開しない");
            Assert.That(Flow.Position, Is.EqualTo(position), "止まっている間は位置が進まない");
            Assert.That(_game.Hud.OverlayTitle, Is.Not.Empty);

            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            yield return WaitUntil(() => Flow.Position > position, 2f, "再開すると続きから進む");
            Assert.That(Flow.Position - position, Is.LessThan(Clock.SampleRate), "止めていた時間のぶんは飛ばない");
            Assert.That(_game.Audio.MusicPlaying, Is.True);
        }

        [UnityTest]
        public IEnumerator HoldingSpaceKeepsTheFrogChargingUntilRelease()
        {
            yield return StartGameWithKeys(1);
            Assert.That(Flow.Chart.Kind, Is.EqualTo(GameKind.Hold));
            yield return WaitUntil(() => Flow.Position > 0, 5f, "曲が始まる");
            var view = _game.Stage.Views.Single(v => v.Kind == GameKind.Hold);
            var fill = view.transform.Find("GaugeFill").GetComponent<SpriteRenderer>();
            var frog = view.transform.Find("Frog");
            var standing = frog.localScale.y;
            Assert.That(fill.color, Is.EqualTo(RhythmPalette.Dim));

            _keyboard.Hold(Key.Space);
            yield return WaitUntil(() => fill.color == RhythmPalette.Accent(GameKind.Hold), 2f, "押すとゲージが溜まり始める");
            Assert.That(frog.localScale.y, Is.LessThan(standing), "押している間はカエルが縮む");
            var filled = fill.transform.localScale.x;
            yield return WaitSeconds(0.3f);
            Assert.That(fill.color, Is.EqualTo(RhythmPalette.Accent(GameKind.Hold)), "押している間は溜め続ける");
            Assert.That(fill.transform.localScale.x, Is.GreaterThan(filled));

            _keyboard.Hold();
            yield return WaitUntil(() => fill.color == RhythmPalette.Dim, 2f, "離すと溜めが終わる");
            Assert.That(frog.localScale.y, Is.EqualTo(standing).Within(1e-4f));
        }

        [UnityTest]
        public IEnumerator EachGameShowsOnlyItsStage_AndReturningToAGameDrawsItTheSame()
        {
            _game.ExternalDriver = true;
            var now = AudioSettings.dspTime + 1;
            var first = new List<string>();
            for (var game = 0; game < Flow.GameCount; game++)
            {
                var run = Pilot.Begin(Flow, game, PilotStyle.Exact(), now);
                run.AdvanceToSong(6.0);
                now = run.Now;
                _game.Draw();
                var kind = Flow.Chart.Kind;
                Assert.That(_game.Stage.Shown, Is.EqualTo(kind));
                foreach (var view in _game.Stage.Views)
                {
                    Assert.That(view.gameObject.activeSelf, Is.EqualTo(view.Kind == kind), $"{kind} を遊んでいる間の {view.Kind} の描画");
                }

                Assert.That(_game.Hud.HeadingText, Is.EqualTo(Flow.Chart.Title));
                Assert.That(_game.Stage.LitLamp, Is.InRange(0, RhythmStageView.Lamps - 1), "6 秒の位置では拍のランプが光っている");
                if (game == 0) { first = ViewState(kind); }
                yield return null;
            }

            // 5 種を遊んだ後にまねっこを同じ時刻まで遊ぶと、最初と同じ絵になる（他のゲームの状態が残らない）。
            var again = Pilot.Begin(Flow, 0, PilotStyle.Exact(), now);
            again.AdvanceToSong(6.0);
            _game.Draw();
            Assert.That(ViewState(GameKind.Mimic), Is.EqualTo(first));
        }

        [UnityTest]
        public IEnumerator MimicAnnouncesChangesOneBarAhead_AndShowsTwoRowsForTwoBarPhrases()
        {
            _game.ExternalDriver = true;
            var run = Pilot.Begin(Flow, 0, PilotStyle.Exact(), AudioSettings.dspTime + 1);
            var chart = Flow.Chart;
            Assert.That(chart.Kind, Is.EqualTo(GameKind.Mimic));
            var view = _game.Stage.Views.Single(v => v.Kind == GameKind.Mimic);

            // 小節の真ん中（と小節の頭の直後）まで進めて描く。
            void At(int bar, double part)
            {
                var from = chart.SampleAt((long)bar * Clock.StepsPerBar);
                var to = chart.SampleAt((long)(bar + 1) * Clock.StepsPerBar);
                run.AdvanceToSong((from + ((to - from) * part)) / Clock.SampleRate);
                _game.Draw();
                Assert.That(chart.BarAt(Flow.Position), Is.EqualTo(bar), $"{bar} 小節目に居る");
            }

            int Shown(string prefix) => view.GetComponentsInChildren<SpriteRenderer>(true).Count(r => r.name.StartsWith(prefix, StringComparison.Ordinal) && r.enabled);
            Color DotColor(string name) => view.GetComponentsInChildren<SpriteRenderer>(true).Single(r => r.name == name).color;

            At(7, 0.5);
            Assert.That(_game.Hud.NoteText, Is.Null, "7 小節目は案内なし");
            Assert.That(Shown("TeacherDot"), Is.EqualTo(MimicView.Dots), "1 小節の手本は 1 段");
            Assert.That(Shown("PlayerDot"), Is.EqualTo(MimicView.Dots));

            At(8, 0.02);
            Assert.That(_game.Hud.NoteText, Is.EqualTo(chart.NoteAt(8)), "2 小節の手本の直前の小節で案内する");
            Assert.That(_game.Hud.NoteText, Does.Contain("2 小節"));
            At(8, 0.95);
            Assert.That(_game.Hud.NoteText, Is.EqualTo(chart.NoteAt(8)));

            At(10, 0.6);
            Assert.That(_game.Hud.NoteText, Is.Null, "手本が始まったら消える");
            Assert.That(Shown("TeacherDot"), Is.EqualTo(MimicView.Dots * 2), "2 小節の手本は 2 段");
            Assert.That(Shown("PlayerDot"), Is.EqualTo(MimicView.Dots * 2));
            var accent = RhythmPalette.Accent(GameKind.Mimic);
            foreach (var cue in chart.Cues.Where(c => c.Step / Clock.StepsPerBar is 9 or 10))
            {
                var row = (int)(cue.Step / Clock.StepsPerBar) - 9;
                Assert.That(DotColor(MimicView.TeacherDot(MimicView.Dot(row, cue.Step))), Is.EqualTo(cue.Sample <= Flow.Position ? accent : RhythmPalette.Dim), $"{row + 1} 段目の {cue.Step % 16} の合図");
            }

            At(12, 0.5);
            Assert.That(_game.Hud.NoteText, Is.EqualTo(chart.NoteAt(12)), "テンポアップの直前の小節で案内する");
            Assert.That(_game.Hud.NoteText, Does.Contain("テンポアップ"));
            Assert.That(Shown("TeacherDot"), Is.EqualTo(MimicView.Dots * 2), "真似ている間も 2 段");
            foreach (var target in chart.Targets.Where(t => t.Step / Clock.StepsPerBar == 11))
            {
                Assert.That(DotColor(MimicView.PlayerDot(MimicView.Dot(0, target.Step))), Is.EqualTo(RhythmPalette.Of(Grade.Good)), $"1 段目（11 小節目）の {target.Step % 16} の判定");
                Assert.That(chart.Cues.Any(c => c.Step == target.Step - (2 * Clock.StepsPerBar)), Is.True, "2 小節前の手本と同じ位置");
            }

            At(13, 0.5);
            Assert.That(_game.Hud.NoteText, Is.Null);
            Assert.That(Shown("TeacherDot"), Is.EqualTo(MimicView.Dots), "1 小節に戻る");

            // 一時停止の間は案内を出さない。
            At(16, 0.5);
            Assert.That(_game.Hud.NoteText, Is.EqualTo(chart.NoteAt(16)));
            var now = run.Now;
            Pilot.Tap(Flow, FlowKey.Back, ref now);
            _game.Draw();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(_game.Hud.NoteText, Is.Null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ApplyingTheMeasuredOffsetIsSaved_AndShownOnTheTitle()
        {
            // 曲を最後まで遊ぶのは操縦役（60 ms 遅れて押す人）で時刻を進め、結果の画面からは実際のキーで操作する。
            _game.ExternalDriver = true;
            var run = Pilot.Begin(Flow, 0, PilotStyle.Exact(Playability.CalibrationLateMs), AudioSettings.dspTime + 1);
            run.Finish();
            _game.Draw();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Flow.CanApply, Is.True);
            Assert.That(_game.Hud.Menu.Items.Any(i => i.StartsWith(Texts.ApplyOffset, StringComparison.Ordinal) && i.Contains(Texts.Offset(Playability.CalibrationLateMs), StringComparison.Ordinal)), Is.True, string.Join(" / ", _game.Hud.Menu.Items));
            Assert.That(Flow.Suggestion, Is.EqualTo(Playability.CalibrationLateMs));

            _game.ExternalDriver = false;
            yield return _keyboard.Tap(Key.C);
            Assert.That(Flow.Offset, Is.EqualTo(Playability.CalibrationLateMs));
            yield return null;
            Assert.That(PlayerPrefs.GetInt(RhythmGame.OffsetKey), Is.EqualTo(Playability.CalibrationLateMs), "補正値を保存する");
            Assert.That(Flow.CanApply, Is.False, "1 回の結果で 2 回は反映しない");

            yield return _keyboard.Tap(Key.T);
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return null;
            var shown = Texts.Offset(Playability.CalibrationLateMs);
            Assert.That(_game.Hud.Menu.Items.Concat(new[] { _game.Hud.OffsetText, _game.Hud.OverlayBody, _game.Hud.OverlaySubtitle })
                .Any(t => t.Contains(shown, StringComparison.Ordinal)), Is.True, "タイトルに補正値が出る");

            yield return _keyboard.Tap(Key.RightArrow);
            Assert.That(Flow.Offset, Is.EqualTo(Playability.CalibrationLateMs + Calibration.StepMs));
            yield return null;
            Assert.That(PlayerPrefs.GetInt(RhythmGame.OffsetKey), Is.EqualTo(Playability.CalibrationLateMs + Calibration.StepMs));
        }

        [UnityTest]
        public IEnumerator MeasuringWithRealKeysSetsAndSavesTheOffset()
        {
            yield return _keyboard.Tap(Key.DownArrow);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Measure));
            Assert.That(_game.Audio.SongChart, Is.SameAs(Flow.MeasureChart), "測定のクリックを鳴らす");
            Assert.That(_game.Audio.MusicPlaying, Is.True);

            // 実際のキーで、聞こえる時刻ちょうど（の直前のフレーム）にクリックごとに押す。
            var targets = Flow.MeasureChart.Targets;
            var lamps = new HashSet<int>();
            foreach (var target in targets)
            {
                var heard = Flow.StartDsp + Flow.Latency + (target.Sample / (double)Clock.SampleRate);
                yield return WaitForDsp(heard - 0.01);
                yield return _keyboard.Tap(Key.Space);
                Assert.That(_game.Stage.Shown, Is.Null, "測定中はミニゲームの絵を出さない");
                lamps.Add(_game.Stage.LitLamp);
            }

            Assert.That(Flow.TapCount, Is.EqualTo(targets.Count));
            Assert.That(lamps.Count, Is.GreaterThan(1), "拍のランプが進む");
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Measured, 5f, "測定の結果");
            var m = Flow.Measurement.Value;
            Assert.That(m.Matched, Is.EqualTo(targets.Count));
            Assert.That(m.Offset, Is.Not.Null);
            Assert.That(Math.Abs(m.Offset.Value), Is.LessThanOrEqualTo(60), "ちょうどで押せば補正は小さい（フレームの間隔の分だけずれる）");
            Assert.That(Flow.Offset, Is.EqualTo(m.Offset.Value));
            yield return null;
            Assert.That(PlayerPrefs.GetInt(RhythmGame.OffsetKey), Is.EqualTo(Flow.Offset), "測った補正を保存する");
            Assert.That(_game.Hud.OverlayTitle, Does.Contain(Texts.Offset(Flow.Offset)));
            Assert.That(_game.Hud.Menu.Items, Is.EqualTo(new[] { Texts.MeasureAgain, Texts.ToTitle }));

            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [UnityTest]
        public IEnumerator DigitKeysEnterTheOffset_AndItIsSaved()
        {
            yield return _keyboard.Tap(Key.DownArrow);
            yield return _keyboard.Tap(Key.DownArrow);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OffsetEntry));
            yield return _keyboard.Tap(Key.Digit4);
            yield return _keyboard.Tap(Key.Numpad7);
            Assert.That(Flow.EntryText, Is.EqualTo("47"), "上の段とテンキーの数字");
            Assert.That(_game.Hud.OverlayTitle, Does.StartWith("47"));
            yield return _keyboard.Tap(Key.Backspace);
            yield return _keyboard.Tap(Key.Minus);
            Assert.That(Flow.EntryText, Is.EqualTo("-4"));
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Flow.Offset, Is.EqualTo(-4));
            yield return null;
            Assert.That(PlayerPrefs.GetInt(RhythmGame.OffsetKey), Is.EqualTo(-4));
            Assert.That(_game.Hud.OverlayBody, Does.Contain(Texts.Offset(-4)));

            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Digit9);
            yield return _keyboard.Tap(Key.Digit9);
            yield return _keyboard.Tap(Key.Digit9);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.OffsetEntry), "範囲外は決定しない");
            Assert.That(_game.Hud.OverlayBody, Is.EqualTo(Texts.EntryRange));
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Offset, Is.EqualTo(-4));
        }

        [UnityTest]
        public IEnumerator OnChartTapSoundIsSaved_AndWrittenIntoTheSong()
        {
            Assert.That(Flow.TapSound, Is.EqualTo(TapSound.OnPress));
            Assert.That(_game.Hud.Menu.Items[RhythmFlow.TitleTapSound], Is.EqualTo(Texts.TapSoundItem(TapSound.OnPress)));
            for (var i = 0; i < RhythmFlow.TitleTapSound; i++) { yield return _keyboard.Tap(Key.DownArrow); }
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.TapSound, Is.EqualTo(TapSound.OnChart));
            yield return null;
            Assert.That(PlayerPrefs.GetInt(RhythmGame.TapSoundKey), Is.EqualTo((int)TapSound.OnChart), "打鍵音の鳴らし方を保存する");
            Assert.That(_game.Hud.Menu.Items[RhythmFlow.TitleTapSound], Is.EqualTo(Texts.TapSoundItem(TapSound.OnChart)));

            // 演奏を始めると、打鍵音を書き込んだ曲を予約する。
            for (var i = 0; i < RhythmFlow.TitleTapSound; i++) { yield return _keyboard.Tap(Key.UpArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(_game.Audio.SongChart, Is.SameAs(Flow.Chart));
            Assert.That(_game.Audio.SongHits, Is.True);

            // ずれ測定はクリックだけ（打鍵音を書き込まない）。
            yield return _keyboard.Tap(Key.Escape);
            yield return _keyboard.Tap(Key.T);
            yield return _keyboard.Tap(Key.Escape);
            yield return _keyboard.Tap(Key.DownArrow);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Measure));
            Assert.That(_game.Audio.SongChart, Is.SameAs(Flow.MeasureChart));
            Assert.That(_game.Audio.SongHits, Is.False);
        }

        [UnityTest]
        public IEnumerator AudioConfigurationChangeAbortsThePlay_AndTheGameCanBePlayedAgain()
        {
            yield return StartGameWithKeys(0);
            yield return WaitSeconds(0.3f);
            AudioSettings.Reset(AudioSettings.GetConfiguration());
            yield return WaitUntil(() => Flow.Screen == FlowScreen.Select, 3f, "音声の構成が変わったら一覧へ戻る");
            Assert.That(_game.Audio.MusicPlaying, Is.False, "伴奏を止める");
            Assert.That(Flow.Performance, Is.Null);
            Assert.That(Flow.Latency, Is.EqualTo(DspClock.OutputLatency), "出力の遅れを測り直す");

            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(_game.Audio.MusicPlaying, Is.True);
            yield return WaitForDsp(Flow.StartDsp + Flow.Latency + 0.3);
            yield return null;
            Assert.That(Flow.Played, Is.GreaterThan(0), "新しい時計で曲が進む");
            yield return AssertMusicFollowsFlow();
        }

        private IEnumerator StartGameWithKeys(int game)
        {
            yield return _keyboard.Tap(Key.Enter);
            for (var i = 0; i < game; i++) { yield return _keyboard.Tap(Key.DownArrow); }
            yield return _keyboard.Tap(Key.Enter);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(Flow.GameIndex, Is.EqualTo(game));
        }

        private IEnumerator VerifyPause()
        {
            var start = Flow.StartDsp;
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(_game.Audio.MusicPlaying, Is.False, "一時停止で伴奏を止める");
            var position = Flow.Position;
            var played = Flow.Played;
            var dsp = AudioSettings.dspTime;
            yield return WaitSeconds(0.3f);
            Assert.That(Flow.Position, Is.EqualTo(position), "一時停止の間は位置が進まない");
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(Flow.StartDsp - start, Is.GreaterThan((AudioSettings.dspTime - dsp) * 0.5), "止めていた時間のぶん開始をずらす");
            Assert.That(_game.Audio.MusicPlaying, Is.True, "再開で伴奏を予約し直す");

            // 伴奏は止めた時の再生位置から鳴らし直し、予約の余裕の分を飛ばさない。聞こえるまで表示は止めた位置のまま。
            Assert.That(Flow.MusicResumeSample, Is.EqualTo(played));
            Assert.That(_game.Audio.LastResume, Is.EqualTo((Flow.MusicResumeDsp, (int)played)));
            Assert.That(Flow.MusicResumeDsp, Is.GreaterThan(AudioSettings.dspTime), "再開の音はこれから鳴る");
            if (AudioSettings.dspTime < Flow.MusicResumeDsp) { Assert.That(Flow.Position, Is.EqualTo(position), "曲が鳴り直す前は止めた位置"); }
        }

        private IEnumerator AssertMusicFollowsFlow()
        {
            var music = _game.Audio.GetComponents<AudioSource>().Single(s => s.clip != null && s.clip.name == Flow.Chart.Title);
            yield return WaitUntil(() => music.timeSamples > 0, 2f, "伴奏が鳴っている");
            AudioSettings.GetDSPBufferSize(out var length, out var count);
            var tolerance = (length * (count + 2) * (double)Clock.SampleRate / AudioSettings.outputSampleRate) + (0.05 * Clock.SampleRate);
            var heard = music.timeSamples - (Flow.Latency * Clock.SampleRate);
            Assert.That(heard, Is.EqualTo((double)Flow.Played).Within(tolerance), "伴奏の位置と Flow の位置（補正前）");
        }

        /// <summary>今の描画の要約（HUD の文・選んでいる項目・ステージの絵）。</summary>
        private List<string> Snapshot()
        {
            var hud = _game.Hud;
            var lines = new List<string>
            {
                hud.TopBarVisible.ToString(), hud.OverlayVisible.ToString(), hud.OverlayTitle, hud.OverlaySubtitle, hud.OverlayBody,
                hud.Menu.Selected.ToString(CultureInfo.InvariantCulture), string.Join("|", hud.Menu.Items),
                _game.Stage.Shown.ToString(), _game.Stage.LitLamp.ToString(CultureInfo.InvariantCulture),
            };
            if (hud.TopBarVisible) { lines.AddRange(new[] { hud.HeadingText, hud.ScoreText, hud.JudgementText, hud.OffsetText }); }
            foreach (var view in _game.Stage.Views) { lines.Add(view.Kind + ":" + view.gameObject.activeSelf); }
            lines.AddRange(ViewState(_game.Stage.Shown ?? GameKind.Mimic));
            return lines;
        }

        private List<string> ViewState(GameKind kind)
        {
            var view = _game.Stage.Views.Single(v => v.Kind == kind);
            var lines = new List<string>();
            foreach (var renderer in view.GetComponentsInChildren<SpriteRenderer>(true))
            {
                var t = renderer.transform;
                lines.Add(FormattableString.Invariant(
                    $"{t.name} {renderer.enabled} {t.localPosition:F4} {t.localScale:F4} {t.localEulerAngles.z:F2} {renderer.color}"));
            }

            return lines;
        }

        private static IEnumerator WaitForDsp(double target)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 10;
            while (AudioSettings.dspTime < target)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "DSP 時計が進んでいません。");
                yield return null;
            }
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds, string what)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition())
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), what + " まで待てませんでした。");
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(float seconds)
        {
            var until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) { yield return null; }
        }
    }
}
