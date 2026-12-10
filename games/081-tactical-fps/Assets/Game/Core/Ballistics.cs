using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>移動状態に応じた拡散ペナルティの区分。</summary>
    public enum MovementStance
    {
        Still = 0,
        Walking = 1,
        Running = 2,
    }

    /// <summary>弾道計算・命中解決の 1 発分の結果。</summary>
    public readonly struct BallisticResult
    {
        public BallisticResult(
            Vec3i origin,
            Vec3i impactPoint,
            int shotYaw,
            int shotPitch,
            int spreadAngle,
            HitZone zone,
            int targetId,
            int damage)
        {
            Origin = origin;
            ImpactPoint = impactPoint;
            ShotYaw = shotYaw;
            ShotPitch = shotPitch;
            SpreadAngle = spreadAngle;
            Zone = zone;
            TargetId = targetId;
            Damage = damage;
        }

        public Vec3i Origin { get; }

        public Vec3i ImpactPoint { get; }

        public int ShotYaw { get; }

        public int ShotPitch { get; }

        public int SpreadAngle { get; }

        public HitZone Zone { get; }

        public int TargetId { get; }

        public int Damage { get; }

        public bool HitTarget => Zone == HitZone.Head || Zone == HitZone.Body;
    }

    /// <summary>
    /// 弾道計算モジュール（射撃判定の 2 段目）。
    /// 純粋な視線角度（Yaw, Pitch）とは分離し、反動オフセット・移動拡散・決定論的乱数から実弾方向を合成して着弾を解決する。
    /// </summary>
    public static class Ballistics
    {
        /// <summary>現在の武器・移動姿勢・反動蓄積に対する有効拡散角（HUD クロスヘア広がりにも共用）。</summary>
        public static int ComputeSpreadAngle(WeaponSpec spec, MovementStance stance, in RecoilState recoil)
        {
            if (spec == null) { throw new ArgumentNullException(nameof(spec)); }
            var movePenalty = stance switch
            {
                MovementStance.Running => spec.MoveSpreadPenaltyAngle,
                MovementStance.Walking => spec.WalkSpreadPenaltyAngle,
                _ => 0,
            };

            var recoilSpread = (Math.Abs(recoil.PitchOffset) + Math.Abs(recoil.YawOffset)) / 6;
            return spec.BaseSpreadAngle + movePenalty + recoilSpread;
        }

        /// <summary>プレイヤーまたは武器仕様に基づく 1 発の弾道と命中を解決する。</summary>
        public static BallisticResult ResolveWeaponShot(
            ArenaMap map,
            Vec3i origin,
            int aimYaw,
            int aimPitch,
            WeaponSpec spec,
            in RecoilState recoil,
            MovementStance stance,
            RandomSeries rng,
            IReadOnlyList<TargetHitbox> targets)
        {
            if (spec == null) { throw new ArgumentNullException(nameof(spec)); }
            if (rng == null) { throw new ArgumentNullException(nameof(rng)); }

            var spread = ComputeSpreadAngle(spec, stance, in recoil);
            var jitterYaw = spread > 0 ? rng.Range(-spread, spread) : 0;
            var jitterPitch = spread > 0 ? rng.Range(-spread, spread) : 0;

            var shotYaw = Trig.Normalize(aimYaw + recoil.YawOffset + jitterYaw);
            var shotPitch = Angle3i.ClampPitch(aimPitch + recoil.PitchOffset + jitterPitch);

            var dir = Angle3i.Direction(shotYaw, shotPitch);
            var hit = SightRaycast.CastRay(map, origin, dir, spec.MaxRangeUnits, targets);
            var damage = hit.Zone switch
            {
                HitZone.Head => spec.HeadDamage,
                HitZone.Body => spec.BodyDamage,
                _ => 0,
            };

            return new(origin, hit.Point, shotYaw, shotPitch, spread, hit.Zone, hit.TargetId, damage);
        }

        /// <summary>敵 AI からの射撃弾道を解決する（指定の拡散角でターゲット中心方向へ射撃）。</summary>
        public static BallisticResult ResolveEnemyShot(
            ArenaMap map,
            Vec3i origin,
            int aimYaw,
            int aimPitch,
            int maxRangeUnits,
            int spreadAngle,
            int damageOnHit,
            RandomSeries rng,
            IReadOnlyList<TargetHitbox> targets)
        {
            if (rng == null) { throw new ArgumentNullException(nameof(rng)); }
            var jitterYaw = spreadAngle > 0 ? rng.Range(-spreadAngle, spreadAngle) : 0;
            var jitterPitch = spreadAngle > 0 ? rng.Range(-spreadAngle, spreadAngle) : 0;

            var shotYaw = Trig.Normalize(aimYaw + jitterYaw);
            var shotPitch = Angle3i.ClampPitch(aimPitch + jitterPitch);
            var dir = Angle3i.Direction(shotYaw, shotPitch);
            var hit = SightRaycast.CastRay(map, origin, dir, maxRangeUnits, targets);
            var damage = hit.HitEnemy ? damageOnHit : 0;

            return new(origin, hit.Point, shotYaw, shotPitch, spreadAngle, hit.Zone, hit.TargetId, damage);
        }
    }
}
