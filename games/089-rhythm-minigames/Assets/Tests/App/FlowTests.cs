using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static readonly GameKind[] _kinds = { GameKind.Mimic, GameKind.Hold, GameKind.Side, GameKind.Pose, GameKind.Offbeat };
        private static readonly bool[] _pressOnly = { true };
        private static readonly bool[] _pressThenRelease = { true, false };
        private static readonly double[] _escOnce = { 2.9 };
        private static readonly double[] _escExact = { 2.5, 2.9 };
        private static readonly double[] _escFine = { 2.1, 2.2, 2.4, 2.51, 2.7, 2.9 };
        private static ChartBook? _book;

        private static readonly int[] _announcedMimicBars = { 8, 12, 16, 20 };

        private static ChartBook Book => _book ??= ChartBook.Parse(Data("Charts.txt")).Require();

        public static string Data(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        private static RhythmFlow NewFlow(int offset = 0) => new(Book, new RhythmRules(), new FlowSettings(), offset);

        private static int IndexOf(GameKind kind) => Book.Charts.Select(c => c.Kind).ToList().IndexOf(kind);

        [Test]
        public void 製品の譜面は全てのテンポの変わり目と手本の長さの変わり目を案内する()
        {
            var book = Book;
            foreach (var chart in book.Charts)
            {
                foreach (var change in chart.Tempo.Changes.Where(c => c.Bar > 0))
                {
                    Assert.That(chart.NoteAt(change.Bar - 1), Is.Not.Null, $"{chart.Title} の {change.Bar} 小節目");
                }
            }

            var mimic = book.Find(GameKind.Mimic)!;
            Assert.That(mimic.Phrases.Select(p => (p.CueBar, p.Bars)), Is.EqualTo(new[] { (1, 1), (3, 1), (5, 1), (7, 1), (9, 2), (13, 1), (15, 1), (17, 2), (21, 1) }));
            Assert.That(_announcedMimicBars.Select(mimic.NoteAt), Is.All.Not.Null);
        }

        [Test]
        public void 製品の譜面は五種を1つずつ持ち_長さは40秒から60秒()
        {
            Assert.That(Book.Charts.Select(c => c.Kind).OrderBy(k => k), Is.EqualTo(_kinds));
            foreach (var chart in Book.Charts)
            {
                var seconds = chart.Length / (double)Clock.SampleRate;
                Assert.That(seconds, Is.InRange(40.0, 60.0), chart.Title);
                Assert.That(chart.Tempo.Changes.Count, Is.GreaterThanOrEqualTo(2), $"{chart.Title} はテンポが変わる");
            }

            Assert.That(Book.Find(GameKind.Offbeat)!.IsRest(12), Is.True, "裏拍には休止がある");
        }

        [Test]
        public void 製品の譜面は遊べる_ちょうどで見事_ぶれで合格_連打と無入力は不合格_補正で全て良()
        {
            var problems = Playability.Check(Book, new RhythmRules(), new FlowSettings());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void タイトルから一覧_説明_演奏_結果_もう一度の順に進む()
        {
            var flow = NewFlow();
            var now = 0.0;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Pilot.Tap(flow, FlowKey.Down, ref now);
            Pilot.Tap(flow, FlowKey.Up, ref now);
            Pilot.Tap(flow, FlowKey.Up, ref now);
            Assert.That(flow.Cursor, Is.EqualTo(flow.GameCount - 1), "上の端から下の端へ回る");
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro));
            Assert.That(flow.GameIndex, Is.EqualTo(flow.GameCount - 1));
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));

            var report = Pilot.Play(flow, 0, PilotStyle.Exact(), ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(report.Rank, Is.EqualTo(Rank.Superb));
            Assert.That(flow.BestRank(0), Is.EqualTo(Rank.Superb));
            Assert.That(flow.Stats!.Count, Is.EqualTo(flow.Chart.Targets.Count));
            var round = flow.Round;

            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro), "もう一度は説明から");
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Round, Is.EqualTo(round + 1));
            Assert.That(flow.Records, Is.Empty);
            Assert.That(flow.Performance!.Score.Determined, Is.EqualTo(0), "新しい演奏");
            Assert.That(flow.BestRank(0), Is.EqualTo(Rank.Superb), "最高の評価は残す");
        }

        [Test]
        public void 結果の後の操作キーは演奏を変えない()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.Play(flow, IndexOf(GameKind.Pose), PilotStyle.Human(30, 9), ref now);
            var hash = flow.Performance!.Hash();
            foreach (var key in new[] { FlowKey.Space, FlowKey.F, FlowKey.J, FlowKey.Left, FlowKey.Right })
            {
                flow.Key(now, key, true);
                flow.Key(now + 0.01, key, false);
                now += 0.05;
                flow.Advance(now);
            }

            Assert.That(flow.Performance.Hash(), Is.EqualTo(hash));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void 今のゲームで使わないキーは記録にも音にも出ない()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            flow.TakeEvents();
            now = flow.StartDsp + 2;
            flow.Key(now, FlowKey.F, true);
            flow.Key(now, FlowKey.J, true);
            flow.Advance(now + 0.01);
            Assert.That(flow.Records, Is.Empty);
            Assert.That(flow.TakeEvents(), Is.Empty);
            flow.Key(now + 0.02, FlowKey.Space, true);
            flow.Advance(now + 0.03);
            Assert.That(flow.Records.Single().Key, Is.EqualTo(GameKey.Space));
        }

        [Test]
        public void 曲の始まりより前の押下は捨てて空打ちにしない()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Offbeat), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            flow.Key(flow.StartDsp - 0.5, FlowKey.Space, true);
            flow.Key(flow.StartDsp - 0.4, FlowKey.Space, false);
            flow.Advance(flow.StartDsp - 0.3);
            flow.Advance(flow.StartDsp + 0.5);
            Assert.That(flow.Records, Is.Empty);
            Assert.That(flow.Performance!.Score.Strays, Is.EqualTo(0));
        }

        [Test]
        public void 保留の幅までに届いた入力は押した時刻で当てる()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Offbeat), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var target = flow.Chart.Targets[0];
            var at = flow.StartDsp + (target.Sample / (double)Clock.SampleRate);

            // 良の窓（40 ms）を過ぎた後に、窓の中の時刻の押下が届く。
            flow.Advance(at + 0.045);
            flow.Key(at + 0.005, FlowKey.Space, true);
            flow.Advance(at + 0.046);
            var record = flow.Records.Single();
            Assert.That(record.Late, Is.False);
            Assert.That(record.Sample, Is.EqualTo(flow.SampleAt(at + 0.005)));
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good));
        }

        [Test]
        public void 保留の幅より遅れて届いた入力は判定の位置に当てて数える()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Offbeat), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var target = flow.Chart.Targets[0];
            var at = flow.StartDsp + (target.Sample / (double)Clock.SampleRate);
            flow.Advance(at + 0.08);
            flow.Key(at, FlowKey.Space, true);
            flow.Advance(at + 0.081);
            var record = flow.Records.Single();
            Assert.That(record.Late, Is.True);
            Assert.That(record.Sample, Is.EqualTo(flow.SampleAt(at + 0.08) - Clock.Ms(RhythmFlow.HoldMs)));
            Assert.That(flow.LateInputs, Is.EqualTo(1));
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good), "ずれ 30 ms");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void 一時停止の間は位置が進まず_再開すると続きから(bool dspRuns)
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            now = flow.StartDsp + 3;
            flow.Advance(now);
            var position = flow.Position;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var paused = flow.Position;
            Assert.That(paused, Is.GreaterThanOrEqualTo(position));

            // 一時停止の間に押したキーは演奏に当てない。
            if (dspRuns) { now += 10; }
            flow.Key(now, FlowKey.Space, true);
            flow.Key(now + 0.001, FlowKey.Space, false);
            flow.Advance(now + 0.002);
            Assert.That(flow.Records, Is.Empty);
            Assert.That(flow.Position, Is.EqualTo(paused));

            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Position - paused, Is.InRange(0, Clock.Ms(40)), "再開した位置は止めた位置の続き");
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Paused).And.Member(FlowEvent.Resumed));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Escは押した時刻まで進めてから止め_フレームの分け方によらず同じ位置で止まる(bool pressFirst)
        {
            (long Played, long Position, long Resume, int Records) PauseAt(double[] frames)
            {
                var flow = NewFlow();
                var now = 0.0;
                Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
                Pilot.Tap(flow, FlowKey.Confirm, ref now);
                var start = flow.StartDsp;
                flow.Advance(start + 2);
                if (pressFirst)
                {
                    flow.Key(start + 2.3, FlowKey.Space, true);
                    flow.Key(start + 2.35, FlowKey.Space, false);
                }

                flow.Key(start + 2.5, FlowKey.Back, true);
                flow.Key(start + 2.55, FlowKey.Back, false);
                foreach (var frame in frames) { flow.Advance(start + frame); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                Assert.That(flow.Played, Is.EqualTo(Clock.SampleRate * 5 / 2), "Esc を押した時刻の再生位置");
                if (pressFirst) { Assert.That(flow.Records.Single().Sample, Is.LessThanOrEqualTo(flow.Position)); }

                Pilot.Tap(flow, FlowKey.Back, ref now);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
                return (flow.Played, flow.Position, flow.MusicResumeSample, flow.Records.Count);
            }

            // 1 回で Esc の後まで進める・Esc の時刻ちょうど・細かく分ける、のどれでも同じ。
            var once = PauseAt(_escOnce);
            Assert.That(PauseAt(_escExact), Is.EqualTo(once));
            Assert.That(PauseAt(_escFine), Is.EqualTo(once));
            Assert.That(once.Resume, Is.EqualTo(Clock.SampleRate * 5 / 2), "再開は止めた位置の音から鳴らす");
        }

        [Test]
        public void 公開の設定を書き換えても_検証済みの設定は変わらない()
        {
            var flow = NewFlow();
            var clicks = flow.MeasureChart.Targets.Count;
            flow.Settings.LeadInSeconds = double.NaN;
            flow.Settings.MeasureClicks = clicks + 4;
            Assert.That(flow.Settings.LeadInSeconds, Is.EqualTo(new FlowSettings().LeadInSeconds));
            Assert.That(flow.Settings.MeasureClicks, Is.EqualTo(new FlowSettings().MeasureClicks));

            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(double.IsFinite(flow.StartDsp), Is.True);
            Assert.That(flow.StartDsp, Is.EqualTo(now + new FlowSettings().LeadInSeconds).Within(0.1));
        }

        [Test]
        public void フォーカスを失うと一時停止し_溜まった入力を捨て_押していた操作キーは止めた位置で離す()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Hold), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var press = flow.Chart.Targets[0];
            var at = flow.StartDsp + (press.Sample / (double)Clock.SampleRate);
            flow.Key(at, FlowKey.Space, true);
            flow.Advance(at + 0.01);
            Assert.That(((HoldGame)flow.Performance!.Game).Holding, Is.True);

            flow.Key(at + 0.05, FlowKey.Space, false);
            var position = flow.Position;
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Advance(at + 0.1);
            Assert.That(flow.Records.Count, Is.EqualTo(2), "失う前に溜まっていた離しは捨て、止めた位置で 1 回だけ離す");
            var released = flow.Records[1];
            Assert.That((released.Down, released.Sample), Is.EqualTo((false, position)));
            Assert.That(((HoldGame)flow.Performance!.Game).Holding, Is.False, "溜めは止めた位置で終わる");
            Assert.That(flow.Performance.Score.GradeOf(1), Is.EqualTo(Grade.Miss), "早く離したので離すはミス");

            // 再開しても前の溜めは残らず、次の組はふつうに取れる。
            now = at + 1;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            var targets = flow.Chart.Targets;
            Assert.That((targets[2].Kind, targets[3].Kind), Is.EqualTo((TargetKind.Tap, TargetKind.Release)));
            HoldAndRelease(flow, targets[2].Sample, targets[3].Sample);
            Assert.That((flow.Performance.Score.GradeOf(2), flow.Performance.Score.GradeOf(3)), Is.EqualTo((Grade.Good, Grade.Good)));
            Assert.That(flow.Performance.Score.Strays, Is.EqualTo(0));
        }

        [Test]
        public void 長押しの途中で一時停止し_押したまま再開してちょうどに離すと両方が良()
        {
            var flow = HoldingThenPaused(out var played);

            // 一時停止の間も Space は押したまま。DSP 時計は進む。
            var now = flow.StartDsp + 30;
            flow.Advance(now);
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.MusicResumeSample, Is.EqualTo(played));

            var release = flow.Chart.Targets[1];
            var at = flow.StartDsp + (release.Sample / (double)Clock.SampleRate);
            flow.Key(at, FlowKey.Space, false);
            flow.Advance(at + 0.1);
            var score = flow.Performance!.Score;
            Assert.That((score.GradeOf(0), score.GradeOf(1)), Is.EqualTo((Grade.Good, Grade.Good)));
            Assert.That(score.Strays, Is.EqualTo(0));
            Assert.That(flow.Records.Select(r => r.Down), Is.EqualTo(_pressThenRelease));
        }

        [Test]
        public void 一時停止の間に離すと止めた位置で離したとみなし_再開後に押し直しを求めない()
        {
            var flow = HoldingThenPaused(out _);
            var position = flow.Position;
            var now = flow.StartDsp + 30;
            flow.Key(now, FlowKey.Space, false);
            flow.Advance(now + 0.01);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var released = flow.Records.Last();
            Assert.That((released.Down, released.Sample), Is.EqualTo((false, position)));
            Assert.That(((HoldGame)flow.Performance!.Game).Holding, Is.False);
            Assert.That(flow.Performance.Score.GradeOf(1), Is.EqualTo(Grade.Miss), "溜めの途中で離した");

            now += 0.1;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            var targets = flow.Chart.Targets;
            HoldAndRelease(flow, targets[2].Sample, targets[3].Sample);
            Assert.That((flow.Performance.Score.GradeOf(2), flow.Performance.Score.GradeOf(3)), Is.EqualTo((Grade.Good, Grade.Good)));
            Assert.That(flow.Performance.Score.Strays, Is.EqualTo(0));
        }

        [Test]
        public void 一時停止の間に離して押し直したキーは再開後に押し直すまで効かない()
        {
            var flow = HoldingThenPaused(out _);
            var now = flow.StartDsp + 30;
            flow.Key(now, FlowKey.Space, false);
            flow.Key(now + 0.01, FlowKey.Space, true);
            flow.Advance(now + 0.02);
            now += 0.1;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            var count = flow.Records.Count;

            // 押し直した Space は再開をまたいだので、離しても演奏に当てない。
            flow.Key(now + 0.2, FlowKey.Space, false);
            flow.Advance(now + 0.3);
            Assert.That(flow.Records.Count, Is.EqualTo(count));
        }

        [Test]
        public void 再開は止めた位置の音から鳴らし直し_聞こえるまで表示と判定を止めた位置に置く()
        {
            var flow = NewFlow();
            flow.SetLatency(0.05);
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            now = flow.StartDsp + 5;
            flow.Advance(now);
            Pilot.Tap(flow, FlowKey.Back, ref now);
            var played = flow.Played;
            var position = flow.Position;

            now += 10;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.MusicResumeSample, Is.EqualTo(played), "止めた時の再生位置から鳴らす（予約の余裕の分を飛ばさない）");
            Assert.That(flow.MusicResumeDsp, Is.EqualTo(now + RhythmFlow.ResumeLeadSeconds).Within(1e-9));
            Assert.That(flow.StartDsp + (played / (double)Clock.SampleRate), Is.EqualTo(flow.MusicResumeDsp).Within(1e-9), "伴奏と Flow が同じ開始時刻");

            // 予約の余裕と出力の遅れの間は止めた位置のまま。その間の押下も止めた位置に当たる。
            var heard = flow.MusicResumeDsp + flow.Latency;
            flow.Key(heard - 0.02, FlowKey.Space, true);
            flow.Key(heard - 0.015, FlowKey.Space, false);
            flow.Advance(heard - 0.001);
            Assert.That((flow.Played, flow.Position), Is.EqualTo((played, position)));
            Assert.That(flow.Records.Last().Sample, Is.EqualTo(position));

            // 聞こえ始めてからは止めた位置から続けて進む。
            flow.Advance(heard + 0.2);
            Assert.That(flow.Played - played, Is.EqualTo(Clock.Ms(200)).Within(1));
        }

        [Test]
        public void 後の時刻の入力が先に当たると_前の時刻の入力はその位置に寄せて数える()
        {
            // 50 ms の保留は、届く順が時刻の順のときの保証。後の時刻の入力が先のフレームで当たって演奏を進めたら、
            // 次のフレームで届いた前の時刻の入力は遅れて届いた入力として、進んだ位置に寄せる。
            var target = SideTarget(out var flow, out var at);
            flow.Key(at + 0.045, FlowKey.J, true);
            flow.Advance(at + 0.045);
            flow.Key(at + 0.005, FlowKey.F, true);
            flow.Advance(at + 0.046);
            var record = flow.Records.Single(r => r.Key == GameKey.F);
            Assert.That(record.Late, Is.True);
            Assert.That(record.Sample, Is.EqualTo(target.Sample + Clock.Ms(45)));
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Fair));
            Assert.That(flow.LateInputs, Is.EqualTo(1));

            // 同じフレームに届けば時刻の順に当てるので、押した時刻で良になる。
            target = SideTarget(out flow, out at);
            flow.Key(at + 0.045, FlowKey.J, true);
            flow.Key(at + 0.005, FlowKey.F, true);
            flow.Advance(at + 0.046);
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good));
            Assert.That(flow.LateInputs, Is.EqualTo(0));
        }

        [Test]
        public void 音声の構成が変わると演奏をやめて一覧へ戻り_遅れを測り直す()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            flow.Advance(flow.StartDsp + 3);
            flow.TakeEvents();
            flow.AudioReset(0.08);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(flow.Performance, Is.Null);
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Aborted));
            Assert.That(flow.Latency, Is.EqualTo(0.08));

            // DSP 時計が戻っても、新しい時計で遊び直せる。
            now = 1.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.StartDsp, Is.EqualTo(now + new FlowSettings().LeadInSeconds).Within(0.1));
            var target = flow.Chart.Targets[0];
            var at = flow.StartDsp + flow.Latency + (target.Sample / (double)Clock.SampleRate);
            flow.Key(at, FlowKey.Space, true);
            flow.Advance(at + 0.1);
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good));
        }

        [Test]
        public void ずれ測定の途中で音声の構成が変わると補正値を変えずにやめる()
        {
            var flow = NewFlow(37);
            var now = 0.0;
            Pilot.Tap(flow, FlowKey.Down, ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measure));
            flow.AudioReset(0.2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Offset, Is.EqualTo(37));
        }

        /// <summary>ためて はなすの最初の対象を押し、押したまま離すの前で一時停止する。</summary>
        private static RhythmFlow HoldingThenPaused(out long played)
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Hold), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var targets = flow.Chart.Targets;
            Assert.That((targets[0].Kind, targets[1].Kind), Is.EqualTo((TargetKind.Tap, TargetKind.Release)));
            var press = flow.StartDsp + (targets[0].Sample / (double)Clock.SampleRate);
            flow.Key(press, FlowKey.Space, true);
            now = flow.StartDsp + ((targets[0].Sample + targets[1].Sample) / 2.0 / Clock.SampleRate);
            flow.Advance(now);
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good));
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(((HoldGame)flow.Performance.Game).Holding, Is.True);
            played = flow.Played;
            return flow;
        }

        /// <summary>押す・離すを対象の時刻ちょうどに送って、離すの判定が決まるまで進める。</summary>
        private static void HoldAndRelease(RhythmFlow flow, long press, long release)
        {
            double At(long sample) => flow.StartDsp + flow.Latency + (sample / (double)Clock.SampleRate);
            flow.Key(At(press), FlowKey.Space, true);
            flow.Key(At(release), FlowKey.Space, false);
            flow.Advance(At(release) + 0.1);
        }

        /// <summary>みぎ ひだりの最初の対象（左）の手前まで進めた Flow。</summary>
        private static Target SideTarget(out RhythmFlow flow, out double at)
        {
            flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Side), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var target = flow.Chart.Targets[0];
            Assert.That(target.Kind, Is.EqualTo(TargetKind.Left));
            at = flow.StartDsp + (target.Sample / (double)Clock.SampleRate);
            flow.Advance(at - 0.01);
            return target;
        }

        [Test]
        public void 画面が変わる前から押していたキーは押し直すまで効かない()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, IndexOf(GameKind.Hold), ref now);

            // 説明の画面で Space を押したまま演奏を始める。
            flow.Key(now, FlowKey.Space, true);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var press = flow.Chart.Targets[0];
            var at = flow.StartDsp + (press.Sample / (double)Clock.SampleRate);
            flow.Key(at - 0.2, FlowKey.Space, false);
            flow.Key(at - 0.1, FlowKey.Space, true);
            flow.Advance(at - 0.05);
            Assert.That(flow.Records.Select(r => r.Down), Is.EqualTo(_pressOnly), "離しは当てず、押し直しだけ当てる");

            // 溜めたまま一時停止 → 一覧 → 別のゲームへ。押したままの Space の離しは次のゲームに届かない。
            flow.Advance(at + 0.01);
            Pilot.Tap(flow, FlowKey.Back, ref now);
            now = Math.Max(now, at + 0.02);
            Pilot.Tap(flow, FlowKey.List, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(flow.Performance, Is.Null);
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Aborted));
            Pilot.ToIntro(flow, IndexOf(GameKind.Mimic), ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            var mimic = flow.Chart.Targets[0];
            var hit = flow.StartDsp + (mimic.Sample / (double)Clock.SampleRate);
            flow.Key(hit - 0.3, FlowKey.Space, false);
            flow.Key(hit, FlowKey.Space, true);
            flow.Advance(hit + 0.01);
            Assert.That(flow.Records.Count, Is.EqualTo(1));
            Assert.That(flow.Performance!.Score.GradeOf(0), Is.EqualTo(Grade.Good));
        }

        [Test]
        public void 補正値はタイトルと一覧でだけ5ms刻みで変わり_範囲に収まる()
        {
            var flow = NewFlow(295);
            var now = 0.0;
            Pilot.Tap(flow, FlowKey.Right, ref now);
            Pilot.Tap(flow, FlowKey.Right, ref now);
            Assert.That(flow.Offset, Is.EqualTo(300));
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Pilot.Tap(flow, FlowKey.Left, ref now);
            Assert.That(flow.Offset, Is.EqualTo(295));
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Pilot.Tap(flow, FlowKey.Left, ref now);
            Assert.That(flow.Offset, Is.EqualTo(295), "説明の画面では変わらない");
            Assert.Throws<ArgumentOutOfRangeException>(() => NewFlow(301));
            Assert.Throws<ArgumentOutOfRangeException>(() => NewFlow(-201));
            Assert.That(NewFlow(3).Offset, Is.EqualTo(3), "数値入力の値は 1 ms 単位");
        }

        [TestCase(-200)]
        [TestCase(0)]
        [TestCase(300)]
        public void 補正値だけ遅れて押せば全て良で_曲の終わりは補正に依らない(int offset)
        {
            var flow = NewFlow(offset);
            var now = 0.0;
            var report = Pilot.Play(flow, IndexOf(GameKind.Side), PilotStyle.Exact(offset), ref now);
            Assert.That(report.Mismatches, Is.EqualTo(0));
            Assert.That(report.Percent, Is.EqualTo(100));
            var end = flow.StartDsp + (flow.Chart.Length / (double)Clock.SampleRate);
            Assert.That(now - end, Is.InRange(-1e-9, Pilot.Frame + 1e-9), "補正前の位置が曲の終わりに着いたフレームで結果へ");
        }

        [Test]
        public void 測ったずれを1回だけ補正に反映できる()
        {
            var flow = NewFlow();
            var now = 0.0;
            var game = IndexOf(GameKind.Mimic);
            Pilot.Play(flow, game, PilotStyle.Exact(-25), ref now);
            Assert.That(flow.Stats!.Median, Is.EqualTo(Clock.Ms(-25)));
            Assert.That(flow.Suggestion, Is.EqualTo(-25));
            Assert.That(flow.CanApply, Is.True);
            flow.TakeEvents();
            Pilot.Tap(flow, FlowKey.Apply, ref now);
            Assert.That(flow.Offset, Is.EqualTo(-25));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.OffsetChanged));
            Assert.That(flow.CanApply, Is.False);
            Pilot.Tap(flow, FlowKey.Apply, ref now);
            Assert.That(flow.Offset, Is.EqualTo(-25), "2 回目は効かない");

            // 押さなかった演奏は測れないので反映できない。
            Pilot.Play(flow, game, PilotStyle.Silent(), ref now);
            Assert.That(flow.CanApply, Is.False);
        }

        [Test]
        public void クリックは押した画面の版でだけ効く()
        {
            var flow = NewFlow();
            var now = 0.0;
            var version = flow.ScreenVersion;
            flow.Click(now, version, RhythmFlow.TitleTapSound);
            flow.Advance(now);
            Assert.That(flow.TapSound, Is.EqualTo(TapSound.OnChart), "タイトルの打鍵音");
            flow.Click(now, version, 0);
            flow.Click(now, version, 0);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            flow.Click(now, version, 3);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select), "前の画面の版のクリックは捨てる");
            flow.Click(now, flow.ScreenVersion, 3);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro));
            Assert.That(flow.GameIndex, Is.EqualTo(3));
            flow.Click(now, flow.ScreenVersion, 99);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro), "範囲外の項目は無視");
        }

        [Test]
        public void 同じ操作の物理キーは別々に押している状態を持つ()
        {
            var flow = NewFlow();
            var now = 0.0;
            flow.Key(now, FlowKey.Confirm, true, 0);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));

            // キー 0 を押したままでも、別の物理キー 1 の押下は効く。
            flow.Key(now + 0.1, FlowKey.Confirm, true, 1);
            flow.Advance(now + 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro));

            // 押したままのキー 0 の重複した押下は効かない。離して押し直すと効く。
            flow.Key(now + 0.2, FlowKey.Confirm, true, 0);
            flow.Advance(now + 0.2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Intro));
            flow.Key(now + 0.3, FlowKey.Confirm, false, 0);
            flow.Key(now + 0.4, FlowKey.Confirm, true, 0);
            flow.Advance(now + 0.4);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void 一時停止の一覧へで演奏をやめる()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.ToIntro(flow, 1, ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Pilot.Tap(flow, FlowKey.Down, ref now);
            flow.TakeEvents();
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.Aborted }));
            Assert.That(flow.BestRank(1), Is.EqualTo(Rank.None));
        }

        [Test]
        public void 操縦役の5種の演奏のハッシュは固定値で_MonoとNETで一致する()
        {
            var flow = NewFlow();
            var now = 0.0;
            var hash = TileMotion.StateHash.Start();
            for (var game = 0; game < flow.GameCount; game++)
            {
                var report = Pilot.Play(flow, game, PilotStyle.Human(40, 100 + game, -10), ref now);
                hash.Mix(report.Hash);
                hash.Mix(report.Percent);
            }

            Assert.That(hash.Value, Is.EqualTo(0x4013D701u));
        }

        [TestCase(0, 60)]
        [TestCase(100, 60)]
        [TestCase(-150, -40)]
        [TestCase(47, 0)]
        public void ずれ測定は補正をかけずに測り_遅れを補正値にする(int before, int late)
        {
            var flow = NewFlow(before);
            var now = 0.0;
            var run = Pilot.BeginMeasure(flow, PilotStyle.Exact(late), now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measure));
            Assert.That(flow.SongChart, Is.SameAs(flow.MeasureChart), "測定の譜面を鳴らす");
            Assert.That(flow.MeasureChart.Targets.Count, Is.EqualTo(new FlowSettings().MeasureClicks));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.PlayStarted));
            run.Finish();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measured));
            Assert.That(flow.TapCount, Is.EqualTo(flow.MeasureChart.Targets.Count));
            var m = flow.Measurement!.Value;
            Assert.That(m.Matched, Is.EqualTo(m.Clicks));
            Assert.That(flow.Offset, Is.EqualTo(late), "前の補正に依らず、測った遅れがそのまま補正値になる");
            Assert.That(flow.MeasuredFrom, Is.EqualTo(before));
            var events = flow.TakeEvents();
            Assert.That(events, Has.Member(FlowEvent.Finished));
            Assert.That(events.Contains(FlowEvent.OffsetChanged), Is.EqualTo(before != late));
        }

        [Test]
        public void ずれ測定は5回のぶれでも中央値で同じ補正になる()
        {
            foreach (var seed in new[] { 1, 2, 3, 4, 5 })
            {
                var flow = NewFlow();
                var now = 0.0;
                var m = Pilot.Measure(flow, PilotStyle.Human(25, seed, 80), ref now);
                Assert.That(m.Matched, Is.EqualTo(m.Clicks));
                Assert.That(flow.Offset, Is.InRange(70, 90), $"シード {seed}");
            }
        }

        [Test]
        public void 押さないで測ると補正は変わらず_もう一度測れる()
        {
            var flow = NewFlow(35);
            var now = 0.0;
            var m = Pilot.Measure(flow, PilotStyle.Silent(), ref now);
            Assert.That(m.Offset, Is.Null);
            Assert.That(m.Taps, Is.EqualTo(0));
            Assert.That(flow.Offset, Is.EqualTo(35));
            Assert.That(flow.TakeEvents(), Has.No.Member(FlowEvent.OffsetChanged));

            var round = flow.Round;
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measure), "もう一度測る");
            Assert.That(flow.Round, Is.EqualTo(round + 1));
            Assert.That(flow.TapCount, Is.EqualTo(0));
        }

        [Test]
        public void 測定の結果からタイトルへ戻ると測る項目を選んでいる()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.Measure(flow, PilotStyle.Exact(20), ref now);
            Pilot.Tap(flow, FlowKey.Down, ref now);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cursor, Is.EqualTo(RhythmFlow.TitleMeasure));
            Assert.That(flow.SongChart, Is.SameAs(flow.Chart));
        }

        [Test]
        public void 測定中のEscとフォーカス喪失はやめてタイトルへ戻り_補正を変えない()
        {
            var flow = NewFlow(10);
            var run = Pilot.BeginMeasure(flow, PilotStyle.Exact(100), 0);
            run.AdvanceToSong(5);
            Assert.That(flow.TapCount, Is.GreaterThan(0));
            var now = run.Now;
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cursor, Is.EqualTo(RhythmFlow.TitleMeasure));
            Assert.That(flow.Offset, Is.EqualTo(10));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Aborted));

            run = Pilot.BeginMeasure(flow, PilotStyle.Exact(100), now);
            run.AdvanceToSong(5);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Offset, Is.EqualTo(10));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Aborted));
        }

        [Test]
        public void 測定ではSpaceだけを数え_他のキーと曲の前の押下は数えない()
        {
            var flow = NewFlow();
            var run = Pilot.BeginMeasure(flow, PilotStyle.Silent(), 0);
            var now = run.Now;
            flow.Key(now, FlowKey.Space, true);
            flow.Key(now + 0.01, FlowKey.Space, false);
            flow.Advance(now + 0.02);
            Assert.That(flow.TapCount, Is.EqualTo(0), "曲が始まる前（位置が負）は数えない");

            run.AdvanceToSong(3);
            now = run.Now;
            foreach (var key in new[] { FlowKey.F, FlowKey.J, FlowKey.Up, FlowKey.Digit5, FlowKey.Confirm, FlowKey.Space })
            {
                flow.Key(now, key, true);
                flow.Key(now + 0.01, key, false);
                now += 0.02;
            }

            flow.Advance(now);
            Assert.That(flow.TapCount, Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measure));
        }

        [Test]
        public void 補正値を数字で入力すると1ms単位で決まる()
        {
            var flow = NewFlow(20);
            var now = 0.0;
            ToEntry(flow, ref now);
            Assert.That(flow.EntryText, Is.EqualTo("20"), "今の値から始める");
            Type(flow, ref now, FlowKey.Digit4, FlowKey.Digit7);
            Assert.That(flow.EntryText, Is.EqualTo("47"), "最初の数字は今の値を置き換える");
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Offset, Is.EqualTo(47));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cursor, Is.EqualTo(RhythmFlow.TitleEntry));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.OffsetChanged));

            Pilot.Tap(flow, FlowKey.Right, ref now);
            Assert.That(flow.Offset, Is.EqualTo(52), "←→ は 5 ms ずつ");
        }

        [Test]
        public void 数値入力はマイナス_消す_3桁までを受け付ける()
        {
            var flow = NewFlow(20);
            var now = 0.0;
            ToEntry(flow, ref now);
            Type(flow, ref now, FlowKey.Erase);
            Assert.That(flow.EntryText, Is.EqualTo("2"), "消すは今の値の最後を消す");
            Type(flow, ref now, FlowKey.Minus);
            Assert.That(flow.EntryText, Is.EqualTo("-2"));
            Type(flow, ref now, FlowKey.Digit0, FlowKey.Digit0, FlowKey.Digit9);
            Assert.That(flow.EntryText, Is.EqualTo("-200"), "数字は 3 桁まで");
            Type(flow, ref now, FlowKey.Minus);
            Assert.That(flow.EntryText, Is.EqualTo("200"));
            Type(flow, ref now, FlowKey.Minus);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Offset, Is.EqualTo(-200));
        }

        [TestCase(new[] { FlowKey.Digit3, FlowKey.Digit5, FlowKey.Digit0 }, "範囲")]
        [TestCase(new[] { FlowKey.Minus, FlowKey.Digit2, FlowKey.Digit0, FlowKey.Digit1 }, "範囲")]
        [TestCase(new[] { FlowKey.Minus }, "数字")]
        [TestCase(new[] { FlowKey.Erase, FlowKey.Erase }, "数字")]
        public void 範囲外や空の入力は理由を出して決定しない(FlowKey[] keys, string reason)
        {
            var flow = NewFlow(20);
            var now = 0.0;
            ToEntry(flow, ref now);
            Type(flow, ref now, keys);
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OffsetEntry));
            Assert.That(flow.EntryError, Does.Contain(reason));
            Assert.That(flow.Offset, Is.EqualTo(20));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Stray));

            Type(flow, ref now, FlowKey.Erase);
            Assert.That(flow.EntryError, Is.Null, "打ち直すと理由を消す");
        }

        [Test]
        public void 数値入力はEscとやめるで変えずに戻り_数字は他の画面で効かない()
        {
            var flow = NewFlow(20);
            var now = 0.0;
            Type(flow, ref now, FlowKey.Digit5, FlowKey.Minus, FlowKey.Erase);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Offset, Is.EqualTo(20));

            ToEntry(flow, ref now);
            Type(flow, ref now, FlowKey.Digit9);
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Offset, Is.EqualTo(20));

            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Type(flow, ref now, FlowKey.Digit9);
            flow.Click(now, flow.ScreenVersion, 1);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "やめるのクリック");
            Assert.That(flow.Offset, Is.EqualTo(20));

            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Type(flow, ref now, FlowKey.Digit9);
            flow.Click(now, flow.ScreenVersion, 0);
            flow.Advance(now);
            Assert.That(flow.Offset, Is.EqualTo(9), "決定のクリック");
        }

        [Test]
        public void タイトルの項目はクリックと上下で選べる()
        {
            var flow = NewFlow();
            var now = 0.0;
            flow.Click(now, flow.ScreenVersion, RhythmFlow.TitleEntry);
            flow.Advance(now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OffsetEntry));
            Pilot.Tap(flow, FlowKey.Back, ref now);
            Pilot.Tap(flow, FlowKey.Up, ref now);
            Assert.That(flow.Cursor, Is.EqualTo(RhythmFlow.TitleMeasure));
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Measure));
            Pilot.Tap(flow, FlowKey.Back, ref now);
            foreach (var expected in new[] { TapSound.OnChart, TapSound.Off, TapSound.OnPress })
            {
                flow.Click(now, flow.ScreenVersion, RhythmFlow.TitleTapSound);
                flow.Advance(now);
                Assert.That(flow.TapSound, Is.EqualTo(expected), "打鍵音は押すたびに 押した時 → 譜面どおり → なし と回る");
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Offset, Is.EqualTo(0));
            Pilot.Tap(flow, FlowKey.Left, ref now);
            Assert.That(flow.Offset, Is.EqualTo(-5), "補正の ±5 ms は ←→");
        }

        [TestCase(TapSound.OnPress, true, true)]
        [TestCase(TapSound.OnChart, false, true)]
        [TestCase(TapSound.Off, false, false)]
        public void 押した時の音は押した時だけ_空打ちの音はなし以外で鳴らす(TapSound mode, bool tapped, bool stray)
        {
            var flow = NewFlow();
            flow.SetTapSound(mode);
            var now = 0.0;
            Pilot.Play(flow, IndexOf(GameKind.Mimic), PilotStyle.Exact(), ref now);
            Assert.That(flow.TakeEvents().Contains(FlowEvent.Tapped), Is.EqualTo(tapped));
            Pilot.Play(flow, IndexOf(GameKind.Mimic), PilotStyle.Spam(1), ref now);
            var events = flow.TakeEvents();
            Assert.That(events.Contains(FlowEvent.Stray), Is.EqualTo(stray));
            Assert.That(events.Contains(FlowEvent.Tapped), Is.EqualTo(tapped));
        }

        [Test]
        public void 譜面どおりのときだけ演奏の曲に打鍵音を書き込み_ずれ測定には書き込まない()
        {
            var flow = NewFlow();
            var now = 0.0;
            Pilot.Begin(flow, 0, PilotStyle.Exact(), now);
            Assert.That(flow.SongHasHits, Is.False);

            flow = NewFlow();
            flow.SetTapSound(TapSound.OnChart);
            var run = Pilot.Begin(flow, 0, PilotStyle.Exact(), now);
            Assert.That(flow.SongHasHits, Is.True);
            run.Finish();
            Assert.That(flow.SongHasHits, Is.True, "結果の画面でも同じ曲");

            var measure = Pilot.BeginMeasure(flow, PilotStyle.Exact(), run.Now);
            Assert.That(flow.SongHasHits, Is.False, "ずれ測定はクリックだけ");
            measure.Finish();
            Assert.That(flow.TakeEvents(), Has.No.Member(FlowEvent.Tapped), "ずれ測定では押した音を鳴らさない");
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.SetTapSound((TapSound)3));
        }

        private static void ToEntry(RhythmFlow flow, ref double now)
        {
            while (flow.Cursor != RhythmFlow.TitleEntry) { Pilot.Tap(flow, FlowKey.Down, ref now); }
            Pilot.Tap(flow, FlowKey.Confirm, ref now);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OffsetEntry));
        }

        private static void Type(RhythmFlow flow, ref double now, params FlowKey[] keys)
        {
            foreach (var key in keys) { Pilot.Tap(flow, key, ref now); }
        }
    }
}
