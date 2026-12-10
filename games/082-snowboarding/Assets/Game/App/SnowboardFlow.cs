using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面遷移・固定 Tick 蓄積・フォーカス管理・開始時誤ジャンプ抑止を統括するアプリ層フロー。
    /// </summary>
    public sealed class SnowboardFlow
    {
        public const double FixedDeltaSeconds = 1.0 / SnowboardConfig.TicksPerSecond;
        public const int MaxTicksPerAdvance = 6;

        private readonly List<RunEvent> _frameEvents = new();
        private readonly List<TimedKeyEvent> _timedQueue = new();
        private readonly bool[] _keyStates = new bool[12];
        private double _accumulatorSeconds;
        private double _clockSeconds;
        private bool _clockInitialized;
        private bool _pendingJumpPress;
        private bool _suppressJumpUntilRelease;
        private bool _hasFocus = true;

        public SnowboardFlow(SnowboardConfig config, uint initialSeed = 82001u)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            Rules = config.BuildRules();
            NextSeed = initialSeed == 0 ? 1u : initialSeed;
            Screen = AppScreen.Title;
            Run = new SnowboardRun(Rules, NextSeed);
        }

        public SnowboardRules Rules { get; }

        public AppScreen Screen { get; private set; }

        public SnowboardRun Run { get; private set; }

        public int MatchId { get; private set; }

        public uint NextSeed { get; private set; }

        public bool HasFocus => _hasFocus;

        /// <summary>1 フレームの Tick 上限を超過して切り捨てた累計 Tick 数。</summary>
        public int DroppedTicks { get; private set; }

        public IReadOnlyList<RunEvent> FrameEvents => _frameEvents;

        /// <summary>新しいランを開始する（1 試合 = 1 シード）。</summary>
        public void StartRun(uint? explicitSeed = null, bool jumpCurrentlyHeld = false)
        {
            var seed = explicitSeed ?? NextSeed;
            NextSeed = seed + 1u == 0 ? 1u : seed + 1u;
            MatchId++;
            Run = new SnowboardRun(Rules, seed);
            Screen = AppScreen.Playing;
            _accumulatorSeconds = 0.0;
            DroppedTicks = 0;
            _pendingJumpPress = false;
            _suppressJumpUntilRelease = jumpCurrentlyHeld;
            ResetTimedInputs();
            _frameEvents.Clear();
        }

        public void ReturnToTitle()
        {
            Screen = AppScreen.Title;
            _accumulatorSeconds = 0.0;
            DroppedTicks = 0;
            _pendingJumpPress = false;
            _suppressJumpUntilRelease = false;
            ResetTimedInputs();
            _frameEvents.Clear();
            Run = new SnowboardRun(Rules, NextSeed);
        }

        public void Pause()
        {
            if (Screen == AppScreen.Playing)
            {
                Screen = AppScreen.Paused;
                _pendingJumpPress = false;
                ResetTimedInputs();
            }
        }

        public bool TryResume(bool jumpCurrentlyHeld = false)
        {
            if (Screen != AppScreen.Paused || !_hasFocus)
            {
                return false;
            }

            Screen = AppScreen.Playing;
            _pendingJumpPress = false;
            _suppressJumpUntilRelease = jumpCurrentlyHeld;
            ResetTimedInputs();
            return true;
        }

        /// <summary>ウィンドウフォーカスの変化を通知する。プレイ中の喪失は自動で一時停止する。</summary>
        public void SetFocus(bool hasFocus)
        {
            _hasFocus = hasFocus;
            if (!hasFocus && Screen == AppScreen.Playing)
            {
                Screen = AppScreen.Paused;
                _pendingJumpPress = false;
                ResetTimedInputs();
            }
        }

        /// <summary>時刻付き入力時計の基準時刻を初期化する。</summary>
        public void SyncClock(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(nowSeconds), nowSeconds, "時刻は有限値にしてください。");
            }

            _clockSeconds = nowSeconds;
            _clockInitialized = true;
            _accumulatorSeconds = 0.0;
        }

        /// <summary>発生時刻付きのキー押下・解放イベントをキューへ積む。</summary>
        public void EnqueueKeyEvent(TimedKeyEvent keyEvent)
        {
            if (double.IsNaN(keyEvent.TimeSeconds) || double.IsInfinity(keyEvent.TimeSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(keyEvent), "入力時刻は有限値にしてください。");
            }

            if (Screen != AppScreen.Playing || !_hasFocus)
            {
                return;
            }

            _timedQueue.Add(keyEvent);
        }

        /// <summary>
        /// キュー内の時刻付きキーイベントを発生時刻順に処理しながら、<paramref name="nowSeconds"/> まで固定 Tick を進める。
        /// 各イベントはその発生時刻より前の Tick へは遡って反映されず、該当時刻到達後の Tick から適用される。
        /// </summary>
        public int AdvanceTo(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(nowSeconds), nowSeconds, "nowSeconds は有限値にしてください。");
            }

            _frameEvents.Clear();
            if (Screen != AppScreen.Playing)
            {
                _timedQueue.Clear();
                return 0;
            }

            if (!_clockInitialized)
            {
                _clockSeconds = nowSeconds;
                _clockInitialized = true;
            }

            if (nowSeconds < _clockSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(nowSeconds), nowSeconds, "nowSeconds は前回時刻以上にしてください。");
            }

            // 安定挿入ソート（同一時刻は投入順を維持）
            for (var i = 1; i < _timedQueue.Count; i++)
            {
                var item = _timedQueue[i];
                var j = i - 1;
                while (j >= 0 && _timedQueue[j].TimeSeconds > item.TimeSeconds)
                {
                    _timedQueue[j + 1] = _timedQueue[j];
                    j--;
                }

                _timedQueue[j + 1] = item;
            }

            var ticksRemaining = MaxTicksPerAdvance;
            var totalTicksExecuted = 0;

            for (var i = 0; i < _timedQueue.Count; i++)
            {
                var ev = _timedQueue[i];
                var targetTime = ev.TimeSeconds < _clockSeconds
                    ? _clockSeconds
                    : ev.TimeSeconds > nowSeconds ? nowSeconds : ev.TimeSeconds;

                if (Screen == AppScreen.Playing)
                {
                    var ran = AdvanceTimedSpan(targetTime - _clockSeconds, ref ticksRemaining);
                    totalTicksExecuted += ran;
                    _clockSeconds = targetTime;
                }

                ApplyTimedKeyEvent(ev);
            }

            _timedQueue.Clear();

            if (Screen == AppScreen.Playing)
            {
                var ran = AdvanceTimedSpan(nowSeconds - _clockSeconds, ref ticksRemaining);
                totalTicksExecuted += ran;
            }

            _clockSeconds = nowSeconds;
            return totalTicksExecuted;
        }

        /// <summary>1 フレーム分の経過時間と入力意図を処理する。</summary>
        public int Advance(double deltaSeconds, in SnowboardIntent intent)
        {
            if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds), deltaSeconds, "経過時間は 0 以上の有限値にしてください。");
            }

            _frameEvents.Clear();

            switch (Screen)
            {
                case AppScreen.Title:
                    if (intent.StartOrRetryPressed)
                    {
                        StartRun(jumpCurrentlyHeld: intent.JumpHeld || intent.JumpPressed);
                    }

                    return 0;

                case AppScreen.Paused:
                    if (intent.ReturnToTitlePressed)
                    {
                        ReturnToTitle();
                    }
                    else if (intent.PauseTogglePressed)
                    {
                        TryResume(jumpCurrentlyHeld: intent.JumpHeld);
                    }

                    return 0;

                case AppScreen.Finished:
                    if (intent.ReturnToTitlePressed)
                    {
                        ReturnToTitle();
                    }
                    else if (intent.StartOrRetryPressed)
                    {
                        StartRun(jumpCurrentlyHeld: intent.JumpHeld || intent.JumpPressed);
                    }

                    return 0;

                case AppScreen.Playing:
                    if (intent.PauseTogglePressed)
                    {
                        Pause();
                        return 0;
                    }

                    if (_suppressJumpUntilRelease)
                    {
                        if (!intent.JumpHeld && !intent.JumpPressed)
                        {
                            _suppressJumpUntilRelease = false;
                        }
                    }
                    else if (intent.JumpPressed)
                    {
                        _pendingJumpPress = true;
                    }

                    _accumulatorSeconds += deltaSeconds;
                    var maxAccum = FixedDeltaSeconds * MaxTicksPerAdvance;
                    if (_accumulatorSeconds > maxAccum)
                    {
                        var excessSeconds = _accumulatorSeconds - maxAccum;
                        DroppedTicks += (int)Math.Floor((excessSeconds + 1e-12) / FixedDeltaSeconds);
                        _accumulatorSeconds = maxAccum;
                    }

                    var ticksExecuted = 0;
                    while (_accumulatorSeconds >= FixedDeltaSeconds - 1e-12 && ticksExecuted < MaxTicksPerAdvance)
                    {
                        _accumulatorSeconds -= FixedDeltaSeconds;
                        if (_accumulatorSeconds < 0.0)
                        {
                            _accumulatorSeconds = 0.0;
                        }

                        var jumpThisTick = _pendingJumpPress;
                        _pendingJumpPress = false;

                        var cmd = new RiderCommand(
                            intent.Steer,
                            intent.Crouch,
                            intent.Brake,
                            jumpThisTick,
                            intent.IndyGrabHeld,
                            intent.MethodGrabHeld,
                            intent.FlipHeld);

                        Run.Step(cmd);
                        ticksExecuted++;

                        for (var i = 0; i < Run.LastEvents.Count; i++)
                        {
                            _frameEvents.Add(Run.LastEvents[i]);
                        }

                        if (Run.IsFinished)
                        {
                            Screen = AppScreen.Finished;
                            _accumulatorSeconds = 0.0;
                            _pendingJumpPress = false;
                            break;
                        }
                    }

                    return ticksExecuted;

                default:
                    return 0;
            }
        }

        /// <summary>証跡撮影や決定論テスト用：1 Tick を直接進める。</summary>
        public void StepSingleTick(in RiderCommand command)
        {
            _frameEvents.Clear();
            if (Screen != AppScreen.Playing)
            {
                return;
            }

            Run.Step(command);
            for (var i = 0; i < Run.LastEvents.Count; i++)
            {
                _frameEvents.Add(Run.LastEvents[i]);
            }

            if (Run.IsFinished)
            {
                Screen = AppScreen.Finished;
            }
        }

        private int AdvanceTimedSpan(double spanSeconds, ref int ticksRemaining)
        {
            if (spanSeconds < 0.0 || Screen != AppScreen.Playing)
            {
                return 0;
            }

            _accumulatorSeconds += spanSeconds;
            var maxAllowed = FixedDeltaSeconds * ticksRemaining;
            if (_accumulatorSeconds > maxAllowed)
            {
                var excess = _accumulatorSeconds - maxAllowed;
                DroppedTicks += (int)Math.Floor((excess + 1e-12) / FixedDeltaSeconds);
                _accumulatorSeconds = maxAllowed;
            }

            var executed = 0;
            while (_accumulatorSeconds >= FixedDeltaSeconds - 1e-12 && ticksRemaining > 0)
            {
                _accumulatorSeconds -= FixedDeltaSeconds;
                if (_accumulatorSeconds < 0.0)
                {
                    _accumulatorSeconds = 0.0;
                }

                var jumpThisTick = _pendingJumpPress;
                _pendingJumpPress = false;

                var left = _keyStates[(int)TimedKeyKind.SteerLeftA] || _keyStates[(int)TimedKeyKind.SteerLeftArrow];
                var right = _keyStates[(int)TimedKeyKind.SteerRightD] || _keyStates[(int)TimedKeyKind.SteerRightArrow];
                var steer = (right ? 1 : 0) - (left ? 1 : 0);
                var crouch = _keyStates[(int)TimedKeyKind.CrouchW] || _keyStates[(int)TimedKeyKind.CrouchUp];
                var brake = _keyStates[(int)TimedKeyKind.BrakeS] || _keyStates[(int)TimedKeyKind.BrakeDown];
                var indy = _keyStates[(int)TimedKeyKind.IndyGrabJ];
                var method = _keyStates[(int)TimedKeyKind.MethodGrabK];
                var flip = _keyStates[(int)TimedKeyKind.BackflipL];

                var cmd = new RiderCommand(steer, crouch, brake, jumpThisTick, indy, method, flip);
                Run.Step(cmd);
                executed++;
                ticksRemaining--;

                for (var i = 0; i < Run.LastEvents.Count; i++)
                {
                    _frameEvents.Add(Run.LastEvents[i]);
                }

                if (Run.IsFinished)
                {
                    Screen = AppScreen.Finished;
                    _accumulatorSeconds = 0.0;
                    _pendingJumpPress = false;
                    ResetTimedInputs();
                    break;
                }
            }

            return executed;
        }

        private void ApplyTimedKeyEvent(TimedKeyEvent ev)
        {
            var idx = (int)ev.Key;
            if (idx < 0 || idx >= _keyStates.Length)
            {
                return;
            }

            var prev = _keyStates[idx];
            _keyStates[idx] = ev.Pressed;

            if (ev.Key == TimedKeyKind.JumpSpace)
            {
                if (!ev.Pressed)
                {
                    _suppressJumpUntilRelease = false;
                }
                else if (!_suppressJumpUntilRelease && !prev)
                {
                    _pendingJumpPress = true;
                }
            }
        }

        private void ResetTimedInputs()
        {
            _timedQueue.Clear();
            Array.Clear(_keyStates, 0, _keyStates.Length);
            _clockInitialized = false;
        }
    }
}
