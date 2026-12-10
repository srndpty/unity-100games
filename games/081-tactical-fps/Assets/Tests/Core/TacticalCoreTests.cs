using System;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    [TestFixture]
    public sealed class TacticalCoreTests
    {
        [Test]
        public void FullWallBlocksBothSightRaycastAndBallistics()
        {
            var map = ArenaMap.CreateDefault();
            var rules = TacticalConfig.CreateDefault().BuildRules();

            // Row 6 の Col 6..9 はフル壁（高さ 2.5m）。南側 (7, 5) から北側 (7, 7) を狙う。
            var origin = new Vec3i(new MapCell(7, 5).CenterXY.X, new MapCell(7, 5).CenterXY.Y, rules.PlayerEyeHeight);
            var enemyPos = new MapCell(7, 7).CenterXY;
            var targets = new[] { new TargetHitbox(0, enemyPos) };

            Assert.That(SightRaycast.HasClearLineOfSight(map, origin, new(enemyPos.X, enemyPos.Y, 400)), Is.False);

            var sightHit = SightRaycast.CastAimRay(map, origin, Trig.Up, 0, 4096, targets);
            Assert.That(sightHit.Zone, Is.EqualTo(HitZone.Obstacle));
            Assert.That(sightHit.HitEnemy, Is.False);

            var rng = new RandomSeries(101);
            var recoil = default(RecoilState);
            var shot = Ballistics.ResolveWeaponShot(
                map,
                origin,
                Trig.Up,
                0,
                rules.GetWeapon(WeaponId.Rifle),
                in recoil,
                MovementStance.Still,
                rng,
                targets);

            Assert.That(shot.Zone, Is.EqualTo(HitZone.Obstacle));
            Assert.That(shot.HitTarget, Is.False);
            Assert.That(shot.Damage, Is.EqualTo(0));
        }

        [Test]
        public void LowCoverBlocksLowerBodyButAllowsHeadshot()
        {
            var map = ArenaMap.CreateDefault();
            var rules = TacticalConfig.CreateDefault().BuildRules();

            // Row 2 の Col 7 は腰高カバー（高さ 282 = 1.10m）。南側 (7, 1) から北側 (7, 3) の敵を狙う。
            var origin = new Vec3i(new MapCell(7, 1).CenterXY.X, new MapCell(7, 1).CenterXY.Y, rules.PlayerEyeHeight);
            var enemyPos = new MapCell(7, 3).CenterXY;
            var targets = new[] { new TargetHitbox(0, enemyPos) };

            // 胴体下部（Z=140）を狙うと腰高カバーに遮られる
            Angle3i.LookAt(origin, new(enemyPos.X, enemyPos.Y, 140), Trig.Up, out var lowYaw, out var lowPitch);
            var lowHit = SightRaycast.CastAimRay(map, origin, lowYaw, lowPitch, 4096, targets);
            Assert.That(lowHit.Zone, Is.EqualTo(HitZone.Obstacle));

            // 頭部中心（Z=403）を狙うと腰高カバーを越えて頭部命中
            Angle3i.LookAt(origin, new(enemyPos.X, enemyPos.Y, 403), Trig.Up, out var headYaw, out var headPitch);
            var headHit = SightRaycast.CastAimRay(map, origin, headYaw, headPitch, 4096, targets);
            Assert.That(headHit.Zone, Is.EqualTo(HitZone.Head));
            Assert.That(headHit.TargetId, Is.EqualTo(0));
        }

        [Test]
        public void SightRaycastAndBallisticsSeparateRecoilAndMoveSpread()
        {
            var map = ArenaMap.CreateDefault();
            var rules = TacticalConfig.CreateDefault().BuildRules();
            var rifle = rules.GetWeapon(WeaponId.Rifle);

            // 視線が通る開けた縦レーン：Col 1 の Row 1 から Row 13 の敵頭部を狙う（12m 先）
            var origin = new Vec3i(new MapCell(1, 1).CenterXY.X, new MapCell(1, 1).CenterXY.Y, rules.PlayerEyeHeight);
            var enemyPos = new MapCell(1, 13).CenterXY;
            var targets = new[] { new TargetHitbox(0, enemyPos) };
            Angle3i.LookAt(origin, new(enemyPos.X, enemyPos.Y, 403), Trig.Up, out var aimYaw, out var aimPitch);

            // 純粋な視線 Raycast は確実に頭部を捉える
            var sight = SightRaycast.CastAimRay(map, origin, aimYaw, aimPitch, rifle.MaxRangeUnits, targets);
            Assert.That(sight.Zone, Is.EqualTo(HitZone.Head));

            // 連射後の反動蓄積状態では、視線が頭部を捉えたままでも弾道は大きく上に外れる
            var recoil = default(RecoilState);
            for (var i = 0; i < 6; i++)
            {
                recoil.ApplyShot(rifle);
            }

            var shot = Ballistics.ResolveWeaponShot(
                map,
                origin,
                aimYaw,
                aimPitch,
                rifle,
                in recoil,
                MovementStance.Running,
                new(77),
                targets);

            Assert.That(shot.ShotPitch, Is.GreaterThan(aimPitch + 1000));
            Assert.That(shot.HitTarget, Is.False);
        }

        [Test]
        public void AmmoAndReloadIntegrityEnforcedAcrossWeapons()
        {
            var config = TacticalConfig.CreateDefault();
            config.StartingCredits = 3000;
            config.SmgMagazineSize = 4;
            config.SmgReserveAmmo = 6;
            config.SmgReloadTicks = 12;
            config.SmgFireIntervalTicks = 4;

            var match = new TacticalMatch(config, seed: 42);
            Assert.That(match.BuyWeapon(WeaponId.Smg).Accepted, Is.True);
            Assert.That(match.FinishBuyPhase().Accepted, Is.True);

            // 満弾時はリロード拒否
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.MagazineFull));

            // 4 発撃ち切る
            for (var i = 0; i < 4; i++)
            {
                Assert.That(match.TryFire().Accepted, Is.True);
                for (var t = 0; t < config.SmgFireIntervalTicks; t++)
                {
                    match.Step(TickInput.None);
                }
            }

            Assert.That(match.AmmoInMagazine, Is.EqualTo(0));
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.EmptyMagazine));

            // リロード開始 → 途中は射撃も重複リロードも拒否
            Assert.That(match.StartReload().Accepted, Is.True);
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.AlreadyReloading));
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.AlreadyReloading));

            // ReloadTicks - 1 まではまだ 0 発
            for (var t = 0; t < config.SmgReloadTicks - 1; t++)
            {
                match.Step(TickInput.None);
            }

            Assert.That(match.AmmoInMagazine, Is.EqualTo(0));
            match.Step(TickInput.None);
            Assert.That(match.AmmoInMagazine, Is.EqualTo(4));
            Assert.That(match.ReserveAmmo, Is.EqualTo(2));

            // さらに 4 発撃ち切ってリロードすると残り予備 2 発のみ装填される
            for (var i = 0; i < 4; i++)
            {
                Assert.That(match.TryFire().Accepted, Is.True);
                for (var t = 0; t < config.SmgFireIntervalTicks; t++)
                {
                    match.Step(TickInput.None);
                }
            }

            Assert.That(match.StartReload().Accepted, Is.True);
            for (var t = 0; t < config.SmgReloadTicks; t++)
            {
                match.Step(TickInput.None);
            }

            Assert.That(match.AmmoInMagazine, Is.EqualTo(2));
            Assert.That(match.ReserveAmmo, Is.EqualTo(0));

            // 2 発撃ち切ると予備 0 でリロード拒否
            for (var i = 0; i < 2; i++)
            {
                Assert.That(match.TryFire().Accepted, Is.True);
                for (var t = 0; t < config.SmgFireIntervalTicks; t++)
                {
                    match.Step(TickInput.None);
                }
            }

            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.NoReserveAmmo));

            // 武器切替でリロード中断を検証（ピストルは予備無限）
            Assert.That(match.SwitchSlot(primary: false).Accepted, Is.True);
            Assert.That(match.ActiveWeaponId, Is.EqualTo(WeaponId.Pistol));
            for (var t = 0; t < 10; t++) { match.Step(TickInput.None); }
            Assert.That(match.TryFire().Accepted, Is.True);
            var ammoBeforeCancel = match.AmmoInMagazine;
            Assert.That(match.StartReload().Accepted, Is.True);
            Assert.That(match.SwitchSlot(primary: true).Accepted, Is.True);
            Assert.That(match.ReloadTicksRemaining, Is.EqualTo(0));
            Assert.That(match.SwitchSlot(primary: false).Accepted, Is.True);
            Assert.That(match.AmmoInMagazine, Is.EqualTo(ammoBeforeCancel));
        }

        [Test]
        public void CannotAttackInBuyPhaseOrAfterDefeatAndMatchEnd()
        {
            var config = TacticalConfig.CreateDefault();
            config.CombatTimeLimitTicks = 600;
            config.RoundsToWin = 1;
            config.RoundEndTicks = 30;

            var match = new TacticalMatch(config, seed: 7);

            // BuyPhase 中は攻撃不可
            Assert.That(match.Phase, Is.EqualTo(RoundPhase.BuyPhase));
            var ammoBuy = match.AmmoInMagazine;
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            match.Step(new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
            Assert.That(match.AmmoInMagazine, Is.EqualTo(ammoBuy));

            // 戦闘開始後、時間切れまで待機して敗北させる
            Assert.That(match.FinishBuyPhase().Accepted, Is.True);
            for (var t = 0; t < config.CombatTimeLimitTicks; t++)
            {
                match.Step(TickInput.None);
                if (match.Phase != RoundPhase.Combat) { break; }
            }

            Assert.That(match.Phase, Is.EqualTo(RoundPhase.RoundEnd));
            Assert.That(match.LastRoundOutcome, Is.Not.EqualTo(RoundOutcome.PlayerWin));

            // 敗北直後（RoundEnd）は攻撃・リロード不可
            var shotsBefore = match.TotalShotsFired;
            var ammoBefore = match.AmmoInMagazine;
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            match.Step(new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
            Assert.That(match.TotalShotsFired, Is.EqualTo(shotsBefore));
            Assert.That(match.AmmoInMagazine, Is.EqualTo(ammoBefore));

            // MatchEnd 到達後も攻撃不可・ハッシュ不変
            for (var t = 0; t < config.RoundEndTicks + 5; t++)
            {
                match.Step(TickInput.None);
            }

            Assert.That(match.Phase, Is.EqualTo(RoundPhase.MatchEnd));
            var hashAtEnd = match.ComputeStateHash();
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            match.Step(new(1, 0, false, 100, 50, fireHeld: true, firePressed: true));
            Assert.That(match.ComputeStateHash(), Is.EqualTo(hashAtEnd));
        }

        [Test]
        public void WeaponsExhibitDistinctRecoilAndSpreadProfiles()
        {
            var rules = TacticalConfig.CreateDefault().BuildRules();
            var pistol = rules.GetWeapon(WeaponId.Pistol);
            var smg = rules.GetWeapon(WeaponId.Smg);
            var rifle = rules.GetWeapon(WeaponId.Rifle);

            MeasureBurst(pistol, 6, out var pistolMaxPitch, out var pistolYawSpan);
            MeasureBurst(smg, 6, out var smgMaxPitch, out var smgYawSpan);
            MeasureBurst(rifle, 6, out var rifleMaxPitch, out var rifleYawSpan);

            // ライフルは縦反動が最も大きく、SMG は横ブレがピストルより大きい
            Assert.That(rifleMaxPitch, Is.GreaterThan(smgMaxPitch));
            Assert.That(smgMaxPitch, Is.GreaterThan(pistolMaxPitch));
            Assert.That(smgYawSpan, Is.GreaterThan(pistolYawSpan));

            // 移動拡散の差：ライフルは静止時最も高精度だが、走り撃ちペナルティが最大
            var zeroRecoil = default(RecoilState);
            var rifleStill = Ballistics.ComputeSpreadAngle(rifle, MovementStance.Still, in zeroRecoil);
            var rifleRun = Ballistics.ComputeSpreadAngle(rifle, MovementStance.Running, in zeroRecoil);
            var smgStill = Ballistics.ComputeSpreadAngle(smg, MovementStance.Still, in zeroRecoil);
            Assert.That(rifleStill, Is.LessThan(smgStill));
            Assert.That(rifleRun, Is.GreaterThan(rifleStill * 10));
            Assert.That(rifleYawSpan, Is.GreaterThan(pistolYawSpan));
        }

        [Test]
        public void EnemyPerceptionAndFsmRespectOcclusionAndObservationEquivalence()
        {
            var matchA = new TacticalMatch(TacticalConfig.CreateDefault(), seed: 202);
            var matchB = new TacticalMatch(TacticalConfig.CreateDefault(), seed: 203);
            matchA.FinishBuyPhase();
            matchB.FinishBuyPhase();

            // 初期配置では中央の壁と距離でプレイヤーから見えない敵が存在する
            var viewA = matchA.BuildPlayerView();
            Assert.That(viewA.VisibleEnemies.Count, Is.LessThan(ArenaMap.EnemyCount));

            // 異なるシードで視界外の敵の乱数状態が異なっていても、同一初期配置での PlayerView は同値
            var viewB = matchB.BuildPlayerView();
            Assert.That(viewB.VisibleEnemies.Count, Is.EqualTo(viewA.VisibleEnemies.Count));
            Assert.That(viewB.AimSightHit.Zone, Is.EqualTo(viewA.AimSightHit.Zone));
            Assert.That(viewB.AimSightHit.Point, Is.EqualTo(viewA.AimSightHit.Point));

            // 発砲すると聴覚範囲内の敵が Investigate 以上へ反応する
            matchA.Step(new(0, 0, false, 0, 0, fireHeld: true, firePressed: true));
            var anyAlerted = false;
            for (var i = 0; i < matchA.Enemies.Count; i++)
            {
                if (matchA.Enemies[i].State != EnemyTacticState.Patrol)
                {
                    anyAlerted = true;
                }
            }

            Assert.That(anyAlerted, Is.True);
        }

        [Test]
        public void PlayerViewExcludesEnemiesOutsideHorizontalAndVerticalFov()
        {
            var match = new TacticalMatch(TacticalConfig.CreateDefault(), seed: 8101);
            match.FinishBuyPhase();

            // 敵の視界に入る位置まで前進し、視界内の敵を 1 体見つける
            // 左レーン（Col 2）へ移動して北を向くと Enemy 0 (2, 14) が視界内に入る
            for (var t = 0; t < 180; t++)
            {
                match.Step(new(moveForward: 0, moveRight: -1, walk: true, 0, 0, false, false));
                if (match.PlayerXY.X <= new MapCell(2, 1).CenterXY.X) { break; }
            }

            // 北向き（Yaw = Trig.Up, Pitch = 0）で正面に敵が見える状態を作る
            var frontView = match.BuildPlayerView();
            if (frontView.VisibleEnemies.Count == 0)
            {
                for (var t = 0; t < 180; t++)
                {
                    match.Step(new(moveForward: 1, moveRight: 0, walk: true, 0, 0, false, false));
                    frontView = match.BuildPlayerView();
                    if (frontView.VisibleEnemies.Count > 0) { break; }
                }
            }

            Assert.That(frontView.VisibleEnemies.Count, Is.GreaterThan(0), "正面に敵が見える状態を作れませんでした。");

            // 背後（180度回転）を向くと、遮蔽物がなくても視野角外のため PlayerView から除外される
            var behindMatch = match.Clone();
            behindMatch.Step(new(0, 0, false, yawDelta: Trig.FullTurn / 2, pitchDelta: 0, false, false));
            Assert.That(behindMatch.BuildPlayerView().VisibleEnemies.Count, Is.EqualTo(0));

            // 真横（90度回転）を向くと視野角外のため除外される
            var sideMatch = match.Clone();
            sideMatch.Step(new(0, 0, false, yawDelta: Trig.FullTurn / 4, pitchDelta: 0, false, false));
            Assert.That(sideMatch.BuildPlayerView().VisibleEnemies.Count, Is.EqualTo(0));

            // 真上（MaxPitch = 約80度）を向くと垂直視野角外のため除外される
            var upMatch = match.Clone();
            upMatch.Step(new(0, 0, false, yawDelta: 0, pitchDelta: Angle3i.MaxPitch, false, false));
            Assert.That(upMatch.BuildPlayerView().VisibleEnemies.Count, Is.EqualTo(0));
        }

        [Test]
        public void RejectedCommandsNeverMutateStateOrHash()
        {
            var config = TacticalConfig.CreateDefault();
            config.StartingCredits = 1500;
            var match = new TacticalMatch(config, seed: 8101);

            // 資金不足のライフル購入は拒否され、ハッシュ不変
            var hashBeforePoorBuy = match.ComputeStateHash();
            Assert.That(match.BuyWeapon(WeaponId.Rifle).Reason, Is.EqualTo(ActionRejectReason.InsufficientCredits));
            Assert.That(match.ComputeStateHash(), Is.EqualTo(hashBeforePoorBuy));

            // SMG を購入 → ピストルへ切替 → 再度 SMG 購入（AlreadyOwned 拒否）で装備もハッシュも変わらない
            Assert.That(match.BuyWeapon(WeaponId.Smg).Accepted, Is.True);
            Assert.That(match.SwitchSlot(primary: false).Accepted, Is.True);
            Assert.That(match.ActiveWeaponId, Is.EqualTo(WeaponId.Pistol));

            var hashBeforeDupBuy = match.ComputeStateHash();
            var dupResult = match.BuyWeapon(WeaponId.Smg);
            Assert.That(dupResult.Accepted, Is.False);
            Assert.That(dupResult.Reason, Is.EqualTo(ActionRejectReason.AlreadyOwned));
            Assert.That(match.ActiveWeaponId, Is.EqualTo(WeaponId.Pistol));
            Assert.That(match.ComputeStateHash(), Is.EqualTo(hashBeforeDupBuy));

            // BuyPhase 中の射撃・リロード拒否でもハッシュ不変
            Assert.That(match.TryFire().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.WrongPhase));
            Assert.That(match.ComputeStateHash(), Is.EqualTo(hashBeforeDupBuy));

            // Combat 開始後の満弾リロード拒否でもハッシュ不変
            Assert.That(match.FinishBuyPhase().Accepted, Is.True);
            var hashBeforeFullReload = match.ComputeStateHash();
            Assert.That(match.StartReload().Reason, Is.EqualTo(ActionRejectReason.MagazineFull));
            Assert.That(match.ComputeStateHash(), Is.EqualTo(hashBeforeFullReload));
        }

        [Test]
        public void DeterminismCloneAndConfigValidation()
        {
            var config = TacticalConfig.CreateDefault();
            var m1 = new TacticalMatch(config, seed: 8101);
            var m2 = new TacticalMatch(config, seed: 8101);
            m1.FinishBuyPhase();
            m2.FinishBuyPhase();

            for (var t = 0; t < 180; t++)
            {
                var input = new TickInput(
                    moveForward: t < 60 ? 1 : 0,
                    moveRight: t % 40 < 20 ? 1 : -1,
                    walk: t % 30 < 15,
                    yawDelta: t % 20 == 0 ? 500 : 0,
                    pitchDelta: 0,
                    fireHeld: t % 15 == 0,
                    firePressed: t % 15 == 0);
                m1.Step(input);
                m2.Step(input);
                Assert.That(m1.ComputeStateHash(), Is.EqualTo(m2.ComputeStateHash()));
            }

            // .NET と Mono の両ランタイムで固定期待ハッシュと完全一致することを確認
            Assert.That(m1.ComputeStateHash(), Is.EqualTo(0x2891981Cu));

            // Clone は同一ハッシュを保ち、以後の進行は独立
            var clone = m1.Clone();
            Assert.That(clone.ComputeStateHash(), Is.EqualTo(m1.ComputeStateHash()));
            clone.Step(new(1, 0, false, 1000, 0, true, true));
            Assert.That(clone.ComputeStateHash(), Is.Not.EqualTo(m1.ComputeStateHash()));

            // 設定の 1 項目変更で指紋とハッシュが変わる
            var modConfig = config.Clone();
            modConfig.RifleBodyDamage += 1;
            var m3 = new TacticalMatch(modConfig, seed: 8101);
            Assert.That(m3.Rules.Fingerprint, Is.Not.EqualTo(m1.Rules.Fingerprint));

            // 範囲外の設定は拒否される
            var badConfig = config.Clone();
            badConfig.RoundsToWin = 0;
            Assert.Throws<ArgumentOutOfRangeException>(() => badConfig.Validate());
        }

        private static void MeasureBurst(WeaponSpec spec, int shots, out int maxPitch, out int yawSpan)
        {
            var recoil = default(RecoilState);
            maxPitch = 0;
            var minYaw = 0;
            var maxYaw = 0;
            for (var i = 0; i < shots; i++)
            {
                recoil.ApplyShot(spec);
                if (recoil.PitchOffset > maxPitch) { maxPitch = recoil.PitchOffset; }
                if (recoil.YawOffset < minYaw) { minYaw = recoil.YawOffset; }
                if (recoil.YawOffset > maxYaw) { maxYaw = recoil.YawOffset; }
            }

            yawSpan = maxYaw - minYaw;
        }
    }
}
