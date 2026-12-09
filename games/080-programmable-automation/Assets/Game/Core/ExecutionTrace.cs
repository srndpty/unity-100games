using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>1 サイクルにおける 1 台のアクチュエータ状態。</summary>
    public readonly struct ActuatorFrame
    {
        public ActuatorFrame(int id, Vec2i pos, ItemKind holding, int pc, int executedLine, OpCode executedOp, bool waitingSync)
        {
            Id = id;
            Pos = pos;
            Holding = holding;
            Pc = pc;
            ExecutedLine = executedLine;
            ExecutedOp = executedOp;
            WaitingSync = waitingSync;
        }

        public int Id { get; }
        public Vec2i Pos { get; }
        public ItemKind Holding { get; }
        public int Pc { get; }
        public int ExecutedLine { get; }
        public OpCode ExecutedOp { get; }
        public bool WaitingSync { get; }
    }

    /// <summary>1 サイクル内で発生した視覚・音響イベント種別。</summary>
    public enum CycleEventKind
    {
        None = 0,
        Moved = 1,
        Grabbed = 2,
        Dropped = 3,
        Processed = 4,
        Combined = 5,
        Delivered = 6,
        Synced = 7,
        Failed = 8,
    }

    /// <summary>1 サイクル内で発生したイベント。</summary>
    public readonly struct CycleEvent
    {
        public CycleEvent(CycleEventKind kind, int botIndex, Vec2i pos, ItemKind item)
        {
            Kind = kind;
            BotIndex = botIndex;
            Pos = pos;
            Item = item;
        }

        public CycleEventKind Kind { get; }
        public int BotIndex { get; }
        public Vec2i Pos { get; }
        public ItemKind Item { get; }
    }

    /// <summary>失敗時の詳細情報（再現トレース表示用）。</summary>
    public sealed class FailureInfo
    {
        public FailureInfo(
            FailureKind kind,
            int cycle,
            int primaryBot,
            int secondaryBot,
            Vec2i primaryPos,
            Vec2i secondaryPos,
            int primaryLine,
            int secondaryLine,
            ItemKind expectedItem = ItemKind.None,
            ItemKind actualItem = ItemKind.None)
        {
            Kind = kind;
            Cycle = cycle;
            PrimaryBot = primaryBot;
            SecondaryBot = secondaryBot;
            PrimaryPos = primaryPos;
            SecondaryPos = secondaryPos;
            PrimaryLine = primaryLine;
            SecondaryLine = secondaryLine;
            ExpectedItem = expectedItem;
            ActualItem = actualItem;
        }

        public FailureKind Kind { get; }
        public int Cycle { get; }
        public int PrimaryBot { get; }
        public int SecondaryBot { get; }
        public Vec2i PrimaryPos { get; }
        public Vec2i SecondaryPos { get; }
        public int PrimaryLine { get; }
        public int SecondaryLine { get; }
        public ItemKind ExpectedItem { get; }
        public ItemKind ActualItem { get; }
    }

    /// <summary>1 サイクル分の不変スナップショット。</summary>
    public sealed class CycleFrame
    {
        private readonly ReadOnlyCollection<ActuatorFrame> _actuators;
        private readonly ReadOnlyCollection<ItemKind> _boardItems;
        private readonly ReadOnlyCollection<int> _outputDelivered;
        private readonly ReadOnlyCollection<CycleEvent> _events;

        public CycleFrame(
            int cycle,
            ActuatorFrame[] actuators,
            ItemKind[] boardItems,
            int[] outputDelivered,
            CycleEvent[] events,
            uint hash)
        {
            Cycle = cycle;
            _actuators = Array.AsReadOnly((ActuatorFrame[])(actuators ?? throw new ArgumentNullException(nameof(actuators))).Clone());
            _boardItems = Array.AsReadOnly((ItemKind[])(boardItems ?? throw new ArgumentNullException(nameof(boardItems))).Clone());
            _outputDelivered = Array.AsReadOnly((int[])(outputDelivered ?? throw new ArgumentNullException(nameof(outputDelivered))).Clone());
            _events = Array.AsReadOnly((CycleEvent[])(events ?? throw new ArgumentNullException(nameof(events))).Clone());
            Hash = hash;
        }

        public int Cycle { get; }
        public IReadOnlyList<ActuatorFrame> Actuators => _actuators;
        public IReadOnlyList<ItemKind> BoardItems => _boardItems;
        public IReadOnlyList<int> OutputDelivered => _outputDelivered;
        public IReadOnlyList<CycleEvent> Events => _events;
        public uint Hash { get; }

        public int TotalDelivered
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _outputDelivered.Count; i++)
                {
                    sum += _outputDelivered[i];
                }

                return sum;
            }
        }
    }

    /// <summary>1 回の実行の全履歴（不変）。UI の再生・シーク・巻き戻しはすべてこの上で動く。</summary>
    public sealed class ExecutionTrace
    {
        private readonly ReadOnlyCollection<CycleFrame> _frames;

        public ExecutionTrace(
            PuzzleSpec puzzle,
            CycleFrame[] frames,
            bool succeeded,
            FailureInfo? failure,
            int cycles,
            int totalOps,
            int stars)
        {
            Puzzle = puzzle ?? throw new ArgumentNullException(nameof(puzzle));
            var copy = (CycleFrame[])(frames ?? throw new ArgumentNullException(nameof(frames))).Clone();
            if (copy.Length == 0) { throw new ArgumentException("フレームが 1 件以上必要です。", nameof(frames)); }
            _frames = Array.AsReadOnly(copy);
            Succeeded = succeeded;
            Failure = failure;
            Cycles = cycles;
            TotalOps = totalOps;
            Stars = stars;
            FinalHash = _frames[_frames.Count - 1].Hash;
        }

        public PuzzleSpec Puzzle { get; }
        public IReadOnlyList<CycleFrame> Frames => _frames;
        public bool Succeeded { get; }
        public FailureInfo? Failure { get; }
        public int Cycles { get; }
        public int TotalOps { get; }
        public int Stars { get; }
        public uint FinalHash { get; }
        public CycleFrame LastFrame => _frames[_frames.Count - 1];
    }
}
