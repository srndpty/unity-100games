using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>クリック（押したときの画面の版と、押したときに指していた物を持つ）。</summary>
        Pick,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>決定（メニュー・遊び方を閉じる）。</summary>
        Confirm,

        /// <summary>Esc：住人の選択を外す、外れていれば一時停止メニュー（一時停止メニューでは再開）。</summary>
        Cancel,

        /// <summary>Space：時間を止める ⇔ 動かす。</summary>
        Stop,

        /// <summary>F1：1 倍。</summary>
        Normal,

        /// <summary>F2：3 倍。</summary>
        Fast,

        /// <summary>F3：8 倍。</summary>
        Faster,

        /// <summary>Tab：次の住人を選ぶ。</summary>
        NextResident,

        /// <summary>Delete：選んでいる住人のキューの最後の行動を取り消す。</summary>
        DropLast,

        /// <summary>PageUp・ホイール上：行動根拠ログを古い方へ送る。</summary>
        LogOlder,

        /// <summary>PageDown・ホイール下：行動根拠ログを新しい方へ戻す。</summary>
        LogNewer,
    }

    /// <summary>クリックの対象。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>速さ（<see cref="Intent.Value"/> は <see cref="GameSpeed"/>）。</summary>
        Speed,

        /// <summary>遊び方を閉じる。</summary>
        Next,

        /// <summary>住人（間取りの住人か、HUD の住人の札。<see cref="Intent.Value"/> は住人）。</summary>
        Resident,

        /// <summary>
        /// 家具（<see cref="Intent.Value"/> は家具、<see cref="Intent.Shown"/> は押したときに選んでいた住人）。
        /// 選んでいた住人のキューに積む。当てるときに選んでいる住人が変わっていたら拒否する（063）。
        /// </summary>
        Furniture,

        /// <summary>キューの行の ×（<see cref="Intent.Value"/> はキューの番号、<see cref="Intent.Shown"/> はその住人）。番号で指す（059）。</summary>
        Dequeue,

        /// <summary>床・壁など、何もない所（住人の選択を外す）。</summary>
        Floor,
    }

    public enum GameSpeed
    {
        Stopped = 0,
        Normal = 1,
        Fast = 3,
        Faster = 8,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="LifeFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックは押したときの画面の版（<see cref="LifeFlow.PickVersion"/>）と、押したときに指していた物（描いていた住人の位置で決めた住人・家具）を持つ。
    /// 時刻まで Tick を進める間に住人が動いても、押したときの対象に効く（063）。キーとクリックは同じ時刻付きの列で順に当てる（065）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, int shown, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Shown = shown;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        public int Value { get; }

        /// <summary>押したときに選んでいた住人（家具・キューの行のクリック）。それ以外は −1。</summary>
        public int Shown { get; }

        public int Version { get; }

        public double Time { get; }

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, -1, -1, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, target, value, -1, version, time);

        /// <summary>家具のクリック（押したときに選んでいた住人のキューに積む）。</summary>
        public static Intent PickFurniture(int furniture, int selected, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, PickTarget.Furniture, furniture, selected, version, time);

        /// <summary>キューの行の ×（住人と番号）。</summary>
        public static Intent PickDequeue(int resident, int entry, int version, double time = double.NaN) =>
            new(IntentKind.Pick, default, PickTarget.Dequeue, entry, resident, version, time);

        /// <summary>時刻だけを付け直した写し。</summary>
        public Intent WithTime(double time) => new(Kind, Key, Target, Value, Shown, Version, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Shown == other.Shown
            && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, Shown, Version, Time);

        public override string ToString() => Kind == IntentKind.Key
            ? $"Key({Key}, {Time})"
            : $"Pick({Target}, {Value}, 選択 {Shown}, 版 {Version}, {Time})";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }

        /// <summary>行動を積んだ。</summary>
        public int Queued { get; internal set; }

        /// <summary>行動を取り消した。</summary>
        public int Cancelled { get; internal set; }

        /// <summary>家具を使い始めた（眠り始めた）。</summary>
        public int Use { get; internal set; }

        /// <summary>飢餓・睡眠 0 で行動を中断した。</summary>
        public int Alarm { get; internal set; }

        /// <summary>目標を達成した。</summary>
        public int Goal { get; internal set; }

        /// <summary>出勤した・帰ってきた（玄関の扉）。</summary>
        public int Door { get; internal set; }

        public int Win { get; internal set; }
        public int Lose { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>Flow の時計の刻み（毎秒）。</summary>
        public const int StepRate = 60;

        /// <summary>
        /// 1 倍の速さで Core の Tick（ゲーム内 1 分）1 つに要る Flow の刻み。1 倍は 2 Tick/秒（1 日 9 分）、3 倍は 6 Tick/秒、8 倍は 16 Tick/秒（1 日 68 秒）。
        /// </summary>
        public const int StepsPerTick = 30;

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
