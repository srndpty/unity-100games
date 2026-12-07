using System;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>信号・セクション・メニューの行・ボタンのクリック（押したときの画面の版と照合する）。</summary>
        Pick,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>Enter：メニューの決定・遊び方を閉じる。結果では「次のダイヤ」。</summary>
        Confirm,

        /// <summary>Esc：一時停止メニューを開く・閉じる。始点の選択中なら選択を外す。</summary>
        Back,

        /// <summary>Space：時計を止める・動かす（止めている間も進路は設定できる）。</summary>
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

        /// <summary>
        /// 信号（<see cref="Intent.Value"/> は信号）。始点がなければ始点に選ぶ。始点があれば、その始点から この信号で終わる進路を設定する
        /// （そういう進路がなければ、この信号を始点に選び直す）。
        /// </summary>
        Signal,

        /// <summary>セクション（<see cref="Intent.Value"/> はセクション）。始点から このセクションで終わる進路を設定する。</summary>
        Section,

        /// <summary>信号の右クリック（<see cref="Intent.Value"/> は信号）：その信号の待ちの進路か、列車がまだ入っていない進路を取り消す。</summary>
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
    /// <see cref="Queue"/> は Shift を押したクリック（設定できなければ待ちに積む）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, bool queue, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Queue = queue;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }
        public InputKey Key { get; }
        public PickTarget Target { get; }
        public int Value { get; }
        public bool Queue { get; }
        public int Version { get; }
        public double Time { get; }

        public static Intent KeyPress(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, false, 0, time);

        /// <summary>番号付きのキー（1〜3 の速さ）。</summary>
        public static Intent KeyPress(InputKey key, int value, double time = double.NaN) => new(IntentKind.Key, key, default, value, false, 0, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN, bool queue = false) =>
            new(IntentKind.Pick, default, target, value, queue, version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Queue == other.Queue && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Kind * 397) ^ ((int)Key << 8) ^ ((int)Target << 4) ^ Value) * 397) ^ (Queue ? 1 << 30 : 0) ^ (Version << 16));

        public override string ToString() => Kind == IntentKind.Key
            ? $"キー {Key} {Value}"
            : $"クリック {Target} {Value}{(Queue ? "（Shift）" : "")}（版 {Version}）";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }
}
