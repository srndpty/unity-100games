using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum InputButton
    {
        Up,
        Down,
        Left,
        Right,

        /// <summary>決定（メニュー）・観戦中の早送りの切り替え。</summary>
        Confirm,

        /// <summary>一時停止（一時停止中は戻る）。</summary>
        Cancel,

        /// <summary>爆弾を置く（押した瞬間に 1 回）。</summary>
        Bomb,
    }

    /// <summary>
    /// 入力の意図。押下と解放を物理キーごとに送る（<see cref="Key"/> は同じ操作に割り当てた別のキーを区別する番号）。
    /// 押している移動キーは Flow がキーごとに持ち、一時停止・フォーカス喪失・画面の切り替えで空にする（035・037）。
    /// <see cref="Time"/> は入力が起きた時刻（秒、<see cref="BombFlow.Advance"/> に渡す時計と同じ）。
    /// 時刻を持たない意図（NaN。テスト・撮影・操縦役）は、当てはめた時点の時刻に起きたとする。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        public Intent(InputButton button, bool pressed, int key = 0, double time = double.NaN)
        {
            Button = button;
            Pressed = pressed;
            Key = key;
            Time = time;
        }

        public InputButton Button { get; }

        /// <summary>押下なら true、解放なら false。</summary>
        public bool Pressed { get; }

        public int Key { get; }

        /// <summary>入力が起きた時刻（秒）。NaN なら時刻を持たない。</summary>
        public double Time { get; }

        public static Intent Press(InputButton button, int key = 0, double time = double.NaN) => new(button, true, key, time);

        public static Intent Release(InputButton button, int key = 0, double time = double.NaN) => new(button, false, key, time);

        public bool Equals(Intent other) => Button == other.Button && Pressed == other.Pressed && Key == other.Key && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => ((int)Button * 397) ^ (Pressed ? 1 : 0) ^ (Key << 8);

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Place { get; internal set; }
        public int Explode { get; internal set; }
        public int Break { get; internal set; }
        public int Pickup { get; internal set; }
        public int Down { get; internal set; }
        public int Reject { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Start { get; internal set; }
        public int End { get; internal set; }
    }

    /// <summary>画面の流れの調整値（遊んで決める値。Unity 側は設定アセットから渡す）。</summary>
    public sealed class FlowSettings
    {
        /// <summary>固定 Tick の数（1 秒あたり）。</summary>
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は進めずに飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>試合の始めの「よーい」の Tick。この間は操作を受け付けない。</summary>
        public int ReadyTicks { get; set; } = 90;

        /// <summary>決着してから結果の画面へ移るまでの Tick。</summary>
        public int FinishTicks { get; set; } = 150;

        /// <summary>観戦中の早送りで 1 Tick に進める対戦の Step の数。</summary>
        public int FastForward { get; set; } = 4;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MaxTicksPerFrame), MaxTicksPerFrame, 1, 60);
            Range(nameof(ReadyTicks), ReadyTicks, 0, 600);
            Range(nameof(FinishTicks), FinishTicks, 1, 600);
            Range(nameof(FastForward), FastForward, 1, 16);
            return e;
        }
    }
}
