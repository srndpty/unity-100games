using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタン・メニューの行のクリック（押したときの画面の版と照合する）。</summary>
        Pick,

        /// <summary>マップのドラッグ（離したときに 1 回の建設。押したときの道具と画面の版を持つ）。</summary>
        Drag,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>決定（メニュー・遊び方を閉じる）。</summary>
        Confirm,

        /// <summary>Esc：一時停止メニュー（一時停止メニューでは再開）。</summary>
        Cancel,

        /// <summary>Space：時間を止める ⇔ 動かす。</summary>
        Stop,

        /// <summary>F1：1 倍。</summary>
        Normal,

        /// <summary>F2：3 倍。</summary>
        Fast,

        /// <summary>P：電力の重ね表示。</summary>
        Overlay,

        ToolRoad,
        ToolLine,
        ToolResidential,
        ToolCommercial,
        ToolIndustrial,
        ToolPlant,
        ToolBulldoze,
    }

    /// <summary>HUD のボタン。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>道具（<see cref="Intent.Value"/> は <see cref="BuildTool"/>）。</summary>
        Tool,

        /// <summary>速さ（<see cref="Intent.Value"/> は <see cref="GameSpeed"/>）。</summary>
        Speed,

        Overlay,

        /// <summary>遊び方を閉じる。</summary>
        Next,
    }

    public enum GameSpeed
    {
        Stopped = 0,
        Normal = 1,
        Fast = 3,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="CityFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックとドラッグは押したときの画面の版（<see cref="CityFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044・048）。
    /// ドラッグは押したときの道具を持つので、離すまでに道具を替えても押したときの道具で建てる（063）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, BuildTool tool, Vec2i from, Vec2i to, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Tool = tool;
            From = from;
            To = to;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        public int Value { get; }

        public BuildTool Tool { get; }

        public Vec2i From { get; }

        public Vec2i To { get; }

        public int Version { get; }

        public double Time { get; }

        public bool IsPointer => Kind != IntentKind.Key;

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, default, default, default, -1, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) => new(IntentKind.Pick, default, target, value, default, default, default, version, time);

        public static Intent Drag(BuildTool tool, Vec2i from, Vec2i to, int version, double time = double.NaN) => new(IntentKind.Drag, default, default, 0, tool, from, to, version, time);

        /// <summary>時刻だけを付け直した写し。</summary>
        public Intent At(double time) => new(Kind, Key, Target, Value, Tool, From, To, Version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Tool == other.Tool && From == other.From && To == other.To && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, Tool, From, To, HashCode.Combine(Version, Time));

        public override string ToString() => Kind switch
        {
            IntentKind.Key => $"Key({Key}, {Time})",
            IntentKind.Pick => $"Pick({Target}, {Value}, 版 {Version}, {Time})",
            _ => $"Drag({Tool}, {From} → {To}, 版 {Version}, {Time})",
        };

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }
        public int Build { get; internal set; }
        public int Bulldoze { get; internal set; }
        public int Month { get; internal set; }
        public int Grow { get; internal set; }
        public int Success { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>Flow の時計の刻み（毎秒）。Core の Tick は 1 倍でこの 3 回に 1 回、3 倍で毎回進む。</summary>
        public const int StepRate = 30;

        /// <summary>1 倍の速さで Core の Tick 1 つに要る Flow の刻み。</summary>
        public const int StepsPerTick = 3;

        /// <summary>1 フレームで進める刻みの上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxStepsPerFrame { get; set; } = 8;

        /// <summary>拒否の理由などの案内を出しておく刻み。</summary>
        public int NoticeSteps { get; set; } = 90;

        /// <summary>フォーカスが戻った時刻の前後この秒数に起きたクリックは捨てる（ウィンドウを選び直すクリック、010）。</summary>
        public double FocusGuardSeconds { get; set; } = 0.15;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, double value, double min, double max)
            {
                if (!(value >= min && value <= max)) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MaxStepsPerFrame), MaxStepsPerFrame, 1, 60);
            Range(nameof(NoticeSteps), NoticeSteps, 1, 600);
            Range(nameof(FocusGuardSeconds), FocusGuardSeconds, 0, 1);
            return e;
        }
    }
}
