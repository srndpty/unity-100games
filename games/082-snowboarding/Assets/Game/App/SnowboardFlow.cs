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
        private double _accumulatorSeconds;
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
            _frameEvents.Clear();
        }

        public void ReturnToTitle()
        {
            Screen = AppScreen.Title;
            _accumulatorSeconds = 0.0;
            DroppedTicks = 0;
            _pendingJumpPress = false;
            _suppressJumpUntilRelease = false;
            _frameEvents.Clear();
            Run = new SnowboardRun(Rules, NextSeed);
        }

        public void Pause()
        {
            if (Screen == AppScreen.Playing)
            {
                Screen = AppScreen.Paused;
                _pendingJumpPress = false;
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
            }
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
    }
}
