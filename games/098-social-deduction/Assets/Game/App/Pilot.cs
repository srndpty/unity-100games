using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>自動操縦。AI 対戦で1試合を決着させる。</summary>
    public sealed class Pilot
    {
        private readonly DeductionFlow _flow;
        private readonly List<string> _failures = new();
        private int _cooldown;

        public Pilot(DeductionFlow flow) => _flow = flow;

        public IReadOnlyList<string> Failures => _failures;

        public bool Done => _flow.Screen == FlowScreen.Result;

        /// <summary>1 試合を決着まで進める上限の Tick 数（15 分）。</summary>
        public const int MaxSteps = 60 * 900;

        /// <summary>結果画面まで進める。上限を超えたら失敗を記録して止める。</summary>
        public void RunToEnd()
        {
            for (var i = 0; i < MaxSteps && !Done; i++)
            {
                Step();
            }

            if (!Done)
            {
                _failures.Add("上限の Tick 数までに決着しない");
            }
        }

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

            if (--_cooldown > 0)
            {
                _flow.StepOneTick();
                return;
            }

            _cooldown = 20;
            var view = _flow.View;
            switch (view.Phase)
            {
                case Phase.Action:
                    ActInRoom(view);
                    break;
                case Phase.Meeting:
                    Tap(FlowKey.Button1);
                    break;
                case Phase.Voting:
                    if (!view.IHaveVoted)
                    {
                        var target = 1;
                        while (target < 4 && !view.Players[target].Alive)
                        {
                            target++;
                        }

                        if (target < 4)
                        {
                            Tap((FlowKey)((int)FlowKey.Button1 + target));
                        }
                    }
                    else
                    {
                        _flow.StepOneTick();
                    }

                    break;
                default:
                    _flow.StepOneTick();
                    break;
            }
        }

        public bool Finish()
        {
            if (_flow.Screen != FlowScreen.Result || !_flow.View.Finished)
            {
                _failures.Add("試合が決着していない");
                return false;
            }

            return true;
        }

        private void ActInRoom(PlayerView view)
        {
            var myRoom = view.Players[view.Me].Room;
            if (view.IAmImpostor)
            {
                Tap(view.KillCooldownLeft <= 0 ? FlowKey.Kill : FlowKey.Button2);
                return;
            }

            foreach (var player in view.Players)
            {
                if (player.HasBody && player.Room == myRoom)
                {
                    Tap(FlowKey.Report);
                    return;
                }
            }

            foreach (var task in view.MyTasks)
            {
                if (!task.Done)
                {
                    Tap(task.Room == myRoom
                        ? FlowKey.Task
                        : (FlowKey)((int)FlowKey.Button1 + task.Room));
                    return;
                }
            }

            _flow.StepOneTick();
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
        public static List<string> Check(DeductionConfig config)
        {
            var problems = new List<string>();
            if (config.MeetingTicks < 60 * 10)
            {
                problems.Add("会議時間が短すぎます。");
            }

            if (config.VotingTicks < 60 * 5)
            {
                problems.Add("投票時間が短すぎます。");
            }

            return problems;
        }
    }
}
