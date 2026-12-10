using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>敵 AI の戦術 FSM 状態。</summary>
    public enum EnemyTacticState
    {
        Patrol = 0,
        Investigate = 1,
        Engage = 2,
        TakeCover = 3,
        Flank = 4,
        Dead = 5,
    }

    /// <summary>敵 AI の知覚スナップショット（判断層 <see cref="EnemyBrain"/> はこれだけを読む）。</summary>
    public readonly struct EnemyPercept
    {
        public EnemyPercept(
            bool seesPlayer,
            bool heardSound,
            bool damagedThisTick,
            Vec2i lastKnownPlayerXY,
            bool hasLastKnown,
            bool allyEngaging,
            int distanceToPlayerUnits)
        {
            SeesPlayer = seesPlayer;
            HeardSound = heardSound;
            DamagedThisTick = damagedThisTick;
            LastKnownPlayerXY = lastKnownPlayerXY;
            HasLastKnown = hasLastKnown;
            AllyEngaging = allyEngaging;
            DistanceToPlayerUnits = distanceToPlayerUnits;
        }

        public bool SeesPlayer { get; }

        public bool HeardSound { get; }

        public bool DamagedThisTick { get; }

        public Vec2i LastKnownPlayerXY { get; }

        public bool HasLastKnown { get; }

        public bool AllyEngaging { get; }

        public int DistanceToPlayerUnits { get; }
    }

    /// <summary>敵 1 体の読み取り専用スナップショット。外部からの状態改変を防ぐ。</summary>
    public readonly struct EnemySnapshot
    {
        public EnemySnapshot(int id, Vec2i positionXY, int facingYaw, int hp, bool isAlive, EnemyTacticState state)
        {
            Id = id;
            PositionXY = positionXY;
            FacingYaw = facingYaw;
            Hp = hp;
            IsAlive = isAlive;
            State = state;
        }

        public int Id { get; }

        public Vec2i PositionXY { get; }

        public int FacingYaw { get; }

        public int Hp { get; }

        public bool IsAlive { get; }

        public EnemyTacticState State { get; }
    }

    /// <summary>敵 1 体の状態。知覚・判断・移動・射撃・ハッシュ計算に使用する。</summary>
    public sealed class EnemyState
    {
        public EnemyState(int id, Vec2i spawnXY, int facingYaw, int maxHp, int magazineSize)
        {
            Id = id;
            PositionXY = spawnXY;
            FacingYaw = Trig.Normalize(facingYaw);
            Hp = maxHp;
            AmmoInMagazine = magazineSize;
            State = EnemyTacticState.Patrol;
        }

        public int Id { get; }

        public Vec2i PositionXY { get; set; }

        public int FacingYaw { get; set; }

        public int Hp { get; set; }

        public bool IsAlive => Hp > 0 && State != EnemyTacticState.Dead;

        public EnemyTacticState State { get; set; }

        public int PatrolIndex { get; set; }

        public int ReactionTicksRemaining { get; set; }

        public int FireCooldownTicks { get; set; }

        public int BurstShotsRemaining { get; set; }

        public int AmmoInMagazine { get; set; }

        public int ReloadTicksRemaining { get; set; }

        public int StrafeDir { get; set; } = 1;

        public int StrafeTimerTicks { get; set; }

        public bool HasLastKnown { get; set; }

        public Vec2i LastKnownXY { get; set; }

        public int MemoryTicksRemaining { get; set; }

        public bool HasCoverCell { get; set; }

        public MapCell CoverCell { get; set; }

        public bool DamagedThisTick { get; set; }

        public Vec3i EyePos => new(PositionXY.X, PositionXY.Y, 410);

        public TargetHitbox Hitbox => new(Id, PositionXY);

        public EnemyState Clone() => (EnemyState)MemberwiseClone();

        public EnemySnapshot ToSnapshot() => new(Id, PositionXY, FacingYaw, Hp, IsAlive, State);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Id);
            hash.Mix(PositionXY.X);
            hash.Mix(PositionXY.Y);
            hash.Mix(FacingYaw);
            hash.Mix(Hp);
            hash.Mix((int)State);
            hash.Mix(PatrolIndex);
            hash.Mix(ReactionTicksRemaining);
            hash.Mix(FireCooldownTicks);
            hash.Mix(BurstShotsRemaining);
            hash.Mix(AmmoInMagazine);
            hash.Mix(ReloadTicksRemaining);
            hash.Mix(StrafeDir);
            hash.Mix(StrafeTimerTicks);
            hash.Mix(HasLastKnown);
            hash.Mix(LastKnownXY.X);
            hash.Mix(LastKnownXY.Y);
            hash.Mix(MemoryTicksRemaining);
            hash.Mix(HasCoverCell);
            hash.Mix(CoverCell.Column);
            hash.Mix(CoverCell.Row);
            hash.Mix(DamagedThisTick);
        }
    }

    /// <summary>敵 AI の知覚センサ。状態判断を知らず、視覚・聴覚・被弾・味方コールアウトのみを評価する。</summary>
    public static class EnemyPerception
    {
        public static EnemyPercept Sense(
            ArenaMap map,
            TacticalRules rules,
            EnemyState enemy,
            Vec2i playerXY,
            int playerEyeZ,
            bool playerAlive,
            bool playerFiredThisTick,
            bool playerFootstepThisTick,
            bool allySeesPlayer,
            Vec2i allyCalloutXY)
        {
            if (!enemy.IsAlive || !playerAlive)
            {
                return new(false, false, false, enemy.LastKnownXY, enemy.HasLastKnown, false, int.MaxValue);
            }

            var diff = playerXY - enemy.PositionXY;
            var distSq = diff.LengthSquared;
            var dist = (int)IntMath.Sqrt(distSq);

            // 1. 視覚：距離 + 視野角 + 3D SightRaycast（目線→プレイヤー頭部または胴体）
            var sees = false;
            if (distSq <= (long)rules.EnemyVisionRangeUnits * rules.EnemyVisionRangeUnits)
            {
                var angleToPlayer = Trig.Atan2(diff.Y, diff.X, enemy.FacingYaw);
                var angleDiff = Math.Abs(Angle3i.ShortestDelta(enemy.FacingYaw, angleToPlayer));
                if (angleDiff <= rules.EnemyVisionHalfAngle)
                {
                    var playerHead = new Vec3i(playerXY.X, playerXY.Y, playerEyeZ);
                    var playerChest = new Vec3i(playerXY.X, playerXY.Y, 280);
                    sees = SightRaycast.HasClearLineOfSight(map, enemy.EyePos, playerHead)
                        || SightRaycast.HasClearLineOfSight(map, enemy.EyePos, playerChest);
                }
            }

            // 2. 聴覚：発砲音または通常歩行の足音
            var heard = false;
            if (playerFiredThisTick && distSq <= (long)rules.GunshotHearingRangeUnits * rules.GunshotHearingRangeUnits)
            {
                heard = true;
            }
            else if (playerFootstepThisTick && distSq <= (long)rules.FootstepHearingRangeUnits * rules.FootstepHearingRangeUnits)
            {
                heard = true;
            }

            // 3. 記憶の更新（視覚・聴覚・被弾・味方コールアウト）
            var damaged = enemy.DamagedThisTick;
            var lastKnown = enemy.LastKnownXY;
            var hasLastKnown = enemy.HasLastKnown;
            if (sees || heard || damaged)
            {
                lastKnown = playerXY;
                hasLastKnown = true;
            }
            else if (allySeesPlayer)
            {
                lastKnown = allyCalloutXY;
                hasLastKnown = true;
            }

            return new(sees, heard, damaged, lastKnown, hasLastKnown, allySeesPlayer, dist);
        }
    }

    /// <summary>敵 AI の戦術判断 FSM。知覚結果 <see cref="EnemyPercept"/> のみから次行動を決める。</summary>
    public static class EnemyBrain
    {
        public readonly struct Decision
        {
            public Decision(Vec2i moveDelta, int desiredYaw, bool wantsToFire, bool startReload)
            {
                MoveDelta = moveDelta;
                DesiredYaw = desiredYaw;
                WantsToFire = wantsToFire;
                StartReload = startReload;
            }

            public Vec2i MoveDelta { get; }

            public int DesiredYaw { get; }

            public bool WantsToFire { get; }

            public bool StartReload { get; }
        }

        public static Decision Decide(
            ArenaMap map,
            TacticalRules rules,
            EnemyState enemy,
            in EnemyPercept percept,
            RandomSeries rng)
        {
            if (!enemy.IsAlive)
            {
                enemy.State = EnemyTacticState.Dead;
                return new(Vec2i.Zero, enemy.FacingYaw, false, false);
            }

            // 記憶の保持と減衰
            if (percept.SeesPlayer || percept.HeardSound || percept.DamagedThisTick || percept.AllyEngaging)
            {
                enemy.HasLastKnown = percept.HasLastKnown;
                enemy.LastKnownXY = percept.LastKnownPlayerXY;
                enemy.MemoryTicksRemaining = 240; // 4 秒
            }
            else if (enemy.MemoryTicksRemaining > 0)
            {
                enemy.MemoryTicksRemaining--;
                if (enemy.MemoryTicksRemaining == 0)
                {
                    enemy.HasLastKnown = false;
                }
            }

            // 弾切れならリロード開始
            var startReload = false;
            if (enemy.AmmoInMagazine == 0 && enemy.ReloadTicksRemaining == 0)
            {
                startReload = true;
            }

            var lowHp = enemy.Hp * 100 <= rules.EnemyMaxHp * 40;
            var reloading = enemy.ReloadTicksRemaining > 0 || startReload;

            // 状態遷移の決定
            if (reloading || (lowHp && percept.SeesPlayer))
            {
                if (enemy.State != EnemyTacticState.TakeCover)
                {
                    enemy.State = EnemyTacticState.TakeCover;
                    enemy.HasCoverCell = TryFindCoverCell(map, enemy.PositionXY, percept.LastKnownPlayerXY, out var cover);
                    enemy.CoverCell = cover;
                }
            }
            else if (percept.SeesPlayer)
            {
                if (enemy.State != EnemyTacticState.Engage)
                {
                    enemy.State = EnemyTacticState.Engage;
                    enemy.ReactionTicksRemaining = rules.EnemyReactionTicks;
                    enemy.BurstShotsRemaining = rules.EnemyBurstLength;
                    enemy.StrafeTimerTicks = 30 + rng.Next(30);
                    enemy.StrafeDir = rng.Chance(50) ? 1 : -1;
                }
            }
            else if (percept.AllyEngaging && percept.HasLastKnown)
            {
                enemy.State = EnemyTacticState.Flank;
            }
            else if (enemy.HasLastKnown)
            {
                enemy.State = EnemyTacticState.Investigate;
            }
            else
            {
                enemy.State = EnemyTacticState.Patrol;
                enemy.HasCoverCell = false;
            }

            return enemy.State switch
            {
                EnemyTacticState.Engage => ActEngage(rules, enemy, in percept, rng),
                EnemyTacticState.TakeCover => ActTakeCover(map, rules, enemy, in percept, startReload),
                EnemyTacticState.Flank => ActMoveToward(map, rules, enemy, enemy.LastKnownXY, startReload),
                EnemyTacticState.Investigate => ActInvestigate(map, rules, enemy, startReload),
                _ => ActPatrol(map, rules, enemy, startReload),
            };
        }

        private static Decision ActEngage(TacticalRules rules, EnemyState enemy, in EnemyPercept percept, RandomSeries rng)
        {
            var diff = percept.LastKnownPlayerXY - enemy.PositionXY;
            var desiredYaw = Trig.Atan2(diff.Y, diff.X, enemy.FacingYaw);

            if (enemy.StrafeTimerTicks <= 0)
            {
                enemy.StrafeDir = -enemy.StrafeDir;
                enemy.StrafeTimerTicks = 35 + rng.Next(30);
            }
            else
            {
                enemy.StrafeTimerTicks--;
            }

            // 適正距離を保ちつつ横ストレイフ
            var strafeYaw = Trig.Normalize(desiredYaw + (enemy.StrafeDir * (Trig.FullTurn / 4)));
            var speed = Math.Max(4, rules.EnemyMoveSpeedUnitsPerTick * 2 / 3);
            var move = new Vec2i(
                (int)((long)Trig.Cos(strafeYaw) * speed / Trig.One),
                (int)((long)Trig.Sin(strafeYaw) * speed / Trig.One));

            var wantsFire = false;
            if (enemy.ReactionTicksRemaining > 0)
            {
                enemy.ReactionTicksRemaining--;
            }
            else if (enemy.FireCooldownTicks == 0 && enemy.AmmoInMagazine > 0 && enemy.ReloadTicksRemaining == 0)
            {
                wantsFire = true;
            }

            return new(move, desiredYaw, wantsFire, false);
        }

        private static Decision ActTakeCover(
            ArenaMap map,
            TacticalRules rules,
            EnemyState enemy,
            in EnemyPercept percept,
            bool startReload)
        {
            var desiredYaw = percept.HasLastKnown
                ? Trig.Atan2(percept.LastKnownPlayerXY.Y - enemy.PositionXY.Y, percept.LastKnownPlayerXY.X - enemy.PositionXY.X, enemy.FacingYaw)
                : enemy.FacingYaw;

            if (!enemy.HasCoverCell)
            {
                return new(Vec2i.Zero, desiredYaw, false, startReload);
            }

            var targetXY = enemy.CoverCell.CenterXY;
            var move = StepAlongPath(map, enemy.PositionXY, enemy.CoverCell, rules.EnemyMoveSpeedUnitsPerTick);
            if ((targetXY - enemy.PositionXY).LengthSquared <= 64L * 64L && !percept.SeesPlayer && enemy.ReloadTicksRemaining == 0)
            {
                // 遮蔽裏でリロード完了したら警戒へ戻る
                enemy.HasCoverCell = false;
            }

            return new(move, desiredYaw, false, startReload);
        }

        private static Decision ActInvestigate(ArenaMap map, TacticalRules rules, EnemyState enemy, bool startReload)
        {
            var targetCell = ArenaMap.CellOf(enemy.LastKnownXY);
            if ((enemy.LastKnownXY - enemy.PositionXY).LengthSquared <= 128L * 128L)
            {
                enemy.HasLastKnown = false;
                enemy.MemoryTicksRemaining = 0;
                return new(Vec2i.Zero, enemy.FacingYaw, false, startReload);
            }

            return ActMoveToward(map, rules, enemy, targetCell.CenterXY, startReload);
        }

        private static Decision ActPatrol(ArenaMap map, TacticalRules rules, EnemyState enemy, bool startReload)
        {
            var route = map.GetPatrolRoute(enemy.Id);
            var waypoint = route[enemy.PatrolIndex % route.Count];
            var targetXY = waypoint.CenterXY;
            if ((targetXY - enemy.PositionXY).LengthSquared <= 96L * 96L)
            {
                enemy.PatrolIndex = (enemy.PatrolIndex + 1) % route.Count;
                waypoint = route[enemy.PatrolIndex];
                targetXY = waypoint.CenterXY;
            }

            return ActMoveToward(map, rules, enemy, targetXY, startReload);
        }

        private static Decision ActMoveToward(
            ArenaMap map,
            TacticalRules rules,
            EnemyState enemy,
            Vec2i targetXY,
            bool startReload)
        {
            var targetCell = ArenaMap.CellOf(targetXY);
            var move = StepAlongPath(map, enemy.PositionXY, targetCell, rules.EnemyMoveSpeedUnitsPerTick);
            var desiredYaw = move.LengthSquared > 0
                ? Trig.Atan2(move.Y, move.X, enemy.FacingYaw)
                : enemy.FacingYaw;
            return new(move, desiredYaw, false, startReload);
        }

        private static Vec2i StepAlongPath(ArenaMap map, Vec2i currentXY, MapCell targetCell, int speed)
        {
            var currentCell = ArenaMap.CellOf(currentXY);
            Vec2i waypointXY;
            if (currentCell == targetCell)
            {
                waypointXY = targetCell.CenterXY;
            }
            else
            {
                var field = map.BuildDistanceField(targetCell);
                var nextCell = field.NextStepFrom(currentCell);
                waypointXY = nextCell.CenterXY;
            }

            var diff = waypointXY - currentXY;
            var distSq = diff.LengthSquared;
            if (distSq == 0) { return Vec2i.Zero; }
            var dist = (int)IntMath.Sqrt(distSq);
            if (dist <= speed) { return diff; }

            return new(
                (int)((long)diff.X * speed / dist),
                (int)((long)diff.Y * speed / dist));
        }

        private static bool TryFindCoverCell(ArenaMap map, Vec2i enemyXY, Vec2i threatXY, out MapCell bestCell)
        {
            bestCell = ArenaMap.CellOf(enemyXY);
            var threatEye = new Vec3i(threatXY.X, threatXY.Y, 410);
            var bestScore = long.MaxValue;
            var found = false;

            var walkables = map.WalkableCells;
            for (var i = 0; i < walkables.Count; i++)
            {
                var cell = walkables[i];
                var center = cell.CenterXY;
                var candidateEye = new Vec3i(center.X, center.Y, 410);
                // 脅威から視線が通らないセルだけ候補にする
                if (SightRaycast.HasClearLineOfSight(map, threatEye, candidateEye)) { continue; }
                var distSq = (center - enemyXY).LengthSquared;
                if (distSq < bestScore)
                {
                    bestScore = distSq;
                    bestCell = cell;
                    found = true;
                }
            }

            return found;
        }
    }
}
