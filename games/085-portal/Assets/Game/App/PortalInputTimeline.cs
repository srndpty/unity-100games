using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum MovementKey { Right, Left, Forward, Back }

    public sealed class PortalInputTimeline<T> where T : struct
    {
        public const int TickRate = 60;
        public const int FrameTickLimit = 6;
        public const int PendingActionLimit = 32;

        private readonly List<(double Time, MovementKey? Key, bool Down, T Command, bool Keep)> _events = new();
        private readonly bool[] _held = new bool[4];
        private double _origin;
        private long _tick;
        private int _next;
        private int _pendingActions;

        public void Reset(double now, bool right, bool left, bool forward, bool back)
        {
            _origin = now;
            _tick = 0;
            _next = 0;
            _pendingActions = 0;
            _events.Clear();
            _held[(int)MovementKey.Right] = right;
            _held[(int)MovementKey.Left] = left;
            _held[(int)MovementKey.Forward] = forward;
            _held[(int)MovementKey.Back] = back;
        }

        public void Move(double time, MovementKey key, bool down) => Insert((time, key, down, default, true));

        public bool Command(double time, T command, bool keepWhenSkipping = false)
        {
            if (!double.IsFinite(time) || (!keepWhenSkipping && _pendingActions == PendingActionLimit))
            {
                return false;
            }

            if (!keepWhenSkipping)
            {
                _pendingActions++;
            }

            Insert((time, null, false, command, keepWhenSkipping));
            return true;
        }

        public void Preview(double now, Action<T> visit)
        {
            for (var i = _next; i < _events.Count && _events[i].Time <= now; i++)
            {
                var item = _events[i];
                if (!item.Key.HasValue && item.Keep)
                {
                    visit(item.Command);
                }
            }
        }

        public double Advance(double now, Action<T> apply, Func<int, int, bool> step)
        {
            var due = Math.Floor((now - _origin) * TickRate - _tick);
            var dropped = Math.Max(0, due - FrameTickLimit);
            if (dropped > 0)
            {
                // Drop the oldest ticks. Keep movement and look state across the skipped interval.
                _origin += dropped / TickRate;
                Consume(_origin + _tick / (double)TickRate, apply, skipping: true);
            }

            for (var i = 0; i < FrameTickLimit; i++)
            {
                var deadline = _origin + (_tick + 1) / (double)TickRate;
                if (deadline > now)
                {
                    break;
                }

                Consume(deadline, apply, skipping: false);
                _tick++;
                if (!step(Axis(MovementKey.Right, MovementKey.Left), Axis(MovementKey.Forward, MovementKey.Back)))
                {
                    break;
                }
            }

            _events.RemoveRange(0, _next);
            _next = 0;
            return dropped;
        }

        private int Axis(MovementKey positive, MovementKey negative) =>
            Convert.ToInt32(_held[(int)positive]) - Convert.ToInt32(_held[(int)negative]);

        private void Consume(double time, Action<T> apply, bool skipping)
        {
            while (_next < _events.Count && _events[_next].Time <= time)
            {
                var input = _events[_next++];
                if (input.Key.HasValue)
                {
                    _held[(int)input.Key.Value] = input.Down;
                }
                else
                {
                    if (!input.Keep)
                    {
                        _pendingActions--;
                    }

                    if (!skipping || input.Keep)
                    {
                        apply(input.Command);
                    }
                }
            }
        }

        private void Insert((double Time, MovementKey? Key, bool Down, T Command, bool Keep) input)
        {
            if (!double.IsFinite(input.Time))
            {
                return;
            }

            var index = _events.Count;
            while (index > _next && input.Time < _events[index - 1].Time)
            {
                index--;
            }

            _events.Insert(index, input);
        }
    }
}
