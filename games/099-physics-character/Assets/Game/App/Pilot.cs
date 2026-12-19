using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 自動操縦。物理完走ではなく、掴み状態機械と進行の通しを検証する。
    /// 実プレイ完走は人間側で確認する。
    /// </summary>
    public sealed class Pilot
    {
        private readonly GripFlow _flow;
        private readonly List<string> _failures = new();
        private int _step;

        public Pilot(GripFlow flow) => _flow = flow;

        public IReadOnlyList<string> Failures => _failures;

        public bool Done => _flow.Screen == FlowScreen.Result;

        public void Step()
        {
            if (Done)
            {
                return;
            }

            if (_flow.Screen == FlowScreen.Title)
            {
                Tap(FlowKey.Confirm);
                return;
            }

            if (_flow.Screen != FlowScreen.Play)
            {
                _flow.StepOneTick();
                return;
            }

            var session = _flow.Session;
            switch (_step++)
            {
                case 0:
                    if (!session.PressGrip(Hand.Left, 1, new GripObservation(true, 1f, 0f)))
                    {
                        _failures.Add("左手で掴めない");
                    }

                    break;
                case 1:
                    session.ReleaseGrip(Hand.Left);
                    _flow.ObserveSwitch(true);
                    break;
                case 2:
                    _flow.ObserveSection(0);
                    break;
                case 3:
                    session.PressGrip(Hand.Left, 2, new GripObservation(true, 1f, 0f));
                    session.PressGrip(Hand.Right, 3, new GripObservation(true, 1f, 0f));
                    break;
                case 4:
                    session.ReleaseGrip(Hand.Left);
                    session.ReleaseGrip(Hand.Right);
                    _flow.ObserveSection(1);
                    break;
                case 5:
                    _flow.ObserveSection(2);
                    break;
                default:
                    _flow.StepOneTick();
                    break;
            }

            _flow.StepOneTick();
        }

        public bool Finish()
        {
            if (_flow.Screen != FlowScreen.Result || !_flow.Session.Finished)
            {
                _failures.Add("クリアしていない");
                return false;
            }

            return _failures.Count == 0;
        }

        private void Tap(FlowKey key)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, true, (int)key + 1);
            _flow.Key(time, key, false, (int)key + 1);
            _flow.StepOneTick();
        }
    }

    public static class Playability
    {
        public static List<string> Check(GripConfig config)
        {
            var problems = new List<string>();
            if (config.ReachDistance < 0.8f)
            {
                problems.Add("掴める距離が短すぎます。");
            }

            return problems;
        }
    }
}
