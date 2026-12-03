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

        /// <summary>受け付けた命令の案内（「壁を建てました（−80 円）」）。</summary>
        public static string Done(Command c, long cost, HouseRules rules)
        {
            var money = cost >= 0 ? $"−{Yen(cost)}" : $"＋{Yen(-cost)}";
            var what = Phrase(c, rules, true);
            return cost == 0 ? what : $"{what}（{money}）";
        }

        /// <summary>離したら送る命令の見積もり（「壁を建てる（80 円かかる）」）。</summary>
        public static string Will(Command c, long cost, HouseRules rules)
        {
            var what = Phrase(c, rules, false);
            var money = cost > 0 ? $"{Yen(cost)}かかる" : $"{Yen(-cost)}戻る";
            return cost == 0 ? what : $"{what}（{money}）";
        }

        private static string Phrase(Command c, HouseRules rules, bool done)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            return c.Kind switch
            {
                CommandKind.PaintFloor => $"{Floor(c.Floor)}の床を" + (done ? "張りました" : "張る"),
                CommandKind.ClearFloor => done ? "床をはがしました" : "床をはがす",
                CommandKind.BuildWalls => done ? "壁を建てました" : "壁を建てる",
                CommandKind.RemoveWalls => done ? "壁を壊しました" : "壁を壊す",
                CommandKind.PlaceDoor => done ? "扉を付けました" : "扉を付ける",
                CommandKind.PlaceWindow => done ? "窓を付けました" : "窓を付ける",
                CommandKind.RemoveOpening => done ? "扉・窓を外しました" : "扉・窓を外す",
                CommandKind.PlaceFurniture => $"{rules.Furniture[c.Furniture].Name}を" + (done ? "置きました" : "置く"),
                CommandKind.MoveFurniture => done ? "家具を動かしました" : "家具を動かす",
                CommandKind.RemoveFurniture => done ? "家具を撤去しました" : "家具を撤去する",
                _ => throw new ArgumentOutOfRangeException(nameof(c)),
            };
        }
    }
}
