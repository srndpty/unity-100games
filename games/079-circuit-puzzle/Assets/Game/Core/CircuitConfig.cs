using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 回路設計パズルの設定。Unity の ScriptableObject からシリアライズするため公開フィールドにする。
    /// 実行前に <see cref="Validate"/> で妥当性を保証し、<see cref="ToRules"/> で不変なルールに変換する。
    /// </summary>
    [Serializable]
    public sealed class CircuitConfig
    {
        public const int MinStepLimit = 10;
        public const int MaxStepLimit = 20000;
        public const int MinInstructionLimit = 1;
        public const int MaxInstructionLimit = 64;
        public const int MinSourceLengthLimit = 64;
        public const int MaxSourceLengthLimit = 4000;

        public int StepLimit = MachineSpec.DefaultStepLimit;
        public int MaxInstructions = MachineSpec.DefaultMaxInstructions;
        public int MaxSourceLength = MachineSpec.DefaultMaxSourceLength;
        public int PlaybackStepsPerSecond = 8;

        public string? Validate()
        {
            if (StepLimit < MinStepLimit || StepLimit > MaxStepLimit)
            {
                return $"ステップ上限は {MinStepLimit}〜{MaxStepLimit} の範囲で指定してください（現在: {StepLimit}）。";
            }

            if (MaxInstructions < MinInstructionLimit || MaxInstructions > MaxInstructionLimit)
            {
                return $"命令数上限は {MinInstructionLimit}〜{MaxInstructionLimit} の範囲で指定してください（現在: {MaxInstructions}）。";
            }

            if (MaxSourceLength < MinSourceLengthLimit || MaxSourceLength > MaxSourceLengthLimit)
            {
                return $"原文の文字数上限は {MinSourceLengthLimit}〜{MaxSourceLengthLimit} の範囲で指定してください（現在: {MaxSourceLength}）。";
            }

            if (PlaybackStepsPerSecond < 1 || PlaybackStepsPerSecond > 60)
            {
                return $"自動再生の速度は 1〜60 ステップ/秒の範囲で指定してください（現在: {PlaybackStepsPerSecond}）。";
            }

            return null;
        }

        public CircuitRules ToRules()
        {
            var error = Validate();
            if (error != null)
            {
                throw new InvalidOperationException(error);
            }

            return new CircuitRules(StepLimit, MaxInstructions, MaxSourceLength, PlaybackStepsPerSecond);
        }
    }

    /// <summary>検証済みの不変ルール。<see cref="CircuitConfig.ToRules"/> 経由でのみ生成できる。</summary>
    public sealed class CircuitRules
    {
        internal CircuitRules(int stepLimit, int maxInstructions, int maxSourceLength, int playbackStepsPerSecond)
        {
            StepLimit = stepLimit;
            MaxInstructions = maxInstructions;
            MaxSourceLength = maxSourceLength;
            PlaybackStepsPerSecond = playbackStepsPerSecond;
        }

        public int StepLimit { get; }
        public int MaxInstructions { get; }
        public int MaxSourceLength { get; }
        public int PlaybackStepsPerSecond { get; }

        public uint ComputeFingerprint(PuzzleCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            var hash = StateHash.Start();
            hash.Mix(StepLimit);
            hash.Mix(MaxInstructions);
            hash.Mix(MaxSourceLength);
            hash.Mix(catalog.ComputeFingerprint());
            return hash.Value;
        }
    }
}
