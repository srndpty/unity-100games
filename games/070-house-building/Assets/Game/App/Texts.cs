using System;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文（拒否の理由・道具・要件）。</summary>
    public static class Texts
    {
        public static string Refusal(Refusal reason) => reason switch
        {
            Game.Core.Refusal.None => "",
            Game.Core.Refusal.Finished => "申告が済んだ家は編集できません",
            Game.Core.Refusal.Unknown => "その物は置けません",
            Game.Core.Refusal.OutOfLot => "敷地の外です",
            Game.Core.Refusal.NotStraight => "壁は横か縦にまっすぐ引きます",
            Game.Core.Refusal.NoSuchPiece => "その家具はもうありません",
            Game.Core.Refusal.NoWall => "扉と窓は壁のある辺にだけ置けます",
            Game.Core.Refusal.HasOpening => "扉か窓のある壁です（先に外します）",
            Game.Core.Refusal.Nothing => "何も変わりません",
            Game.Core.Refusal.Overlap => "他の家具と重なります",
            Game.Core.Refusal.NoFloor => "床のない所です",
            Game.Core.Refusal.SplitByWall => "家具を壁が割ります",
            Game.Core.Refusal.FrontBlocked => "家具の正面がふさがります",
            Game.Core.Refusal.NeedsWallBehind => "壁付けの家具の背面に壁が要ります",
            Game.Core.Refusal.DoorNeedsFloor => "扉の両側とも床がありません",
            Game.Core.Refusal.BlocksDoor => "扉の前をふさぎます",
            Game.Core.Refusal.OverBudget => "予算が足りません",
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        };

        public static string Tool(BuildTool tool) => tool switch
        {
            BuildTool.Floor => "床",
            BuildTool.Wall => "壁",
            BuildTool.Door => "扉",
            BuildTool.Window => "窓",
            BuildTool.Furniture => "家具",
            BuildTool.Remove => "撤去",
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };

        public static string Floor(FloorKind kind) => kind switch
        {
            FloorKind.Wood => "板張り",
            FloorKind.Tile => "タイル",
            FloorKind.Tatami => "畳",
            _ => "床なし",
        };

        public static string Room(RoomKind kind) => kind switch
        {
            RoomKind.Bedroom => "寝室",
            RoomKind.Kitchen => "台所",
            RoomKind.Bathroom => "浴室",
            RoomKind.Living => "居間",
            _ => "部屋",
        };

        /// <summary>部屋の種類の並び（兼ねる部屋は「台所・居間」）。種類がなければ「部屋」。</summary>
        public static string Rooms(RoomKind kinds)
        {
            if (kinds == RoomKind.None) { return "部屋"; }
            var s = "";
            foreach (var k in new[] { RoomKind.Bedroom, RoomKind.Kitchen, RoomKind.Bathroom, RoomKind.Living })
            {
                if ((kinds & k) == 0) { continue; }
                s += (s.Length > 0 ? "・" : "") + Room(k);
            }

            return s;
        }

        public static string Requirement(Requirement r) => r.Kind switch
        {
            RequirementKind.Rooms => $"{Room(r.Room)}が {r.Count} つ以上",
            RequirementKind.Sleeps => $"{r.Count} 人が眠れる",
            RequirementKind.Connected => "全ての部屋に玄関から行ける",
            RequirementKind.Enclosed => "壁で囲まれていない床がない",
            RequirementKind.BedroomWindows => "寝室に窓がある",
            RequirementKind.SeparateBath => "浴室は他の部屋を兼ねない",
            _ => throw new ArgumentOutOfRangeException(nameof(r)),
        };

        /// <summary>要件の今の値（「1 / 2」「足りない部屋 1」など）。</summary>
        public static string Actual(RequirementResult r) => r.Requirement.Kind switch
        {
            RequirementKind.Rooms or RequirementKind.Sleeps => $"{r.Actual} / {r.Requirement.Count}",
            _ => r.Passed ? "OK" : $"{r.Actual} か所",
        };

        public static string Yen(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture) + " 円";

        /// <summary>受け付けた命令の案内。</summary>
        public static string Done(Command c, long cost, HouseRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var money = cost >= 0 ? $"−{Yen(cost)}" : $"＋{Yen(-cost)}";
            var what = c.Kind switch
            {
                CommandKind.PaintFloor => $"{Floor(c.Floor)}の床を張りました",
                CommandKind.ClearFloor => "床をはがしました",
                CommandKind.BuildWalls => "壁を建てました",
                CommandKind.RemoveWalls => "壁を壊しました",
                CommandKind.PlaceDoor => "扉を付けました",
                CommandKind.PlaceWindow => "窓を付けました",
                CommandKind.RemoveOpening => "扉・窓を外しました",
                CommandKind.PlaceFurniture => $"{rules.Furniture[c.Furniture].Name}を置きました",
                CommandKind.MoveFurniture => "家具を動かしました",
                CommandKind.RemoveFurniture => "家具を撤去しました",
                _ => throw new ArgumentOutOfRangeException(nameof(c)),
            };
            return cost == 0 ? what : $"{what}（{money}）";
        }
    }
}
