using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役。課題ごとに決まった構造を編集入力で組み、実行して 3 課題を達成する。
    /// </summary>
    public sealed class Pilot
    {
        private readonly ContraptionFlow _flow;
        private readonly List<string> _failures = new();
        private int _builtFor = -1;

        public Pilot(ContraptionFlow flow)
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
                if (++guard > 60 * 600)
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
            if (!_flow.AllCleared)
            {
                _failures.Add("全課題を達成していない");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Edit, "編集に入らない");
                    break;
                case FlowScreen.Edit:
                    Build();
                    Tap(FlowKey.ToggleRun);
                    Expect(_flow.Screen == FlowScreen.Run, $"課題 {_flow.Challenge + 1} が実行できない");
                    if (_flow.Screen != FlowScreen.Run)
                    {
                        Done = true;
                    }

                    break;
                case FlowScreen.Run:
                    DriveTick();
                    break;
                case FlowScreen.Result:
                    Done = true;
                    break;
                default:
                    Tap(FlowKey.Back);
                    break;
            }
        }

        private void DriveTick()
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, FlowKey.Right, true, 90);
            var thrust = _flow.Challenge == 2 &&
                _flow.Simulation?.CoreParticle()?.X > 20 * 4096;
            _flow.Key(time, FlowKey.Up, thrust, 91);
            _flow.StepOneTick();
            var after = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(after, FlowKey.Right, false, 90);
            _flow.Key(after, FlowKey.Up, false, 91);
        }

        private void Build()
        {
            if (_builtFor == _flow.Challenge)
            {
                return;
            }

            _builtFor = _flow.Challenge;
            var design = Design(_flow.Challenge);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    var part = design.At(x, y);
                    if (part == Part.Empty || _flow.Machine.At(x, y) == part)
                    {
                        continue;
                    }

                    Tap((FlowKey)((int)FlowKey.Digit1 + (int)part - 1));
                    var time = _flow.TimeOf(_flow.Tick) + 0.001;
                    _flow.CellClick(time, x, y, false);
                    _flow.StepOneTick();
                }
            }

            Expect(_flow.Machine.Unconnected().Count == 0, "未接続の部品がある");
            Expect(
                _flow.Machine.TotalCost() <= Challenges.Budget(_flow.Challenge), "予算超過");
        }

        internal static Machine Design(int challenge)
        {
            var machine = new Machine();
            machine.Place(2, 0, Part.Wheel);
            machine.Place(6, 0, Part.Wheel);
            for (var x = 3; x <= 5; x++)
            {
                machine.Place(x, 0, Part.Wood);
            }

            for (var x = 2; x <= 6; x++)
            {
                machine.Place(x, 1, Part.Wood);
            }

            machine.Place(3, 2, Part.Wood);
            machine.Place(5, 2, Part.Wood);
            machine.Place(4, 2, Part.Core);
            if (challenge == 1)
            {
                machine.Place(2, 2, Part.Wood);
                machine.Place(6, 2, Part.Wood);
                machine.Place(4, 0, Part.Wheel);
            }

            if (challenge == 2)
            {
                machine.Place(3, 2, Part.Balloon);
                machine.Place(5, 2, Part.Balloon);
                machine.Place(3, 3, Part.Balloon);
                machine.Place(4, 3, Part.Balloon);
                machine.Place(5, 3, Part.Balloon);
                machine.Place(4, 4, Part.Propeller);
            }

            return machine;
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
        public static List<string> Check(ContraptionConfig config)
        {
            var failures = new List<string>();
            for (var challenge = 0; challenge < config.ChallengeCount; challenge++)
            {
                var design = Pilot.Design(challenge);
                if (design.TotalCost() > Challenges.Budget(challenge))
                {
                    failures.Add($"課題 {challenge + 1} の見本が予算超過");
                }

                if (design.Unconnected().Count > 0)
                {
                    failures.Add($"課題 {challenge + 1} の見本に未接続部品");
                }
            }

            return failures;
        }
    }
}
