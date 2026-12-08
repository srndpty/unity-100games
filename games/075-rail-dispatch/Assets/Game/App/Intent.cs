using System;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>列車・行き先・メニューの行・ボタンのクリック（押したときの画面の版と照合する）。</summary>
        Pick,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>Enter：メニューの決定・遊び方を閉じる。結果では「次のダイヤ」。</summary>
        Confirm,

        /// <summary>Esc：一時停止メニューを開く・閉じる。列車を選んでいれば選択を外す。</summary>
        Back,

        /// <summary>Space：時計を止める・動かす（止めている間も行き先は指示できる）。</summary>
        Halt,

        /// <summary>1〜3：速さ（<see cref="Intent.Value"/> は <see cref="ClockConfig.Speeds"/> の番号）。</summary>
        Speed,

        /// <summary>R：結果・一時停止で同じダイヤをやり直す。</summary>
        Retry,

        /// <summary>T：結果・一時停止でタイトルへ。</summary>
        Title,
    }

    /// <summary>クリックの対象。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は行）。</summary>
        Menu,

        /// <summary>列車（線路の上の車体か表の行。<see cref="Intent.Value"/> は列車）。選ぶ。選んでいる列車なら選択を外す。</summary>
        Train,

        /// <summary>
        /// 選んでいる列車の行き先の印（<see cref="Intent.Value"/> は行程）。次の駅の番線か出口までを一度に開通する。
        /// 開けなければ予約（全てが空いた Tick に開通）、<see cref="Intent.Rush"/> なら空いている所まで先に進めて残りを予約する。
        /// </summary>
        Destination,

        /// <summary>列車の右クリック（<see cref="Intent.Value"/> は列車）：予約か、列車がまだ入っていない進路を取り消す。</summary>
        Cancel,

        /// <summary>遊び方を閉じて運行を始める。</summary>
        Next,

        /// <summary>時計を止める・動かすボタン。</summary>
        Halt,

        /// <summary>速さのボタン（<see cref="Intent.Value"/> は <see cref="ClockConfig.Speeds"/> の番号）。</summary>
        Speed,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は起きた時刻（秒）で、その時刻を含む Tick から効く（022・056）。NaN なら時計を進めずに当てる。
    /// クリックは押したときの画面の版（<see cref="DispatchFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044・074）。
    /// <see cref="Rush"/> は Shift を押したクリック（急ぎ：空いている所まで先に進める）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, bool rush, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Rush = rush;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }
        public InputKey Key { get; }
        public PickTarget Target { get; }
        public int Value { get; }
        public bool Rush { get; }
        public int Version { get; }
        public double Time { get; }

        public static Intent KeyPress(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, false, 0, time);

        /// <summary>番号付きのキー（1〜3 の速さ）。</summary>
        public static Intent KeyPress(InputKey key, int value, double time = double.NaN) => new(IntentKind.Key, key, default, value, false, 0, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN, bool rush = false) =>
            new(IntentKind.Pick, default, target, value, rush, version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Rush == other.Rush && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Kind * 397) ^ ((int)Key << 8) ^ ((int)Target << 4) ^ Value) * 397) ^ (Rush ? 1 << 30 : 0) ^ (Version << 16));

        public override string ToString() => Kind == IntentKind.Key
            ? $"キー {Key} {Value}"
            : $"クリック {Target} {Value}{(Rush ? "（Shift）" : "")}（版 {Version}）";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }
}
