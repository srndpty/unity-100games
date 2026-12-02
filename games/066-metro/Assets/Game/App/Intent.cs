using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタン・メニューの行のクリック（押したときの画面の版と照合する）。</summary>
        Pick,

        /// <summary>地図で左ボタンを押した（Flow が押した駅・選択中の路線・路線の版を覚える）。</summary>
        DragBegin,

        /// <summary>地図で左ボタンを離した（押した駅から離した駅へ 1 回の編集）。</summary>
        DragEnd,

        /// <summary>ドラッグの取り消し（右クリック・Esc・HUD の上で離した）。</summary>
        DragCancel,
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

        /// <summary>F2：2 倍。</summary>
        Fast,

        /// <summary>1〜3：路線（色）の選択。</summary>
        Line1,
        Line2,
        Line3,

        /// <summary>Delete：選んでいる路線の削除。</summary>
        Delete,
    }

    /// <summary>HUD のボタン。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>路線の札（<see cref="Intent.Value"/> は色）。</summary>
        Line,

        /// <summary>路線の札の ×（<see cref="Intent.Value"/> は色）。</summary>
        Remove,

        /// <summary>速さ（<see cref="Intent.Value"/> は <see cref="GameSpeed"/>）。</summary>
        Speed,

        /// <summary>遊び方を閉じる。</summary>
        Next,
    }

    public enum GameSpeed
    {
        Stopped = 0,
        Normal = 1,
        Fast = 2,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="MetroFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックとドラッグは押したときの画面の版（<see cref="MetroFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044・048）。
    /// 押す・離す・取り消し・キーは全て同じ時刻付きの列で順に当てる（065）。地図の位置は Core の単位（1 マス = 1000）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, Vec2i at, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            At = at;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        public int Value { get; }

        /// <summary>押した・離した地図の位置。</summary>
        public Vec2i At { get; }

        public int Version { get; }

        public double Time { get; }

        /// <summary>画面の版と照合する入力（クリックとドラッグ）。取り消しは照合しない（いつでも効く）。</summary>
        public bool IsPointer => Kind is IntentKind.Pick or IntentKind.DragBegin or IntentKind.DragEnd;

        /// <summary>フォーカスを戻した前後に起きたら捨てる入力（押す操作。離す・取り消しは捨てない）。</summary>
        public bool IsPress => Kind is IntentKind.Pick or IntentKind.DragBegin;

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, default, -1, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) => new(IntentKind.Pick, default, target, value, default, version, time);

        public static Intent DragBegin(Vec2i at, int version, double time = double.NaN) => new(IntentKind.DragBegin, default, default, 0, at, version, time);

        public static Intent DragEnd(Vec2i at, int version, double time = double.NaN) => new(IntentKind.DragEnd, default, default, 0, at, version, time);

        public static Intent DragCancel(double time = double.NaN) => new(IntentKind.DragCancel, default, default, 0, default, -1, time);

        /// <summary>時刻だけを付け直した写し。</summary>
        public Intent WithTime(double time) => new(Kind, Key, Target, Value, At, Version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && At == other.At && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, At, Version, Time);

        public override string ToString() => Kind switch
        {
            IntentKind.Key => $"Key({Key}, {Time})",
            IntentKind.Pick => $"Pick({Target}, {Value}, 版 {Version}, {Time})",
            IntentKind.DragBegin => $"DragBegin({At}, 版 {Version}, {Time})",
            IntentKind.DragEnd => $"DragEnd({At}, 版 {Version}, {Time})",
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
        public int Deliver { get; internal set; }

        /// <summary>どこかの駅で混雑の計時が始まった。</summary>
        public int Crowd { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>Flow の時計の刻み（毎秒）。Core の Tick は 1 倍でこの 2 回に 1 回（30 Tick/秒）、2 倍で毎回進む。</summary>
        public const int StepRate = 60;

        /// <summary>1 倍の速さで Core の Tick 1 つに要る Flow の刻み。</summary>
        public const int StepsPerTick = 2;

        /// <summary>1 フレームで進める刻みの上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxStepsPerFrame { get; set; } = 12;

        /// <summary>拒否の理由などの案内を出しておく刻み。</summary>
        public int NoticeSteps { get; set; } = 150;

        /// <summary>フォーカスが戻った時刻の前後この秒数に起きたクリックは捨てる（ウィンドウを選び直すクリック、010）。</summary>
        public double FocusGuardSeconds { get; set; } = 0.15;

        /// <summary>駅を指したとみなす距離（単位）。</summary>
        public int PickRadius { get; set; } = 700;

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
            Range(nameof(PickRadius), PickRadius, 100, 2000);
            return e;
        }
    }
}
