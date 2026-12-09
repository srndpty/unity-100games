using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 決定論的シミュレータ。原文テキストを知らず、パース済み命令列のみを受け取って
    /// 同時更新・衝突検出・SYNC 同期・加工/組立・納品を実行し、ExecutionTrace を返す。
    /// </summary>
    public static class Simulator
    {
        public static ExecutionTrace Run(PuzzleSpec puzzle, IReadOnlyList<ParsedProgram> programs, AutomationRules rules)
        {
            if (puzzle == null) { throw new ArgumentNullException(nameof(puzzle)); }
            if (programs == null) { throw new ArgumentNullException(nameof(programs)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }

            int botCount = puzzle.Actuators.Count;
            if (programs.Count != botCount)
            {
                throw new ArgumentException($"プログラム数（{programs.Count}）がアクチュエータ数（{botCount}）と一致しません。", nameof(programs));
            }

            int totalOps = 0;
            for (int i = 0; i < botCount; i++)
            {
                var prog = programs[i];
                if (prog == null)
                {
                    throw new ArgumentException($"Bot {i} のプログラムが null です。", nameof(programs));
                }

                if (prog.BotIndex != i)
                {
                    throw new ArgumentException($"Bot {i} の BotIndex（{prog.BotIndex}）が一致しません。", nameof(programs));
                }

                if (!prog.IsValid)
                {
                    throw new ArgumentException($"Bot {i} にパースエラーが含まれています。", nameof(programs));
                }

                if (prog.Instructions.Count > rules.MaxInstructionsPerBot)
                {
                    throw new ArgumentException($"Bot {i} の命令数（{prog.Instructions.Count}）が上限（{rules.MaxInstructionsPerBot}）を超えています。", nameof(programs));
                }

                for (int k = 0; k < prog.Instructions.Count; k++)
                {
                    var op = prog.Instructions[k].Op;
                    if (op < OpCode.Up || op > OpCode.Sync)
                    {
                        throw new ArgumentException($"Bot {i} に無効な命令コード（{(int)op}）が含まれています。", nameof(programs));
                    }
                }

                totalOps += prog.Instructions.Count;
            }

            var pos = new Vec2i[botCount];
            var holding = new ItemKind[botCount];
            var pc = new int[botCount];
            var waitingSync = new bool[botCount];
            for (int i = 0; i < botCount; i++)
            {
                pos[i] = puzzle.Actuators[i].Pos;
                holding[i] = ItemKind.None;
                pc[i] = 0;
                waitingSync[i] = false;
            }

            var board = new ItemKind[puzzle.Width * puzzle.Height];
            RefillInputs(puzzle, board);

            var delivered = new int[puzzle.OutputPositions.Count];
            var frames = new List<CycleFrame>(rules.MaxCycles + 1);

            var initActuators = new ActuatorFrame[botCount];
            for (int i = 0; i < botCount; i++)
            {
                initActuators[i] = new ActuatorFrame(puzzle.Actuators[i].Id, pos[i], holding[i], pc[i], 0, OpCode.Wait, false);
            }

            frames.Add(CreateFrame(0, initActuators, board, delivered, Array.Empty<CycleEvent>(), FailureKind.None));

            var currentOps = new OpCode[botCount];
            var currentLines = new int[botCount];
            var nextPos = new Vec2i[botCount];
            var events = new List<CycleEvent>();

            for (int cycle = 1; cycle <= rules.MaxCycles; cycle++)
            {
                events.Clear();

                // 1. 命令読み出し
                bool allSync = true;
                for (int i = 0; i < botCount; i++)
                {
                    var insts = programs[i].Instructions;
                    if (insts.Count == 0)
                    {
                        currentOps[i] = OpCode.Wait;
                        currentLines[i] = 0;
                        allSync = false;
                    }
                    else
                    {
                        var inst = insts[pc[i]];
                        currentOps[i] = inst.Op;
                        currentLines[i] = inst.LineNumber;
                        if (inst.Op != OpCode.Sync)
                        {
                            allSync = false;
                        }
                    }
                }

                // 2. 同期判定
                for (int i = 0; i < botCount; i++)
                {
                    waitingSync[i] = !allSync && currentOps[i] == OpCode.Sync;
                }

                if (allSync)
                {
                    for (int i = 0; i < botCount; i++)
                    {
                        events.Add(new CycleEvent(CycleEventKind.Synced, i, pos[i], ItemKind.None));
                    }
                }

                // 3. Phase A: 全機の移動意図とアイテム操作の合法性を状態変更前に一括検証
                for (int i = 0; i < botCount; i++)
                {
                    nextPos[i] = waitingSync[i] ? pos[i] : pos[i] + MoveDelta(currentOps[i]);
                }

                FailureInfo? failure = ValidateMoves(puzzle, cycle, pos, nextPos, currentLines);
                if (failure == null)
                {
                    failure = ValidateActions(puzzle, cycle, nextPos, holding, currentOps, currentLines, waitingSync, board);
                }

                if (failure != null)
                {
                    // 失敗時はサイクル開始時の物理状態を一切変更せず、失敗情報のみ記録して停止
                    events.Clear();
                    events.Add(new CycleEvent(CycleEventKind.Failed, failure.PrimaryBot, failure.PrimaryPos, failure.ActualItem));
                    frames.Add(CreateFrame(cycle, BuildActuatorFrames(puzzle, pos, holding, pc, currentLines, currentOps, waitingSync), board, delivered, events.ToArray(), failure.Kind));
                    return new ExecutionTrace(puzzle, frames.ToArray(), false, failure, cycle, totalOps, 0);
                }

                // 4. Phase B: 全命令が合法なため、移動・操作を一斉に確定
                for (int i = 0; i < botCount; i++)
                {
                    if (nextPos[i] != pos[i])
                    {
                        pos[i] = nextPos[i];
                        events.Add(new CycleEvent(CycleEventKind.Moved, i, pos[i], holding[i]));
                    }
                }

                CommitActions(puzzle, pos, holding, currentOps, waitingSync, board, delivered, events);

                // 5. 供給口補充
                RefillInputs(puzzle, board);

                // 6. PC 更新 & 勝利判定
                for (int i = 0; i < botCount; i++)
                {
                    int count = programs[i].Instructions.Count;
                    if (count > 0 && !waitingSync[i])
                    {
                        pc[i] = (pc[i] + 1) % count;
                    }
                }

                bool allDelivered = IsGoalReached(puzzle, delivered);
                if (allDelivered)
                {
                    frames.Add(CreateFrame(cycle, BuildActuatorFrames(puzzle, pos, holding, pc, currentLines, currentOps, waitingSync), board, delivered, events.ToArray(), FailureKind.None));
                    int stars = ComputeStars(puzzle, cycle, totalOps);
                    return new ExecutionTrace(puzzle, frames.ToArray(), true, null, cycle, totalOps, stars);
                }

                if (cycle == rules.MaxCycles)
                {
                    var limitFailure = new FailureInfo(
                        FailureKind.StepLimitExceeded,
                        cycle,
                        0,
                        -1,
                        pos[0],
                        pos[0],
                        currentLines[0],
                        0);
                    events.Add(new CycleEvent(CycleEventKind.Failed, 0, pos[0], ItemKind.None));
                    frames.Add(CreateFrame(cycle, BuildActuatorFrames(puzzle, pos, holding, pc, currentLines, currentOps, waitingSync), board, delivered, events.ToArray(), limitFailure.Kind));
                    return new ExecutionTrace(puzzle, frames.ToArray(), false, limitFailure, cycle, totalOps, 0);
                }

                frames.Add(CreateFrame(cycle, BuildActuatorFrames(puzzle, pos, holding, pc, currentLines, currentOps, waitingSync), board, delivered, events.ToArray(), FailureKind.None));
            }

            // MaxCycles >= 10 がルールで保証されているため通常到達しない
            throw new InvalidOperationException("シミュレーションが予期せず終了しました。");
        }

        private static Vec2i MoveDelta(OpCode op)
        {
            switch (op)
            {
                case OpCode.Up: return new Vec2i(0, 1);
                case OpCode.Down: return new Vec2i(0, -1);
                case OpCode.Left: return new Vec2i(-1, 0);
                case OpCode.Right: return new Vec2i(1, 0);
                default: return Vec2i.Zero;
            }
        }

        private static FailureInfo? ValidateMoves(
            PuzzleSpec puzzle,
            int cycle,
            Vec2i[] pos,
            Vec2i[] nextPos,
            int[] currentLines)
        {
            int count = pos.Length;

            // 盤外・壁チェック
            for (int i = 0; i < count; i++)
            {
                if (!puzzle.InBounds(nextPos[i]))
                {
                    return new FailureInfo(FailureKind.OutOfBounds, cycle, i, -1, nextPos[i], pos[i], currentLines[i], 0);
                }

                if (puzzle.TileAt(nextPos[i]).Kind == TileKind.Wall)
                {
                    return new FailureInfo(FailureKind.WallCollision, cycle, i, -1, nextPos[i], pos[i], currentLines[i], 0);
                }
            }

            // 同時占有チェック
            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (nextPos[i] == nextPos[j])
                    {
                        return new FailureInfo(FailureKind.CellConflict, cycle, i, j, nextPos[i], nextPos[j], currentLines[i], currentLines[j]);
                    }
                }
            }

            // すれ違い（位置交換）チェック
            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (nextPos[i] == pos[j] && nextPos[j] == pos[i])
                    {
                        return new FailureInfo(FailureKind.SwapConflict, cycle, i, j, pos[i], pos[j], currentLines[i], currentLines[j]);
                    }
                }
            }

            return null;
        }

        private static FailureInfo? ValidateActions(
            PuzzleSpec puzzle,
            int cycle,
            Vec2i[] nextPos,
            ItemKind[] holding,
            OpCode[] currentOps,
            int[] currentLines,
            bool[] waitingSync,
            ItemKind[] board)
        {
            for (int i = 0; i < nextPos.Length; i++)
            {
                if (waitingSync[i]) { continue; }

                var op = currentOps[i];
                int cellIdx = puzzle.CellIndex(nextPos[i]);
                var tile = puzzle.TileAt(nextPos[i]);

                if (op == OpCode.Grab)
                {
                    if (holding[i] != ItemKind.None)
                    {
                        return new FailureInfo(FailureKind.AlreadyHolding, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0, ItemKind.None, holding[i]);
                    }

                    if (board[cellIdx] == ItemKind.None)
                    {
                        return new FailureInfo(FailureKind.NothingToGrab, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0);
                    }
                }
                else if (op == OpCode.Drop)
                {
                    if (holding[i] == ItemKind.None)
                    {
                        return new FailureInfo(FailureKind.NotHolding, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0);
                    }

                    var item = holding[i];

                    if (tile.Kind == TileKind.Output)
                    {
                        if (item != tile.ExpectedItem)
                        {
                            return new FailureInfo(FailureKind.WrongOutput, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0, tile.ExpectedItem, item);
                        }
                    }
                    else if (tile.Kind == TileKind.Combiner)
                    {
                        var existing = board[cellIdx];
                        if (existing != ItemKind.None && !tile.TryCombine(existing, item, out _))
                        {
                            return new FailureInfo(FailureKind.CellOccupied, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0, existing, item);
                        }
                    }
                    else if (board[cellIdx] != ItemKind.None)
                    {
                        return new FailureInfo(FailureKind.CellOccupied, cycle, i, -1, nextPos[i], nextPos[i], currentLines[i], 0, board[cellIdx], item);
                    }
                }
            }

            return null;
        }

        private static void CommitActions(
            PuzzleSpec puzzle,
            Vec2i[] pos,
            ItemKind[] holding,
            OpCode[] currentOps,
            bool[] waitingSync,
            ItemKind[] board,
            int[] delivered,
            List<CycleEvent> events)
        {
            for (int i = 0; i < pos.Length; i++)
            {
                if (waitingSync[i]) { continue; }

                var op = currentOps[i];
                int cellIdx = puzzle.CellIndex(pos[i]);
                var tile = puzzle.TileAt(pos[i]);

                if (op == OpCode.Grab)
                {
                    holding[i] = board[cellIdx];
                    board[cellIdx] = ItemKind.None;
                    events.Add(new CycleEvent(CycleEventKind.Grabbed, i, pos[i], holding[i]));
                }
                else if (op == OpCode.Drop)
                {
                    var item = holding[i];
                    holding[i] = ItemKind.None;

                    if (tile.Kind == TileKind.Output)
                    {
                        int outIdx = puzzle.OutputIndexAt(pos[i]);
                        delivered[outIdx]++;
                        events.Add(new CycleEvent(CycleEventKind.Delivered, i, pos[i], item));
                    }
                    else if (tile.Kind == TileKind.Combiner)
                    {
                        var existing = board[cellIdx];
                        if (existing == ItemKind.None)
                        {
                            board[cellIdx] = item;
                            events.Add(new CycleEvent(CycleEventKind.Dropped, i, pos[i], item));
                        }
                        else if (tile.TryCombine(existing, item, out var combined))
                        {
                            board[cellIdx] = combined;
                            events.Add(new CycleEvent(CycleEventKind.Combined, i, pos[i], combined));
                        }
                    }
                    else if (tile.Kind == TileKind.Processor && item == tile.ProcessInput)
                    {
                        board[cellIdx] = tile.ProcessOutput;
                        events.Add(new CycleEvent(CycleEventKind.Processed, i, pos[i], tile.ProcessOutput));
                    }
                    else
                    {
                        board[cellIdx] = item;
                        events.Add(new CycleEvent(CycleEventKind.Dropped, i, pos[i], item));
                    }
                }
            }
        }

        private static void RefillInputs(PuzzleSpec puzzle, ItemKind[] board)
        {
            for (int y = 0; y < puzzle.Height; y++)
            {
                for (int x = 0; x < puzzle.Width; x++)
                {
                    int idx = (y * puzzle.Width) + x;
                    var tile = puzzle.TileAt(x, y);
                    if (tile.Kind == TileKind.Input && board[idx] == ItemKind.None)
                    {
                        board[idx] = tile.SupplyItem;
                    }
                }
            }
        }

        private static bool IsGoalReached(PuzzleSpec puzzle, int[] delivered)
        {
            for (int i = 0; i < delivered.Length; i++)
            {
                var tile = puzzle.TileAt(puzzle.OutputPositions[i]);
                if (delivered[i] < tile.RequiredCount)
                {
                    return false;
                }
            }

            return true;
        }

        private static int ComputeStars(PuzzleSpec puzzle, int cycles, int totalOps)
        {
            int stars = 1;
            if (cycles <= puzzle.ParCycles) { stars++; }
            if (totalOps <= puzzle.ParOps) { stars++; }
            return stars;
        }

        private static ActuatorFrame[] BuildActuatorFrames(
            PuzzleSpec puzzle,
            Vec2i[] pos,
            ItemKind[] holding,
            int[] pc,
            int[] currentLines,
            OpCode[] currentOps,
            bool[] waitingSync)
        {
            var result = new ActuatorFrame[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                result[i] = new ActuatorFrame(
                    puzzle.Actuators[i].Id,
                    pos[i],
                    holding[i],
                    pc[i],
                    currentLines[i],
                    currentOps[i],
                    waitingSync[i]);
            }

            return result;
        }

        private static CycleFrame CreateFrame(
            int cycle,
            ActuatorFrame[] actuators,
            ItemKind[] board,
            int[] delivered,
            CycleEvent[] events,
            FailureKind failureKind)
        {
            var hash = StateHash.Start();
            hash.Mix(cycle);
            hash.Mix((int)failureKind);
            for (int i = 0; i < actuators.Length; i++)
            {
                hash.Mix(actuators[i].Id);
                hash.Mix(actuators[i].Pos.X);
                hash.Mix(actuators[i].Pos.Y);
                hash.Mix((int)actuators[i].Holding);
                hash.Mix(actuators[i].Pc);
                hash.Mix(actuators[i].WaitingSync);
            }

            for (int i = 0; i < board.Length; i++)
            {
                hash.Mix((int)board[i]);
            }

            for (int i = 0; i < delivered.Length; i++)
            {
                hash.Mix(delivered[i]);
            }

            return new CycleFrame(
                cycle,
                actuators,
                (ItemKind[])board.Clone(),
                (int[])delivered.Clone(),
                events,
                hash.Value);
        }
    }
}
