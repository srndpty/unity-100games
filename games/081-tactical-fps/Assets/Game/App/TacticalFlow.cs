using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面遷移・固定 Tick 蓄積・イベントバッファリング・入力オーケストレーションを担う App 層。
    /// Unity API に依存せず、時間（deltaTime）は引数で受け取る。
    /// </summary>
    public sealed class TacticalFlow
    {
        public const int MaxTicksPerFrame = 8;

        private readonly TacticalRules _rules;
        private readonly ArenaMap _map;
        private readonly List<ShotTraceEvent> _bufferedShots = new();
        private readonly List<PlayerDamagedEvent> _bufferedDamages = new();
        private readonly List<CommandRecord> _commandRecords = new();

        private TacticalMatch? _match;
        private ScreenState _screen = ScreenState.Title;
        private int _matchId;
        private int _nextSeed;
        private int _commandSeq;
        private double _accumulator;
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

        public bool CaptureMode { get; set; }

        public TacticalRules Rules => _rules;

        public ArenaMap Map => _map;

        public TacticalMatch? CurrentMatch => _match;

        public string NoticeMessage => _noticeTicksRemaining > 0 ? _noticeMessage : string.Empty;

        public IReadOnlyList<CommandRecord> CommandRecords => _commandRecords.AsReadOnly();

        public PlayerView? CurrentView => _match?.BuildPlayerView();

        public CommandRecord StartNewMatch(int? explicitSeed = null)
        {
            var seed = explicitSeed ?? _nextSeed++;
            _match = new(_rules, seed, _map);
            _matchId++;
            _screen = ScreenState.Playing;
            _accumulator = 0;
            ClearPendingInputs();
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
            _accumulator = 0;
            ClearPendingInputs();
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
                _accumulator = 0;
                ClearPendingInputs();
                return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Ok);
            }

            if (_screen == ScreenState.Paused)
            {
                _screen = ScreenState.Playing;
                return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Ok);
            }

            return Record(CommandKind.TogglePause, WeaponId.Pistol, ActionResult.Reject(ActionRejectReason.WrongPhase));
        }

        public void OnFocusLost()
        {
            if (CaptureMode) { return; }
            if (_screen == ScreenState.Playing)
            {
                _screen = ScreenState.Paused;
                _accumulator = 0;
                ClearPendingInputs();
            }
        }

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

        /// <summary>実時間（秒）を固定 Tick へ変換して進める。非有限値や負値は例外で拒否する。</summary>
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

            // 高 FPS で 1 Tick 未満のフレームが続いても視点回転・単発クリックを取りこぼさないよう蓄積する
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
                    ClearPendingInputs();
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

        private void ClearPendingInputs()
        {
            _pendingYawDelta = 0;
            _pendingPitchDelta = 0;
            _pendingFirePressed = false;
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
