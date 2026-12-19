using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>自動操縦。Core 上で解法 A を通し、解法 B も別世界で検証する。</summary>
    public sealed class Pilot
    {
        private readonly ShrineFlow _flow;
        private readonly List<string> _failures = new();
        private int _step;

        public Pilot(ShrineFlow flow) => _flow = flow;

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

            switch (_step++)
            {
                case 0:
                    _flow.SelectEffect(Effect.Electric);
                    _flow.ApplyEffect(Shrine.MetalBox);
                    break;
                case 1:
                    _flow.SelectEffect(Effect.Water);
                    _flow.ApplyEffect(Shrine.Plank);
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
                _failures.Add("祭壇に到達していない");
                return false;
            }

            if (!VerifySolutionB())
            {
                _failures.Add("解法Bが成立しない");
                return false;
            }

            return _failures.Count == 0;
        }

        private static bool VerifySolutionB()
        {
            var shrine = new Shrine(new SystemicConfig { BurnTicks = 2 });
            shrine.World.Apply(Shrine.Bridge, Effect.Fire);
            shrine.World.Advance();
            shrine.World.Advance();
            shrine.World.Apply(Shrine.Plank, Effect.Water);
            shrine.World.Apply(Shrine.Channel, Effect.Electric);
            return shrine.CanReachAltar;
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
        public static List<string> Check(SystemicConfig config)
        {
            var problems = new List<string>();
            if (config.MaxChainDepth < 3)
            {
                problems.Add("連鎖の深さが浅すぎます。");
            }

            return problems;
        }
    }
}
