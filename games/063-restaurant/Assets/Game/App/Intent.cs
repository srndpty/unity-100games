using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下（メニューの移動・決定・一時停止）。</summary>
        Key,

        /// <summary>店の中の左クリック（座標は Core の単位）。</summary>
        Select,

        /// <summary>右クリック（選択の解除か、最後の予約の取り消し）。</summary>
        Back,

        /// <summary>予約の札のクリック（作業の番号で取り消す）。</summary>
        CancelTask,

        /// <summary>メニューの項目のクリック（押したときの画面の版と照合する）。</summary>
        MenuPick,
    }

    public enum InputKey
    {
        Up,
        Down,
        Confirm,
        Cancel,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="DinerFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// <see cref="Version"/> はメニューの項目を押したときの画面の版（違えば捨てる）。
    /// 店のクリックは、ためた時点（押した時に描かれていた 1 日）で指していた組と作業を <see cref="Seen"/> に持つ（<see cref="DinerFlow.Enqueue"/> が付ける）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, int x, int y, int value, int version, double time, bool seen = false, int seenParty = -1, TaskRequest seenRequest = default)
        {
            Kind = kind;
            Key = key;
            X = x;
            Y = y;
            Value = value;
            Version = version;
            Time = time;
            Seen = seen;
            SeenParty = seenParty;
            SeenRequest = seenRequest;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public int X { get; }

        public int Y { get; }

        /// <summary>作業の番号・メニューの項目。</summary>
        public int Value { get; }

        public int Version { get; }

        public double Time { get; }

        /// <summary>押した時に見えていた対象を持つか。</summary>
        public bool Seen { get; }

        /// <summary>押した時に、行列の枠・料理口の枠・席にいた組（空なら -1）。</summary>
        public int SeenParty { get; }

        /// <summary>押した時に、料理口・席のクリックで予約する作業。</summary>
        public TaskRequest SeenRequest { get; }

        /// <summary>押した時に見えていた対象を付けた写し。</summary>
        public Intent WithSeen(int party, TaskRequest request) => new(Kind, Key, X, Y, Value, Version, Time, true, party, request);

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, 0, 0, 0, -1, time);

        public static Intent Select(int x, int y, double time = double.NaN) => new(IntentKind.Select, default, x, y, 0, -1, time);

        public static Intent Back(double time = double.NaN) => new(IntentKind.Back, default, 0, 0, 0, -1, time);

        public static Intent CancelTask(int taskId, double time = double.NaN) => new(IntentKind.CancelTask, default, 0, 0, taskId, -1, time);

        public static Intent MenuPick(int item, int version, double time = double.NaN) => new(IntentKind.MenuPick, default, 0, 0, item, version, time);

        /// <summary>押下として数えるか（フォーカス復帰の直後に捨てる対象）。</summary>
        public bool IsPointer => Kind is IntentKind.Select or IntentKind.Back or IntentKind.CancelTask or IntentKind.MenuPick;

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && X == other.X && Y == other.Y && Value == other.Value && Version == other.Version && Time.Equals(other.Time) &&
            Seen == other.Seen && SeenParty == other.SeenParty && SeenRequest == other.SeenRequest;

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(HashCode.Combine(Kind, Key, X, Y, Value, Version, Time), Seen, SeenParty, SeenRequest);

        public override string ToString() => Seen ? $"{Kind}({Key}, {X}, {Y}, {Value}, 版 {Version}, {Time}, 組 {SeenParty}, {SeenRequest})" : $"{Kind}({Key}, {X}, {Y}, {Value}, 版 {Version}, {Time})";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }
        public int Reserve { get; internal set; }
        public int Cancel { get; internal set; }
        public int Pick { get; internal set; }
        public int Arrive { get; internal set; }
        public int Seat { get; internal set; }
        public int Order { get; internal set; }
        public int Cooked { get; internal set; }
        public int Serve { get; internal set; }
        public int Pay { get; internal set; }
        public int Angry { get; internal set; }
        public int Close { get; internal set; }
        public int Success { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>拒否の理由を出しておく Tick。</summary>
        public int NoticeTicks { get; set; } = 120;

        /// <summary>「本日の営業終了」を出してから結果へ移るまでの Tick。0 なら閉店した Tick に結果へ移る。</summary>
        public int ClosingTicks { get; set; } = 150;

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

            Range(nameof(MaxTicksPerFrame), MaxTicksPerFrame, 1, 60);
            Range(nameof(NoticeTicks), NoticeTicks, 1, 600);
            Range(nameof(ClosingTicks), ClosingTicks, 0, 600);
            Range(nameof(FocusGuardSeconds), FocusGuardSeconds, 0, 1);
            return e;
        }
    }
}
