using System;

namespace SaveText
{
    /// <summary>
    /// ふだんの項目の途中に復旧の操作を挟んだメニュー。描く名前・行う操作・元の番号を 1 回の計算で決めるので、互いにずれない。
    /// 作った後は変わらない。記録の状態が変わったら、作品が作り直す（画面・カーソル・版・連打の扱いは作品が決める）。
    /// </summary>
    public sealed class RecoveryMenu
    {
        private readonly string[] _items;
        private readonly RecoveryAction[] _actions;
        private readonly int _at;

        /// <summary>復旧の操作を出さないメニュー。</summary>
        public RecoveryMenu(params string[] items)
            : this(items, 0, Array.Empty<RecoveryAction>(), _ => "")
        {
        }

        /// <param name="items">ふだんの項目。</param>
        /// <param name="at">復旧の操作を挟む位置。0 なら先頭、<paramref name="items"/> の数なら末尾。</param>
        /// <param name="actions">
        /// 出す操作。この順に並ぶ（<see cref="TallyRecovery{T}.Available"/>）。
        /// <see cref="RecoveryAction.None"/> と未定義の値は、1 つでもあれば <see cref="ArgumentException"/> で断る（項目名は求めない）。
        /// </param>
        /// <param name="label">操作の項目名。</param>
        public RecoveryMenu(string[] items, int at, RecoveryAction[] actions, Func<RecoveryAction, string> label)
        {
            if (items == null) { throw new ArgumentNullException(nameof(items)); }
            if (actions == null) { throw new ArgumentNullException(nameof(actions)); }
            if (label == null) { throw new ArgumentNullException(nameof(label)); }
            if (at < 0 || at > items.Length) { throw new ArgumentOutOfRangeException(nameof(at)); }
            _at = at;
            _actions = (RecoveryAction[])actions.Clone();
            foreach (var action in _actions)
            {
                if (action is not (RecoveryAction.Retry or RecoveryAction.Reload or RecoveryAction.Remake))
                {
                    throw new ArgumentException($"復旧の操作ではない：{action}", nameof(actions));
                }
            }

            _items = new string[items.Length + _actions.Length];
            Array.Copy(items, _items, at);
            for (var i = 0; i < _actions.Length; i++) { _items[at + i] = label(_actions[i]); }
            Array.Copy(items, at, _items, at + _actions.Length, items.Length - at);
        }

        public int Count => _items.Length;

        /// <summary>描く項目名。毎回新しい写しを返すので、毎フレームは呼ばない。</summary>
        public string[] Items => (string[])_items.Clone();

        /// <summary>最初の復旧の操作の番号。なければ -1。</summary>
        public int FirstRecovery => _actions.Length > 0 ? _at : -1;

        /// <summary>その番号の項目が行う復旧の操作。ふだんの項目と範囲外は <see cref="RecoveryAction.None"/>。</summary>
        public RecoveryAction ActionAt(int index) =>
            index >= _at && index < _at + _actions.Length ? _actions[index - _at] : RecoveryAction.None;

        /// <summary>その番号の項目の、復旧の操作を挟む前の番号。復旧の操作と範囲外は -1。</summary>
        public int BaseIndexAt(int index)
        {
            if (index < 0 || index >= Count || ActionAt(index) != RecoveryAction.None) { return -1; }
            return index < _at ? index : index - _actions.Length;
        }
    }
}
