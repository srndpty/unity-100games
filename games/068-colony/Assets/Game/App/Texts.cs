using Game.Core;

namespace Game.App
{
    /// <summary>名前と案内の文。行動理由の文は Core の記録（理由の種類と値）から作る（Core は文を持たない）。</summary>
    public static class Texts
    {
        public static string StructureName(StructureKind kind) => kind switch
        {
            StructureKind.Bed => "ベッド",
            StructureKind.Stove => "調理台",
            StructureKind.Shelf => "食料棚",
            StructureKind.Stockpile => "資材置き場",
            StructureKind.Field => "畑",
            StructureKind.Wall => "壁",
            StructureKind.Door => "扉",
            StructureKind.Torch => "たいまつ",
            StructureKind.Table => "テーブル",
            StructureKind.Floor => "床",
            _ => "",
        };

        public static string ToolName(ToolKind tool) => tool == ToolKind.Chop ? "伐採" : StructureName((StructureKind)tool);

        public static string JobName(JobKind job) => job switch
        {
            JobKind.Build => "建設",
            JobKind.Haul => "運搬",
            JobKind.Chop => "伐採",
            JobKind.Grow => "栽培",
            _ => "調理",
        };

        public static string ItemName(ItemKind item) => item switch
        {
            ItemKind.Wood => "木材",
            ItemKind.Crop => "作物",
            ItemKind.Meal => "食事",
            _ => "",
        };

        public static string ActionName(ActionKind action) => action switch
        {
            ActionKind.Eat => "食べる",
            ActionKind.Sleep => "寝る",
            ActionKind.Build => "建設",
            ActionKind.Haul => "運搬",
            ActionKind.Chop => "伐採",
            ActionKind.Grow => "栽培",
            ActionKind.Cook => "調理",
            _ => "待つ",
        };

        public static string RejectText(Reject reason) => reason switch
        {
            Reject.Finished => "試合は終わっています",
            Reject.OutOfMap => "地図の外です",
            Reject.Blocked => "岩・水・木の上には置けません",
            Reject.NotSoil => "畑は肥沃な土（濃い茶色）の上に作ります",
            Reject.Occupied => "別の設備・設計図があります（右ドラッグで取り消し）",
            Reject.PileThere => "物の山の上には設備を置けません（運び出してから）",
            Reject.NoChange => "範囲に対象がありません",
            _ => "その操作はできません",
        };

        /// <summary>行動の名詞（「〜を終えた」「〜を中断」に使う）。</summary>
        public static string ActionNoun(ActionKind action) => action switch
        {
            ActionKind.Eat => "食事",
            ActionKind.Sleep => "睡眠",
            ActionKind.Idle => "待機",
            _ => ActionName(action),
        };

        /// <summary>行動を選んだ理由の文（例「飢餓（空腹 80）のため食べに行く」）。</summary>
        public static string StartText(LogEntry e) => e.Reason switch
        {
            ReasonKind.Starving => $"飢餓（空腹 {Percent(e.Hunger)}）のため{(e.Action == ActionKind.Eat ? "食べに行く" : ActionName(e.Action))}",
            ReasonKind.Hungry => $"空腹（{Percent(e.Hunger)}）なので食べる",
            ReasonKind.Tired => $"疲れた（休息 {Percent(e.Rest)}）ので寝る",
            ReasonKind.Exhausted => "休息が尽きてその場で眠る",
            ReasonKind.Priority => $"優先度に従って{ActionName(e.Action)}",
            ReasonKind.NothingToDo => "やることがないので待つ",
            _ => ActionName(e.Action),
        };

        /// <summary>行動を終えた理由の文（例「飢餓のため建設を中断」）。</summary>
        public static string EndText(LogEntry e) => e.Reason switch
        {
            ReasonKind.Completed => $"{ActionNoun(e.Action)}を終えた",
            ReasonKind.CancelledByPlayer => $"取り消されたので{ActionNoun(e.Action)}をやめた",
            ReasonKind.TargetGone => $"対象がなくなったので{ActionNoun(e.Action)}をやめた",
            ReasonKind.NoPath => $"たどり着けないので{ActionNoun(e.Action)}をやめた",
            ReasonKind.StarvingInterrupt => $"飢餓（空腹 {Percent(e.Hunger)}）のため{ActionNoun(e.Action)}を中断",
            ReasonKind.ExhaustedInterrupt => $"休息が尽きたので{ActionNoun(e.Action)}を中断",
            ReasonKind.Collapsed => "倒れた",
            ReasonKind.Displaced => $"壁に押し出されたので{ActionNoun(e.Action)}をやめた",
            ReasonKind.WouldTrap => "閉じ込めてしまうので壁の完成を見合わせた",
            _ => ActionName(e.Action),
        };

        public static string EntryText(LogEntry e) => e.IsEnd ? EndText(e) : StartText(e);

        /// <summary>欲求の値を 0〜100 の整数に。</summary>
        public static int Percent(int need) => need / 100;
    }
}
