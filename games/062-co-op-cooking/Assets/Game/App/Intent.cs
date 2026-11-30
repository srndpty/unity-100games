using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum InputButton
    {
        Up,
        Right,
        Down,
        Left,

        /// <summary>持つ・置く（メニューでは決定）。</summary>
        Grab,

        /// <summary>作業（押している間、まな板で切る）。</summary>
        Work,

        /// <summary>決定（Enter）。</summary>
        Confirm,

        /// <summary>一時停止・戻る（Esc）。</summary>
        Cancel,
    }

    /// <summary>
    /// 入力の意図。押下と解放を、プレイヤー（0 = 1P、1 = 2P）と物理キーごとに送る（035・037・042）。
    /// <see cref="Key"/> は同じプレイヤーの同じ操作に割り当てた別のキーを区別する番号。
    /// <see cref="Time"/> は入力が起きた時刻（秒、<see cref="CookFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        public Intent(int player, InputButton button, bool pressed, int key = 0, double time = double.NaN)
        {
            if (player is < 0 or > 1) { throw new ArgumentOutOfRangeException(nameof(player)); }
            Player = player;
            Button = button;
            Pressed = pressed;
            Key = key;
            Time = time;
        }

        public int Player { get; }

        public InputButton Button { get; }

        public bool Pressed { get; }

        public int Key { get; }

        public double Time { get; }

        public static Intent Press(int player, InputButton button, int key = 0, double time = double.NaN) => new(player, button, true, key, time);

        public static Intent Release(int player, InputButton button, int key = 0, double time = double.NaN) => new(player, button, false, key, time);

        public bool Equals(Intent other) => Player == other.Player && Button == other.Button && Pressed == other.Pressed && Key == other.Key && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Player, Button, Pressed, Key, Time);

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }
        public int Take { get; internal set; }
        public int Place { get; internal set; }
        public int Chop { get; internal set; }
        public int Chopped { get; internal set; }
        public int Cooked { get; internal set; }
        public int Burnt { get; internal set; }
        public int Trash { get; internal set; }
        public int Served { get; internal set; }
        public int Expired { get; internal set; }
        public int NewOrder { get; internal set; }
        public int Countdown { get; internal set; }
        public int Finish { get; internal set; }
        public int Success { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>拒否の理由を人物の上に出しておく Tick。</summary>
        public int NoticeTicks { get; set; } = 90;

        /// <summary>始めの「よーい」の Tick（この間は動けない）。</summary>
        public int ReadyTicks { get; set; } = 120;

        /// <summary>終わりの「そこまで」を出してから結果へ移るまでの Tick。</summary>
        public int FinishTicks { get; set; } = 120;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MaxTicksPerFrame), MaxTicksPerFrame, 1, 60);
            Range(nameof(NoticeTicks), NoticeTicks, 1, 600);
            Range(nameof(ReadyTicks), ReadyTicks, 0, 600);
            Range(nameof(FinishTicks), FinishTicks, 0, 600);
            return e;
        }
    }
}
