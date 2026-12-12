using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum PlatformerScreen { Title, Playing, Paused, Cleared }

    public enum PlatformerKey { Forward, Back, Left, Right, Jump }

    public readonly struct MoveIntent
    {
        public MoveIntent(int right, int forward, bool jump, float lookX, float lookY)
        {
            Right = right;
            Forward = forward;
            Jump = jump;
            LookX = lookX;
            LookY = lookY;
        }

        public int Right { get; }
        public int Forward { get; }
        public bool Jump { get; }
        public float LookX { get; }
        public float LookY { get; }
    }

    public sealed class PlatformerFlow
    {
        public const int TickRate = 60;
        public const int MaxTicksPerAdvance = 8;
        private readonly List<(double Time, PlatformerKey? Key, bool Down, float LookX, float LookY)> _events = new();
        private readonly bool[] _held = new bool[5];
        private int _nextEvent;
        private double _origin;
        private bool _focused = true;

        public PlatformerScreen Screen { get; private set; }
        public PlatformerRound Round { get; private set; } = new();
        public long DroppedTicks { get; private set; }

        public bool Toggle(double now)
        {
            ValidateTime(now);
            if (!_focused)
            {
                return false;
            }

            ClearInput();
            if (Screen == PlatformerScreen.Playing)
            {
                Screen = PlatformerScreen.Paused;
                return false;
            }

            var restart = Screen != PlatformerScreen.Paused;
            if (restart)
            {
                Round = new();
                DroppedTicks = 0;
            }

            _origin = now - Round.Ticks / (double)TickRate;
            Screen = PlatformerScreen.Playing;
            return restart;
        }

        public void SetFocus(bool value)
        {
            _focused = value;
            if (!value && Screen == PlatformerScreen.Playing)
            {
                Screen = PlatformerScreen.Paused;
                ClearInput();
            }
        }

        public void SynchronizeKeys(bool forward, bool back, bool left, bool right, bool jumpHeld)
        {
            _held[(int)PlatformerKey.Forward] = forward;
            _held[(int)PlatformerKey.Back] = back;
            _held[(int)PlatformerKey.Left] = left;
            _held[(int)PlatformerKey.Right] = right;
            // 押されたまま再開したジャンプは、次の解放まで新規押下にしない。
            _held[(int)PlatformerKey.Jump] = jumpHeld;
        }

        public void Enqueue(double time, PlatformerKey key, bool down)
        {
            if (Screen == PlatformerScreen.Playing && double.IsFinite(time) && (uint)key < _held.Length)
            {
                Insert((time, key, down, 0, 0));
            }
        }

        public void EnqueueLook(double time, float x, float y)
        {
            if (Screen == PlatformerScreen.Playing && double.IsFinite(time)
                && float.IsFinite(x) && float.IsFinite(y))
            {
                Insert((time, null, false, x, y));
            }
        }

        public void Advance(double now, Action<MoveIntent> move)
        {
            ValidateTime(now);
            if (Screen != PlatformerScreen.Playing)
            {
                return;
            }

            var pendingTicks = (now - _origin) * TickRate - Round.Ticks;
            var whole = Math.Floor(pendingTicks);
            if (whole > MaxTicksPerAdvance)
            {
                var dropped = whole - MaxTicksPerAdvance;
                DroppedTicks = dropped >= long.MaxValue - DroppedTicks
                    ? long.MaxValue
                    : DroppedTicks + (long)dropped;
                var fraction = double.IsFinite(pendingTicks) ? pendingTicks - whole : 0;
                _origin = now - (Round.Ticks + MaxTicksPerAdvance + fraction) / TickRate;
                // 破棄区間の保持キーだけ反映し、ジャンプや旋回のような一回限りの入力は捨てる。
                Consume(_origin + Round.Ticks / (double)TickRate);
            }

            for (var count = 0; count < MaxTicksPerAdvance
                && Screen == PlatformerScreen.Playing && Round.Ticks < int.MaxValue; count++)
            {
                var tickTime = _origin + (Round.Ticks + 1) / (double)TickRate;
                if (tickTime > now)
                {
                    break;
                }

                var (jump, lookX, lookY) = Consume(tickTime);
                Round.Tick();
                move(new MoveIntent(
                    Convert.ToInt32(_held[(int)PlatformerKey.Right]) - Convert.ToInt32(_held[(int)PlatformerKey.Left]),
                    Convert.ToInt32(_held[(int)PlatformerKey.Forward]) - Convert.ToInt32(_held[(int)PlatformerKey.Back]),
                    jump, lookX, lookY));
                if (Round.Cleared)
                {
                    Screen = PlatformerScreen.Cleared;
                    ClearInput();
                }
            }

            _events.RemoveRange(0, _nextEvent);
            _nextEvent = 0;
        }

        private static void ValidateTime(double now)
        {
            if (!double.IsFinite(now))
            {
                throw new ArgumentOutOfRangeException(nameof(now));
            }
        }

        private void Insert((double Time, PlatformerKey? Key, bool Down, float LookX, float LookY) input)
        {
            var index = _events.Count;
            while (index > _nextEvent && input.Time < _events[index - 1].Time)
            {
                index--;
            }

            _events.Insert(index, input);
        }

        private (bool Jump, float LookX, float LookY) Consume(double time)
        {
            var jump = false;
            var x = 0f;
            var y = 0f;
            while (_nextEvent < _events.Count && _events[_nextEvent].Time <= time)
            {
                var input = _events[_nextEvent++];
                if (input.Key is PlatformerKey key)
                {
                    jump |= key == PlatformerKey.Jump && input.Down && !_held[(int)key];
                    _held[(int)key] = input.Down;
                }
                else
                {
                    x += input.LookX;
                    y += input.LookY;
                }
            }

            return (jump, x, y);
        }

        private void ClearInput()
        {
            _events.Clear();
            _nextEvent = 0;
            Array.Clear(_held, 0, _held.Length);
        }
    }
}
