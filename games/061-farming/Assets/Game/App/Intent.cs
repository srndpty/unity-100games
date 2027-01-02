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

        /// <summary>使う（向いているマス・台・箱・寝床）。メニューでは決定。店では買う。</summary>
        Use,

        /// <summary>決定（メニュー・夜の報告）。</summary>
        Confirm,

        /// <summary>一時停止（一時停止中・店では戻る・閉じる）。</summary>
        Cancel,

        ToolHoe,
        ToolCan,
        ToolSeeds,

        /// <summary>種を前へ切り替える（店では数を減らす）。</summary>
        PrevSeed,

        /// <summary>種を次へ切り替える（店では数を増やす）。</summary>
        NextSeed,
    }

    /// <summary>
    /// 入力の意図。押下と解放を物理キーごとに送る（<see cref="Key"/> は同じ操作に割り当てた別のキーを、<see cref="Device"/> は端末の接続を区別する番号）。
    /// 押している移動キーは Flow がキーごとに持ち、一時停止・フォーカス喪失・画面の切り替えで空にする（035・037）。
    /// <see cref="Time"/> は入力が起きた時刻（秒、<see cref="FarmFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点に起きたとする。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        public Intent(InputButton button, bool pressed, int key = 0, double time = double.NaN, long device = 0, bool late = false)
        {
            Button = button;
            Pressed = pressed;
            Key = key;
            Time = time;
            Device = device;
            Late = late;
        }

        public InputButton Button { get; }

        public bool Pressed { get; }

        public int Key { get; }

        public double Time { get; }

        public long Device { get; }

        /// <summary>端末が採用しない古い押下。確認の選択が確かかどうかの判断にだけ使い、ふだんの操作には当てない。</summary>
        public bool Late { get; }

        public static Intent Press(InputButton button, int key = 0, double time = double.NaN, long device = 0) => new(button, true, key, time, device);

        public static Intent Release(InputButton button, int key = 0, double time = double.NaN, long device = 0) => new(button, false, key, time, device);

        public static Intent LatePress(InputButton button, double time) => new(button, true, 0, time, late: true);

        public bool Equals(Intent other) => Button == other.Button && Pressed == other.Pressed && Key == other.Key && Time.Equals(other.Time) && Device == other.Device && Late == other.Late;

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => ((int)Button * 397) ^ (Pressed ? 1 : 0) ^ (Key << 8) ^ (Device.GetHashCode() << 16) ^ (Late ? 2 : 0);

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Step { get; internal set; }
        public int Till { get; internal set; }
        public int Water { get; internal set; }
        public int Plant { get; internal set; }
        public int Harvest { get; internal set; }
        public int Ship { get; internal set; }
        public int Buy { get; internal set; }
        public int Reject { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Sleep { get; internal set; }
        public int Coins { get; internal set; }
        public int Success { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>固定 Tick の数（1 秒あたり）。</summary>
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>拒否・セーブの失敗などの案内を出しておく Tick（農場の画面の Tick で数える）。</summary>
        public int NoticeTicks { get; set; } = 150;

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
            return e;
        }
    }
}
