using System;

namespace Game.App
{
    public enum InputKey
    {
        Up,
        Down,

        /// <summary>Space / Enter：振る・メニューの決定・遊び方を閉じる・手番の並びを飛ばす。</summary>
        Confirm,

        /// <summary>Esc：一時停止メニューを開く・閉じる。遊び方からタイトルへ。</summary>
        Back,

        /// <summary>← / → / 1 / 2：サイコロの種類（<see cref="Intent.Value"/> は <see cref="Game.Core.DieKind"/>）。</summary>
        Die,

        /// <summary>F：早送りの切替。</summary>
        Fast,

        /// <summary>R：結果で新しいシードの再戦。</summary>
        Rematch,

        /// <summary>T：結果・一時停止でタイトルへ。</summary>
        Title,
    }

    /// <summary>
    /// キー入力の意図。<see cref="Time"/> は起きた時刻（秒）で、その時刻までの Tick を進めてから当てる（022・056）。NaN なら時計を進めずに当てる。
    /// <see cref="Version"/> は押したときの受付の版（<see cref="PartyFlow.InputVersion"/>）。当てるときに違えば捨てる：
    /// 同じフレームの 2 回目の Space（1 回目で演出に移った）や、CPU の演出中に押した Space が人の手番に効くことを防ぐ（044・063）。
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

        public static Intent Press(InputKey key, int version, double time = double.NaN) => new(key, 0, version, time);

        public static Intent Press(InputKey key, int value, int version, double time) => new(key, value, version, time);

        public bool Equals(Intent other) => Key == other.Key && Value == other.Value && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Key * 397) ^ Value) * 397) ^ Version);

        public override string ToString() => $"キー {Key} {Value}（版 {Version}）";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }
}
