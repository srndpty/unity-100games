using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>目標の達成状況。</summary>
    public readonly struct GoalState
    {
        public GoalState(bool waterPooled, bool woodBurned, bool sandPiled)
        {
            WaterPooled = waterPooled;
            WoodBurned = woodBurned;
            SandPiled = sandPiled;
        }

        public bool WaterPooled { get; }

        public bool WoodBurned { get; }

        public bool SandPiled { get; }

        public bool All => WaterPooled && WoodBurned && SandPiled;
    }

    /// <summary>
    /// 1 回の遊び。世界と目標を持ち、ブラシ編集と Tick 進行の入口になる。
    /// 目標は一度達成したら保持する（水が減っても取り消さない）。
    /// </summary>
    public sealed class SandRun
    {
        public SandRun(SandConfig config, int seed)
            : this(TerrainGenerator.Generate(config, seed))
        {
        }

        private SandRun(SandWorld world)
        {
            World = world;
            InitialWood = world.CountOf(Material.Wood);
        }

        public SandWorld World { get; }

        public int InitialWood { get; private set; }

        public GoalState Goal { get; private set; }

        public long GoalTick { get; private set; } = -1;

        /// <summary>ブラシ編集。変わったセル数を返す。</summary>
        public int Paint(int x, int y, int radius, Material material)
        {
            var changed = World.Paint(x, y, radius, material);
            UpdateGoal();
            return changed;
        }

        public void Step()
        {
            World.Step();
            UpdateGoal();
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(World.Hash());
            hash.Mix(InitialWood);
            hash.Mix(Goal.WaterPooled);
            hash.Mix(Goal.WoodBurned);
            hash.Mix(Goal.SandPiled);
            hash.Mix(GoalTick);
            return hash.Value;
        }

        public SandRun Clone()
        {
            var clone = new SandRun(World.Clone())
            {
                InitialWood = InitialWood,
                Goal = Goal,
                GoalTick = GoalTick,
            };
            return clone;
        }

        /// <summary>保存からの復元。検証は App 側で行う。</summary>
        public static SandRun Restore(
            SandWorld world, int initialWood, GoalState goal, long goalTick)
        {
            if (initialWood < 0 || initialWood > SandWorld.CellCount)
            {
                throw new ArgumentOutOfRangeException(nameof(initialWood));
            }

            return new SandRun(world)
            {
                InitialWood = initialWood,
                Goal = goal,
                GoalTick = goalTick,
            };
        }

        private void UpdateGoal()
        {
            var config = World.Config;
            var goal = new GoalState(
                Goal.WaterPooled || World.CountOf(Material.Water) >= config.WaterGoalCount,
                Goal.WoodBurned || (InitialWood > 0 && World.BurnedWood >= InitialWood),
                Goal.SandPiled || World.SandPileHeight() >= config.SandGoalHeight);
            Goal = goal;
            if (goal.All && GoalTick < 0)
            {
                GoalTick = World.Tick;
            }
        }
    }
}
