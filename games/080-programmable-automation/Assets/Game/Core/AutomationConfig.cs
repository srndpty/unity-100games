using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>Unity の Inspector から調整できる設定値（公開フィールド）。</summary>
    [Serializable]
    public sealed class AutomationConfig
    {
        public const int MaxSourceLengthLimit = 16384;

        public int MaxCycles = 120;
        public int MaxInstructionsPerBot = 64;
        public int MaxSourceLength = 2048;

        public static AutomationConfig CreateDefault() => new();

        public string? Validate()
        {
            if (MaxCycles < 10 || MaxCycles > 500)
            {
                return $"MaxCycles は 10〜500 の範囲にしてください（現在: {MaxCycles}）。";
            }

            if (MaxInstructionsPerBot < 4 || MaxInstructionsPerBot > 256)
            {
                return $"MaxInstructionsPerBot は 4〜256 の範囲にしてください（現在: {MaxInstructionsPerBot}）。";
            }

            if (MaxSourceLength < 64 || MaxSourceLength > MaxSourceLengthLimit)
            {
                return $"MaxSourceLength は 64〜{MaxSourceLengthLimit} の範囲にしてください（現在: {MaxSourceLength}）。";
            }

            return null;
        }

        public AutomationRules ToRules()
        {
            var error = Validate();
            if (error != null)
            {
                throw new ArgumentException(error, nameof(MaxCycles));
            }

            return new AutomationRules(MaxCycles, MaxInstructionsPerBot, MaxSourceLength);
        }
    }

    /// <summary>検証済みの不変ルール。</summary>
    public sealed class AutomationRules
    {
        public AutomationRules(int maxCycles, int maxInstructionsPerBot, int maxSourceLength)
        {
            MaxCycles = maxCycles;
            MaxInstructionsPerBot = maxInstructionsPerBot;
            MaxSourceLength = maxSourceLength;
        }

        public int MaxCycles { get; }
        public int MaxInstructionsPerBot { get; }
        public int MaxSourceLength { get; }

        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(GameInfo.SaveVersion);
            hash.Mix(MaxCycles);
            hash.Mix(MaxInstructionsPerBot);
            hash.Mix(MaxSourceLength);
            var puzzles = PuzzleCatalog.All;
            hash.Mix(puzzles.Count);
            for (int i = 0; i < puzzles.Count; i++)
            {
                puzzles[i].MixHash(ref hash);
            }

            return hash.Value;
        }
    }
}
