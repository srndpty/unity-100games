using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタン・メニューの行のクリック（押したときの画面の版と照合する）。</summary>
        Pick,

        /// <summary>地図でボタンを押した（Flow が押したマス・ボタン・道具・向きを覚える）。</summary>
        DragBegin,

        /// <summary>地図でボタンを離した（押したマスから離したマスへ 1 回の建設・撤去）。</summary>
        DragEnd,

        /// <summary>ドラッグの取り消し（Esc・HUD の上や地図の外で離した）。</summary>
        DragCancel,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>決定（メニュー・遊び方を閉じる）。</summary>
        Confirm,

        /// <summary>Esc：ドラッグの取り消し、なければ一時停止メニュー（一時停止メニューでは再開）。</summary>
        Cancel,

        /// <summary>Space：時間を止める ⇔ 動かす。</summary>
        Stop,

        /// <summary>F1：1 倍。</summary>
        Normal,

        /// <summary>F2：3 倍。</summary>
        Fast,

        /// <summary>1〜5：道具（コンベヤ・分岐・採掘機・精錬炉・組立機）。</summary>
        Tool1,
        Tool2,
        Tool3,
        Tool4,
        Tool5,

        /// <summary>R：置く向きを右回りに回す。</summary>
        Rotate,

        /// <summary>Tab：滞留の重ね表示の切り替え。</summary>
        Overlay,
    }

    /// <summary>HUD のボタン。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>道具の札（<see cref="Intent.Value"/> は <see cref="BuildingKind"/>）。</summary>
        Tool,

        /// <summary>速さ（<see cref="Intent.Value"/> は <see cref="GameSpeed"/>）。</summary>
        Speed,

        /// <summary>遊び方を閉じる。</summary>
        Next,
    }

    /// <summary>マウスのボタン。左は建設、右は撤去。</summary>
    public enum PointerButton
    {
        Left = 0,
        Right = 1,
    }

    public enum GameSpeed
    {
        Stopped = 0,
        Normal = 1,
        Fast = 3,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="FactoryFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックとドラッグは押したときの画面の版（<see cref="FactoryFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044・048）。
    /// 押す・離す・取り消し・キーは全て同じ時刻付きの列で順に当てる（065）。地図の位置はマスの番号（地図の外は −1）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, int cell, PointerButton button, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Cell = cell;
            Button = button;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        public int Value { get; }

        /// <summary>押した・離したマス（地図の外は −1）。</summary>
        public int Cell { get; }

        public PointerButton Button { get; }

        public int Version { get; }

        public double Time { get; }

        /// <summary>画面の版と照合する入力（クリックとドラッグ）。取り消しは照合しない（いつでも効く）。</summary>
        public bool IsPointer => Kind is IntentKind.Pick or IntentKind.DragBegin or IntentKind.DragEnd;

        /// <summary>フォーカスを戻した前後に起きたら捨てる入力（押す操作。離す・取り消しは捨てない）。</summary>
        public bool IsPress => Kind is IntentKind.Pick or IntentKind.DragBegin;

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, -1, default, -1, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, target, value, -1, default, version, time);

        public static Intent DragBegin(int cell, PointerButton button, int version, double time = double.NaN) =>
            new(IntentKind.DragBegin, default, default, 0, cell, button, version, time);

        public static Intent DragEnd(int cell, PointerButton button, int version, double time = double.NaN) =>
            new(IntentKind.DragEnd, default, default, 0, cell, button, version, time);

        public static Intent DragCancel(double time = double.NaN) => new(IntentKind.DragCancel, default, default, 0, -1, default, -1, time);

        /// <summary>時刻だけを付け直した写し。</summary>
        public Intent WithTime(double time) => new(Kind, Key, Target, Value, Cell, Button, Version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Cell == other.Cell
            && Button == other.Button && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, Cell, Button, Version, Time);

        public override string ToString() => Kind switch
        {
            IntentKind.Key => $"Key({Key}, {Time})",
            IntentKind.Pick => $"Pick({Target}, {Value}, 版 {Version}, {Time})",
            IntentKind.DragBegin => $"DragBegin({Cell}, {Button}, 版 {Version}, {Time})",
            IntentKind.DragEnd => $"DragEnd({Cell}, {Button}, 版 {Version}, {Time})",
            _ => $"DragCancel({Time})",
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
        public int Remove { get; internal set; }

        /// <summary>製品が納品口に届いた。</summary>
        public int Deliver { get; internal set; }

        /// <summary>組立機が製品を作った。</summary>
        public int Assemble { get; internal set; }
        public int Win { get; internal set; }
        public int Lose { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>Flow の時計の刻み（毎秒）。Core の Tick は 1 倍でこの 2 回に 1 回（30 Tick/秒）、3 倍で 1 刻みに 1.5 回。</summary>
        public const int StepRate = 60;

        /// <summary>1 倍の速さで Core の Tick 1 つに要る Flow の刻み。</summary>
        public const int StepsPerTick = 2;

        /// <summary>1 フレームで進める刻みの上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxStepsPerFrame { get; set; } = 12;

        /// <summary>拒否の理由などの案内を出しておく刻み。</summary>
        public int NoticeSteps { get; set; } = 150;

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

            Range(nameof(MaxStepsPerFrame), MaxStepsPerFrame, 1, 120);
            Range(nameof(NoticeSteps), NoticeSteps, 1, 1200);
            Range(nameof(FocusGuardSeconds), FocusGuardSeconds, 0, 1);
            return e;
        }
    }
}
