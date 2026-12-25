using Game.Core;

namespace Game.App
{
    /// <summary>
    /// <see cref="Core.Records"/> を <c>TallySave</c> に渡すための値。中身は不変で、合算・形式・検証は Core のものをそのまま使う。
    /// </summary>
    internal readonly struct ClearTally
    {
        private readonly Records? _records;

        public ClearTally(Records records) => _records = records;

        /// <summary>default も空の記録として扱う。</summary>
        public Records Records => _records ?? Records.Empty;

        public static ClearTally Merge(ClearTally a, ClearTally b) => new(Records.Merge(a.Records, b.Records));
    }
}
