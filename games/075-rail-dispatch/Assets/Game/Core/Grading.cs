namespace Game.Core
{
    /// <summary>試合の結果：勝ち（完走）なら遅れの合計で星 3/2/1/0、立ち往生・時間切れは敗北。</summary>
    public readonly struct Grade
    {
        public Grade(RunStatus status, long totalDelay, int stars)
        {
            Status = status;
            TotalDelay = totalDelay;
            Stars = stars;
        }

        public RunStatus Status { get; }

        public long TotalDelay { get; }

        /// <summary>勝ちのときの星（0〜3）。敗北なら 0。</summary>
        public int Stars { get; }

        public bool Won => Status == RunStatus.Won;

        public static int StarsFor(long totalDelay, RailConfig config)
        {
            if (totalDelay <= config.StarThreeDelay) { return 3; }
            if (totalDelay <= config.StarTwoDelay) { return 2; }
            return totalDelay <= config.StarOneDelay ? 1 : 0;
        }

        /// <summary>終わった試合の採点。</summary>
        public static Grade Of(RailRun run)
        {
            var delay = run.TotalDelay();
            return new Grade(run.Status, delay, run.Status == RunStatus.Won ? StarsFor(delay, run.Config) : 0);
        }
    }
}
