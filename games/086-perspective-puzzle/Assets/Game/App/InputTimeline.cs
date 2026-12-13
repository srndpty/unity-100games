using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum MoveKey
    {
        Right,
        Left,
        Forward,
        Back,
    }

    /// <summary>
    /// 発生時刻の付いた入力を 60 Hz の Tick に割り当てる（085 の PortalInputTimeline と同じ方式）。
    /// 移動キーの押下・解放は押している状態として、単発の操作と視点の変化はその時刻を含む Tick に効かせる。
    /// 1 フレームの Tick は <see cref="FrameTickLimit"/> までで、超えた古い区間は飛ばす（押している状態と視点は追従し、単発の操作は捨てる）。
    /// </summary>
    public sealed class InputTimeline<T>
        where T : struct
    {
        public const int TickRate = 60;
        public const int FrameTickLimit = 6;
        public const int PendingActionLimit = 32;

        private readonly List<Input> _events = new();
        private readonly bool[] _held = new bool[4];
        private double _origin;
        private long _tick;
        private int _next;
        private int _pendingActions;

        public int PendingActions => _pendingActions;

        /// <summary>時計を <paramref name="now"/> から始め直し、溜まった入力と押している状態を捨てる。</summary>
        public void Reset(double now)
        {
            _origin = now;
            _tick = 0;
            _next = 0;
            _pendingActions = 0;
            _events.Clear();
            Array.Clear(_held, 0, _held.Length);
        }

        /// <summary>
        /// 時計は保ったまま、まだ当てていない単発の操作と視点の変化を捨てる。移動キーの押下・解放は残し、次の Tick から当てる
        /// （捨てると、画面が変わった直後に離したキーが押したままになる）。
        /// </summary>
        public void DropPendingActions()
        {
            _events.RemoveAll(input => input.Kind != InputKind.Move);
            _next = 0;
            _pendingActions = 0;
        }

        public void Move(double time, MoveKey key, bool down) => Insert(new(time, InputKind.Move, key, down, default, default));

        /// <summary>視点の変化（角度の差分）。<paramref name="tag"/> は当てるときにそのまま返す（呼び出し側が古い変化を見分ける）。</summary>
        public void Look(double time, int deltaYaw, int deltaPitch, int tag) =>
            Insert(new(time, InputKind.Look, default, false, default, (deltaYaw, deltaPitch, tag)));

        public bool Command(double time, T command)
        {
            if (!double.IsFinite(time) || _pendingActions >= PendingActionLimit)
            {
                return false;
            }

            _pendingActions++;
            Insert(new(time, InputKind.Command, default, false, command, default));
            return true;
        }

        /// <summary>
        /// <paramref name="now"/> までの Tick を進める。各 Tick の前にその Tick までの入力を <paramref name="apply"/> に渡し、
        /// <paramref name="step"/>（横、前後）が false を返したら止める。視点の変化は <paramref name="look"/> に渡す。飛ばした Tick の数を返す。
        /// </summary>
        public double Advance(double now, Action<T> apply, Func<int, int, bool> step, Action<int, int, int>? look = null)
        {
            if (apply == null || step == null)
            {
                throw new ArgumentNullException(apply == null ? nameof(apply) : nameof(step));
            }

            var due = Math.Floor(((now - _origin) * TickRate) - _tick);
            var dropped = Math.Max(0, due - FrameTickLimit);
            if (dropped > 0)
            {
                _origin += dropped / TickRate;
                Consume(_origin + (_tick / (double)TickRate), apply, look, skipping: true);
            }

            for (var i = 0; i < FrameTickLimit; i++)
            {
                var deadline = _origin + ((_tick + 1) / (double)TickRate);
                if (deadline > now)
                {
                    break;
                }

                Consume(deadline, apply, look, skipping: false);
                _tick++;
                if (!step(Axis(MoveKey.Right, MoveKey.Left), Axis(MoveKey.Forward, MoveKey.Back)))
                {
                    break;
                }
            }

            _events.RemoveRange(0, _next);
            _next = 0;
            return dropped;
        }

        private int Axis(MoveKey positive, MoveKey negative) =>
            (_held[(int)positive] ? 1 : 0) - (_held[(int)negative] ? 1 : 0);

        private void Consume(double time, Action<T> apply, Action<int, int, int>? look, bool skipping)
        {
            while (_next < _events.Count && _events[_next].Time <= time)
            {
                var input = _events[_next++];
                switch (input.Kind)
                {
                    case InputKind.Move:
                        _held[(int)input.Key] = input.Down;
                        break;
                    case InputKind.Look:
                        look?.Invoke(input.Look.Yaw, input.Look.Pitch, input.Look.Tag);
                        break;
                    default:
                        _pendingActions--;
                        if (!skipping)
                        {
                            apply(input.Command);
                        }

                        break;
                }
            }
        }

        private void Insert(Input input)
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

        private enum InputKind
        {
            Move,
            Command,
            Look,
        }

        private readonly struct Input
        {
            public Input(double time, InputKind kind, MoveKey key, bool down, T command, (int Yaw, int Pitch, int Tag) look)
            {
                Time = time;
                Kind = kind;
                Key = key;
                Down = down;
                Command = command;
                Look = look;
            }

            public double Time { get; }

            public InputKind Kind { get; }

            public MoveKey Key { get; }

            public bool Down { get; }

            public T Command { get; }

            public (int Yaw, int Pitch, int Tag) Look { get; }
        }
    }
}
