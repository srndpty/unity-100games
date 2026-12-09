using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>1 つのテストケースを実行した全履歴。UI はこの履歴の上でカーソルを動かす。</summary>
    public sealed class ExecutionTrace
    {
        private readonly StepResult[] _steps;
        private readonly int[] _outputs;

        public ExecutionTrace(MachineState initialState, StepResult[] steps, int[] outputs)
        {
            InitialState = initialState;
            _steps = new StepResult[steps.Length];
            Array.Copy(steps, _steps, steps.Length);
            _outputs = new int[outputs.Length];
            Array.Copy(outputs, _outputs, outputs.Length);
        }

        public MachineState InitialState { get; }
        public int StepCount => _steps.Length;
        public int OutputCount => _outputs.Length;

        public MachineState FinalState => _steps.Length == 0 ? InitialState : _steps[_steps.Length - 1].StateAfter;
        public bool Passed => FinalState.Halt == HaltReason.Passed;

        public StepResult GetStep(int index) => _steps[index];

        public int GetOutput(int index) => _outputs[index];

        /// <summary>stepIndex = 0 は初期状態、1..StepCount は k ステップ目の実行後状態。</summary>
        public MachineState GetStateAt(int stepIndex)
        {
            if (stepIndex < 0 || stepIndex > _steps.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(stepIndex));
            }

            return stepIndex == 0 ? InitialState : _steps[stepIndex - 1].StateAfter;
        }

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(InitialState.ComputeHash());
            hash.Mix(_steps.Length);
            for (int i = 0; i < _steps.Length; i++)
            {
                var s = _steps[i];
                hash.Mix(s.ExecutedPc);
                hash.Mix(s.SourceLine);
                hash.Mix((int)s.ExecutedOp);
                hash.Mix(s.ReadIn0);
                hash.Mix(s.ReadIn1);
                hash.Mix(s.WroteOut);
                hash.Mix(s.OutputValue);
                hash.Mix(s.StateAfter.ComputeHash());
            }

            return hash.Value;
        }
    }

    /// <summary><see cref="Vm"/> の公開 API だけから <see cref="ExecutionTrace"/> を記録する。</summary>
    public static class TraceRecorder
    {
        public static ExecutionTrace Run(ChipProgram program, TestCase testCase, int stepLimit)
        {
            var vm = new Vm(program, testCase, stepLimit);
            var initial = vm.Snapshot();
            var steps = new List<StepResult>();

            // 安全弁：VM が停止するまで回す（通常 stepLimit + 1 回以内に必ず停止する）
            var hardGuard = stepLimit + 2;
            while (!vm.IsHalted && steps.Count < hardGuard)
            {
                var result = vm.Step();
                if (!result.Accepted)
                {
                    break;
                }

                steps.Add(result);
            }

            var outputs = new int[vm.OutputCount];
            for (int i = 0; i < outputs.Length; i++)
            {
                outputs[i] = vm.GetOutput(i);
            }

            return new ExecutionTrace(initial, steps.ToArray(), outputs);
        }
    }

    /// <summary>履歴の任意の位置を VM の再実行で再構築する。履歴と VM の整合性検証に使う。</summary>
    public static class TraceReplay
    {
        public static MachineState ReconstructStateAt(
            ChipProgram program,
            TestCase testCase,
            int stepLimit,
            int stepIndex)
        {
            if (stepIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stepIndex));
            }

            var vm = new Vm(program, testCase, stepLimit);
            for (int i = 0; i < stepIndex; i++)
            {
                var result = vm.Step();
                if (!result.Accepted)
                {
                    break;
                }
            }

            return vm.Snapshot();
        }
    }
}
