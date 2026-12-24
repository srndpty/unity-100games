using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 操縦役。迷路の形（壁の配列）は見ず、人と同じ入力の経路で Space（反響ピン）を送り、
    /// 向いている方向の返りの音（遅れと大きさ）だけで右手法の進路を決める。
    /// 返りの音は、鳴らしてから遅れの分の Tick が過ぎてから「聞く」。再使用待ちの間の押下は受け付けられないので押し直す。
    /// 歩く制御は補助として位置と向きを読む（セルの中心まで歩く・90 度単位に向きを揃える）。
    /// したがって保証するのは「反響ピンの経路だけで進路を決められる」ことで、鐘の聞き取りや
    /// 人が向きと位置を推し量れるかは保証しない（ヘッドホンの試遊で確かめる）。
    /// </summary>
    public sealed class Pilot
    {
        /// <summary>この遅れより遅く返る（＝壁が 1.5m より遠い）か、返らない方向を開けているとみなす。</summary>
        public static readonly int OpenDelayMs = Acoustics.ReturnOf(Maze.CellUnits * 3 / 4).DelayMs;

        private static readonly int[] _turnOrder = { 1, 0, 3, 2 };

        private readonly EchoFlow _flow;
        private readonly ISaveStore _store;
        private readonly List<string> _failures = new();
        private Phase _phase = Phase.Probe;
        private int _heading;
        private int _probe;
        private int _pingIndex = -1;
        private long _listenUntil;
        private int _targetX;
        private int _targetZ;
        private int _stageSeen;
        private int _verifiedSaves;
        private long _nextPingRunTick;

        public Pilot(EchoFlow flow, ISaveStore store)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            if (flow.Screen != FlowScreen.Title || flow.Existing != ExistingSave.Missing)
            {
                throw new InvalidOperationException("操縦役はセーブのないタイトルから始める。");
            }
        }

        private enum Phase
        {
            Probe,
            Listen,
            Walk,
        }

        public bool Done { get; private set; }

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>送った反響ピン（再使用待ちで受け付けられなかったものを含む）。</summary>
        public int PingsSent { get; private set; }

        /// <summary>受け付けられて、返りの音を聞いて進路の判断に使った反響ピン。</summary>
        public int PingsHeard { get; private set; }

        /// <summary>通しの上限（Tick）。反響を待ちながら進むので、最大の問でも数分かかる。</summary>
        public const int MaxTicks = 60 * 60 * 30;

        public void RunToEnd()
        {
            var guard = 0;
            while (!Done)
            {
                if (++guard > MaxTicks)
                {
                    _failures.Add("操縦が長すぎる");
                    Done = true;
                    break;
                }

                Step();
            }
        }

        /// <summary>
        /// 通しの成否。結果の画面まで進み、全問を解き、各問の自動保存が成功して保存領域から同じ状態に
        /// 読み戻せ、反響を聞いて進路を決めたことを確かめる。Done の前に呼ぶと失敗にする。
        /// </summary>
        public bool Finish()
        {
            if (!Done)
            {
                _failures.Add("通しが終わる前に確かめた");
            }

            var run = _flow.Run;
            if (_flow.Screen != FlowScreen.Result)
            {
                _failures.Add($"結果の画面にいない（{_flow.Screen}）");
            }

            if (run == null)
            {
                _failures.Add("世界がない");
                return false;
            }

            if (!run.Finished)
            {
                _failures.Add($"全問終わっていない（{run.Stage}/{run.Config.StageCount}）");
            }

            if (_flow.AutoSaveFailures != 0 || _flow.AutoSaves != run.Config.StageCount)
            {
                _failures.Add($"自動保存 {_flow.AutoSaves} 回・失敗 {_flow.AutoSaveFailures} 回");
            }

            if (_verifiedSaves != run.Config.StageCount)
            {
                _failures.Add($"読み戻して確かめた自動保存が {_verifiedSaves} 回");
            }

            VerifyStore(run, "最後");
            if (PingsHeard == 0)
            {
                _failures.Add("反響を一度も聞いていない");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Play, "始まらない");
                    break;
                case FlowScreen.StageClear:
                    Tap(FlowKey.Confirm);
                    break;
                case FlowScreen.Result:
                    Done = true;
                    break;
                case FlowScreen.Play:
                    PlayTick();
                    break;
                default:
                    Tap(FlowKey.Back);
                    break;
            }
        }

        private void PlayTick()
        {
            var run = _flow.Run!;
            if (run.Stage != _stageSeen)
            {
                // 問を解いた Tick に自動保存している。クリアの待ちでは Core が進まないので、保存と同じ状態のはず。
                _stageSeen = run.Stage;
                VerifyStore(run, $"第 {run.Stage} 問の後");
                _verifiedSaves++;
                _heading = 0;
                _probe = 0;
                _phase = Phase.Probe;
                _pingIndex = -1;
            }

            switch (_phase)
            {
                case Phase.Probe:
                    Probe(run);
                    break;
                case Phase.Listen:
                    Listen(run);
                    break;
                default:
                    Walk(run);
                    break;
            }
        }

        private int CandidateHeading => (_heading + _turnOrder[_probe]) % 4;

        private void Probe(EchoRun run)
        {
            // 調べる方向へ向きを揃えてから鳴らす（向いている方向の反響しか返らない）。
            var yawDelta = SignedDelta((CandidateHeading * (65536 / 4)) - run.Yaw);
            if (yawDelta != 0)
            {
                _flow.Look(Now(), yawDelta);
                _flow.StepOneTick();
                return;
            }

            // 再使用待ちの長さ（設定の値）は人も鳴らすリズムで覚えられる。前のピンから待ちが明けるまで押さない
            // （待ちは遊んでいる時間で数える。クリア画面・一時停止の間は減らない）。
            if (run.Tick < _nextPingRunTick)
            {
                _flow.StepOneTick();
                return;
            }

            var before = _flow.PingLog.Count;
            PingsSent++;
            Tap(FlowKey.Ping);
            if (_flow.PingLog.Count == before)
            {
                // 再使用待ち。次の Tick にまた押す。
                return;
            }

            _pingIndex = _flow.PingLog.Count - 1;
            _nextPingRunTick = run.Tick + _flow.Config.PingCooldownTicks - 1;
            var echo = _flow.PingLog[_pingIndex].Echo;

            // 返りがなければ、届く限りの遅れまで待ってから「返らなかった」と分かる。
            var waitMs = echo.Audible ? echo.DelayMs : Acoustics.ReturnOf(Acoustics.PingRangeUnits - 1).DelayMs;
            _listenUntil = _flow.PingLog[_pingIndex].Tick + (((long)waitMs * _flow.TickRate) + 999) / 1000;
            _phase = Phase.Listen;
        }

        private void Listen(EchoRun run)
        {
            if (_flow.Tick <= _listenUntil)
            {
                _flow.StepOneTick();
                return;
            }

            PingsHeard++;
            var echo = _flow.PingLog[_pingIndex].Echo;
            var open = !echo.Audible || echo.DelayMs > OpenDelayMs;
            if (!open)
            {
                _probe++;
                _phase = Phase.Probe;
                if (_probe >= _turnOrder.Length)
                {
                    _failures.Add("どの方向からも近くで返る（行き止まりで方向が決められない）");
                    Done = true;
                }

                return;
            }

            _heading = CandidateHeading;
            _probe = 0;
            var (dx, dz) = Direction(_heading);
            _targetX = Maze.CenterOf(Maze.CellOf(run.PlayerX) + dx);
            _targetZ = Maze.CenterOf(Maze.CellOf(run.PlayerZ) + dz);
            _phase = Phase.Walk;
        }

        private void Walk(EchoRun run)
        {
            // 目標のセルの中心へ向けて歩く。向きは毎 Tick 正確に合わせる（補助）。
            var yawDelta = SignedDelta((_heading * (65536 / 4)) - run.Yaw);
            var time = Now();
            _flow.Look(time, yawDelta);
            _flow.Key(time, FlowKey.Up, true, 90);
            _flow.StepOneTick();
            _flow.Key(Now(), FlowKey.Up, false, 90);

            var dx = _targetX - run.PlayerX;
            var dz = _targetZ - run.PlayerZ;
            if (((long)dx * dx) + ((long)dz * dz) < 512L * 512)
            {
                _phase = Phase.Probe;
            }
        }

        private void VerifyStore(EchoRun run, string when)
        {
            if (_store.TryRead(out var text, out var failure) != SaveReadStatus.Loaded)
            {
                _failures.Add($"{when}：保存を読めない（{failure}）");
                return;
            }

            if (!SaveCodec.TryDecode(text, _flow.Config, out var saved, out var reason))
            {
                _failures.Add($"{when}：保存を復元できない（{reason}）");
                return;
            }

            if (saved!.Hash() != run.Hash())
            {
                _failures.Add($"{when}：保存の状態が今の状態と違う");
            }
        }

        private static (int Dx, int Dz) Direction(int heading) => heading switch
        {
            0 => (0, 1),
            1 => (1, 0),
            2 => (0, -1),
            _ => (-1, 0),
        };

        private static int SignedDelta(int delta)
        {
            var normalized = ((delta % 65536) + 65536) % 65536;
            return normalized >= 32768 ? normalized - 65536 : normalized;
        }

        private double Now() => _flow.TimeOf(_flow.Tick) + 0.001;

        private void Tap(FlowKey key)
        {
            var time = Now();
            _flow.Key(time, key, true, (int)key + 1);
            _flow.Key(time, key, false, (int)key + 1);
            _flow.StepOneTick();
        }

        private void Expect(bool condition, string message)
        {
            if (!condition)
            {
                _failures.Add(message);
            }
        }
    }

    /// <summary>開始時点で解けるかを見る静的な前提検査。</summary>
    public static class Playability
    {
        public static List<string> Check(int seed, EchoConfig config)
        {
            var failures = new List<string>();
            for (var stage = 0; stage < config.StageCount; stage++)
            {
                var maze = Maze.Generate(seed, stage);
                if (!maze.IsSolvable())
                {
                    failures.Add($"第 {stage + 1} 問が解けない");
                }
            }

            return failures;
        }

        public static List<string> CheckSeeds(int firstSeed, int count, EchoConfig config)
        {
            var failures = new List<string>();
            for (var seed = firstSeed; seed < firstSeed + count; seed++)
            {
                foreach (var failure in Check(seed, config))
                {
                    failures.Add($"seed {seed}: {failure}");
                }
            }

            return failures;
        }
    }
}
