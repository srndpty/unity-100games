using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面遷移・時刻付き入力による固定 Tick 蓄積・フォーカス状態管理・イベントバッファリングを担う App 層。
    /// Unity API に依存せず、時刻（秒）は引数で受け取る。
    /// </summary>
    public sealed class TacticalFlow
    {
        public const int MaxTicksPerFrame = 8;

        private readonly TacticalRules _rules;
        private readonly ArenaMap _map;
        private readonly List<ShotTraceEvent> _bufferedShots = new();
        private readonly List<PlayerDamagedEvent> _bufferedDamages = new();
        private readonly List<CommandRecord> _commandRecords = new();
        private readonly List<TimedInput> _timedQueue = new();

        private TacticalMatch? _match;
        private ScreenState _screen = ScreenState.Title;
        private int _matchId;
        private int _nextSeed;
        private int _commandSeq;
        private bool _hasFocus = true;
        private bool _clockInitialized;
        private double _clockSeconds;
        private double _accumulator;

        private bool _keyForwardPos;
        private bool _keyForwardNeg;
        private bool _keyRightPos;
        private bool _keyRightNeg;
        private bool _keyWalk;
        private bool _keyFireHeld;
        private int _pendingYawDelta;
        private int _pendingPitchDelta;
        private bool _pendingFirePressed;

        private string _noticeMessage = string.Empty;
        private int _noticeTicksRemaining;

        public TacticalFlow(TacticalConfig config, int initialSeed = 8101, ArenaMap? map = null)
            : this((config ?? throw new ArgumentNullException(nameof(config))).BuildRules(), initialSeed, map)
        {
        }

        public TacticalFlow(TacticalRules rules, int initialSeed = 8101, ArenaMap? map = null)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _map = map ?? ArenaMap.CreateDefault();
            _nextSeed = initialSeed;
        }

        public ScreenState Screen => _screen;

        public int MatchId => _matchId;

        public bool HasFocus => _hasFocus;

        public bool CaptureMode { get; set; }

        public TacticalRules Rules => _rules;

        public ArenaMap Map => _map;

        public TacticalMatch? CurrentMatch => _match;

        public string NoticeMessage => _noticeTicksRemaining > 0 ? _noticeMessage : string.Empty;

        public IReadOnlyList<CommandRecord> CommandRecords => _commandRecords.AsReadOnly();

        public PlayerView? CurrentView => _match?.BuildPlayerView();

        public CommandRecord StartNewMatch(int? explicitSeed = null)
        {
            if (!_hasFocus && !CaptureMode)
            {
                return Record(CommandKind.StartMatch, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.FocusLost));
            }

            var seed = explicitSeed ?? _nextSeed++;
            _match = new(_rules, seed, _map);
            _matchId++;
            _screen = ScreenState.Playing;
            ResetClockAndInputs();
            _bufferedShots.Clear();
            _bufferedDamages.Clear();
            _noticeMessage = string.Empty;
            _noticeTicksRemaining = 0;
            return Record(CommandKind.StartMatch, WeaponId.Pistol, ActionResult.Ok);
        }

        public CommandRecord OpenHowToPlay()
        {
            if (_screen != ScreenState.Title)
            {
                return Record(CommandKind.OpenHowToPlay, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
            }

            _screen = ScreenState.HowToPlay;
            return Record(CommandKind.OpenHowToPlay, WeaponId.Pistol, ActionResult.Ok);
        }

        public CommandRecord ReturnToTitle()
        {
            _screen = ScreenState.Title;
            _match = null;
            ResetClockAndInputs();
            _bufferedShots.Clear();
            _bufferedDamages.Clear();
            _noticeMessage = string.Empty;
            _noticeTicksRemaining = 0;
            return Record(CommandKind.ReturnToTitle, WeaponId.Pistol, ActionResult.Ok);
        }

        public CommandRecord TogglePause()
        {
            if (_screen == ScreenState.Playing)
            {
                _screen = ScreenState.Paused;
                ResetClockAndInputs();
                return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Ok);
            }

            if (_screen == ScreenState.Paused)
            {
                if (!_hasFocus && !CaptureMode)
                {
                    return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.FocusLost));
                }

                _screen = ScreenState.Playing;
                ResetClockAndInputs();
                return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Ok);
            }

            return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
        }

        /// <summary>ウィンドウのフォーカス状態を反映する。喪失中は自動一時停止し、復帰まで再開を拒否する。</summary>
        public void SetFocus(bool hasFocus)
        {
            _hasFocus = hasFocus;
            if (!hasFocus && !CaptureMode)
            {
                if (_screen == ScreenState.Playing)
                {
                    _screen = ScreenState.Paused;
                }

                ResetClockAndInputs();
            }
        }

        public void OnFocusLost() => SetFocus(false);

        public CommandRecord BuyWeapon(WeaponId weaponId)
        {
            if (_screen != ScreenState.Playing || _match == null)
            {
                return Record(CommandKind.BuyWeapon, weaponId, ActionResult.Reject(ActionRejectReason.WrongPhase));
            }

            var res = _match.BuyWeapon(weaponId);
            if (!res.Accepted)
            {
                SetNotice(TacticalTexts.RejectReason(res.Reason));
            }
            else
            {
                SetNotice($"{TacticalTexts.WeaponName(weaponId)} を装備しました");
            }

            return Record(CommandKind.BuyWeapon, weaponId, res);
        }

        public CommandRecord FinishBuyPhase()
        {
            if (_screen != ScreenState.Playing || _match == null)
            {
                return Record(CommandKind.FinishBuyPhase, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
            }

            var res = _match.FinishBuyPhase();
            if (res.Accepted)
            {
                // 出撃前の射撃押下キューが戦闘フェーズへ流入しないようクリアする
                _keyFireHeld = false;
                _pendingFirePressed = false;
                RemoveQueuedFireInputs();
            }

            return Record(CommandKind.FinishBuyPhase, WeaponId.Pistol, res);
        }

        public CommandRecord SwitchSlot(bool primary)
        {
            var kind = primary ? CommandKind.SwitchPrimary : CommandKind.SwitchSecondary;
            if (_screen != ScreenState.Playing || _match == null)
            {
                return Record(kind, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
            }

            var res = _match.SwitchSlot(primary);
            if (!res.Accepted)
            {
                SetNotice(TacticalTexts.RejectReason(res.Reason));
            }

            return Record(kind, WeaponId.Pistol, res);
        }

        public CommandRecord StartReload()
        {
            if (_screen != ScreenState.Playing || _match == null)
            {
                return Record(CommandKind.StartReload, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
            }

            var res = _match.StartReload();
            if (!res.Accepted && res.Reason != ActionRejectReason.AlreadyReloading)
            {
                SetNotice(TacticalTexts.RejectReason(res.Reason));
            }

            return Record(CommandKind.StartReload, WeaponId.Pistol, res);
        }

        /// <summary>発生時刻付きの入力イベントをキューへ積む。</summary>
        public void EnqueueInput(TimedInput timedInput)
        {
            if (double.IsNaN(timedInput.TimeSeconds) || double.IsInfinity(timedInput.TimeSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(timedInput), "入力時刻は有限値にしてください。");
            }

            if ((!_hasFocus && !CaptureMode) || _screen != ScreenState.Playing || _match == null)
            {
                return;
            }

            _timedQueue.Add(timedInput);
        }

        /// <summary>時刻付き入力時計の基準時刻を初期化する（テスト・試合開始直後用）。</summary>
        public void SyncClock(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(nowSeconds), "時刻は有限値にしてください。");
            }

            _clockSeconds = nowSeconds;
            _clockInitialized = true;
            _accumulator = 0;
        }

        /// <summary>
        /// キュー内の時刻付き入力を発生時刻順に処理しながら、<paramref name="nowSeconds"/> まで固定 Tick を進める。
        /// 処理落ち時の Tick 上限（<see cref="MaxTicksPerFrame"/>）はフレーム全体で共有し、上限到達後も押下・解放状態は整合を保つ。
        /// </summary>
        public int AdvanceTo(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(nowSeconds), nowSeconds, "nowSeconds は有限値にしてください。");
            }

            if (_screen != ScreenState.Playing || _match == null)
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

            var ticksRemaining = MaxTicksPerFrame;
            var totalTicksRun = 0;

            for (var i = 0; i < _timedQueue.Count; i++)
            {
                var ev = _timedQueue[i];
                var targetTime = ev.TimeSeconds < _clockSeconds
                    ? _clockSeconds
                    : (ev.TimeSeconds > nowSeconds ? nowSeconds : ev.TimeSeconds);

                var dt = targetTime - _clockSeconds;
                if (dt > 0)
                {
                    totalTicksRun += AdvanceClockSegment(dt, ref ticksRemaining);
                    _clockSeconds = targetTime;
                }

                ApplyTimedInput(ev);
            }

            _timedQueue.Clear();

            var tailDt = nowSeconds - _clockSeconds;
            if (tailDt > 0)
            {
                totalTicksRun += AdvanceClockSegment(tailDt, ref ticksRemaining);
                _clockSeconds = nowSeconds;
            }

            return totalTicksRun;
        }

        /// <summary>実時間（秒）とスナップショット入力から固定 Tick を進める（単体テスト・簡易駆動用）。</summary>
        public int Advance(double deltaSeconds, TickInput input)
        {
            if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds), deltaSeconds, "deltaSeconds は 0 以上の有限値にしてください。");
            }

            if (_screen != ScreenState.Playing || _match == null)
            {
                return 0;
            }

            _pendingYawDelta += input.YawDelta;
            _pendingPitchDelta += input.PitchDelta;
            _pendingFirePressed |= input.FirePressed;

            var stepSec = 1.0 / _rules.TicksPerSecond;
            _accumulator = Math.Min(_accumulator + deltaSeconds, stepSec * MaxTicksPerFrame);
            var ticksRun = 0;

            while (_accumulator >= stepSec && ticksRun < MaxTicksPerFrame && _screen == ScreenState.Playing)
            {
                _accumulator -= stepSec;
                TickInput tickInput;
                if (ticksRun == 0)
                {
                    tickInput = new TickInput(
                        input.MoveForward,
                        input.MoveRight,
                        input.Walk,
                        _pendingYawDelta,
                        _pendingPitchDelta,
                        input.FireHeld,
                        _pendingFirePressed);
                    ClearPendingDeltas();
                }
                else
                {
                    tickInput = new TickInput(input.MoveForward, input.MoveRight, input.Walk, 0, 0, input.FireHeld, false);
                }

                StepOneTick(tickInput);
                ticksRun++;
            }

            return ticksRun;
        }

        /// <summary>テスト・撮影台本向けに正確に 1 Tick だけ進める。</summary>
        public void StepOneTick(TickInput input)
        {
            if (_screen != ScreenState.Playing || _match == null) { return; }

            _match.Step(input);
            if (_noticeTicksRemaining > 0) { _noticeTicksRemaining--; }

            var shots = _match.TickShots;
            for (var i = 0; i < shots.Count; i++)
            {
                _bufferedShots.Add(shots[i]);
            }

            var damages = _match.TickDamages;
            for (var i = 0; i < damages.Count; i++)
            {
                _bufferedDamages.Add(damages[i]);
            }

            if (_match.IsMatchOver)
            {
                _screen = ScreenState.MatchEnd;
            }
        }

        public ShotTraceEvent[] DrainShotEvents()
        {
            if (_bufferedShots.Count == 0) { return Array.Empty<ShotTraceEvent>(); }
            var copy = _bufferedShots.ToArray();
            _bufferedShots.Clear();
            return copy;
        }

        public PlayerDamagedEvent[] DrainDamageEvents()
        {
            if (_bufferedDamages.Count == 0) { return Array.Empty<PlayerDamagedEvent>(); }
            var copy = _bufferedDamages.ToArray();
            _bufferedDamages.Clear();
            return copy;
        }

        private int AdvanceClockSegment(double deltaSeconds, ref int ticksRemaining)
        {
            if (_screen != ScreenState.Playing || _match == null) { return 0; }

            var stepSec = 1.0 / _rules.TicksPerSecond;
            _accumulator += deltaSeconds;
            if (ticksRemaining <= 0)
            {
                // 上限超過区間は飛ばすが、入力状態は保持する
                _accumulator %= stepSec;
                return 0;
            }

            var ran = 0;
            while (_accumulator + 1e-9 >= stepSec && ticksRemaining > 0 && _screen == ScreenState.Playing)
            {
                _accumulator = Math.Max(0.0, _accumulator - stepSec);
                var fwd = (_keyForwardPos ? 1 : 0) - (_keyForwardNeg ? 1 : 0);
                var right = (_keyRightPos ? 1 : 0) - (_keyRightNeg ? 1 : 0);
                var tickInput = new TickInput(
                    fwd,
                    right,
                    _keyWalk,
                    _pendingYawDelta,
                    _pendingPitchDelta,
                    _keyFireHeld,
                    _pendingFirePressed);
                ClearPendingDeltas();
                StepOneTick(tickInput);
                ran++;
                ticksRemaining--;
            }

            if (ticksRemaining <= 0 && _accumulator >= stepSec)
            {
                _accumulator %= stepSec;
            }

            return ran;
        }

        private void ApplyTimedInput(TimedInput ev)
        {
            switch (ev.Kind)
            {
                case TimedInputKind.MoveForwardPos:
                    _keyForwardPos = ev.Pressed;
                    break;
                case TimedInputKind.MoveForwardNeg:
                    _keyForwardNeg = ev.Pressed;
                    break;
                case TimedInputKind.MoveRightPos:
                    _keyRightPos = ev.Pressed;
                    break;
                case TimedInputKind.MoveRightNeg:
                    _keyRightNeg = ev.Pressed;
                    break;
                case TimedInputKind.Walk:
                    _keyWalk = ev.Pressed;
                    break;
                case TimedInputKind.Fire:
                    _keyFireHeld = ev.Pressed;
                    if (ev.Pressed) { _pendingFirePressed = true; }
                    break;
                case TimedInputKind.LookDelta:
                    _pendingYawDelta += ev.YawDelta;
                    _pendingPitchDelta += ev.PitchDelta;
                    break;
            }
        }

        private void ResetClockAndInputs()
        {
            _clockInitialized = false;
            _accumulator = 0;
            _timedQueue.Clear();
            _keyForwardPos = false;
            _keyForwardNeg = false;
            _keyRightPos = false;
            _keyRightNeg = false;
            _keyWalk = false;
            _keyFireHeld = false;
            ClearPendingDeltas();
        }

        private void ClearPendingDeltas()
        {
            _pendingYawDelta = 0;
            _pendingPitchDelta = 0;
            _pendingFirePressed = false;
        }

        private void RemoveQueuedFireInputs()
        {
            for (var i = _timedQueue.Count - 1; i >= 0; i--)
            {
                if (_timedQueue[i].Kind == TimedInputKind.Fire)
                {
                    _timedQueue.RemoveAt(i);
                }
            }
        }

        private void SetNotice(string message)
        {
            _noticeMessage = message;
            _noticeTicksRemaining = _rules.TicksPerSecond * 2;
        }

        private CommandRecord Record(CommandKind kind, WeaponId weaponArg, ActionResult result)
        {
            _commandSeq++;
            var rec = new CommandRecord(_commandSeq, kind, weaponArg, result);
            _commandRecords.Add(rec);
            return rec;
        }
    }
}
