using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>キーの操作（物理キーは Unity 側で割り当てる）。</summary>
    public enum InputButton
    {
        Up,
        Down,
        Confirm,
        Cancel,
        NextUnit,
        EndTurn,
        Found,
    }

    /// <summary>HUD のボタンの操作。</summary>
    public enum UiAction
    {
        EndTurn,
        NextUnit,
        Found,
        Produce,
        Research,
        Menu,
    }

    public enum IntentKind
    {
        Button,
        Click,
        Ui,
    }

    /// <summary>
    /// 入力の意図。クリックと HUD のボタンは、押したときの画面の版（<see cref="BattleVersion"/>）を持ち、
    /// 当てる時点で版が変わっていれば捨てる（044 の押した画面の照合）。
    /// マウスから来た意図（盤のクリックと、マウスで押した HUD のボタン）は <see cref="FromMouse"/> を持ち、フォーカスが戻った直後の 1 つを捨てる。
    /// </summary>
    public readonly struct Intent
    {
        private Intent(IntentKind kind, InputButton button, int tile, bool right, UiAction action, Item item, Tech tech, int index, int version, bool fromMouse)
        {
            FromMouse = fromMouse;
            Kind = kind;
            Button = button;
            Tile = tile;
            Right = right;
            Action = action;
            Item = item;
            Tech = tech;
            Index = index;
            BattleVersion = version;
        }

        public IntentKind Kind { get; }

        public InputButton Button { get; }

        /// <summary>クリックしたマス（盤の外は −1）。</summary>
        public int Tile { get; }

        /// <summary>右クリック（選択を外す）。</summary>
        public bool Right { get; }

        public UiAction Action { get; }

        public Item Item { get; }

        public Tech Tech { get; }

        /// <summary>メニューの項目。</summary>
        public int Index { get; }

        /// <summary>押したときの画面の版。</summary>
        public int BattleVersion { get; }

        /// <summary>マウスの押下から来た意図か（盤のクリックは常に true）。</summary>
        public bool FromMouse { get; }

        public static Intent Press(InputButton button) => new(IntentKind.Button, button, -1, false, default, Item.None, Tech.None, -1, -1, false);

        public static Intent Click(int tile, int version, bool right = false) => new(IntentKind.Click, default, tile, right, default, Item.None, Tech.None, -1, version, true);

        /// <summary>HUD のボタンの意図（キーの操作・撮影・テストから。マウスで押したなら <see cref="AsMouse"/> を付ける）。</summary>
        public static Intent Ui(UiAction action, int version, Item item = Item.None, Tech tech = Tech.None, int index = -1) => new(IntentKind.Ui, default, -1, false, action, item, tech, index, version, false);

        /// <summary>マウスの押下から来た意図にする。</summary>
        public Intent AsMouse() => new(Kind, Button, Tile, Right, Action, Item, Tech, Index, BattleVersion, true);

        public override string ToString() => $"{Kind}({Button}, マス {Tile}, {Action}, {Item}, {Tech}, {Index}, 版 {BattleVersion}{(FromMouse ? "、マウス" : "")})";
    }

    /// <summary>効果音の合図（数が増えたら鳴らす）。</summary>
    public sealed class AudioCues
    {
        public int Move { get; internal set; }
        public int Attack { get; internal set; }
        public int Kill { get; internal set; }
        public int Found { get; internal set; }
        public int Built { get; internal set; }
        public int Tech { get; internal set; }
        public int Capture { get; internal set; }
        public int TurnStart { get; internal set; }
        public int Reject { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int End { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = 60;

        /// <summary>1 フレームで進める Tick の上限。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>AI の命令の間隔（Tick）。0 なら AI の手番を 1 Tick で終える（テスト）。</summary>
        public int AiStepTicks { get; set; } = 12;

        /// <summary>決着から結果の画面までの Tick。</summary>
        public int FinishTicks { get; set; } = 90;

        /// <summary>出来事の欄に残す行の数。</summary>
        public int LogLines { get; set; } = 6;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MaxTicksPerFrame), MaxTicksPerFrame, 1, 60);
            Range(nameof(AiStepTicks), AiStepTicks, 0, 120);
            Range(nameof(FinishTicks), FinishTicks, 1, 600);
            Range(nameof(LogLines), LogLines, 1, 20);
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

    /// <summary>出来事と拒否の理由を、人間に見せる文にする。</summary>
    public static class Messages
    {
        /// <summary>拒否の理由の文。都市の間の距離は <paramref name="rules"/> の値で出す（無ければ数を出さない）。</summary>
        public static string Reason(Rejection r, GameRules? rules = null) => r switch
        {
            Rejection.None => "",
            Rejection.GameOver => "試合は終わりました",
            Rejection.NotYourTurn => "相手の手番です",
            Rejection.NoSuchUnit => "部隊がいません",
            Rejection.NoSuchCity => "都市がありません",
            Rejection.NotYours => "自分の物ではありません",
            Rejection.NoMovesLeft => "移動力がありません",
            Rejection.Unreachable => "そこへは行けません",
            Rejection.InvalidTarget => "攻撃できる相手がいません",
            Rejection.NotVisible => "見えていない相手は攻撃できません",
            Rejection.OutOfRange => "届きません",
            Rejection.AlreadyAttacked => "この手番はもう攻撃しました",
            Rejection.CannotAttack => "この部隊は戦えません",
            Rejection.NotSettler => "都市を建てられるのは開拓者だけです",
            Rejection.BadCitySite => "ここには都市を建てられません（平地・草原・丘だけ）",
            Rejection.TooCloseToCity => rules == null ? "ほかの都市に近すぎます" : $"ほかの都市に近すぎます（{rules.CityMinDistance} マス以上離す）",
            Rejection.TechNotKnown => "その技術をまだ研究していません",
            Rejection.PrerequisiteMissing => "前提の技術をまだ研究していません",
            Rejection.AlreadyKnown => "研究済みです",
            Rejection.AlreadyBuilt => "もう建っています",
            Rejection.InvalidValue => "選べません",
            _ => r.ToString(),
        };

        /// <summary>文明の名前（観戦の文と結果）。</summary>
        public static string CivName(int civ) => civ == 0 ? "赤の国" : "青の国";

        /// <summary>観戦の出来事の文：両方の文明の大きな出来事だけを、文明の名前で出す（霧は無い）。</summary>
        public static string? DescribeSpectating(GameEvent e, Match match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var who = CivName(e.Civ);
            string CityName(int id) => match.FindCity(id)?.Name ?? "都市";
            return e.Kind switch
            {
                GameEventKind.TurnStarted => $"ターン {e.Amount}：{who}の番",
                GameEventKind.TechDiscovered => $"{who}が{Catalog.Of(e.Tech).Name}を研究",
                GameEventKind.CityFounded => $"{who}が{CityName(e.City)}を建てた",
                GameEventKind.Attacked => $"{who}の攻撃：{e.Amount} を与え {e.Other} を受けた",
                GameEventKind.UnitKilled => $"{who}の{Catalog.Of(e.Item).Name}が倒れた",
                GameEventKind.CityCaptured => $"{who}が{CityName(e.City)}を占領",
                GameEventKind.Eliminated => $"{who}は滅びた",
                _ => null,
            };
        }

        /// <summary>出来事の文（人間に見せない物は null）。<paramref name="me"/> は人間の文明。</summary>
        public static string? Describe(GameEvent e, Match match, int me)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var who = e.Civ == me ? "あなた" : "相手";
            string CityName(int id) => match.FindCity(id)?.Name ?? "都市";
            return e.Kind switch
            {
                GameEventKind.TurnStarted when e.Civ == me => $"ターン {e.Amount}：あなたの番です",
                GameEventKind.TechDiscovered when e.Civ == me => $"{Catalog.Of(e.Tech).Name}を研究しました",
                GameEventKind.Built when e.Civ == me => $"{CityName(e.City)}で{Catalog.Of(e.Item).Name}ができました",
                GameEventKind.ProductionWaiting when e.Civ == me => $"{CityName(e.City)}の{Catalog.Of(e.Item).Name}は待っています（{(e.Item == Item.Settler ? "人口 2 以上が要る" : "置く所が無い")}）",
                GameEventKind.CityGrew when e.Civ == me => $"{CityName(e.City)}の人口が {e.Amount} になりました",
                GameEventKind.CityShrank when e.Civ == me => $"{CityName(e.City)}は食料が足りず人口 {e.Amount} に",
                GameEventKind.CityFounded when e.Civ == me => $"{CityName(e.City)}を建てました",
                GameEventKind.RuinFound when e.Civ == me => $"遺跡を調べて研究 +{e.Amount}",
                GameEventKind.Attacked when e.Civ == me || match.IsVisible(me, e.Tile) => $"{who}の攻撃：{e.Amount} を与え {e.Other} を受けた",
                GameEventKind.UnitKilled when e.Civ == me || match.IsVisible(me, e.Tile) => $"{(e.Civ == me ? "あなた" : "相手")}の{Catalog.Of(e.Item).Name}が倒れました",
                GameEventKind.CityCaptured => $"{who}が{CityName(e.City)}を占領しました",
                GameEventKind.Eliminated => e.Civ == me ? "あなたの文明は滅びました" : "相手の文明は滅びました",
                GameEventKind.Rejected when e.Civ == me => Reason(e.Rejection, match.Rules),
                GameEventKind.MoveStopped when e.Civ == me => "敵に気づいて、移動を途中で止めました",
                _ => null,
            };
        }
    }
}
