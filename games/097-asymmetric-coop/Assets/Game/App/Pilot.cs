using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役。仮想相手モード（図書係）で3問を完走する。
    /// 入力は通常のキー経路だけを使う。
    /// </summary>
    public sealed class Pilot
    {
        private readonly CoopFlow _flow;
        private readonly List<string> _failures = new();
        private int _cooldown;

        public Pilot(CoopFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (flow.Screen != FlowScreen.Title)
            {
                throw new InvalidOperationException("操縦役はタイトルから始める。");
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
            if (!Done || _flow.Screen != FlowScreen.Result || !_flow.View.Won)
            {
                _failures.Add("脱出できていない");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Play && _flow.Mode == MatchMode.VirtualLibrarian,
                        "仮想相手（図書係）で対戦に入らない");
                    Done = _failures.Count > 0;
                    break;
                case FlowScreen.Play:
                    PlayTick();
                    break;
                case FlowScreen.Result:
                    Done = true;
                    break;
                default:
                    Tap(FlowKey.Back);
                    break;
            }
        }

        private void PlayTick()
        {
            if (--_cooldown > 0)
            {
                _flow.StepOneTick();
                return;
            }

            _cooldown = 30;
            var view = _flow.View;
            switch (view.Puzzle)
            {
                case 1 when !view.MyConfirm:
                    Tap(FlowKey.Confirm);
                    return;
                case 2 when view.MySwitchProgress < 4:
                    Tap(ButtonKey(view.MySwitchOrder[view.MySwitchProgress]));
                    return;
                default:
                    _flow.StepOneTick();
                    return;
            }
        }

        private static FlowKey ButtonKey(int index) => index switch
        {
            0 => FlowKey.Button1,
            1 => FlowKey.Button2,
            2 => FlowKey.Button3,
            _ => FlowKey.Button4,
        };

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
        public static List<string> Check(CoopConfig config)
        {
            var failures = new List<string>();
            if (config.ConfirmWindowTicks < 30)
            {
                failures.Add("同時確定の窓が狭すぎる");
            }

            return failures;
        }
    }
}
