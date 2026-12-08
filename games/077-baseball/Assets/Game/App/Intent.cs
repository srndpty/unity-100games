using System;

namespace Game.App
{
    public enum InputKey
    {
        /// <summary>矢印。<see cref="Intent.Value"/> は 1 で押下、0 で解放（押している間カーソルが動くので解放も送る）。</summary>
        Up,
        Down,
        Left,
        Right,

        /// <summary>Space / Enter：メニューの決定・投球の開始・リリース・スイング。</summary>
        Confirm,

        /// <summary>Esc：一時停止を開く・閉じる。遊び方からタイトルへ。</summary>
        Back,

        /// <summary>1 / 2 / 3：球種（<see cref="Intent.Value"/> は <see cref="Game.Core.PitchKind"/>）。</summary>
        Kind,

        /// <summary>F：早送りの切替。</summary>
        Fast,

        /// <summary>R：結果で新しいシードの再戦。</summary>
        Rematch,

        /// <summary>T：結果・一時停止でタイトルへ。</summary>
        Title,
    }

    /// <summary>
    /// キー入力の意図。<see cref="Time"/> は起きた時刻（秒）で、その時刻までの Tick を進めてから当てる（022・056）。NaN なら時計を進めずに当てる。
    /// <see cref="Version"/> は押したときの受付の版（<see cref="BallFlow.InputVersion"/>）。当てるときに違えば捨てる（矢印の解放だけは版に依らず当てる、035）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        public Intent(InputKey key, int value, int version, double time)
        {
            Key = key;
            Value = value;
            Version = version;
            Time = time;
        }

        public InputKey Key { get; }

        public int Value { get; }

        public int Version { get; }

        public double Time { get; }

        public bool IsArrow => Key == InputKey.Up || Key == InputKey.Down || Key == InputKey.Left || Key == InputKey.Right;

        public bool IsRelease => IsArrow && Value == 0;

        public static Intent Press(InputKey key, int version, double time = double.NaN) => new(key, 1, version, time);

        public static Intent Press(InputKey key, int value, int version, double time) => new(key, value, version, time);

        public static Intent Release(InputKey key, int version, double time = double.NaN) => new(key, 0, version, time);

        public bool Equals(Intent other) => Key == other.Key && Value == other.Value && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Key * 397) ^ Value) * 397) ^ Version);

        public override string ToString() => $"キー {Key} {Value}（版 {Version}）";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }
}
