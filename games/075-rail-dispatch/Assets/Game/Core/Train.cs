using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>列車の段階。</summary>
    public enum TrainPhase
    {
        /// <summary>まだ入線していない。</summary>
        Waiting,

        /// <summary>線路の上にいる。</summary>
        Running,

        /// <summary>境界から出た。</summary>
        Exited,
    }

    /// <summary>列車の体が 1 つのセクションの上で占める範囲（セクションの西の端からの mm、<see cref="From"/> &lt; <see cref="To"/>）。</summary>
    public readonly struct BodyPart
    {
        public BodyPart(int section, int from, int to)
        {
            Section = section;
            From = from;
            To = to;
        }

        public int Section { get; }

        public int From { get; }

        public int To { get; }
    }

    /// <summary>
    /// 列車の状態（試合の中だけで書き換える）。
    /// 位置は「道筋」：自分が占有・予約しているセクションを進む順に並べた列 <see cref="Path"/> と、その始めから先頭までの距離 <see cref="Head"/>。
    /// 最後尾は Head − 長さ。最後尾が抜けたセクションは道筋の始めから外して解放する（区分解放）。道筋の終わりは必ず信号（境界を含む）で、列車はそこで止まる。
    /// </summary>
    internal sealed class Train
    {
        public Train(int index, TrainSchedule schedule, int length, int entryDelay, int[] dwellExtra)
        {
            Index = index;
            Schedule = schedule;
            Length = length;
            EntryDelay = entryDelay;
            DwellExtra = dwellExtra;
            Heading = schedule.StartHeading;
            ArriveTicks = new int[schedule.Stops.Length];
            DepartTicks = new int[schedule.Stops.Length];
            for (var i = 0; i < ArriveTicks.Length; i++)
            {
                ArriveTicks[i] = -1;
                DepartTicks[i] = -1;
            }
        }

        public int Index { get; }

        public TrainSchedule Schedule { get; }

        public int Length { get; }

        public int EntryDelay { get; }

        public int[] DwellExtra { get; }

        public TrainPhase Phase { get; set; }

        public Heading Heading { get; set; }

        public List<int> Path { get; } = new();

        public long Head { get; set; }

        /// <summary>次の停車の番号。停車の数に等しければ、残りは退場だけ。</summary>
        public int NextStop { get; set; }

        /// <summary>次の停車の駅に着いて、まだ発っていない。</summary>
        public bool AtStop { get; set; }

        public int EntryTick { get; set; } = -1;

        public int ExitTick { get; set; } = -1;

        public int[] ArriveTicks { get; }

        public int[] DepartTicks { get; }
    }

    /// <summary>画面・テスト向けの列車の写し（書き換えられない）。</summary>
    public sealed class TrainView
    {
        internal TrainView(Train train, IReadOnlyList<BodyPart> body, int headSection, int nextStation)
        {
            Index = train.Index;
            Name = train.Schedule.Name;
            Phase = train.Phase;
            Heading = train.Heading;
            NextStop = train.NextStop;
            AtStop = train.AtStop;
            Body = body;
            HeadSection = headSection;
            NextStation = nextStation;
            EntryTick = train.EntryTick;
            ExitTick = train.ExitTick;
            ArriveTicks = Array.AsReadOnly((int[])train.ArriveTicks.Clone());
            DepartTicks = Array.AsReadOnly((int[])train.DepartTicks.Clone());
        }

        public int Index { get; }

        public string Name { get; }

        public TrainPhase Phase { get; }

        public Heading Heading { get; }

        public int NextStop { get; }

        public bool AtStop { get; }

        /// <summary>体の占めるセクションの範囲（最後尾から先頭の順）。線路の上にいなければ空。</summary>
        public IReadOnlyList<BodyPart> Body { get; }

        /// <summary>先頭のいるセクション。線路の上にいなければ -1。</summary>
        public int HeadSection { get; }

        /// <summary>次の停車の駅。残りが退場だけなら -1。</summary>
        public int NextStation { get; }

        public int EntryTick { get; }

        public int ExitTick { get; }

        /// <summary>停車ごとの着いた Tick（まだなら -1）。</summary>
        public IReadOnlyList<int> ArriveTicks { get; }

        /// <summary>停車ごとの発った Tick（まだなら -1）。</summary>
        public IReadOnlyList<int> DepartTicks { get; }
    }
}
