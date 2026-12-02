using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタン・メニューの行・優先度表のマスのクリック（押したときの画面の版と照合する）。</summary>
        Pick,

        /// <summary>地図でボタンを押した（Flow が押したマス・ボタン・道具を覚える）。</summary>
        DragBegin,

        /// <summary>地図でボタンを離した（押したマスから離したマスまでの矩形に 1 回の命令）。</summary>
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

        /// <summary>1〜9・0：設備（ベッド〜床）。</summary>
        Tool1,
        Tool2,
        Tool3,
        Tool4,
        Tool5,
        Tool6,
        Tool7,
        Tool8,
        Tool9,
        Tool10,

        /// <summary>T：伐採の指定。</summary>
        ToolChop,

        /// <summary>Tab：住民の札を次の住民へ。</summary>
        NextColonist,
    }

    /// <summary>道具。1〜10 は設備（<see cref="StructureKind"/> と同じ値）、11 は伐採の指定。</summary>
    public enum ToolKind
    {
        Bed = 1,
        Stove = 2,
        Shelf = 3,
        Stockpile = 4,
        Field = 5,
        Wall = 6,
        Door = 7,
        Torch = 8,
        Table = 9,
        Floor = 10,
        Chop = 11,
    }

    /// <summary>HUD のボタン。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>道具の札（<see cref="Intent.Value"/> は <see cref="ToolKind"/>）。</summary>
        Tool,

        /// <summary>速さ（<see cref="Intent.Value"/> は <see cref="GameSpeed"/>）。</summary>
        Speed,

        /// <summary>遊び方を閉じる。</summary>
        Next,

        /// <summary>住民の札を選ぶ（<see cref="Intent.Value"/> は住民）。</summary>
        Colonist,

        /// <summary>
        /// 優先度表のマス（<see cref="Intent.Value"/> は 住民 × 5 ＋ 仕事、<see cref="Intent.Shown"/> は押したときに描いていた値）。
        /// 左で 1 段上げ（0→1→…→4→0）、右で 1 段下げる。
        /// </summary>
        Priority,
    }

    /// <summary>マウスのボタン。左は置く・伐採の指定、右は取消。</summary>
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
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="ColonyFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックとドラッグは押したときの画面の版（<see cref="ColonyFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044・048）。
    /// 押す・離す・取り消し・キーは全て同じ時刻付きの列で順に当てる（065）。地図の位置はマスの番号（地図の外は −1）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, int shown, int cell, PointerButton button, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Shown = shown;
            Cell = cell;
            Button = button;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        public int Value { get; }

        /// <summary>押したときに描いていた値（優先度表のマス。当てるときに変わっていたら拒否、063）。</summary>
        public int Shown { get; }

        /// <summary>押した・離したマス（地図の外は −1）。</summary>
        public int Cell { get; }

        public PointerButton Button { get; }

        public int Version { get; }

        public double Time { get; }

        /// <summary>画面の版と照合する入力（クリックとドラッグ）。取り消しは照合しない（いつでも効く）。</summary>
        public bool IsPointer => Kind is IntentKind.Pick or IntentKind.DragBegin or IntentKind.DragEnd;

        /// <summary>フォーカスを戻した前後に起きたら捨てる入力（押す操作。離す・取り消しは捨てない）。</summary>
        public bool IsPress => Kind is IntentKind.Pick or IntentKind.DragBegin;

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, 0, -1, default, -1, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, target, value, 0, -1, default, version, time);

        /// <summary>優先度表のマスのクリック。</summary>
        public static Intent PickPriority(int colonist, JobKind job, int shown, PointerButton button, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, PickTarget.Priority, (colonist * Kinds.JobCount) + (int)job, shown, -1, button, version, time);

        public static Intent DragBegin(int cell, PointerButton button, int version, double time = double.NaN) =>
            new(IntentKind.DragBegin, default, default, 0, 0, cell, button, version, time);

        public static Intent DragEnd(int cell, PointerButton button, int version, double time = double.NaN) =>
            new(IntentKind.DragEnd, default, default, 0, 0, cell, button, version, time);

        public static Intent DragCancel(double time = double.NaN) => new(IntentKind.DragCancel, default, default, 0, 0, -1, default, -1, time);

        /// <summary>時刻だけを付け直した写し。</summary>
        public Intent WithTime(double time) => new(Kind, Key, Target, Value, Shown, Cell, Button, Version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Shown == other.Shown && Cell == other.Cell
            && Button == other.Button && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, Shown, Cell, Button, HashCode.Combine(Version, Time));

        public override string ToString() => Kind switch
        {
            IntentKind.Key => $"Key({Key}, {Time})",
            IntentKind.Pick => $"Pick({Target}, {Value}, 表示 {Shown}, {Button}, 版 {Version}, {Time})",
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

        /// <summary>設計図を置いた・区画を作った・伐採の印を付けた・優先度を変えた。</summary>
        public int Order { get; internal set; }

        /// <summary>取り消した。</summary>
        public int Cancel { get; internal set; }

        /// <summary>設備が完成した。</summary>
        public int Built { get; internal set; }

        /// <summary>木を切り倒した。</summary>
        public int Chopped { get; internal set; }

        /// <summary>収穫した。</summary>
        public int Harvested { get; internal set; }

        /// <summary>食事を作った。</summary>
        public int Cooked { get; internal set; }

        /// <summary>飢餓で仕事を中断した。</summary>
        public int Starving { get; internal set; }

        /// <summary>住民が倒れた。</summary>
        public int Collapsed { get; internal set; }

        /// <summary>新しい日が始まった。</summary>
        public int Dawn { get; internal set; }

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
        public int NoticeSteps { get; set; } = 180;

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
