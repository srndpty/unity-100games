using System;
using System.Collections.Generic;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタンのクリック（押したときの画面の版と照合する）。</summary>
        Pick,
    }

    public enum InputKey
    {
        Up,
        Down,
        Left,
        Right,

        /// <summary>決定（メニュー・開店・値段を出す・夜の報告を閉じる）。</summary>
        Confirm,

        /// <summary>一時停止（一時停止中は再開）。</summary>
        Cancel,

        /// <summary>朝：選んだ品を 1 個仕入れる。</summary>
        Buy,

        /// <summary>朝：選んだ品を倉庫から棚へ 1 個。</summary>
        Shelve,

        /// <summary>朝：選んだ品を棚から倉庫へ 1 個。</summary>
        Unshelve,

        /// <summary>交渉：客の言い返しを受け入れる。</summary>
        Accept,

        /// <summary>交渉：断って客を帰す。</summary>
        Decline,
    }

    /// <summary>HUD のボタン。品の行のボタンは <see cref="Intent.Value"/> に品の番号を持つ。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>品の行を選ぶ。</summary>
        Row,

        Buy,
        Shelve,
        Unshelve,
        TagDown,
        TagUp,
        Open,
        OfferDown,
        OfferUp,
        Offer,
        Accept,
        Decline,

        /// <summary>夜の報告・遊び方を閉じる。</summary>
        Next,
    }

    /// <summary>
    /// 入力の意図。<see cref="Time"/> は入力が起きた時刻（秒、<see cref="ShopFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// クリックは押したときの画面の版（<see cref="ShopFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044）。
    /// 品の行のボタンは品の番号を持つので、押してから当てるまでに選んでいる行が変わっても押した品に効く（059・063）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, int version, double time, bool late = false)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Version = version;
            Time = time;
            Late = late;
        }

        public IntentKind Kind { get; }

        public InputKey Key { get; }

        public PickTarget Target { get; }

        /// <summary>メニューの項目・品の番号。</summary>
        public int Value { get; }

        public int Version { get; }

        public double Time { get; }

        /// <summary>端末が採用しない古い押下。確認の選択が確かかどうかの判断にだけ使い、ふだんの操作には当てない。</summary>
        public bool Late { get; }

        public bool IsPointer => Kind == IntentKind.Pick;

        public static Intent Press(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, -1, time);

        public static Intent LatePress(InputKey key, double time) => new(IntentKind.Key, key, default, 0, -1, time, late: true);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) => new(IntentKind.Pick, default, target, value, version, time);

        /// <summary>時刻だけを付け直した写し（HUD の照合は時刻なしで作る）。</summary>
        public Intent At(double time) => new(Kind, Key, Target, Value, Version, time, Late);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Version == other.Version && Time.Equals(other.Time) && Late == other.Late;

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Key, Target, Value, Version, Time, Late);

        public override string ToString() => Kind == IntentKind.Key ? $"Key({Key}, {Time})" : $"Pick({Target}, {Value}, 版 {Version}, {Time})";

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }
        public int Buy { get; internal set; }
        public int Shelve { get; internal set; }
        public int Tag { get; internal set; }
        public int Door { get; internal set; }
        public int Offer { get; internal set; }
        public int Counter { get; internal set; }
        public int MoodDown { get; internal set; }
        public int Sold { get; internal set; }
        public int Walked { get; internal set; }
        public int Night { get; internal set; }
        public int Success { get; internal set; }
        public int Failure { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>拒否の理由などの案内を出しておく Tick。</summary>
        public int NoticeTicks { get; set; } = 150;

        /// <summary>客が店に入ってカウンターに来るまでの Tick（見るだけの客は棚を見て帰る）。</summary>
        public int EnterTicks { get; set; } = 50;

        /// <summary>交渉が終わってから（見るだけの客が帰ってから）次の客が来るまでの Tick。</summary>
        public int LeaveTicks { get; set; } = 45;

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
            Range(nameof(EnterTicks), EnterTicks, 1, 600);
            Range(nameof(LeaveTicks), LeaveTicks, 1, 600);
            Range(nameof(FocusGuardSeconds), FocusGuardSeconds, 0, 1);
            return e;
        }
    }
}
