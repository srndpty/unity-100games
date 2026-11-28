using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum InputButton
    {
        Left,
        Right,

        /// <summary>狙いを上げる（メニューは上）。</summary>
        Up,

        /// <summary>狙いを下げる（メニューは下）。</summary>
        Down,

        /// <summary>決定（メニュー）・跳ぶ（対戦中）。</summary>
        Confirm,

        /// <summary>撃つ：押している間に強さを溜め、離すと撃つ（メニューでは決定）。</summary>
        Fire,

        /// <summary>武器を選ぶ（<see cref="Intent.Key"/> が武器の番号 0〜3）。</summary>
        Weapon,

        /// <summary>次の武器へ。</summary>
        NextWeapon,

        /// <summary>撃たずにターンを終える。</summary>
        Skip,

        /// <summary>一時停止（一時停止中は戻る）。</summary>
        Cancel,
    }

    /// <summary>
    /// 入力の意図。押下と解放を物理キーごとに送る（<see cref="Key"/> は同じ操作に割り当てた別のキー、武器のキーでは武器の番号）。
    /// <see cref="Time"/> は入力が起きた時刻（秒、<see cref="BattleFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点に起きたとする（056）。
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

        public bool Pressed { get; }

        public int Key { get; }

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
        public int Fire { get; internal set; }
        public int Explode { get; internal set; }
        public int Hurt { get; internal set; }
        public int Splash { get; internal set; }
        public int Bounce { get; internal set; }
        public int Eliminated { get; internal set; }
        public int TurnStart { get; internal set; }
        public int Reject { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int End { get; internal set; }
    }

    /// <summary>画面の流れの調整値（遊んで決める値。Unity 側は設定アセットから渡す）。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>決着してから結果の画面へ移るまでの Tick。</summary>
        public int FinishTicks { get; set; } = 150;

        /// <summary>↑↓ を押している間、狙いを 1 度動かす Tick。</summary>
        public int AimTicksPerDegree { get; set; } = 2;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MaxTicksPerFrame), MaxTicksPerFrame, 1, 60);
            Range(nameof(FinishTicks), FinishTicks, 1, 600);
            Range(nameof(AimTicksPerDegree), AimTicksPerDegree, 1, 30);
            return e;
        }
    }
}
