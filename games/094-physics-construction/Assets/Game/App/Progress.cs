using System.Collections.Generic;
using System.Linq;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 保存する値の写し：全課題の機械、達成、再開する課題、実行時間の合計。保存・読み込み・未保存の判定・確認の文が、同じ写しを使う。
    /// 作るときに複製するので、後の編集では変わらない。
    /// </summary>
    public sealed class Progress
    {
        private readonly Machine[] _machines;
        private readonly bool[] _cleared;

        public Progress(IReadOnlyList<Machine> machines, IReadOnlyList<bool> cleared, int challenge, long runTicks)
        {
            _machines = machines.Select(machine => machine.Clone()).ToArray();
            _cleared = cleared.ToArray();
            Challenge = challenge;
            RunTicks = runTicks;
        }

        /// <summary>再開する課題。</summary>
        public int Challenge { get; }

        public long RunTicks { get; }

        public int ChallengeCount => _cleared.Length;

        public int ClearedCount => _cleared.Count(cleared => cleared);

        public bool IsCleared(int challenge) => _cleared[challenge];

        public int PartCount(int challenge) => _machines[challenge].PartCount();

        public Machine[] CopyMachines() => _machines.Select(machine => machine.Clone()).ToArray();

        public bool[] CopyCleared() => (bool[])_cleared.Clone();

        public bool SameMachine(Progress other, int challenge) =>
            _machines[challenge].ToBytes().SequenceEqual(other._machines[challenge].ToBytes());

        /// <summary>保存すると同じ中身になるか。全ての機械の全セルまで比べる。</summary>
        public bool SameAs(Progress other) =>
            Challenge == other.Challenge && RunTicks == other.RunTicks && _cleared.SequenceEqual(other._cleared) &&
            Enumerable.Range(0, ChallengeCount).All(challenge => SameMachine(other, challenge));
    }
}
