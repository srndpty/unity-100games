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
            Game.Core.Refusal.NeedsWallBehind => "この家具は背面（矢印の反対側）を壁に付けます。R で回せます",
            Game.Core.Refusal.NeedsWallSide => "この家具はどれかの辺を壁に付けます（向きは問いません）",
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

        /// <summary>
        /// 要件の詳しい条件と、満たしていなければ今の家で何が足りないか（要件の行にマウスを重ねる・クリックで出す）。
        /// 部屋の種類の要件は、まだその種類でない部屋のうち必要な家具がいちばん揃っている部屋を挙げ、足りない家具と囲まれているかを言う。
        /// </summary>
        public static string Help(Builder b, RequirementResult r)
        {
            if (b == null) { throw new ArgumentNullException(nameof(b)); }
            var q = r.Requirement;
            var map = b.Rooms;
            string rule;
            string status;
            switch (q.Kind)
            {
                case RequirementKind.Rooms:
                    rule = RoomRule(q.Room);
                    status = MissingForRoom(map, q.Room, q.Count - r.Actual);
                    break;
                case RequirementKind.Sleeps:
                    rule = "寝室のベッドで寝られる人数（シングル 1 人・ダブル 2 人。壁で囲まれていない部屋のベッドは数えない）";
                    status = $"あと {q.Count - r.Actual} 人分のベッドが要ります";
                    break;
                case RequirementKind.Connected:
                    rule = "片側が床なし・敷地の外の扉が玄関。壁で囲まれた全ての部屋に、玄関から扉を通って行ける";
                    status = map.EntranceCount == 0 ? "玄関がありません（外周の壁に扉を付けます）"
                        : r.Actual == 0 ? "壁で囲まれた部屋がまだありません"
                        : $"玄関から行けない部屋が {r.Actual} つあります（青い床。間の壁に扉を付けます）";
                    break;
                case RequirementKind.Enclosed:
                    rule = "床は全て壁で囲む（扉と窓も壁に数える）";
                    status = $"囲まれていない床のまとまりが {r.Actual} つあります（赤い床。壁の切れ目を探します）";
                    break;
                case RequirementKind.BedroomWindows:
                    rule = "寝室ごとに窓を 1 つ以上付ける";
                    status = $"窓のない寝室が {r.Actual} つあります";
                    break;
                case RequirementKind.SeparateBath:
                    rule = "浴室の部屋に、ベッドや台所・居間の家具を揃えない";
                    status = $"他の部屋を兼ねている浴室が {r.Actual} つあります";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(r));
            }

            return $"{Requirement(q)}：{rule}。→ {(r.Passed ? "満たしています" : status)}";
        }

        /// <summary>部屋の種類の決まり（RoomMap の判定と同じ組み合わせ）。</summary>
        public static string RoomRule(RoomKind kind) => kind switch
        {
            RoomKind.Bedroom => "寝室＝ベッドを、壁で囲まれた部屋に置く",
            RoomKind.Kitchen => "台所＝コンロ・流し台・冷蔵庫を、壁で囲まれた 1 つの部屋に揃える",
            RoomKind.Bathroom => "浴室＝トイレと、浴槽か洗面台を、壁で囲まれた 1 つの部屋に揃える",
            RoomKind.Living => "居間＝ソファとテレビ台を、壁で囲まれた 1 つの部屋に揃える",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>種類ごとに要る家具の役割。内側の配列はどれか 1 つでよい（浴槽か洗面台）。</summary>
        private static FurnitureTag[][] Parts(RoomKind kind) => kind switch
        {
            RoomKind.Bedroom => _bedroomParts,
            RoomKind.Kitchen => _kitchenParts,
            RoomKind.Bathroom => _bathroomParts,
            RoomKind.Living => _livingParts,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        private static readonly FurnitureTag[][] _bedroomParts = { new[] { FurnitureTag.Bed } };
        private static readonly FurnitureTag[][] _kitchenParts = { new[] { FurnitureTag.Stove }, new[] { FurnitureTag.Sink }, new[] { FurnitureTag.Fridge } };
        private static readonly FurnitureTag[][] _bathroomParts = { new[] { FurnitureTag.Toilet }, new[] { FurnitureTag.Bath, FurnitureTag.Washbasin } };
        private static readonly FurnitureTag[][] _livingParts = { new[] { FurnitureTag.Sofa }, new[] { FurnitureTag.Television } };

        private static string Part(FurnitureTag[] part) => part.Length > 1 ? "浴槽か洗面台" : part[0] switch
        {
            FurnitureTag.Bed => "ベッド",
            FurnitureTag.Stove => "コンロ",
            FurnitureTag.Sink => "流し台",
            FurnitureTag.Fridge => "冷蔵庫",
            FurnitureTag.Toilet => "トイレ",
            FurnitureTag.Sofa => "ソファ",
            FurnitureTag.Television => "テレビ台",
            _ => throw new ArgumentOutOfRangeException(nameof(part)),
        };

        private static string MissingForRoom(RoomMap map, RoomKind kind, int need)
        {
            var parts = Parts(kind);
            Room? best = null;
            var bestScore = 0;
            foreach (var room in map.Rooms)
            {
                if ((room.Kinds & kind) != 0) { continue; }
                var score = 0;
                foreach (var part in parts)
                {
                    if (Array.Exists(part, room.Has)) { score++; }
                }

                // 同点なら壁で囲まれた部屋を挙げる
                if (score > bestScore || (score == bestScore && score > 0 && best != null && !best.Closed && room.Closed))
                {
                    best = room;
                    bestScore = score;
                }
            }

            var head = $"あと {need} つ。";
            if (best == null)
            {
                var all = "";
                foreach (var part in parts) { all += (all.Length > 0 ? "・" : "") + Part(part); }
                return head + $"まだどの部屋にも{all}を置いていません";
            }

            var missing = "";
            foreach (var part in parts)
            {
                if (!Array.Exists(part, best.Has)) { missing += (missing.Length > 0 ? "・" : "") + Part(part); }
            }

            if (missing.Length == 0) { return head + "家具は揃っていますが、その部屋が壁で囲まれていません（赤い床）"; }
            return head + $"いちばん揃っている部屋に足りないもの：{missing}" + (best.Closed ? "" : "（その部屋は壁で囲まれていません）");
        }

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
