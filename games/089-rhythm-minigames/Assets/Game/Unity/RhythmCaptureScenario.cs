#nullable enable
using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 撮影台本。DSP 時計を使わず、操縦役（<see cref="Pilot"/>）の時刻で Flow を進めて、曲の決まった位置で撮る（同じビルドなら同じ画像）。
    /// 各場面の条件（判定が出た・溜めている・球が飛んでいる・休止の中・補正を反映した）を確かめてから撮り、成り立たなければ失敗にする。
    /// </summary>
    public sealed class RhythmCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        private const int Jitter = 25;
        private const int Seed = 89;

        private double _now;
        private PilotRun? _run;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<RhythmGame>();
            if (game == null || game.Flow == null) { throw new InvalidOperationException("RhythmGame がシーンにありません。"); }
            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriver = true;
            var flow = game.Flow;
            capture.Record("games", flow.GameCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("pilot", $"±{Jitter} ms のぶれ（シード {Seed}）");

            Draw(game);
            await capture.ShootAsync("01-title", "タイトル");

            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Expect(flow.Screen == FlowScreen.Select && flow.Cursor == 2, "一覧で 3 つ目を選ぶ");
            await capture.ShootAsync("02-select", "ゲームの一覧（後ろは選んでいるゲームの絵）");
            Tap(game, FlowKey.Up);
            Tap(game, FlowKey.Up);
            Tap(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.Intro && flow.Chart.Kind == GameKind.Mimic, "まねっこの説明");
            await capture.ShootAsync("03-intro", "操作の説明");

            // まねっこ：2 回目の手本の小節で、自分の鳥が真似て跳ねた直後。
            Begin(game, GameKind.Mimic);
            var mimic = flow.Chart;
            var target = mimic.Targets[6];
            Song(Seconds(target.Sample) + 0.06);
            Expect(flow.Performance!.Score.GradeOf(6) != Grade.None, "まねっこの 7 つ目が判定済み");
            Draw(game);
            await capture.ShootAsync("04-mimic", Note(flow));

            // まねっこ：2 小節の手本の直前の案内と、2 段の点でテンポアップを案内している小節（17・18 はここで撮る）。
            SongBar(mimic, 8, 0.5);
            Draw(game);
            Expect(game.Hud!.NoteText == mimic.NoteAt(8) && mimic.NoteAt(8) != null, "8 小節目の案内");
            await capture.ShootAsync("17-mimic-note", "まねっこ：2 小節の手本の前の小節の案内");
            SongBar(mimic, 12, 0.6);
            Draw(game);
            Expect(game.Hud.NoteText == mimic.NoteAt(12) && mimic.NoteAt(12) != null, "12 小節目の案内");
            Expect(mimic.Phrases[mimic.PhraseAt(12)].Bars == 2, "12 小節目は 2 小節の手本を真似ている");
            await capture.ShootAsync("18-mimic-two-bars", "まねっこ：2 小節の手本を 2 段で出し、次のテンポアップを案内");
            _run!.Finish();
            _now = _run.Now;
            Draw(game);
            capture.Record("mimicPercent", flow.Performance.Score.Percent.ToString(CultureInfo.InvariantCulture));
            capture.Record("mimicTapOffset", Sync(flow.Stats!));
            capture.Record("mimicDispatchLag", FormattableString.Invariant($"最大 {Texts.Ms(flow.Stats!.MaxLag)}・p95 {Texts.Ms(flow.Stats.P95Lag)}（{flow.Stats.LagCount} 件）"));
            await capture.ShootAsync("05-result", "まねっこの結果（打鍵のずれ・配信の遅れ）");

            // ためて はなす：押して溜めている途中。
            Begin(game, GameKind.Hold);
            var press = flow.Chart.Targets[2];
            Song(Seconds(press.Sample) + 0.35);
            Expect(flow.Records.Count > 0 && flow.Records[flow.Records.Count - 1].Down, "溜めている（最後の入力が押下）");
            Draw(game);
            await capture.ShootAsync("06-hold", Note(flow));

            // みぎ ひだり：球が手元へ飛んでいる途中。
            Begin(game, GameKind.Side);
            var side = flow.Chart.Targets[40];
            Song(Seconds(side.Sample) - 0.12);
            Draw(game);
            Expect(game.Stage!.Shown == GameKind.Side, "みぎ ひだりを描いている");
            await capture.ShootAsync("07-side", Note(flow));

            // ポーズ：先生が向きを見せた直後に、自分も前の小節の向きを返している。
            Begin(game, GameKind.Pose);
            var pose = flow.Chart.Targets[12];
            Song(Seconds(pose.Sample) + 0.08);
            Expect(flow.Performance!.Score.GradeOf(12) != Grade.None, "ポーズの 13 個目が判定済み");
            Draw(game);
            await capture.ShootAsync("08-pose", Note(flow));

            // うらはく：休止の小節（クリックが止まっても裏拍を打ち続ける）。
            Begin(game, GameKind.Offbeat);
            var chart = flow.Chart;
            var rest = Seconds(chart.SampleAt((12 * Clock.StepsPerBar) + 6)) + 0.05;
            Song(rest);
            Draw(game);
            Expect(game.Stage!.LitLamp == -1 && chart.IsRest(12), "休止の小節でランプが消えている");
            await capture.ShootAsync("09-offbeat-rest", Note(flow));

            // 一時停止。
            Pilot.Tap(flow, FlowKey.Back, ref _now);
            Expect(flow.Screen == FlowScreen.Paused, "一時停止");
            Draw(game);
            await capture.ShootAsync("10-paused", "一時停止");
            Tap(game, FlowKey.List);
            Expect(flow.Screen == FlowScreen.Select, "一時停止から一覧へ");

            // 補正：60 ms 遅れて押した結果から、測ったずれを補正に反映する。
            var late = Pilot.Begin(flow, Index(flow, GameKind.Hold), PilotStyle.Exact(60), _now);
            late.Finish();
            _now = late.Now;
            Expect(flow.CanApply && flow.Suggestion == 60, "遅れて押した結果から +60 ms を提案");
            capture.Record("lateTapOffset", Sync(flow.Stats!));
            Pilot.Tap(flow, FlowKey.Down, ref _now);
            Draw(game);
            await capture.ShootAsync("11-calibrate", "60 ms 遅れて押した結果（ずれを補正に反映を選ぶ）");
            Tap(game, FlowKey.Confirm);
            Expect(flow.Offset == 60 && !flow.CanApply, "補正が +60 ms になる");
            capture.Record("calibratedOffsetMs", flow.Offset.ToString(CultureInfo.InvariantCulture));
            await capture.ShootAsync("12-calibrated", "補正を反映した後の結果");

            // ずれ測定：40 ms 遅れて（±25 ms のぶれで）押すと、補正が +40 ms 前後になる。
            var measure = Pilot.BeginMeasure(flow, PilotStyle.Human(Jitter, Seed, 40), _now);
            _now = measure.Now;
            var tenth = flow.MeasureChart.Targets[9];
            measure.AdvanceToSong(Seconds(tenth.Sample) + 0.1);
            _now = measure.Now;
            Expect(flow.Screen == FlowScreen.Measure && flow.TapCount == 10, "ずれ測定で 10 回押した");
            Draw(game);
            Expect(game.Stage!.Shown == null, "ずれ測定はミニゲームの絵を出さない");
            await capture.ShootAsync("13-measure", string.Format(CultureInfo.InvariantCulture, "ずれ測定　位置 {0} サンプル", flow.Position));
            measure.Finish();
            _now = measure.Now;
            Draw(game);
            var m = flow.Measurement;
            Expect(m is { Offset: { } found } && found is >= 30 and <= 50 && m.Value.Matched == m.Value.Clicks, "40 ms 遅れて押した測定から補正 +30〜50 ms");
            capture.Record("measuredOffsetMs", flow.Offset.ToString(CultureInfo.InvariantCulture));
            capture.Record("measuredMedian", Texts.Ms(m!.Value.Median));
            await capture.ShootAsync("14-measured", "ずれ測定の結果");

            // 補正値の数値入力：47 と打つ。
            Tap(game, FlowKey.Back);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Digit4);
            Tap(game, FlowKey.Digit7);
            Expect(flow.Screen == FlowScreen.OffsetEntry && flow.EntryText == "47", "数値入力に 47");
            await capture.ShootAsync("15-entry", "補正値の数値入力");
            Tap(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.Title && flow.Offset == 47, "補正が +47 ms になる");
            await capture.ShootAsync("16-title-entered", "入力した補正のタイトル");
        }

        private void Begin(RhythmGame game, GameKind kind)
        {
            var flow = game.Flow!;
            _run = Pilot.Begin(flow, Index(flow, kind), PilotStyle.Human(Jitter, Seed), _now);
            _now = _run.Now;
            flow.TakeEvents();
        }

        /// <summary>演奏を曲の <paramref name="seconds"/> 秒まで進める。</summary>
        private void Song(double seconds)
        {
            _run!.AdvanceToSong(seconds);
            _now = _run.Now;
        }

        /// <summary>演奏を <paramref name="bar"/> 小節目の割合 <paramref name="part"/> の位置まで進める。</summary>
        private void SongBar(Chart chart, int bar, double part)
        {
            var from = chart.SampleAt((long)bar * Clock.StepsPerBar);
            var to = chart.SampleAt((long)(bar + 1) * Clock.StepsPerBar);
            Song(Seconds(from + (long)((to - from) * part)));
        }

        private static int Index(RhythmFlow flow, GameKind kind)
        {
            for (var i = 0; i < flow.GameCount; i++)
            {
                if (flow.Book.Charts[i].Kind == kind) { return i; }
            }

            throw new InvalidOperationException(kind + " の譜面がありません。");
        }

        private void Tap(RhythmGame game, FlowKey key)
        {
            Pilot.Tap(game.Flow!, key, ref _now);
            Draw(game);
        }

        private void Draw(RhythmGame game)
        {
            game.Flow!.TakeEvents();
            game.Draw();
        }

        private static double Seconds(long sample) => sample / (double)Clock.SampleRate;

        private static string Note(RhythmFlow flow) =>
            string.Format(CultureInfo.InvariantCulture, "{0}　位置 {1} サンプル", flow.Chart.Title, flow.Position);

        private static void Expect(bool condition, string what)
        {
            if (!condition) { throw new InvalidOperationException("撮影の場面になりませんでした: " + what); }
        }

        // 打鍵のずれの要約（manifest 用）。
        private static string Sync(SyncStats stats) => FormattableString.Invariant(
            $"{stats.Count} 件 平均 {Texts.Ms(stats.Mean)} 中央値 {Texts.Ms(stats.Median)} 標準偏差 {Texts.Ms(stats.Deviation)} はやい {stats.Fast} おそい {stats.Slow}");
    }
}
