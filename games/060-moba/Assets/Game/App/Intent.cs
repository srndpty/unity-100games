using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,

        /// <summary>英雄を選ぶ（CPU はもう一方）。</summary>
        HeroSelect,
        Playing,
        Paused,
        Result,
    }

    /// <summary>キーの操作（物理キーは Unity 側で割り当てる）。</summary>
    public enum InputButton
    {
        Up,
        Down,
        Confirm,
        Cancel,

        /// <summary>S：その場で止まる。</summary>
        Stop,

        /// <summary>A：次の左クリックを攻撃移動にする。</summary>
        AttackMove,

        /// <summary>B：泉で強化の画面を開く・閉じる。</summary>
        Shop,
    }

    /// <summary>HUD のボタンの操作。</summary>
    public enum UiAction
    {
        /// <summary>メニューの項目（Index）。</summary>
        Menu,

        /// <summary>強化を買う（Index は <see cref="UpgradeKind"/>）。</summary>
        Buy,

        /// <summary>強化の画面を開く・閉じる。</summary>
        Shop,

        Pause,
    }

    public enum IntentKind
    {
        Button,

        /// <summary>左クリック（攻撃移動の決定）。</summary>
        PointerDown,

        /// <summary>右クリック（敵なら攻撃、地面なら移動）。</summary>
        RightClick,

        /// <summary>Q・W・E（Index がスロット、Point がマウスの位置）。</summary>
        Skill,

        Ui,
    }

    /// <summary>
    /// 入力の意図。起きた時刻（<see cref="Time"/>、秒）を持ち、Flow はその時刻を含む Tick に効かせる（022・056）。
    /// マウスの意図と HUD のボタンは押したときの画面の版（<see cref="Version"/>）を持ち、当てる時点で版が変わっていれば捨てる（044）。
    /// マウスから来た意図（<see cref="FromMouse"/>）は、フォーカスが戻った直後の 1 つを捨てる（010）。
    /// </summary>
    public readonly struct Intent
    {
        private Intent(IntentKind kind, InputButton button, Vec2i point, UiAction action, int index, int version, bool fromMouse, double time)
        {
            Kind = kind;
            Button = button;
            Point = point;
            Action = action;
            Index = index;
            Version = version;
            FromMouse = fromMouse;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputButton Button { get; }

        /// <summary>マウスの位置（レーンの座標）。</summary>
        public Vec2i Point { get; }

        public UiAction Action { get; }

        /// <summary>メニューの項目・強化の種類・スキルのスロット。</summary>
        public int Index { get; }

        public int Version { get; }

        public bool FromMouse { get; }

        /// <summary>起きた時刻（秒。NaN なら当てる時点）。</summary>
        public double Time { get; }

        public static Intent Press(InputButton button, double time = double.NaN) => new(IntentKind.Button, button, default, default, -1, -1, false, time);

        public static Intent Down(Vec2i point, int version, double time = double.NaN) => new(IntentKind.PointerDown, default, point, default, -1, version, true, time);

        public static Intent Right(Vec2i point, int version, double time = double.NaN) => new(IntentKind.RightClick, default, point, default, -1, version, true, time);

        /// <summary>
        /// スキルのキー（マウスの位置へ使う）。<paramref name="modeVersion"/> は押したときの <see cref="MobaFlow.ModeVersion"/>：
        /// 当てるまでに強化の画面の開閉や画面の切り替えがあれば捨てる（入力の意味を変えるモードの世代、050・059）。負なら照合しない。
        /// </summary>
        public static Intent Skill(int slot, Vec2i point, int modeVersion, double time = double.NaN) => new(IntentKind.Skill, default, point, default, slot, modeVersion, false, time);

        /// <summary>HUD のボタンの意図（キー・撮影・テストから。マウスで押したなら <see cref="AsMouse"/> を付ける）。</summary>
        public static Intent Ui(UiAction action, int version, int index = -1, double time = double.NaN) => new(IntentKind.Ui, default, default, action, index, version, false, time);

        public Intent AsMouse() => new(Kind, Button, Point, Action, Index, Version, true, Time);

        public Intent At(double time) => new(Kind, Button, Point, Action, Index, Version, FromMouse, time);

        public override string ToString() => $"{Kind}({Button}, {Point}, {Action}, {Index}, 版 {Version}{(FromMouse ? "、マウス" : "")}, {Time})";
    }

    public enum Outcome
    {
        Win,
        Loss,
        Draw,
    }

    /// <summary>効果音の合図（数が増えたら鳴らす。出来事から数えるので、描画の間に何 Tick 進んでも取りこぼさない、039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Order { get; internal set; }
        public int Reject { get; internal set; }

        /// <summary>自分の英雄の通常攻撃。</summary>
        public int Attack { get; internal set; }

        /// <summary>自分の英雄のスキル。</summary>
        public int Skill { get; internal set; }

        /// <summary>英雄のスキルが当たった（どちらの陣営も）。</summary>
        public int Hit { get; internal set; }

        /// <summary>塔の攻撃。</summary>
        public int Tower { get; internal set; }

        /// <summary>自分の英雄がゴールドを得た（自動の収入は除く）。</summary>
        public int Gold { get; internal set; }

        public int Death { get; internal set; }
        public int Respawn { get; internal set; }
        public int LevelUp { get; internal set; }
        public int Buy { get; internal set; }
        public int Destroyed { get; internal set; }
        public int End { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        /// <summary>1 フレームで進める Tick の上限（処理落ちしたら、それより前の時間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 6;

        /// <summary>決着から結果の画面までの Tick。</summary>
        public int FinishTicks { get; set; } = 60;

        /// <summary>出来事の欄に残す行の数。</summary>
        public int LogLines { get; set; } = 5;

        /// <summary>右クリックで敵を選ぶとき、体の半径に足す余裕（レーンの座標の単位）。</summary>
        public int PickSlack { get; set; } = 300;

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
            Range(nameof(LogLines), LogLines, 1, 20);
            Range(nameof(PickSlack), PickSlack, 0, Lane.Cell);
            return e;
        }
    }
}
