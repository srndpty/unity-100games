using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 人間と同じ <see cref="PlayerView"/> と <see cref="TacticalFlow"/> のコマンドだけを使う自動操縦役。
    /// 視界外（視野角外・遮蔽物裏）の敵の位置は読まず、巡回索敵・被弾方向への振り向き・バースト射撃で複数ラウンドを完走する。
    /// 発行した全コマンドは <see cref="CommandRecord.Result"/> の受理可否と事後条件まで厳密に照合する。
    /// </summary>
    public sealed class TacticalPilot
    {
        private static readonly MapCell[] _sweepRoute =
        {
            new(2, 4),
            new(1, 8),
            new(2, 12),
            new(5, 14),
            new(10, 14),
            new(14, 12),
            new(14, 8),
            new(13, 4),
            new(7, 4),
        };

        private readonly TacticalFlow _flow;
        private readonly bool _preferAllWeapons;
        private int _boundMatchId = -1;
        private int _routeIndex;
        private int _lastBuyRound;
        private int _commandsIssued;
        private int _commandsVerified;
        private int _lastVerifiedSequence;
        private bool _burstCooldown;
        private bool _hasAlertTarget;
        private Vec2i _alertTargetXY;
        private int _alertTicksRemaining;

        public TacticalPilot(TacticalFlow flow, bool preferAllWeapons = true)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _preferAllWeapons = preferAllWeapons;
        }

        public int CommandsIssued => _commandsIssued;

        public int CommandsVerified => _commandsVerified;

        public bool UsedPistol { get; private set; }

        public bool UsedSmg { get; private set; }

        public bool UsedRifle { get; private set; }

        /// <summary>設定ルールから導出した最大試合 Tick 上限。</summary>
        public static int ComputeMaxMatchTicks(TacticalRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var maxRounds = (2 * rules.RoundsToWin) - 1;
            var perRound = rules.BuyPhaseTicks + rules.CombatTimeLimitTicks + rules.RoundEndTicks;
            return (maxRounds * perRound) + rules.TicksPerSecond;
        }

        /// <summary>現在の <see cref="PlayerView"/> から 1 Tick 分の操作を判断・実行する。</summary>
        public TickInput StepDecision()
        {
            SyncMatchBinding();

            var view = _flow.CurrentView;
            if (view == null || _flow.Screen != ScreenState.Playing)
            {
                return TickInput.None;
            }

            if (view.Phase == RoundPhase.BuyPhase)
            {
                if (_lastBuyRound != view.RoundNumber)
                {
                    _lastBuyRound = view.RoundNumber;
                    _routeIndex = (view.RoundNumber - 1) * 2 % _sweepRoute.Length;
                    _hasAlertTarget = false;
                    _alertTicksRemaining = 0;
                    TryBuyBestWeapon(view);
                    IssueAndVerify(
                        _flow.FinishBuyPhase(),
                        () =>
                        {
                            var after = _flow.CurrentView;
                            if (after == null || after.Phase != RoundPhase.Combat)
                            {
                                throw new InvalidOperationException("FinishBuyPhase 後に Combat フェーズへ遷移していません。");
                            }
                        });
                }

                return TickInput.None;
            }

            if (view.Phase != RoundPhase.Combat || !view.IsAlive)
            {
                return TickInput.None;
            }

            // 弾切れならリロード、予備も無ければサブ武器へ切替
            if (view.AmmoInMagazine == 0 && !view.IsReloading)
            {
                if (view.InfiniteReserve || view.ReserveAmmo > 0)
                {
                    IssueAndVerify(
                        _flow.StartReload(),
                        () =>
                        {
                            var after = _flow.CurrentView;
                            if (after == null || !after.IsReloading)
                            {
                                throw new InvalidOperationException("StartReload 後にリロード状態になっていません。");
                            }
                        });
                }
                else if (view.ActiveWeapon != WeaponId.Pistol)
                {
                    IssueAndVerify(
                        _flow.SwitchSlot(primary: false),
                        () =>
                        {
                            var after = _flow.CurrentView;
                            if (after == null || after.ActiveWeapon != WeaponId.Pistol)
                            {
                                throw new InvalidOperationException("SwitchSlot(false) 後にピストルへ切り替わっていません。");
                            }
                        });
                }

                return TickInput.None;
            }

            // 1. 視界内（視野角内かつ遮蔽なし）に敵がいる場合：最も近い敵を狙ってバースト射撃
            if (view.VisibleEnemies.Count > 0)
            {
                _hasAlertTarget = false;
                _alertTicksRemaining = 0;
                var target = PickClosestEnemy(view);
                var aimPoint = target.HeadCenter;
                Angle3i.LookAt(view.EyePos, aimPoint, view.Yaw, out var desiredYaw, out var desiredPitch);
                var yawDelta = ClampTurn(Angle3i.ShortestDelta(view.Yaw, desiredYaw), 2400);
                var pitchDelta = ClampTurn(desiredPitch - view.Pitch, 1800);

                var aligned = Math.Abs(Angle3i.ShortestDelta(view.Yaw, desiredYaw)) <= 900
                    && Math.Abs(desiredPitch - view.Pitch) <= 900;

                if (Math.Abs(view.RecoilPitchOffset) > 650)
                {
                    _burstCooldown = true;
                }
                else if (Math.Abs(view.RecoilPitchOffset) < 220)
                {
                    _burstCooldown = false;
                }

                var shouldFire = aligned && !view.IsReloading && !_burstCooldown && view.AmmoInMagazine > 0;
                return new(
                    moveForward: 0,
                    moveRight: 0,
                    walk: true,
                    yawDelta,
                    pitchDelta,
                    fireHeld: shouldFire,
                    firePressed: shouldFire);
            }

            // 2. 被弾方向インジケータが直近にあればその方向へ振り向く（人間と同じ被弾方向手がかり）
            if (_hasAlertTarget && _alertTicksRemaining > 0)
            {
                _alertTicksRemaining--;
                var alertYaw = Trig.Atan2(_alertTargetXY.Y - view.PlayerXY.Y, _alertTargetXY.X - view.PlayerXY.X, view.Yaw);
                var diff = Angle3i.ShortestDelta(view.Yaw, alertYaw);
                if (Math.Abs(diff) <= 600)
                {
                    _hasAlertTarget = false;
                }

                return new(
                    moveForward: 0,
                    moveRight: 0,
                    walk: true,
                    yawDelta: ClampTurn(diff, 2800),
                    pitchDelta: ClampTurn(-view.Pitch, 1200),
                    fireHeld: false,
                    firePressed: false);
            }

            // 3. 視界内に敵がいない場合：アリーナ巡回ルートを移動しながら進行方向を警戒
            var waypoint = _sweepRoute[_routeIndex % _sweepRoute.Length];
            var targetXY = waypoint.CenterXY;
            if ((targetXY - view.PlayerXY).LengthSquared <= 140L * 140L)
            {
                _routeIndex = (_routeIndex + 1) % _sweepRoute.Length;
                waypoint = _sweepRoute[_routeIndex % _sweepRoute.Length];
            }

            var currentCell = ArenaMap.CellOf(view.PlayerXY);
            var field = _flow.Map.BuildDistanceField(waypoint);
            var nextCell = field.NextStepFrom(currentCell);
            var stepTarget = nextCell.CenterXY;
            var moveYaw = Trig.Atan2(stepTarget.Y - view.PlayerXY.Y, stepTarget.X - view.PlayerXY.X, view.Yaw);
            var turnYaw = ClampTurn(Angle3i.ShortestDelta(view.Yaw, moveYaw), 2200);
            var pitchReset = ClampTurn(-view.Pitch, 1200);

            return new(
                moveForward: 1,
                moveRight: 0,
                walk: false,
                yawDelta: turnYaw,
                pitchDelta: pitchReset,
                fireHeld: false,
                firePressed: false);
        }

        /// <summary>1 Tick 実行後に Core が実際に発砲したイベントと被弾イベントを観測する。</summary>
        public void ObserveTickOutcome()
        {
            var match = _flow.CurrentMatch;
            if (match == null) { return; }

            var shots = match.TickShots;
            for (var i = 0; i < shots.Count; i++)
            {
                if (shots[i].FromPlayer)
                {
                    RecordWeaponUsage(shots[i].WeaponId);
                }
            }

            var damages = match.TickDamages;
            if (damages.Count > 0)
            {
                _hasAlertTarget = true;
                _alertTargetXY = damages[damages.Count - 1].AttackerPos.XY;
                _alertTicksRemaining = 45;
            }
        }

        /// <summary>試合終了または導出上限 Tick まで自動操縦で進める。</summary>
        public bool RunMatchToCompletion(int? maxTicks = null)
        {
            var limit = maxTicks ?? ComputeMaxMatchTicks(_flow.Rules);
            for (var t = 0; t < limit && _flow.Screen == ScreenState.Playing; t++)
            {
                var input = StepDecision();
                _flow.StepOneTick(input);
                ObserveTickOutcome();
            }

            VerifyFinished();
            return _flow.Screen == ScreenState.MatchEnd;
        }

        public void VerifyFinished()
        {
            if (_commandsIssued != _commandsVerified)
            {
                throw new InvalidOperationException($"発行コマンド数 ({_commandsIssued}) と照合済み数 ({_commandsVerified}) が一致しません。");
            }
        }

        /// <summary>命令記録が受理済みかつ連番単調増加であることを検証する（テストからも直接検証可能）。</summary>
        public static void AssertCommandAccepted(CommandRecord record, int previousSequence)
        {
            if (record.Sequence <= previousSequence)
            {
                throw new InvalidOperationException($"コマンド記録の連番が単調増加していません（prev={previousSequence}, cur={record.Sequence}）。");
            }

            if (!record.Result.Accepted)
            {
                throw new InvalidOperationException($"想定外のコマンド拒否が発生しました（{record.Kind}: {record.Result.Reason}）。");
            }
        }

        private void SyncMatchBinding()
        {
            if (_boundMatchId == _flow.MatchId) { return; }
            _boundMatchId = _flow.MatchId;
            _routeIndex = 0;
            _lastBuyRound = 0;
            _commandsIssued = 0;
            _commandsVerified = 0;
            _burstCooldown = false;
            _hasAlertTarget = false;
            _alertTicksRemaining = 0;
            UsedPistol = false;
            UsedSmg = false;
            UsedRifle = false;
        }

        private void TryBuyBestWeapon(PlayerView view)
        {
            var rifleSpec = _flow.Rules.GetWeapon(WeaponId.Rifle);
            var smgSpec = _flow.Rules.GetWeapon(WeaponId.Smg);

            if (_preferAllWeapons && view.RoundNumber == 2 && view.Credits >= smgSpec.Price && view.PrimaryWeapon == null)
            {
                BuyAndVerify(WeaponId.Smg, view.Credits, smgSpec.Price);
                return;
            }

            if (view.Credits >= rifleSpec.Price && view.PrimaryWeapon != WeaponId.Rifle)
            {
                BuyAndVerify(WeaponId.Rifle, view.Credits, rifleSpec.Price);
            }
            else if (view.Credits >= smgSpec.Price && view.PrimaryWeapon == null)
            {
                BuyAndVerify(WeaponId.Smg, view.Credits, smgSpec.Price);
            }
        }

        private void BuyAndVerify(WeaponId weaponId, int creditsBefore, int price)
        {
            IssueAndVerify(
                _flow.BuyWeapon(weaponId),
                () =>
                {
                    var after = _flow.CurrentView;
                    if (after == null
                        || after.Credits != creditsBefore - price
                        || after.PrimaryWeapon != weaponId
                        || after.ActiveWeapon != weaponId)
                    {
                        throw new InvalidOperationException($"BuyWeapon({weaponId}) の事後条件（残高・装備）が一致しません。");
                    }
                });
        }

        private void IssueAndVerify(CommandRecord record, Action verifyPostCondition)
        {
            _commandsIssued++;
            AssertCommandAccepted(record, _lastVerifiedSequence);
            verifyPostCondition();
            _lastVerifiedSequence = record.Sequence;
            _commandsVerified++;
        }

        private void RecordWeaponUsage(WeaponId weapon)
        {
            if (weapon == WeaponId.Pistol) { UsedPistol = true; }
            else if (weapon == WeaponId.Smg) { UsedSmg = true; }
            else if (weapon == WeaponId.Rifle) { UsedRifle = true; }
        }

        private static VisibleEnemyView PickClosestEnemy(PlayerView view)
        {
            var best = view.VisibleEnemies[0];
            var bestDist = (best.PositionXY - view.PlayerXY).LengthSquared;
            for (var i = 1; i < view.VisibleEnemies.Count; i++)
            {
                var cand = view.VisibleEnemies[i];
                var d = (cand.PositionXY - view.PlayerXY).LengthSquared;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = cand;
                }
            }

            return best;
        }

        private static int ClampTurn(int delta, int maxStep)
        {
            if (delta > maxStep) { return maxStep; }
            if (delta < -maxStep) { return -maxStep; }
            return delta;
        }
    }

    /// <summary>ビルド前検証・回帰テスト用のプレイアビリティ検査。</summary>
    public static class Playability
    {
        public static void VerifyDefaultConfig(TacticalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var rules = config.BuildRules();

            // 1. 複数シードでの BO3 完走と勝率確認（視錐台制限あり）
            var seeds = new[] { 8101, 8102, 8103, 8104 };
            var playerWins = 0;
            for (var i = 0; i < seeds.Length; i++)
            {
                var flow = new TacticalFlow(rules, seeds[i]);
                flow.StartNewMatch(seeds[i]);
                var pilot = new TacticalPilot(flow);
                var finished = pilot.RunMatchToCompletion();
                if (!finished)
                {
                    throw new InvalidOperationException($"シード {seeds[i]} が上限 Tick 内に決着しませんでした。");
                }

                var match = flow.CurrentMatch!;
                if (match.RoundNumber < rules.RoundsToWin)
                {
                    throw new InvalidOperationException($"シード {seeds[i]} が複数ラウンドを完走していません。");
                }

                if (match.PlayerWonMatch)
                {
                    playerWins++;
                }
            }

            if (playerWins == 0)
            {
                throw new InvalidOperationException("検証シード群で操縦役が 1 試合も勝利できませんでした（難易度設定を確認してください）。");
            }

            // 2. 全 3 武器（Pistol / SMG / Rifle）の購入・実際の発砲・リロード成立を確認
            VerifyAllWeaponsFireAndReload(config);
        }

        private static void VerifyAllWeaponsFireAndReload(TacticalConfig baseConfig)
        {
            var weapons = new[] { WeaponId.Pistol, WeaponId.Smg, WeaponId.Rifle };
            for (var i = 0; i < weapons.Length; i++)
            {
                var weapon = weapons[i];
                var testCfg = baseConfig.Clone();
                testCfg.StartingCredits = Math.Max(testCfg.StartingCredits, testCfg.RiflePrice);
                var flow = new TacticalFlow(testCfg, 8150 + i);
                flow.StartNewMatch(8150 + i);

                var buyRec = flow.BuyWeapon(weapon);
                if (!buyRec.Result.Accepted)
                {
                    throw new InvalidOperationException($"武器 {weapon} の購入に失敗しました: {buyRec.Result.Reason}");
                }

                if (!flow.FinishBuyPhase().Result.Accepted)
                {
                    throw new InvalidOperationException($"武器 {weapon} の戦闘開始に失敗しました。");
                }

                flow.StepOneTick(new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
                var shots = flow.DrainShotEvents();
                var fired = false;
                for (var s = 0; s < shots.Length; s++)
                {
                    if (shots[s].FromPlayer && shots[s].WeaponId == weapon) { fired = true; break; }
                }

                if (!fired)
                {
                    throw new InvalidOperationException($"武器 {weapon} の実発砲イベントが記録されませんでした。");
                }

                var reloadRec = flow.StartReload();
                if (!reloadRec.Result.Accepted)
                {
                    throw new InvalidOperationException($"武器 {weapon} のリロード開始に失敗しました: {reloadRec.Result.Reason}");
                }
            }
        }
    }
}
