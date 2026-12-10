using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>武器 1 丁の所持・残弾状態。</summary>
    public sealed class WeaponSlotState
    {
        public WeaponSlotState(WeaponSpec spec)
        {
            if (spec == null) { throw new ArgumentNullException(nameof(spec)); }
            WeaponId = spec.Id;
            AmmoInMagazine = spec.MagazineSize;
            ReserveAmmo = spec.InitialReserveAmmo;
        }

        private WeaponSlotState(WeaponId weaponId, int ammoInMagazine, int reserveAmmo)
        {
            WeaponId = weaponId;
            AmmoInMagazine = ammoInMagazine;
            ReserveAmmo = reserveAmmo;
        }

        public WeaponId WeaponId { get; }

        public int AmmoInMagazine { get; set; }

        public int ReserveAmmo { get; set; }

        public WeaponSlotState Clone() => new(WeaponId, AmmoInMagazine, ReserveAmmo);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix((int)WeaponId);
            hash.Mix(AmmoInMagazine);
            hash.Mix(ReserveAmmo);
        }
    }

    /// <summary>
    /// タクティカル FPS の 1 試合（BO3 ラウンド制・武器 3 種・CPU 3 体）。
    /// すべてのルール判定は整数・固定 Tick で完結し、.NET と Mono で同一シード・同一入力に対し完全一致する。
    /// </summary>
    public sealed class TacticalMatch
    {
        private const int RngPurposePlayerSpread = 1;
        private const int RngPurposeEnemySpread = 2;
        private const int RngPurposeEnemyAi = 3;

        /// <summary>プレイヤーカメラの水平半視野角（16:9 / 垂直 FOV 72° 相当：約 52°）。</summary>
        public const int PlayerHorizontalHalfFov = 9466;

        /// <summary>プレイヤーカメラの垂直半視野角（垂直 FOV 72° 相当：約 36°）。</summary>
        public const int PlayerVerticalHalfFov = 6553;

        private readonly TacticalRules _rules;
        private readonly ArenaMap _map;
        private readonly int _seed;
        private readonly EnemyState[] _enemies;
        private readonly List<ShotTraceEvent> _tickShots = new();
        private readonly List<PlayerDamagedEvent> _tickDamages = new();

        private RandomSeries _playerSpreadRng;
        private RandomSeries _enemySpreadRng;
        private RandomSeries _enemyAiRng;

        private WeaponSlotState? _primarySlot;
        private WeaponSlotState _secondarySlot;
        private bool _usingPrimary;

        private Vec2i _playerXY;
        private int _playerYaw;
        private int _playerPitch;
        private int _playerHp;
        private MovementStance _playerStance;
        private int _playerFireCooldown;
        private int _playerReloadRemaining;
        private RecoilState _playerRecoil;
        private bool _semiAutoLatched;
        private bool _playerFiredThisTick;
        private bool _playerFootstepThisTick;
        private int _footstepTimer;

        private int _roundNumber;
        private RoundPhase _phase;
        private RoundOutcome _lastRoundOutcome;
        private int _phaseTicksRemaining;
        private int _playerRoundsWon;
        private int _enemyRoundsWon;
        private int _credits;
        private int _totalTick;
        private int _totalKills;
        private int _totalHeadshots;
        private int _totalShotsFired;
        private int _totalShotsHit;

        private ActionResult _lastFireResult;

        public TacticalMatch(TacticalConfig config, int seed, ArenaMap? map = null)
            : this((config ?? throw new ArgumentNullException(nameof(config))).BuildRules(), seed, map ?? ArenaMap.CreateDefault())
        {
        }

        public TacticalMatch(TacticalRules rules, int seed, ArenaMap map)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _seed = seed;

            _playerSpreadRng = RandomSeries.Derive(seed, 0, RngPurposePlayerSpread);
            _enemySpreadRng = RandomSeries.Derive(seed, 0, RngPurposeEnemySpread);
            _enemyAiRng = RandomSeries.Derive(seed, 0, RngPurposeEnemyAi);

            _secondarySlot = new(_rules.GetWeapon(WeaponId.Pistol));
            _credits = _rules.StartingCredits;
            _enemies = new EnemyState[ArenaMap.EnemyCount];
            for (var i = 0; i < _enemies.Length; i++)
            {
                _enemies[i] = new(i, _map.EnemySpawns[i].CenterXY, Trig.Down, _rules.EnemyMaxHp, _rules.EnemyMagazineSize);
            }

            StartRound(1, keepPrimary: false);
        }

        private TacticalMatch(TacticalMatch source)
        {
            _rules = source._rules;
            _map = source._map;
            _seed = source._seed;
            _playerSpreadRng = source._playerSpreadRng.Clone();
            _enemySpreadRng = source._enemySpreadRng.Clone();
            _enemyAiRng = source._enemyAiRng.Clone();

            _primarySlot = source._primarySlot?.Clone();
            _secondarySlot = source._secondarySlot.Clone();
            _usingPrimary = source._usingPrimary;

            _playerXY = source._playerXY;
            _playerYaw = source._playerYaw;
            _playerPitch = source._playerPitch;
            _playerHp = source._playerHp;
            _playerStance = source._playerStance;
            _playerFireCooldown = source._playerFireCooldown;
            _playerReloadRemaining = source._playerReloadRemaining;
            _playerRecoil = source._playerRecoil;
            _semiAutoLatched = source._semiAutoLatched;
            _playerFiredThisTick = source._playerFiredThisTick;
            _playerFootstepThisTick = source._playerFootstepThisTick;
            _footstepTimer = source._footstepTimer;

            _roundNumber = source._roundNumber;
            _phase = source._phase;
            _lastRoundOutcome = source._lastRoundOutcome;
            _phaseTicksRemaining = source._phaseTicksRemaining;
            _playerRoundsWon = source._playerRoundsWon;
            _enemyRoundsWon = source._enemyRoundsWon;
            _credits = source._credits;
            _totalTick = source._totalTick;
            _totalKills = source._totalKills;
            _totalHeadshots = source._totalHeadshots;
            _totalShotsFired = source._totalShotsFired;
            _totalShotsHit = source._totalShotsHit;
            _lastFireResult = source._lastFireResult;

            _enemies = new EnemyState[source._enemies.Length];
            for (var i = 0; i < _enemies.Length; i++)
            {
                _enemies[i] = source._enemies[i].Clone();
            }

            _tickShots.AddRange(source._tickShots);
            _tickDamages.AddRange(source._tickDamages);
        }

        public TacticalRules Rules => _rules;

        public ArenaMap Map => _map;

        public int Seed => _seed;

        public int RoundNumber => _roundNumber;

        public RoundPhase Phase => _phase;

        public RoundOutcome LastRoundOutcome => _lastRoundOutcome;

        public int PhaseTicksRemaining => _phaseTicksRemaining;

        public int PlayerRoundsWon => _playerRoundsWon;

        public int EnemyRoundsWon => _enemyRoundsWon;

        public bool IsMatchOver => _phase == RoundPhase.MatchEnd;

        public bool PlayerWonMatch => _phase == RoundPhase.MatchEnd && _playerRoundsWon >= _rules.RoundsToWin;

        public int Credits => _credits;

        public int TotalTick => _totalTick;

        public int TotalKills => _totalKills;

        public int TotalHeadshots => _totalHeadshots;

        public int TotalShotsFired => _totalShotsFired;

        public int TotalShotsHit => _totalShotsHit;

        public Vec2i PlayerXY => _playerXY;

        public Vec3i PlayerEyePos => new(_playerXY.X, _playerXY.Y, _rules.PlayerEyeHeight);

        public int PlayerYaw => _playerYaw;

        public int PlayerPitch => _playerPitch;

        public int PlayerHp => _playerHp;

        public bool IsPlayerAlive => _playerHp > 0;

        public WeaponId ActiveWeaponId => ActiveSlot.WeaponId;

        public WeaponId? PrimaryWeaponId => _primarySlot?.WeaponId;

        public int AmmoInMagazine => ActiveSlot.AmmoInMagazine;

        public int ReserveAmmo => ActiveSlot.ReserveAmmo;

        public int ReloadTicksRemaining => _playerReloadRemaining;

        public RecoilState PlayerRecoil => _playerRecoil;

        public ActionResult LastFireResult => _lastFireResult;

        public IReadOnlyList<EnemySnapshot> Enemies
        {
            get
            {
                var snapshots = new EnemySnapshot[_enemies.Length];
                for (var i = 0; i < _enemies.Length; i++)
                {
                    snapshots[i] = _enemies[i].ToSnapshot();
                }

                return Array.AsReadOnly(snapshots);
            }
        }

        public IReadOnlyList<ShotTraceEvent> TickShots => _tickShots.AsReadOnly();

        public IReadOnlyList<PlayerDamagedEvent> TickDamages => _tickDamages.AsReadOnly();

        private WeaponSlotState ActiveSlot => _usingPrimary && _primarySlot != null ? _primarySlot : _secondarySlot;

        public TacticalMatch Clone() => new(this);

        /// <summary>購入フェーズ中に武器を購入して装備する。</summary>
        public ActionResult BuyWeapon(WeaponId weaponId)
        {
            if (_phase != RoundPhase.BuyPhase)
            {
                return ActionResult.Reject(ActionRejectReason.WrongPhase);
            }

            if (weaponId == WeaponId.Pistol)
            {
                _usingPrimary = false;
                _playerReloadRemaining = 0;
                _playerRecoil.Reset();
                return ActionResult.Ok;
            }

            if (_primarySlot != null && _primarySlot.WeaponId == weaponId)
            {
                return ActionResult.Reject(ActionRejectReason.AlreadyOwned);
            }

            var spec = _rules.GetWeapon(weaponId);
            if (_credits < spec.Price)
            {
                return ActionResult.Reject(ActionRejectReason.InsufficientCredits);
            }

            _credits -= spec.Price;
            _primarySlot = new(spec);
            _usingPrimary = true;
            _playerReloadRemaining = 0;
            _playerRecoil.Reset();
            return ActionResult.Ok;
        }

        /// <summary>購入フェーズを即時終了して戦闘フェーズへ進む。</summary>
        public ActionResult FinishBuyPhase()
        {
            if (_phase != RoundPhase.BuyPhase)
            {
                return ActionResult.Reject(ActionRejectReason.WrongPhase);
            }

            EnterCombatPhase();
            return ActionResult.Ok;
        }

        /// <summary>武器スロットを切り替える（<paramref name="primary"/> が true ならメイン、false ならピストル）。</summary>
        public ActionResult SwitchSlot(bool primary)
        {
            if (_phase != RoundPhase.BuyPhase && _phase != RoundPhase.Combat)
            {
                return ActionResult.Reject(ActionRejectReason.WrongPhase);
            }

            if (!IsPlayerAlive)
            {
                return ActionResult.Reject(ActionRejectReason.PlayerDead);
            }

            if (primary && _primarySlot == null)
            {
                return ActionResult.Reject(ActionRejectReason.NoPrimaryWeapon);
            }

            if (_usingPrimary != primary)
            {
                _usingPrimary = primary;
                _playerReloadRemaining = 0;
                _playerFireCooldown = Math.Max(_playerFireCooldown, 6);
                _playerRecoil.Reset();
            }

            return ActionResult.Ok;
        }

        /// <summary>現在の武器のリロードを開始する。</summary>
        public ActionResult StartReload()
        {
            if (_phase != RoundPhase.Combat)
            {
                return ActionResult.Reject(ActionRejectReason.WrongPhase);
            }

            if (!IsPlayerAlive)
            {
                return ActionResult.Reject(ActionRejectReason.PlayerDead);
            }

            if (_playerReloadRemaining > 0)
            {
                return ActionResult.Reject(ActionRejectReason.AlreadyReloading);
            }

            var slot = ActiveSlot;
            var spec = _rules.GetWeapon(slot.WeaponId);
            if (slot.AmmoInMagazine >= spec.MagazineSize)
            {
                return ActionResult.Reject(ActionRejectReason.MagazineFull);
            }

            if (!spec.InfiniteReserve && slot.ReserveAmmo <= 0)
            {
                return ActionResult.Reject(ActionRejectReason.NoReserveAmmo);
            }

            _playerReloadRemaining = spec.ReloadTicks;
            return ActionResult.Ok;
        }

        /// <summary>射撃コマンドを直接試行する（テストおよび 1 Tick 内の射撃処理から呼ぶ）。</summary>
        public ActionResult TryFire()
        {
            if (_phase != RoundPhase.Combat)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.WrongPhase);
                return _lastFireResult;
            }

            if (!IsPlayerAlive)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.PlayerDead);
                return _lastFireResult;
            }

            if (_playerReloadRemaining > 0)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.AlreadyReloading);
                return _lastFireResult;
            }

            if (_playerFireCooldown > 0)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.FireCooldown);
                return _lastFireResult;
            }

            var slot = ActiveSlot;
            if (slot.AmmoInMagazine <= 0)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.EmptyMagazine);
                return _lastFireResult;
            }

            var spec = _rules.GetWeapon(slot.WeaponId);
            slot.AmmoInMagazine--;
            _playerFireCooldown = spec.FireIntervalTicks;
            _playerFiredThisTick = true;
            _totalShotsFired++;

            var targets = CollectAliveEnemyHitboxes();
            var shot = Ballistics.ResolveWeaponShot(
                _map,
                PlayerEyePos,
                _playerYaw,
                _playerPitch,
                spec,
                in _playerRecoil,
                _playerStance,
                _playerSpreadRng,
                targets);

            _playerRecoil.ApplyShot(spec);

            var killed = false;
            if (shot.HitTarget && shot.TargetId >= 0 && shot.TargetId < _enemies.Length)
            {
                var enemy = _enemies[shot.TargetId];
                if (enemy.IsAlive)
                {
                    _totalShotsHit++;
                    if (shot.Zone == HitZone.Head) { _totalHeadshots++; }
                    enemy.Hp = Math.Max(0, enemy.Hp - shot.Damage);
                    enemy.DamagedThisTick = true;
                    if (enemy.Hp == 0)
                    {
                        enemy.State = EnemyTacticState.Dead;
                        killed = true;
                        _totalKills++;
                        _credits = Math.Min(_rules.MaxCredits, _credits + _rules.KillReward);
                    }
                }
            }

            _tickShots.Add(new(
                fromPlayer: true,
                shooterId: -1,
                slot.WeaponId,
                shot.Origin,
                shot.ImpactPoint,
                shot.Zone,
                shot.TargetId,
                shot.Damage,
                killed));

            _lastFireResult = ActionResult.Ok;
            return _lastFireResult;
        }

        /// <summary>1 Tick 分のゲーム状態を決定的に進める。</summary>
        public void Step(TickInput input)
        {
            _tickShots.Clear();
            _tickDamages.Clear();
            _playerFiredThisTick = false;
            _playerFootstepThisTick = false;
            _lastFireResult = ActionResult.Ok;

            if (_phase == RoundPhase.MatchEnd)
            {
                if (input.FireHeld || input.FirePressed)
                {
                    _lastFireResult = ActionResult.Reject(ActionRejectReason.WrongPhase);
                }

                return;
            }

            _totalTick++;

            if (_phase == RoundPhase.BuyPhase)
            {
                UpdatePlayerLook(input);
                if (input.FireHeld || input.FirePressed)
                {
                    _lastFireResult = ActionResult.Reject(ActionRejectReason.WrongPhase);
                }

                _phaseTicksRemaining--;
                if (_phaseTicksRemaining <= 0)
                {
                    EnterCombatPhase();
                }

                return;
            }

            if (_phase == RoundPhase.RoundEnd)
            {
                if (input.FireHeld || input.FirePressed)
                {
                    _lastFireResult = ActionResult.Reject(ActionRejectReason.WrongPhase);
                }

                _phaseTicksRemaining--;
                if (_phaseTicksRemaining <= 0)
                {
                    if (_playerRoundsWon >= _rules.RoundsToWin || _enemyRoundsWon >= _rules.RoundsToWin)
                    {
                        _phase = RoundPhase.MatchEnd;
                    }
                    else
                    {
                        StartRound(_roundNumber + 1, keepPrimary: IsPlayerAlive);
                    }
                }

                return;
            }

            // Combat フェーズ
            StepCombat(input);
        }

        /// <summary>現在の <see cref="PlayerView"/> を生成する。視界外の敵は含めない。</summary>
        public PlayerView BuildPlayerView()
        {
            var targets = CollectAliveEnemyHitboxes();
            var activeSpec = _rules.GetWeapon(ActiveSlot.WeaponId);
            var aimHit = SightRaycast.CastAimRay(_map, PlayerEyePos, _playerYaw, _playerPitch, activeSpec.MaxRangeUnits, targets);
            var spread = Ballistics.ComputeSpreadAngle(activeSpec, _playerStance, in _playerRecoil);

            var visible = new List<VisibleEnemyView>();
            var aliveCount = 0;
            for (var i = 0; i < _enemies.Length; i++)
            {
                var enemy = _enemies[i];
                if (!enemy.IsAlive) { continue; }
                aliveCount++;
                var head = new Vec3i(enemy.PositionXY.X, enemy.PositionXY.Y, (TargetHitbox.HeadMinZ + TargetHitbox.HeadMaxZ) / 2);
                var chest = new Vec3i(enemy.PositionXY.X, enemy.PositionXY.Y, TargetHitbox.BodyMaxZ - 60);
                var headVisible = IsPointInPlayerFov(head) && SightRaycast.HasClearLineOfSight(_map, PlayerEyePos, head);
                var chestVisible = IsPointInPlayerFov(chest) && SightRaycast.HasClearLineOfSight(_map, PlayerEyePos, chest);
                if (headVisible || chestVisible)
                {
                    visible.Add(new(enemy.Id, enemy.PositionXY, enemy.FacingYaw, enemy.Hp, _rules.EnemyMaxHp, enemy.State));
                }
            }

            return new(
                _roundNumber,
                _phase,
                _lastRoundOutcome,
                _phaseTicksRemaining,
                _playerRoundsWon,
                _enemyRoundsWon,
                _rules.RoundsToWin,
                _credits,
                _playerXY,
                _rules.PlayerEyeHeight,
                _playerYaw,
                _playerPitch,
                _playerHp,
                _rules.PlayerMaxHp,
                IsPlayerAlive,
                _playerStance,
                ActiveSlot.WeaponId,
                _primarySlot?.WeaponId,
                ActiveSlot.AmmoInMagazine,
                activeSpec.MagazineSize,
                ActiveSlot.ReserveAmmo,
                activeSpec.InfiniteReserve,
                _playerReloadRemaining,
                activeSpec.ReloadTicks,
                _playerRecoil.PitchOffset,
                _playerRecoil.YawOffset,
                spread,
                aimHit,
                aliveCount,
                visible.ToArray());
        }

        /// <summary>設定指紋・マップ指紋・全状態・乱数状態を含む決定論的ハッシュを返す。</summary>
        public uint ComputeStateHash()
        {
            var hash = StateHash.Start();
            hash.Mix(_rules.Fingerprint);
            hash.Mix(_map.Fingerprint);
            hash.Mix(_seed);
            hash.Mix(_roundNumber);
            hash.Mix((int)_phase);
            hash.Mix((int)_lastRoundOutcome);
            hash.Mix(_phaseTicksRemaining);
            hash.Mix(_playerRoundsWon);
            hash.Mix(_enemyRoundsWon);
            hash.Mix(_credits);
            hash.Mix(_totalTick);
            hash.Mix(_totalKills);
            hash.Mix(_totalHeadshots);
            hash.Mix(_totalShotsFired);
            hash.Mix(_totalShotsHit);

            hash.Mix(_playerXY.X);
            hash.Mix(_playerXY.Y);
            hash.Mix(_playerYaw);
            hash.Mix(_playerPitch);
            hash.Mix(_playerHp);
            hash.Mix((int)_playerStance);
            hash.Mix(_playerFireCooldown);
            hash.Mix(_playerReloadRemaining);
            _playerRecoil.MixInto(ref hash);
            hash.Mix(_semiAutoLatched);
            hash.Mix(_usingPrimary);
            hash.Mix(_primarySlot != null);
            if (_primarySlot != null) { _primarySlot.MixInto(ref hash); }
            _secondarySlot.MixInto(ref hash);

            hash.Mix(_playerSpreadRng.State);
            hash.Mix(_enemySpreadRng.State);
            hash.Mix(_enemyAiRng.State);

            for (var i = 0; i < _enemies.Length; i++)
            {
                _enemies[i].MixInto(ref hash);
            }

            return hash.Value;
        }

        private bool IsPointInPlayerFov(Vec3i point)
        {
            Angle3i.LookAt(PlayerEyePos, point, _playerYaw, out var yawToPoint, out var pitchToPoint);
            var yawDiff = Math.Abs(Angle3i.ShortestDelta(_playerYaw, yawToPoint));
            var pitchDiff = Math.Abs(pitchToPoint - _playerPitch);
            return yawDiff <= PlayerHorizontalHalfFov && pitchDiff <= PlayerVerticalHalfFov;
        }

        private void StepCombat(TickInput input)
        {
            // 1. プレイヤー視点と移動
            UpdatePlayerLook(input);
            UpdatePlayerMove(input);

            // 2. 武器クールダウン・リロード・反動回復
            var activeSpec = _rules.GetWeapon(ActiveSlot.WeaponId);
            if (_playerFireCooldown > 0) { _playerFireCooldown--; }
            if (_playerReloadRemaining > 0)
            {
                _playerReloadRemaining--;
                if (_playerReloadRemaining == 0)
                {
                    CompleteReload(ActiveSlot, activeSpec);
                }
            }

            _playerRecoil.Tick(activeSpec);

            // 3. プレイヤー射撃
            if (!input.FireHeld)
            {
                _semiAutoLatched = false;
            }

            var wantsFire = activeSpec.FullAuto
                ? (input.FireHeld || input.FirePressed)
                : (input.FirePressed || (input.FireHeld && !_semiAutoLatched));
            if (wantsFire)
            {
                var res = TryFire();
                if (res.Accepted && !activeSpec.FullAuto)
                {
                    _semiAutoLatched = true;
                }
            }
            else if (input.FireHeld && !activeSpec.FullAuto && _semiAutoLatched)
            {
                _lastFireResult = ActionResult.Reject(ActionRejectReason.SemiAutoRequiresRelease);
            }

            // 4. 敵 AI の知覚（チームコールアウト算出のため全員の視覚を先に評価）
            var allySees = false;
            var allyCallout = _playerXY;
            var rawPercepts = new EnemyPercept[_enemies.Length];
            for (var i = 0; i < _enemies.Length; i++)
            {
                rawPercepts[i] = EnemyPerception.Sense(
                    _map,
                    _rules,
                    _enemies[i],
                    _playerXY,
                    _rules.PlayerEyeHeight,
                    IsPlayerAlive,
                    _playerFiredThisTick,
                    _playerFootstepThisTick,
                    allySeesPlayer: false,
                    allyCalloutXY: Vec2i.Zero);
                if (rawPercepts[i].SeesPlayer)
                {
                    allySees = true;
                    allyCallout = _playerXY;
                }
            }

            // 5. 敵 AI の戦術 FSM・移動・射撃
            var playerHitboxList = new[] { new TargetHitbox(-1, _playerXY) };
            for (var i = 0; i < _enemies.Length; i++)
            {
                var enemy = _enemies[i];
                if (!enemy.IsAlive)
                {
                    enemy.DamagedThisTick = false;
                    continue;
                }

                var percept = allySees && !rawPercepts[i].SeesPlayer
                    ? EnemyPerception.Sense(
                        _map,
                        _rules,
                        enemy,
                        _playerXY,
                        _rules.PlayerEyeHeight,
                        IsPlayerAlive,
                        _playerFiredThisTick,
                        _playerFootstepThisTick,
                        allySeesPlayer: true,
                        allyCalloutXY: allyCallout)
                    : rawPercepts[i];

                if (enemy.FireCooldownTicks > 0) { enemy.FireCooldownTicks--; }
                if (enemy.ReloadTicksRemaining > 0)
                {
                    enemy.ReloadTicksRemaining--;
                    if (enemy.ReloadTicksRemaining == 0)
                    {
                        enemy.AmmoInMagazine = _rules.EnemyMagazineSize;
                    }
                }

                var decision = EnemyBrain.Decide(_map, _rules, enemy, in percept, _enemyAiRng);
                enemy.DamagedThisTick = false;
                enemy.FacingYaw = Trig.Normalize(decision.DesiredYaw);

                if (decision.StartReload && enemy.ReloadTicksRemaining == 0)
                {
                    enemy.ReloadTicksRemaining = _rules.EnemyReloadTicks;
                }

                if (decision.MoveDelta.LengthSquared > 0)
                {
                    enemy.PositionXY = MoveBody(_map, enemy.PositionXY, _rules.PlayerBodyHalfWidth, decision.MoveDelta);
                }

                if (decision.WantsToFire && IsPlayerAlive)
                {
                    FireEnemyShot(enemy, playerHitboxList);
                }
            }

            // 6. 勝敗・時間切れ判定（同 Tick は敗北優先）
            _phaseTicksRemaining--;
            var aliveEnemies = CountAliveEnemies();
            if (!IsPlayerAlive)
            {
                FinishRound(RoundOutcome.PlayerEliminated);
            }
            else if (_phaseTicksRemaining <= 0)
            {
                FinishRound(RoundOutcome.TimeExpired);
            }
            else if (aliveEnemies == 0)
            {
                FinishRound(RoundOutcome.PlayerWin);
            }
        }

        private void FireEnemyShot(EnemyState enemy, TargetHitbox[] playerHitbox)
        {
            enemy.AmmoInMagazine--;
            enemy.BurstShotsRemaining--;
            if (enemy.BurstShotsRemaining <= 0)
            {
                enemy.FireCooldownTicks = _rules.EnemyBurstCooldownTicks;
                enemy.BurstShotsRemaining = _rules.EnemyBurstLength;
            }
            else
            {
                enemy.FireCooldownTicks = _rules.EnemyFireIntervalTicks;
            }

            var targetChest = new Vec3i(_playerXY.X, _playerXY.Y, 290);
            Angle3i.LookAt(enemy.EyePos, targetChest, enemy.FacingYaw, out var aimYaw, out var aimPitch);
            var shot = Ballistics.ResolveEnemyShot(
                _map,
                enemy.EyePos,
                aimYaw,
                aimPitch,
                _rules.EnemyVisionRangeUnits,
                _rules.EnemyShotSpreadAngle,
                _rules.EnemyShotDamage,
                _enemySpreadRng,
                playerHitbox);

            var killedPlayer = false;
            if (shot.HitTarget && IsPlayerAlive)
            {
                _playerHp = Math.Max(0, _playerHp - shot.Damage);
                killedPlayer = _playerHp == 0;
                _tickDamages.Add(new(enemy.Id, enemy.EyePos, shot.Damage, _playerHp));
            }

            _tickShots.Add(new(
                fromPlayer: false,
                shooterId: enemy.Id,
                WeaponId.Smg,
                shot.Origin,
                shot.ImpactPoint,
                shot.Zone,
                targetId: -1,
                shot.Damage,
                killedPlayer));
        }

        private void UpdatePlayerLook(TickInput input)
        {
            _playerYaw = Trig.Normalize(_playerYaw + input.YawDelta);
            _playerPitch = Angle3i.ClampPitch(_playerPitch + input.PitchDelta);
        }

        private void UpdatePlayerMove(TickInput input)
        {
            if (!IsPlayerAlive || (input.MoveForward == 0 && input.MoveRight == 0))
            {
                _playerStance = MovementStance.Still;
                _footstepTimer = 0;
                return;
            }

            var speed = input.Walk ? _rules.PlayerWalkSpeedUnitsPerTick : _rules.PlayerMoveSpeedUnitsPerTick;
            var fwdX = Trig.Cos(_playerYaw);
            var fwdY = Trig.Sin(_playerYaw);
            var rightYaw = Trig.Normalize(_playerYaw - (Trig.FullTurn / 4));
            var rightX = Trig.Cos(rightYaw);
            var rightY = Trig.Sin(rightYaw);

            var rawX = (long)(fwdX * input.MoveForward) + (rightX * input.MoveRight);
            var rawY = (long)(fwdY * input.MoveForward) + (rightY * input.MoveRight);
            var len = IntMath.Sqrt((rawX * rawX) + (rawY * rawY));
            if (len == 0)
            {
                _playerStance = MovementStance.Still;
                return;
            }

            var delta = new Vec2i(
                (int)(rawX * speed / len),
                (int)(rawY * speed / len));

            var before = _playerXY;
            _playerXY = MoveBody(_map, _playerXY, _rules.PlayerBodyHalfWidth, delta);
            if (_playerXY == before)
            {
                _playerStance = MovementStance.Still;
                return;
            }

            _playerStance = input.Walk ? MovementStance.Walking : MovementStance.Running;
            if (!input.Walk)
            {
                _footstepTimer++;
                if (_footstepTimer >= 18)
                {
                    _footstepTimer = 0;
                    _playerFootstepThisTick = true;
                }
            }
            else
            {
                _footstepTimer = 0;
            }
        }

        private static Vec2i MoveBody(ArenaMap map, Vec2i centerXY, int halfWidth, Vec2i delta)
        {
            var size = halfWidth * 2;
            var box = new Box(centerXY.X - halfWidth, centerXY.Y - halfWidth, size, size);
            BodyMotion.MoveX(map, ref box, delta.X);
            BodyMotion.MoveY(map, ref box, delta.Y);
            return new(box.X + halfWidth, box.Y + halfWidth);
        }

        private static void CompleteReload(WeaponSlotState slot, WeaponSpec spec)
        {
            var needed = spec.MagazineSize - slot.AmmoInMagazine;
            if (needed <= 0) { return; }
            if (spec.InfiniteReserve)
            {
                slot.AmmoInMagazine = spec.MagazineSize;
                return;
            }

            var loaded = Math.Min(needed, slot.ReserveAmmo);
            slot.AmmoInMagazine += loaded;
            slot.ReserveAmmo -= loaded;
        }

        private void StartRound(int roundNumber, bool keepPrimary)
        {
            _roundNumber = roundNumber;
            _phase = RoundPhase.BuyPhase;
            _lastRoundOutcome = RoundOutcome.None;
            _phaseTicksRemaining = _rules.BuyPhaseTicks;

            _playerSpreadRng = RandomSeries.Derive(_seed, roundNumber, RngPurposePlayerSpread);
            _enemySpreadRng = RandomSeries.Derive(_seed, roundNumber, RngPurposeEnemySpread);
            _enemyAiRng = RandomSeries.Derive(_seed, roundNumber, RngPurposeEnemyAi);

            _playerXY = _map.PlayerSpawn.CenterXY;
            _playerYaw = _map.PlayerStartYaw;
            _playerPitch = 0;
            _playerHp = _rules.PlayerMaxHp;
            _playerStance = MovementStance.Still;
            _playerFireCooldown = 0;
            _playerReloadRemaining = 0;
            _playerRecoil.Reset();
            _semiAutoLatched = false;
            _footstepTimer = 0;

            _secondarySlot = new(_rules.GetWeapon(WeaponId.Pistol));
            if (keepPrimary && _primarySlot != null)
            {
                _primarySlot = new(_rules.GetWeapon(_primarySlot.WeaponId));
                _usingPrimary = true;
            }
            else
            {
                _primarySlot = null;
                _usingPrimary = false;
            }

            for (var i = 0; i < _enemies.Length; i++)
            {
                _enemies[i] = new(i, _map.EnemySpawns[i].CenterXY, Trig.Down, _rules.EnemyMaxHp, _rules.EnemyMagazineSize);
            }
        }

        private void EnterCombatPhase()
        {
            _phase = RoundPhase.Combat;
            _phaseTicksRemaining = _rules.CombatTimeLimitTicks;
        }

        private void FinishRound(RoundOutcome outcome)
        {
            _lastRoundOutcome = outcome;
            _phase = RoundPhase.RoundEnd;
            _phaseTicksRemaining = _rules.RoundEndTicks;

            if (outcome == RoundOutcome.PlayerWin)
            {
                _playerRoundsWon++;
                _credits = Math.Min(_rules.MaxCredits, _credits + _rules.WinRoundReward);
            }
            else
            {
                _enemyRoundsWon++;
                _credits = Math.Min(_rules.MaxCredits, _credits + _rules.LoseRoundReward);
            }
        }

        private TargetHitbox[] CollectAliveEnemyHitboxes()
        {
            var list = new List<TargetHitbox>(_enemies.Length);
            for (var i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].IsAlive)
                {
                    list.Add(_enemies[i].Hitbox);
                }
            }

            return list.ToArray();
        }

        private int CountAliveEnemies()
        {
            var count = 0;
            for (var i = 0; i < _enemies.Length; i++)
            {
                if (_enemies[i].IsAlive) { count++; }
            }

            return count;
        }
    }
}
