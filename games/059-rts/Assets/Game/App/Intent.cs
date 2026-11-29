using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>キーの操作（物理キーは Unity 側で割り当てる）。</summary>
    public enum InputButton
    {
        Up,
        Down,
        Confirm,
        Cancel,
        Stop,
        AttackMove,
        BuildBarracks,
        BuildDepot,
        SelectArmy,
        SelectIdleWorker,
    }

    /// <summary>HUD のボタンの操作。</summary>
    public enum UiAction
    {
        Menu,
        Train,
        CancelTrain,
        Build,
        Stop,
        AttackMove,
        CancelFoundation,
        SelectArmy,
        SelectIdleWorker,
        Pause,
    }

    public enum IntentKind
    {
        Button,

        /// <summary>左ボタンを押した（箱選択の始め、配置・攻撃移動の決定）。</summary>
        PointerDown,

        /// <summary>左ボタンを離した（クリックか箱選択）。</summary>
        PointerUp,

        /// <summary>右クリック（文脈の指示、モードの取り消し）。</summary>
        RightClick,

        Ui,
    }

    /// <summary>
    /// 入力の意図。起きた時刻（<see cref="Time"/>、秒）を持ち、Flow はその時刻を含む Tick に効かせる（022・056）。
    /// マウスの意図は押したときの画面の版（<see cref="Version"/>）を持ち、当てる時点で版が変わっていれば捨てる（044）。
    /// マウスから来た意図は <see cref="FromMouse"/> を持ち、フォーカスが戻った直後の 1 つを捨てる（010）。
    /// </summary>
    public readonly struct Intent
    {
        private Intent(IntentKind kind, InputButton button, Vec2i point, bool shift, UiAction action, UnitKind unit, BuildingKind building, int index, int version, bool fromMouse, double time, int selection = -1)
        {
            Selection = selection;
            Kind = kind;
            Button = button;
            Point = point;
            Shift = shift;
            Action = action;
            Unit = unit;
            Building = building;
            Index = index;
            Version = version;
            FromMouse = fromMouse;
            Time = time;
        }

        public IntentKind Kind { get; }

        public InputButton Button { get; }

        /// <summary>マウスの位置（面の座標）。</summary>
        public Vec2i Point { get; }

        /// <summary>Shift を押していたか（選択に足す・配置を続ける）。</summary>
        public bool Shift { get; }

        public UiAction Action { get; }

        public UnitKind Unit { get; }

        public BuildingKind Building { get; }

        /// <summary>メニューの項目。生産の予約の取り消しでは予約の番号（<see cref="Production.EntryId"/>）。</summary>
        public int Index { get; }

        /// <summary>押したときの選択の版（HUD の板のボタン。選んだ物が替わっていれば捨てる。−1 は照合しない）。</summary>
        public int Selection { get; }

        public int Version { get; }

        public bool FromMouse { get; }

        /// <summary>起きた時刻（秒。NaN なら当てる時点）。</summary>
        public double Time { get; }

        public static Intent Press(InputButton button, double time = double.NaN) => new(IntentKind.Button, button, default, false, default, default, default, -1, -1, false, time);

        public static Intent Down(Vec2i point, bool shift, int version, double time = double.NaN) => new(IntentKind.PointerDown, default, point, shift, default, default, default, -1, version, true, time);

        public static Intent Up(Vec2i point, bool shift, int version, double time = double.NaN) => new(IntentKind.PointerUp, default, point, shift, default, default, default, -1, version, true, time);

        public static Intent Right(Vec2i point, int version, double time = double.NaN) => new(IntentKind.RightClick, default, point, false, default, default, default, -1, version, true, time);

        /// <summary>HUD のボタンの意図（キー・撮影・テストから。マウスで押したなら <see cref="AsMouse"/> を付ける）。</summary>
        public static Intent Ui(UiAction action, int version, UnitKind unit = UnitKind.Worker, BuildingKind building = BuildingKind.Base, int index = -1, double time = double.NaN, int selection = -1) =>
            new(IntentKind.Ui, default, default, false, action, unit, building, index, version, false, time, selection);

        public Intent AsMouse() => new(Kind, Button, Point, Shift, Action, Unit, Building, Index, Version, true, Time, Selection);

        /// <summary>起きた時刻を付ける（HUD のボタンもクリックの時刻を含む Tick に当てる）。</summary>
        public Intent At(double time) => new(Kind, Button, Point, Shift, Action, Unit, Building, Index, Version, FromMouse, time, Selection);

        public override string ToString() => $"{Kind}({Button}, {Point}{(Shift ? "、Shift" : "")}, {Action}, {Unit}, {Building}, {Index}, 版 {Version}{(FromMouse ? "、マウス" : "")}, {Time})";
    }

    /// <summary>効果音の合図（数が増えたら鳴らす）。</summary>
    public sealed class AudioCues
    {
        public int Select { get; internal set; }
        public int Order { get; internal set; }
        public int Reject { get; internal set; }
        public int Attack { get; internal set; }
        public int Kill { get; internal set; }
        public int Destroyed { get; internal set; }
        public int Place { get; internal set; }
        public int Built { get; internal set; }
        public int Trained { get; internal set; }
        public int Alert { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int End { get; internal set; }
    }

    /// <summary>陣営ごとの集計（結果の画面）。</summary>
    public sealed class SideStats
    {
        public int Trained { get; internal set; }
        public int Lost { get; internal set; }
        public int Kills { get; internal set; }
        public int Gathered { get; internal set; }
        public int Built { get; internal set; }
        public int Razed { get; internal set; }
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

        /// <summary>「攻撃を受けています」を知らせる間隔（Tick）。</summary>
        public int AlertTicks { get; set; } = 160;

        /// <summary>これより短いドラッグはクリック（面の座標の単位）。</summary>
        public int DragThreshold { get; set; } = 256;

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
            Range(nameof(AlertTicks), AlertTicks, 1, 2000);
            Range(nameof(DragThreshold), DragThreshold, 1, 4096);
            return e;
        }
    }

    public enum FlowScreen
    {
        Title,
        HowTo,
        Playing,
        Paused,
        Result,
    }

    public enum Outcome
    {
        Win,
        Loss,
        Draw,
    }

    /// <summary>左クリックの意味。</summary>
    public enum PointerMode
    {
        Select,
        AttackMove,
        Place,
    }

    /// <summary>名前と、出来事・拒否の理由を人間に見せる文にする。</summary>
    public static class Messages
    {
        public static string UnitName(UnitKind k) => k switch
        {
            UnitKind.Worker => "作業員",
            UnitKind.Infantry => "歩兵",
            UnitKind.Archer => "弓兵",
            UnitKind.Siege => "攻城",
            _ => k.ToString(),
        };

        public static string BuildingName(BuildingKind k) => k switch
        {
            BuildingKind.Base => "本拠地",
            BuildingKind.Barracks => "兵舎",
            BuildingKind.Depot => "補給所",
            _ => k.ToString(),
        };

        public static string ResourceName(ResourceKind k) => k == ResourceKind.Ore ? "鉱石" : "木材";

        public static string OrderName(Unit u) => u.Order.Kind switch
        {
            OrderKind.Idle => u.Phase is JobPhase.Attacking or JobPhase.Chasing ? "迎撃" : "待機",
            OrderKind.Move => "移動",
            OrderKind.AttackMove => "攻撃移動",
            OrderKind.Attack => "攻撃",
            OrderKind.Gather => "採掘",
            OrderKind.Build => "建設",
            OrderKind.Resume => "建設",
            _ => u.Order.Kind.ToString(),
        };

        public static string PhaseName(JobPhase p) => p switch
        {
            JobPhase.Idle => "待っている",
            JobPhase.Moving => "歩いている",
            JobPhase.Chasing => "追っている",
            JobPhase.Attacking => "攻撃している",
            JobPhase.ToNode => "資源へ向かう",
            JobPhase.Mining => "掘っている",
            JobPhase.ToDrop => "納めに行く",
            JobPhase.WaitingDrop => "納め先がない",
            JobPhase.ToSite => "現場へ向かう",
            JobPhase.Constructing => "建てている",
            _ => p.ToString(),
        };

        public static string Reason(Rejection r) => r switch
        {
            Rejection.None => "",
            Rejection.GameOver => "試合は終わりました",
            Rejection.NoUnits => "ユニットを選んでいません",
            Rejection.NotWorker => "作業員にしかできません",
            Rejection.OutOfMap => "面の外です",
            Rejection.BadSite => "そこには建てられません",
            Rejection.NotEnoughResources => "資源が足りません",
            Rejection.CannotBuild => "建てられない建物です",
            Rejection.NotComplete => "建物がまだ完成していません",
            Rejection.AlreadyComplete => "もう完成しています",
            Rejection.CannotTrain => "この建物では作れません",
            Rejection.QueueFull => "予約がいっぱいです",
            Rejection.NoSuchEntry => "その予約はもうありません",
            Rejection.Occupied => "敵のいる所には建てられません",
            Rejection.BuildingLimit => "これ以上は建物を建てられません",
            Rejection.Unreachable => "そこへは行けません",
            Rejection.InvalidTarget => "その相手には指示できません",
            _ => "受け付けられません",
        };

        public static string Cost(Cost c) => c.Wood == 0 ? $"鉱 {c.Ore}" : $"鉱 {c.Ore}・木 {c.Wood}";

        /// <summary>試合の時間（Tick → 分:秒）。</summary>
        public static string Clock(int tick)
        {
            var seconds = tick / Match.TicksPerSecond;
            return $"{seconds / 60}:{seconds % 60:00}";
        }
    }
}
