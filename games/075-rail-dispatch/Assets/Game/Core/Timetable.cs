using System;

namespace Game.Core
{
    /// <summary>路線の端（境界）。</summary>
    public enum Side
    {
        West,
        East,
    }

    /// <summary>停車：駅・着と発の予定時刻（Tick ＝ 秒）。<see cref="Reverse"/> なら着いたら向きを変える（折り返し）。番線は指定しない。</summary>
    [Serializable]
    public sealed class ScheduledStop
    {
        public int Station;

        public int Arrive;

        public int Depart;

        public bool Reverse;

        public ScheduledStop Copy() => (ScheduledStop)MemberwiseClone();
    }

    /// <summary>1 本の列車の時刻表：境界から入線し、停車駅を順に回って境界から出る。</summary>
    [Serializable]
    public sealed class TrainSchedule
    {
        public string Name = "";

        public Side Entry;

        public int EntryTime;

        public ScheduledStop[] Stops = Array.Empty<ScheduledStop>();

        public Side Exit;

        public int ExitTime;

        /// <summary>入線したときの向き（西から入れば東行き）。</summary>
        public Heading StartHeading => Entry == Side.West ? Heading.East : Heading.West;

        public TrainSchedule Copy()
        {
            var copy = (TrainSchedule)MemberwiseClone();
            copy.Stops = new ScheduledStop[Stops.Length];
            for (var i = 0; i < Stops.Length; i++) { copy.Stops[i] = Stops[i].Copy(); }
            return copy;
        }
    }

    /// <summary>
    /// 製品の時刻表（3 本）。行き違いは C（1 と 2、3 と 1）と B（3 と 2）で、後から着く列車を待って発つ。
    /// 既定の速さ 20 m/s では駅間（番線の端から次の番線の端まで 3,450 m）が 173 秒なので、時刻表は駅間を 180〜200 秒に取る。
    /// </summary>
    public static class StandardTimetable
    {
        public static TrainSchedule[] Create() => new[]
        {
            Train("1", Side.West, 0, Side.West, 1620,
                Stop(0, 30, 60), Stop(1, 260, 300), Stop(2, 500, 540), Stop(3, 740, 840, true),
                Stop(2, 1040, 1080), Stop(1, 1280, 1320), Stop(0, 1520, 1560)),
            Train("2", Side.East, 220, Side.West, 1080,
                Stop(3, 250, 280), Stop(2, 480, 540), Stop(1, 740, 780), Stop(0, 980, 1020)),
            Train("3", Side.West, 360, Side.East, 1350,
                Stop(0, 390, 420), Stop(1, 620, 760), Stop(2, 960, 1060), Stop(3, 1260, 1290)),
        };

        private static TrainSchedule Train(string name, Side entry, int entryTime, Side exit, int exitTime, params ScheduledStop[] stops) => new()
        {
            Name = name,
            Entry = entry,
            EntryTime = entryTime,
            Stops = stops,
            Exit = exit,
            ExitTime = exitTime,
        };

        private static ScheduledStop Stop(int station, int arrive, int depart, bool reverse = false) => new()
        {
            Station = station,
            Arrive = arrive,
            Depart = depart,
            Reverse = reverse,
        };
    }
}
