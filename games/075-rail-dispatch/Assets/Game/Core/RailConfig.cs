using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合の設定。長さは mm、時間は Tick（1 Tick ＝ ゲームの 1 秒）、速さは mm/Tick。浮動小数点を使わないので Mono と .NET で同じ結果になる。
    /// 列車は全て同じ長さ・同じ速さ（加減速なし）。時刻表は <see cref="Schedules"/>。
    /// </summary>
    [Serializable]
    public sealed class RailConfig
    {
        public const int MaxTrains = 4;

        public const int MaxStops = 16;

        public const int MaxSpeed = 1_000_000;

        public const int MaxTime = 100_000;

        public const int MaxDwell = 3_600;

        /// <summary>星の閾値（遅れの合計の秒）の上限。</summary>
        public const int MaxDelayLimit = 1_000_000;

        /// <summary>1 Tick に進む距離（mm）。既定 20 m/s。</summary>
        public int TrainSpeed = 20_000;

        /// <summary>列車の長さ（mm）。番線と境界の引き上げ線に収まること。</summary>
        public int TrainLength = 200_000;

        /// <summary>停車ごとに最低限止まる Tick。</summary>
        public int MinDwell = 20;

        /// <summary>乱れ：入線の遅れの上限（Tick、0 から一様）。</summary>
        public int EntryDelayMax = 30;

        /// <summary>乱れ：停車の延びの上限（Tick、停車ごとに 0 から一様）。</summary>
        public int DwellExtraMax = 20;

        /// <summary>最後の予定（退場）からこれだけ過ぎても終わらなければ敗北。</summary>
        public int GraceTicks = 600;

        /// <summary>遅れの合計（秒）がこれ以下なら星 3。</summary>
        public int StarThreeDelay = 60;

        public int StarTwoDelay = 240;

        /// <summary>これを超えたら星 0（完走なので勝ち）。</summary>
        public int StarOneDelay = 600;

        public TrainSchedule[] Schedules = StandardTimetable.Create();

        public RailConfig Copy()
        {
            var copy = (RailConfig)MemberwiseClone();
            copy.Schedules = new TrainSchedule[Schedules.Length];
            for (var i = 0; i < Schedules.Length; i++) { copy.Schedules[i] = Schedules[i].Copy(); }
            return copy;
        }

        /// <summary>最後の予定（全ての列車の退場の予定の最大）＋猶予。これを過ぎたら敗北。</summary>
        public int Deadline
        {
            get
            {
                var last = 0;
                foreach (var schedule in Schedules) { last = Math.Max(last, schedule.ExitTime); }
                return last + GraceTicks;
            }
        }

        /// <summary>範囲と時刻表を路線と合わせて検証する。満たさなければ理由付きの例外。</summary>
        public void Validate(TrackLayout layout)
        {
            Require(TrainSpeed, 1, MaxSpeed, nameof(TrainSpeed));
            var shortest = int.MaxValue;
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var section = layout.SectionAt(s);
                if (section.Kind == SectionKind.Platform || section.Kind == SectionKind.Portal) { shortest = Math.Min(shortest, section.Length); }
            }

            Require(TrainLength, 1, shortest, nameof(TrainLength) + "（番線と境界の引き上げ線の最短）");
            Require(MinDwell, 0, MaxDwell, nameof(MinDwell));
            Require(EntryDelayMax, 0, MaxDwell, nameof(EntryDelayMax));
            Require(DwellExtraMax, 0, MaxDwell, nameof(DwellExtraMax));
            Require(GraceTicks, 0, MaxTime, nameof(GraceTicks));
            Require(StarThreeDelay, 0, MaxDelayLimit, nameof(StarThreeDelay));
            Require(StarTwoDelay, StarThreeDelay, MaxDelayLimit, nameof(StarTwoDelay));
            Require(StarOneDelay, StarTwoDelay, MaxDelayLimit, nameof(StarOneDelay));

            if (Schedules == null) { throw new ArgumentException("時刻表がありません。"); }
            Require(Schedules.Length, 1, MaxTrains, "列車の数");
            for (var t = 0; t < Schedules.Length; t++) { ValidateSchedule(Schedules[t], t, layout); }
        }

        /// <summary>全ての値を混ぜる（試合の指紋）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(TrainSpeed);
            hash.Mix(TrainLength);
            hash.Mix(MinDwell);
            hash.Mix(EntryDelayMax);
            hash.Mix(DwellExtraMax);
            hash.Mix(GraceTicks);
            hash.Mix(StarThreeDelay);
            hash.Mix(StarTwoDelay);
            hash.Mix(StarOneDelay);
            hash.Mix(Schedules.Length);
            foreach (var schedule in Schedules)
            {
                hash.Mix((int)schedule.Entry);
                hash.Mix(schedule.EntryTime);
                hash.Mix((int)schedule.Exit);
                hash.Mix(schedule.ExitTime);
                hash.Mix(schedule.Stops.Length);
                foreach (var stop in schedule.Stops)
                {
                    hash.Mix(stop.Station);
                    hash.Mix(stop.Arrive);
                    hash.Mix(stop.Depart);
                    hash.Mix(stop.Reverse);
                }
            }
        }

        private static void ValidateSchedule(TrainSchedule schedule, int index, TrackLayout layout)
        {
            var label = $"列車 {index}";
            if (schedule == null) { throw new ArgumentException($"{label} の時刻表がありません。"); }
            if (string.IsNullOrEmpty(schedule.Name)) { throw new ArgumentException($"{label} の名前が空です。"); }
            if (schedule.Stops == null) { throw new ArgumentException($"{label} の停車がありません。"); }
            label = $"列車 {schedule.Name}";
            Require(schedule.Stops.Length, 1, MaxStops, $"{label} の停車の数");
            Require(schedule.EntryTime, 0, MaxTime, $"{label} の入線");

            // 駅の番号は西から東へ並ぶ。東行きなら番号が増え、西行きなら減る。折り返しで向きが変わる。
            var heading = schedule.StartHeading;
            var previousStation = heading == Heading.East ? -1 : layout.StationCount;
            var previousTime = schedule.EntryTime;
            for (var i = 0; i < schedule.Stops.Length; i++)
            {
                var stop = schedule.Stops[i];
                var where = $"{label} の {i + 1} つ目の停車";
                if (stop == null) { throw new ArgumentException($"{where}がありません。"); }
                Require(stop.Station, 0, layout.StationCount - 1, $"{where}の駅");
                var forward = heading == Heading.East ? stop.Station > previousStation : stop.Station < previousStation;
                if (!forward) { throw new ArgumentException($"{where}（駅 {layout.StationName(stop.Station)}）が進む向きの先にありません。"); }
                Require(stop.Arrive, previousTime + 1, MaxTime, $"{where}の着");
                Require(stop.Depart, stop.Arrive, MaxTime, $"{where}の発");
                previousTime = stop.Depart;
                previousStation = stop.Station;
                if (stop.Reverse) { heading = heading == Heading.East ? Heading.West : Heading.East; }
            }

            var exitHeading = schedule.Exit == Side.East ? Heading.East : Heading.West;
            if (exitHeading != heading) { throw new ArgumentException($"{label} の退場（{schedule.Exit}）が最後の向きと合いません。"); }
            Require(schedule.ExitTime, previousTime + 1, MaxTime, $"{label} の退場");
        }

        private static void Require(long value, long min, long max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentException($"{name} = {value} が範囲 [{min}, {max}] の外です。");
            }
        }
    }
}
