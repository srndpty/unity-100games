using System;

namespace Game.App
{
    /// <summary>キーで操作する動作。物理キーはそれぞれ番号（<see cref="Intent.Key"/>）を持ち、同じ動作に複数のキーを割り当てられる。</summary>
    public enum Control
    {
        Left,
        Right,
        Up,
        Down,

        /// <summary>走る（押している間）。</summary>
        Run,

        /// <summary>構える（押している間）。</summary>
        Aim,

        /// <summary>撃つ（押した瞬間に 1 回）。</summary>
        Fire,

        /// <summary>扉を開ける・閉める・鍵で開ける（押した瞬間に 1 回）。</summary>
        Interact,

        /// <summary>装填（押した瞬間に 1 回）。</summary>
        Reload,

        /// <summary>回復の品を使う（押した瞬間に 1 回）。</summary>
        Heal,
    }

    public enum IntentKind
    {
        /// <summary>決定。タイトル → 操作説明 → 試合、結果 → 新しい試合、一時停止 → 再開。</summary>
        Submit,

        TogglePause,

        /// <summary>新しい試合で始め直す（一時停止中・結果）。</summary>
        Restart,

        /// <summary>タイトルへ戻る（一時停止中・結果・操作説明）。</summary>
        BackToTitle,

        /// <summary>終了（タイトル）。アプリの終了は Unity 層が行う。</summary>
        Quit,

        /// <summary>操作キーを押した。</summary>
        ControlDown,

        /// <summary>操作キーを離した。</summary>
        ControlUp,
    }

    /// <summary>
    /// 入力を変換したプレイヤーの意図。キーの押下・解放と画面の操作を 1 本の列に並べ、起きた順に処理する。
    /// <see cref="Time"/> は入力が起きた時刻（秒）で、この時刻でどの Tick に効くかを決める（022）。
    /// 押下・解放は物理キーの番号（<see cref="Key"/>）を持ち、Flow がキーごとに押している状態を持つ（035・037）。
    /// </summary>
    public readonly struct Intent
    {
        private Intent(IntentKind kind, Control control, int key, double time)
        {
            if (!double.IsFinite(time)) { throw new ArgumentOutOfRangeException(nameof(time), time, "時刻は有限の値にしてください。"); }
            Kind = kind;
            Control = control;
            Key = key;
            Time = time;
        }

        public IntentKind Kind { get; }

        /// <summary>ControlDown と ControlUp の対象。それ以外では使わない。</summary>
        public Control Control { get; }

        /// <summary>物理キーの番号（0〜<see cref="HeldControls.MaxKeys"/> − 1）。ControlDown と ControlUp だけで使う。</summary>
        public int Key { get; }

        /// <summary>入力が起きた時刻（秒）。<see cref="HorrorFlow.Advance"/> に渡す時刻と同じ時計。</summary>
        public double Time { get; }

        public static Intent Of(IntentKind kind, double time)
        {
            if (kind == IntentKind.ControlDown || kind == IntentKind.ControlUp) { throw new ArgumentException("キーの押下・解放は Down / Up で作ってください。", nameof(kind)); }
            if (!Enum.IsDefined(typeof(IntentKind), kind)) { throw new ArgumentOutOfRangeException(nameof(kind), kind, "未定義の操作です。"); }
            return new(kind, default, 0, time);
        }

        public static Intent Down(Control control, int key, double time) => new(IntentKind.ControlDown, Require(control), RequireKey(key), time);

        public static Intent Up(Control control, int key, double time) => new(IntentKind.ControlUp, Require(control), RequireKey(key), time);

        public override string ToString() => Kind == IntentKind.ControlDown || Kind == IntentKind.ControlUp ? $"{Kind}({Control}#{Key})@{Time}" : $"{Kind}@{Time}";

        private static Control Require(Control control)
        {
            if (!Enum.IsDefined(typeof(Control), control)) { throw new ArgumentOutOfRangeException(nameof(control), control, "未定義の操作キーです。"); }
            return control;
        }

        private static int RequireKey(int key)
        {
            if (key < 0 || key >= HeldControls.MaxKeys) { throw new ArgumentOutOfRangeException(nameof(key), key, "キーの番号が範囲外です。"); }
            return key;
        }
    }
}
