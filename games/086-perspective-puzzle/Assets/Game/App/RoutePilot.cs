using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役の 1 Tick の操作。</summary>
    public struct PilotInput
    {
        public int Forward { get; set; }

        public int Right { get; set; }

        public bool Jump { get; set; }

        public bool Use { get; set; }
    }

    /// <summary>解答の 1 手順。毎 Tick <see cref="Act"/> が呼ばれ、終わったら true を返す。</summary>
    public abstract class RouteStep
    {
        public abstract string Name { get; }

        /// <summary>この手順を諦める Tick 数。</summary>
        public virtual int TickLimit => 900;

        /// <summary>向きを合わせ終えて、次の Tick に操作を送る（撮影が構えた姿を写す）。</summary>
        public virtual bool Aiming => false;

        public virtual void Begin(RoutePilot pilot)
        {
        }

        public abstract bool Act(RoutePilot pilot, ref PilotInput input);
    }

    /// <summary>
    /// 解答の手順を実際の Flow に入力として送る操縦役。テスト・撮影で共有する（遊ぶ人には出さない）。
    /// 送った掴む・離すは、次の照合で Flow が返した結果と種類・箱まで一致することを確かめる。
    /// </summary>
    public sealed class RoutePilot
    {
        private readonly PerspectiveFlow _flow;
        private readonly Func<int, IReadOnlyList<RouteStep>> _routes;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;
        private readonly List<Intent> _intents = new();
        private IReadOnlyList<RouteStep> _steps = Array.Empty<RouteStep>();
        private int _match = -1;
        private int _room = -1;
        private int _resets = -1;
        private int _stepIndex;
        private int _stepTicks;
        private bool _stepBegun;
        private bool _gaveUp;

        public RoutePilot(PerspectiveFlow flow, Func<int, IReadOnlyList<RouteStep>>? routes = null)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _routes = routes ?? RouteBook.For;
            _failuresView = _failures.AsReadOnly();
        }

        public PerspectiveFlow Flow => _flow;

        public PuzzleRoom Room => _flow.Room ?? throw new InvalidOperationException("区画がありません。");

        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>送った掴む・離すの数。</summary>
        public int Sent { get; private set; }

        /// <summary>結果を照合して期待どおりだった数。</summary>
        public int Verified { get; private set; }

        /// <summary>次の照合を待っている操作（種類と箱）。</summary>
        public (ActionKind Kind, int Box)? Expected { get; set; }

        public string? CurrentStep => _stepIndex < _steps.Count ? _steps[_stepIndex].Name : null;

        /// <summary>今の手順が向きを合わせ終えて、次の Tick に操作を送る。</summary>
        public bool Aiming => _stepIndex < _steps.Count && _steps[_stepIndex].Aiming;

        /// <summary>照合がすべて済み、失敗がない。</summary>
        public bool Clean => _failures.Count == 0 && Expected == null && Sent == Verified;

        /// <summary>視点をそのまま向ける（人がマウスで向けるのと同じ Flow.Look を使う）。</summary>
        public void LookAt(Vec3i point)
        {
            ViewAngle.LookAt(Room.Eye, point, out var yaw, out var pitch);
            SetView(yaw, pitch);
        }

        public void SetView(int yaw, int pitch)
        {
            _flow.Look(yaw - _flow.Yaw, pitch - _flow.Pitch);
        }

        public void Fail(string reason)
        {
            _failures.Add($"区画 {_flow.RoomIndex + 1} / {CurrentStep ?? "-"}：{reason}");
            _gaveUp = true;
        }

        /// <summary>1 Tick 分の操作を送る。Flow が進まなければ false。</summary>
        public bool Step()
        {
            if (!_flow.IsRunning)
            {
                return false;
            }

            if (_flow.Screen != PerspectiveScreen.Playing)
            {
                return _flow.StepTick(0, 0);
            }

            var room = Room;
            if (_flow.Match != _match || _flow.RoomIndex != _room || _flow.Records[_flow.RoomIndex].Resets != _resets)
            {
                _match = _flow.Match;
                _room = _flow.RoomIndex;
                _resets = _flow.Records[_room].Resets;
                _steps = _routes(_room);
                _stepIndex = 0;
                _stepTicks = 0;
                _stepBegun = false;
                _gaveUp = false;
                Expected = null;
            }

            PilotInput input = default;
            if (!_gaveUp && _stepIndex < _steps.Count)
            {
                var step = _steps[_stepIndex];
                if (!_stepBegun)
                {
                    _stepBegun = true;
                    step.Begin(this);
                }

                if (!_gaveUp && step.Act(this, ref input))
                {
                    _stepIndex++;
                    _stepTicks = 0;
                    _stepBegun = false;
                }
                else if (++_stepTicks > step.TickLimit)
                {
                    Fail($"{step.TickLimit} Tick で終わらなかった");
                }
            }

            _intents.Clear();
            if (input.Jump)
            {
                _intents.Add(new(IntentKind.Jump, _flow.Yaw, _flow.Pitch));
            }

            if (input.Use)
            {
                if (Expected == null)
                {
                    Fail("期待する結果を決めずに操作を送った");
                }

                _intents.Add(new(IntentKind.Use, _flow.Yaw, _flow.Pitch));
                Sent++;
            }

            var stepped = _flow.StepTick(input.Forward, input.Right, _intents);
            if (input.Use)
            {
                Verify();
            }

            return stepped;
        }

        /// <summary>試合の後に、照合されずに残った操作を失敗に数える。</summary>
        public void Finish()
        {
            if (Expected != null)
            {
                _failures.Add($"照合されなかった操作：{Expected.Value.Kind} {Expected.Value.Box}");
                Expected = null;
            }

            if (Sent != Verified)
            {
                _failures.Add($"送った {Sent} 件のうち {Verified} 件しか照合できなかった");
            }
        }

        private void Verify()
        {
            var expected = Expected;
            Expected = null;
            if (expected == null)
            {
                return;
            }

            var results = _flow.LastResults;
            if (results.Count != 1)
            {
                Fail($"結果が {results.Count} 件（1 件を期待）");
                return;
            }

            var result = results[0];
            if (!result.Accepted || result.Kind != expected.Value.Kind || result.Box != expected.Value.Box)
            {
                Fail($"{expected.Value.Kind} {expected.Value.Box} を期待したが {result.Kind} {result.Box} {result.Refusal}");
                return;
            }

            Verified++;
        }
    }
}
