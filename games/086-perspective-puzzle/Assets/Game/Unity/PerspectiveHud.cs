using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>HUD に描く値。ゲームが毎フレーム作り、HUD は値が変わったときだけ書き換える。</summary>
    internal struct HudState : IEquatable<HudState>
    {
        public PerspectiveScreen Screen;
        public bool Paused;
        public int Room;
        public int Match;
        public bool Holding;
        public HoldStatus Hold;
        public int HoldHalf;
        public long HoldDistance;
        public bool Target;
        public bool HintVisible;
        public string Feedback;

        public bool Equals(HudState other) =>
            Screen == other.Screen && Paused == other.Paused && Room == other.Room && Match == other.Match &&
            Holding == other.Holding && Hold == other.Hold && HoldHalf == other.HoldHalf &&
            HoldDistance == other.HoldDistance && Target == other.Target && HintVisible == other.HintVisible &&
            string.Equals(Feedback, other.Feedback, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is HudState other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Screen, Paused, Room, Match, Holding, HoldHalf, HoldDistance);
    }

    internal sealed class PerspectiveHud
    {
        public const string Keys =
            "WASD 移動 ／ マウス 視点 ／ 左クリック・E 掴む・離す ／ Space ジャンプ ／ H ヒント ／ R やり直し ／ Esc 停止";

        private readonly VisualElement course;
        private readonly VisualElement menu;
        private readonly Label room;
        private readonly Label lead;
        private readonly Label hint;
        private readonly Button hintButton;
        private readonly Label hold;
        private readonly VisualElement reticle;
        private readonly Label status;
        private readonly Label title;
        private readonly Label description;
        private readonly VisualElement records;
        private readonly Button button;
        private readonly Button returnToTitle;
        private HudState? shown;

        public PerspectiveHud(VisualElement root, Action activate, Action goToTitle, Action toggleHint)
        {
            course = root.Q("course");
            menu = root.Q("menu");
            room = root.Q<Label>("room");
            lead = root.Q<Label>("lead");
            hint = root.Q<Label>("hint");
            hintButton = root.Q<Button>("hint-button");
            hintButton.clicked += toggleHint;
            hold = root.Q<Label>("hold");
            reticle = root.Q("reticle");
            status = root.Q<Label>("status");
            root.Q<Label>("keys").text = Keys;
            title = root.Q<Label>("title");
            description = root.Q<Label>("description");
            records = root.Q("records");
            button = root.Q<Button>("continue");
            button.clicked += activate;
            returnToTitle = root.Q<Button>("return-to-title");
            returnToTitle.clicked += goToTitle;
        }

        internal Label Title => title;

        internal Label Status => status;

        internal Label Hold => hold;

        internal Button Continue => button;

        internal Button ReturnButton => returnToTitle;

        internal VisualElement Records => records;

        internal VisualElement Course => course;

        internal VisualElement Menu => menu;

        internal VisualElement Reticle => reticle;

        internal Label Hint => hint;

        internal Label Lead => lead;

        internal Button HintButton => hintButton;

        internal Label Description => description;

        public void Show(HudState state, IReadOnlyList<RoomDefinition> rooms, IReadOnlyList<RoomRecord> results)
        {
            if (shown.HasValue && shown.Value.Equals(state))
            {
                return;
            }

            shown = state;
            var playing = state.Screen == PerspectiveScreen.Playing && !state.Paused;
            course.style.display = playing ? DisplayStyle.Flex : DisplayStyle.None;
            menu.style.display = playing ? DisplayStyle.None : DisplayStyle.Flex;
            var definition = rooms[state.Room];
            if (playing)
            {
                room.text = $"{state.Room + 1:00} / {rooms.Count:00}  {definition.Title}";
                lead.text = definition.Lead;
                hint.text = "ヒント：" + definition.Hint;
                hint.style.display = state.HintVisible ? DisplayStyle.Flex : DisplayStyle.None;
                hold.text = HoldText(state);
                reticle.EnableInClassList("target", state.Target && !state.Holding);
                reticle.EnableInClassList("blocked", state.Holding && state.Hold != HoldStatus.Ok);
                status.text = state.Feedback.Length != 0 ? state.Feedback : Guide(state);
                status.style.display = status.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                return;
            }

            records.Clear();
            records.style.display = DisplayStyle.None;
            var waiting = state.Screen is PerspectiveScreen.RoomIntro or PerspectiveScreen.RoomClear && !state.Paused;
            button.style.display = waiting ? DisplayStyle.None : DisplayStyle.Flex;
            returnToTitle.style.display = state.Paused || state.Screen == PerspectiveScreen.Result
                ? DisplayStyle.Flex
                : DisplayStyle.None;
            var hintable = state.Paused || state.Screen == PerspectiveScreen.RoomFailed;
            hintButton.style.display = hintable ? DisplayStyle.Flex : DisplayStyle.None;
            hintButton.text = state.HintVisible ? "ヒントを閉じる  [H]" : "ヒント  [H]";
            var hintLine = state.HintVisible ? "\n\nヒント：" + definition.Hint : "";
            if (state.Paused)
            {
                title.text = "一時停止";
                description.text = $"{state.Room + 1:00}  {definition.Title}\n{definition.Lead}{hintLine}";
                button.text = "再開  [Enter]";
                return;
            }

            switch (state.Screen)
            {
                case PerspectiveScreen.Title:
                    title.text = "SCALE ATELIER";
                    description.text =
                        "見えている大きさのまま、箱は奥へ伸びる。\n近くを見て離せば小さく、遠くの壁を見て離せば大きくなる。\n5 つの区画の出口へ。\n\n" +
                        Keys;
                    button.text = "開始  [Enter]";
                    break;
                case PerspectiveScreen.RoomIntro:
                    title.text = $"{state.Room + 1:00} / {rooms.Count:00}  {definition.Title}";
                    description.text = definition.Lead;
                    break;
                case PerspectiveScreen.RoomClear:
                    title.text = $"区画 {state.Room + 1:00} 通過";
                    description.text = $"{state.Room + 1} / {rooms.Count}";
                    break;
                case PerspectiveScreen.RoomFailed:
                    title.text = "落ちました";
                    description.text = "区画を初めからやり直します。" + hintLine;
                    button.text = "やり直す  [Enter]";
                    break;
                case PerspectiveScreen.Result:
                    title.text = "全区画を通過";
                    description.text = $"合計 {Seconds(Total(results))}";
                    button.text = "再挑戦  [Enter]";
                    ShowRecords(rooms, results);
                    break;
            }
        }

        internal static string HoldText(HudState state)
        {
            if (!state.Holding)
            {
                return "手ぶら";
            }

            var edge = 2.0 * state.HoldHalf / Vec3i.Meter;
            var distance = (double)state.HoldDistance / Vec3i.Meter;
            var place = state.Hold == HoldStatus.Ok ? "" : " ／ 置けない";
            return string.Format(CultureInfo.InvariantCulture, "辺 {0:F2} m ／ 距離 {1:F1} m{2}", edge, distance, place);
        }

        internal static string Refusal(ActionRefusal refusal) => refusal switch
        {
            ActionRefusal.NothingInReach => "届く所に箱がありません",
            ActionRefusal.NotABox => "箱を照準に重ねてください",
            ActionRefusal.StandingOnIt => "乗っている箱は掴めません",
            ActionRefusal.TooClose => "近すぎて掴めません。少し下がってください",
            ActionRefusal.Blocked => "ここには置けません（手前でぶつかります）",
            ActionRefusal.OutOfRange => "この向きでは大きさの限界を超えます",
            _ => "",
        };

        private static string Guide(HudState state)
        {
            if (!state.Holding)
            {
                return state.Target ? "掴める箱です" : "";
            }

            return state.Hold switch
            {
                HoldStatus.Blocked => "近すぎて置けません。離れるか向きを変えてください",
                HoldStatus.OutOfRange => "大きさの限界を超えます。向きを変えてください",
                _ => "",
            };
        }

        private void ShowRecords(IReadOnlyList<RoomDefinition> rooms, IReadOnlyList<RoomRecord> results)
        {
            records.style.display = DisplayStyle.Flex;
            records.Add(Row(true, "区画", "時間", "やり直し", "掴んだ回数", "ヒント"));
            for (var i = 0; i < results.Count; i++)
            {
                var record = results[i];
                records.Add(Row(false, $"{i + 1:00}  {rooms[i].Title}", Seconds(record.Ticks),
                    record.Resets.ToString(CultureInfo.InvariantCulture),
                    record.Grabs.ToString(CultureInfo.InvariantCulture), record.HintUsed ? "見た" : "－"));
            }
        }

        private static VisualElement Row(bool head, string name, string time, string resets, string grabs, string hinted)
        {
            var row = new VisualElement();
            row.AddToClassList("record-row");
            row.EnableInClassList("head", head);
            row.Add(Cell(name, "name"));
            row.Add(Cell(time, null));
            row.Add(Cell(resets, null));
            row.Add(Cell(grabs, null));
            row.Add(Cell(hinted, null));
            return row;
        }

        private static Label Cell(string text, string extra)
        {
            var label = new Label(text);
            label.AddToClassList("record-cell");
            if (extra != null)
            {
                label.AddToClassList(extra);
            }

            return label;
        }

        private static long Total(IReadOnlyList<RoomRecord> results)
        {
            long total = 0;
            foreach (var record in results)
            {
                total += record.Ticks;
            }

            return total;
        }

        internal static string Seconds(long ticks) =>
            string.Format(CultureInfo.InvariantCulture, "{0:F1} 秒", ticks / (double)InputTimeline<int>.TickRate);
    }
}
