using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役。仮想相手モードでボールを追い続け、試合を終わらせる。
    /// 入力は通常のキー経路だけを使う。
    /// </summary>
    public sealed class Pilot
    {
        private readonly RallyFlow _flow;
        private readonly List<string> _failures = new();
        private readonly HashSet<FlowKey> _held = new();

        public Pilot(RallyFlow flow)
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
            if (_flow.Screen != FlowScreen.Result)
            {
                _failures.Add("結果画面まで進んでいない");
            }

            if (_flow.HashMismatch)
            {
                _failures.Add("ハッシュ不一致が出た");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Play, "対戦に入らない");
                    break;
                case FlowScreen.Play:
                    PlayTick();
                    break;
                case FlowScreen.SyncFailed:
                    _failures.Add(_flow.MatchNotice ?? "同期失敗");
                    Done = true;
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
            var state = _flow.Session.State;
            var aim = ((state.LeftScore + state.RightScore) % 2 == 0 ? 6 : -6) * PongMatch.Scale;
            var target = state.BallVx < 0 ? state.BallY + aim : PongMatch.FieldHeight / 2;
            SetHeld(FlowKey.Up, target > state.LeftY + PongMatch.Scale);
            SetHeld(FlowKey.Down, target < state.LeftY - PongMatch.Scale);
            _flow.StepOneTick();
        }

        private void SetHeld(FlowKey key, bool down)
        {
            if (down == _held.Contains(key))
            {
                return;
            }

            if (down)
            {
                _held.Add(key);
            }
            else
            {
                _held.Remove(key);
            }

            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, down, 90 + (int)key);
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

    /// <summary>開始時点で対戦できるかを見る静的な前提検査。</summary>
    public static class Playability
    {
        public static List<string> Check(PongConfig config)
        {
            var failures = new List<string>();
            if (config.SnapshotCapacity <= config.InputDelayTicks + 16)
            {
                failures.Add("スナップショット容量が入力遅延に対して小さい");
            }

            return failures;
        }
    }
}
