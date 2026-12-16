using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役。画面も迷路の形も見ず、反響ピンの距離（壁までの近さ）だけを頼りに
    /// 右手法で 5 問を解く。「音だけで解ける」ことの機械的な裏付け。
    /// </summary>
    public sealed class Pilot
    {
        private readonly EchoFlow _flow;
        private readonly List<string> _failures = new();
        private int _heading;
        private int _targetX;
        private int _targetZ;
        private bool _hasTarget;
        private int _stageSeen;

        public Pilot(EchoFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (flow.Screen != FlowScreen.Title || flow.HasSave)
            {
                throw new InvalidOperationException("操縦役はセーブのないタイトルから始める。");
            }
        }

        public bool Done { get; private set; }

        public IReadOnlyList<string> Failures => _failures;

        public void RunToEnd()
        {
            var guard = 0;
            while (!Done)
            {
                if (++guard > 60 * 900)
                {
                    _failures.Add("操縦が長すぎる");
                    Done = true;
                    break;
                }

                Step();
            }
        }

        public bool Finish()
        {
            if (_flow.Run == null)
            {
                _failures.Add("世界がない");
            }
            else if (!_flow.Run.Finished)
            {
                _failures.Add($"全問終わっていない（{_flow.Run.Stage}/{_flow.Run.Config.StageCount}）");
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
                    _hasTarget = false;
                    _heading = 0;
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
                _stageSeen = run.Stage;
                _hasTarget = false;
                _heading = 0;
            }

            if (!_hasTarget)
            {
                Decide(run);
            }

            // 目標セルの中心へ向けて歩く。向きは毎 Tick 正確に合わせる。
            var desiredYaw = _heading * (65536 / 4);
            var yawDelta = SignedDelta(desiredYaw - run.Yaw);
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Look(time, yawDelta);
            Hold(FlowKey.Up, true);
            _flow.StepOneTick();
            Hold(FlowKey.Up, false);

            var dx = _targetX - run.PlayerX;
            var dz = _targetZ - run.PlayerZ;
            if ((dx * dx) + (dz * dz) < 512 * 512)
            {
                _hasTarget = false;
            }
        }

        private void Decide(EchoRun run)
        {
            // 右・前・左・後ろの順に反響で開けている方向を探す（右手法）。
            var cellX = Maze.CellOf(run.PlayerX);
            var cellZ = Maze.CellOf(run.PlayerZ);
            foreach (var turn in new[] { 1, 0, 3, 2 })
            {
                var heading = (_heading + turn) % 4;
                var yaw = heading * (65536 / 4);
                if (run.Echo(yaw) <= Maze.CellUnits * 3 / 4)
                {
                    continue;
                }

                _heading = heading;
                var (dx, dz) = Direction(heading);
                _targetX = Maze.CenterOf(cellX + dx);
                _targetZ = Maze.CenterOf(cellZ + dz);
                _hasTarget = true;
                return;
            }

            _failures.Add("行き止まりで方向が決められない");
            Done = true;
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

        private void Hold(FlowKey key, bool down)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, down, 90);
        }

        private void Tap(FlowKey key)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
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
