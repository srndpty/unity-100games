using System;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD の札・ボタン・メニューの行・地図のクリック（押したときの画面の版と照合する）。</summary>
        Pick,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>Enter：メニューの決定。計画では出発。</summary>
        Confirm,

        /// <summary>Esc：一時停止・一時停止からの再開・遊び方を閉じる。</summary>
        Back,

        /// <summary>1〜4：車両を選ぶ（<see cref="Intent.Value"/> は車両の番号）。</summary>
        Vehicle,

        /// <summary>Backspace：選んだ車両の列の末尾の作業を外す。</summary>
        RemoveLast,

        /// <summary>Ctrl+Z。</summary>
        Undo,

        /// <summary>Ctrl+Y / Ctrl+Shift+Z。</summary>
        Redo,

        /// <summary>Space：再生の早送り（2 回目で最後まで飛ばす）。</summary>
        Skip,

        /// <summary>Tab：結果の地図に出す案を替える。</summary>
        NextView,
    }

    /// <summary>クリックの対象。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は行）。</summary>
        Menu,

        /// <summary>車両の札（<see cref="Intent.Value"/> は車両）。</summary>
        Vehicle,

        /// <summary>注文の札（<see cref="Intent.Value"/> は注文）。選んだ車両の列の末尾に「積む」か「届ける」を足す。</summary>
        Order,

        /// <summary>経路の一覧の作業（<see cref="Intent.Value"/> は車両、<see cref="Intent.Index"/> は列の位置）。その作業を外す。</summary>
        Job,

        /// <summary>地図の右クリック：選んだ車両の列の末尾を外す。</summary>
        RemoveLast,

        Undo,
        Redo,

        /// <summary>出発ボタン。</summary>
        Depart,

        /// <summary>遊び方を閉じる。</summary>
        Next,

        /// <summary>再生の早送り・飛ばすボタン。</summary>
        Skip,

        /// <summary>結果の地図の表示切替（<see cref="Intent.Value"/> は <see cref="ShownPlan"/>）。</summary>
        View,
    }

    /// <summary>結果の地図に出す案。</summary>
    public enum ShownPlan
    {
        Human,
        Initial,
        Optimized,
        Exact,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は起きた時刻（秒、フォーカスの判定だけに使う）。
    /// クリックは押したときの画面の版（<see cref="RoutingFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, int index, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Index = index;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }
        public InputKey Key { get; }
        public PickTarget Target { get; }
        public int Value { get; }
        public int Index { get; }
        public int Version { get; }
        public double Time { get; }

        public static Intent KeyPress(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, 0, 0, time);

        /// <summary>番号付きのキー（1〜4 の車両の選択）。</summary>
        public static Intent KeyPress(InputKey key, int value, double time = double.NaN) => new(IntentKind.Key, key, default, value, 0, 0, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) => new(IntentKind.Pick, default, target, value, 0, version, time);

        public static Intent PickJob(int vehicle, int index, int version, double time = double.NaN) => new(IntentKind.Pick, default, PickTarget.Job, vehicle, index, version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Index == other.Index && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Kind * 397) ^ ((int)Key << 8) ^ ((int)Target << 4) ^ Value) * 397) ^ (Index << 12) ^ (Version << 16));

        public override string ToString() => Kind == IntentKind.Key
            ? $"キー {Key} {Value}"
            : $"クリック {Target} {Value}/{Index}（版 {Version}）";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }
}
