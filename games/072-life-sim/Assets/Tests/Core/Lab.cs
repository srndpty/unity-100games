using System;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具。欲求を直接書き、条件まで Tick を進め、毎 Tick 不変条件を確かめる。</summary>
    internal static class Lab
    {
        /// <summary>目標を就寝だけにした設定（目標の加点が他の場面に混ざらないように）。</summary>
        public static LifeConfig QuietConfig()
        {
            var c = new LifeConfig();
            c.Goals = new[] { "bed", "bed" };
            return c;
        }

        public static LifeRun Quiet(int seed = 1) => new(LifeRules.Create(QuietConfig()), seed);

        public static LifeRun Create(LifeConfig config, int seed = 1) => new(LifeRules.Create(config), seed);

        /// <summary>全員の欲求を上限にする。</summary>
        public static void Fill(LifeRun run)
        {
            for (var r = 0; r < run.ResidentCount; r++)
            {
                for (var n = 0; n < Kinds.NeedCount; n++) { run.ResidentAt(r).SetNeed((NeedKind)n, run.Rules.NeedMax); }
            }
        }

        /// <summary>次の Step の減り（今の状態で：眠っている間・出勤中）を足して書き、Step の欲求の段の後にちょうど value になるようにする。</summary>
        public static void SetAfterDecay(LifeRun run, int resident, NeedKind need, int value) =>
            run.ResidentAt(resident).SetNeed(need, Math.Min(run.Rules.NeedMax, value + run.DecayAmount(run.ResidentAt(resident), need)));

        /// <summary>1 Tick 進め、不変条件が破れていないことを確かめる。</summary>
        public static void Step(LifeRun run)
        {
            run.Step();
            var v = run.Violations();
            Assert.That(v, Is.Empty, $"Tick {run.Tick}: {string.Join(" / ", v)}");
        }

        /// <summary>条件が成り立つまで進める（上限を超えたら失敗）。</summary>
        public static void StepUntil(LifeRun run, Func<bool> done, int max = 2000)
        {
            for (var i = 0; i < max; i++)
            {
                if (done()) { return; }
                Step(run);
            }

            Assert.That(done(), Is.True, $"{max} Tick 進めても条件が成り立たない");
        }

        /// <summary>住人の行動を終えて空にする（場面を作るため）。</summary>
        public static void Clear(LifeRun run, int resident)
        {
            var r = run.ResidentAt(resident);
            if (r.HasActivity) { run.EndActivity(r, ReasonKind.Completed); }
        }

        public static int FirstFurniture(LifeRun run, FurnitureKind kind)
        {
            foreach (var f in run.Rules.Map.Furniture)
            {
                if (f.Kind == kind) { return f.Id; }
            }

            throw new InvalidOperationException($"{kind} がない");
        }

        /// <summary>最後に選んだ記録。</summary>
        public static LogEntry LastStart(Resident r)
        {
            for (var i = r.Log.Count - 1; i >= 0; i--)
            {
                if (!r.Log[i].IsEnd) { return r.Log[i]; }
            }

            throw new InvalidOperationException("選んだ記録がない");
        }

        /// <summary>最後に終えた記録。</summary>
        public static LogEntry LastEnd(Resident r)
        {
            for (var i = r.Log.Count - 1; i >= 0; i--)
            {
                if (r.Log[i].IsEnd) { return r.Log[i]; }
            }

            throw new InvalidOperationException("終えた記録がない");
        }
    }
}
