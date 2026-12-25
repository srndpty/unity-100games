using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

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
            Game.Core.Refusal.NoMoreIds => "家具の番号を使い切りました（これ以上置けません）",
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
            RequirementKind.Connected => "全ての部屋が玄関から扉でつながる",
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
                    rule = "片側が床なし・敷地の外の扉が玄関。壁で囲まれた全ての部屋が、玄関から扉でつながる（部屋どうしのつながりで見て、家具でふさいだ通路は数えない）";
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

        /// <summary>部屋の種類の決まり（Core の <see cref="RoomDefinition"/> の表から作る。判定と食い違わない）。</summary>
        public static string RoomRule(RoomKind kind)
        {
            var parts = RoomDefinition.PartsOf(kind);
            return $"{Room(kind)}＝{PartList(parts)}を、壁で囲まれた 1 つの部屋に{(parts.Count == 1 ? "置く" : "揃える")}";
        }

        /// <summary>役割の名前（候補が複数なら「浴槽か洗面台」）。</summary>
        public static string Part(IReadOnlyList<FurnitureTag> part)
        {
            if (part == null) { throw new ArgumentNullException(nameof(part)); }
            var s = "";
            foreach (var t in part) { s += (s.Length > 0 ? "か" : "") + Tag(t); }
            return s;
        }

        public static string Tag(FurnitureTag tag) => tag switch
        {
            FurnitureTag.Bed => "ベッド",
            FurnitureTag.Stove => "コンロ",
            FurnitureTag.Sink => "流し台",
            FurnitureTag.Fridge => "冷蔵庫",
            FurnitureTag.Toilet => "トイレ",
            FurnitureTag.Bath => "浴槽",
            FurnitureTag.Washbasin => "洗面台",
            FurnitureTag.Sofa => "ソファ",
            FurnitureTag.Television => "テレビ台",
            _ => throw new ArgumentOutOfRangeException(nameof(tag)),
        };

        private static string PartList(IEnumerable<IReadOnlyList<FurnitureTag>> parts)
        {
            var s = "";
            foreach (var part in parts) { s += (s.Length > 0 ? "・" : "") + Part(part); }
            return s;
        }

        private static string MissingForRoom(RoomMap map, RoomKind kind, int need)
        {
            var parts = RoomDefinition.PartsOf(kind);
            Room? best = null;
            var bestScore = 0;
            foreach (var room in map.Rooms)
            {
                if ((room.Kinds & kind) != 0) { continue; }
                var score = 0;
                foreach (var part in parts)
                {
                    if (RoomDefinition.Present(part, room.Has)) { score++; }
                }

                // 同点なら壁で囲まれた部屋を挙げる
                if (score > bestScore || (score == bestScore && score > 0 && best != null && !best.Closed && room.Closed))
                {
                    best = room;
                    bestScore = score;
                }
            }

            var head = $"あと {need} つ。";
            if (best == null) { return head + $"まだどの部屋にも{PartList(parts)}を置いていません"; }
            var missing = new List<IReadOnlyList<FurnitureTag>>();
            foreach (var part in parts)
            {
                if (!RoomDefinition.Present(part, best.Has)) { missing.Add(part); }
            }

            if (missing.Count == 0) { return head + "家具は揃っていますが、その部屋が壁で囲まれていません（赤い床）"; }
            return head + $"いちばん揃っている部屋に足りないもの：{PartList(missing)}" + (best.Closed ? "" : "（その部屋は壁で囲まれていません）");
        }

        // ---- セーブ ----

        /// <summary>家の見分け（「ひとり暮らし・使った額 160 円・家具 3」）。</summary>
        public static string House(Builder b)
        {
            if (b == null) { throw new ArgumentNullException(nameof(b)); }
            return $"{b.Brief.Name}・使った額 {Yen(b.Spent)}・家具 {b.House.Pieces.Count}";
        }

        /// <summary>失敗の理由として画面に出す最大の文字数。</summary>
        public const int MaxReason = 160;

        /// <summary>OS などから届く理由を、行を画面の外へ押し出さない長さに切る。</summary>
        private static string Short(string reason) => reason.Length <= MaxReason ? reason : reason.Substring(0, MaxReason) + "…";

        /// <summary>保存を始めたが、まだ終わっていない。書けたか理由が分かれば替える。残るのは、保存領域が想定外の例外で抜けたときだけ。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした。この家はまだ保存できていません。";

        /// <summary>一時停止：書き込みに失敗した。</summary>
        public static string SaveFailed(string reason) => $"保存に失敗しました：{Short(reason)}";

        /// <summary>タイトル：続きから始められない理由と、そのセーブがこの後どうなるか。</summary>
        public static string CannotRead(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"セーブを読めません：{Short(reason)}\n「続きから」で読み直します。セーブは元のまま残っています。",
            ExistingSave.Rejected => $"セーブを読めません：{Short(reason)}\nセーブは元のまま残っています。新しい家を保存するときに、上書きするか確かめます。",
            _ => $"{reason}。\n新しい家を保存するときに、もう一度確かめます。",
        };

        /// <summary>タイトル：「無い・読めない」と見せたセーブが読めた。</summary>
        public static string FoundOnTitle(Builder saved) => $"セーブが見つかりました（{House(saved)}）。「続きから」で始められます。";

        /// <summary>一時停止：既存のセーブを読めないので書かなかった。</summary>
        public static string SaveBlocked(string reason) => $"保存していません。今あるセーブを読めないので、上書きを止めました：{Short(reason)}\nもう一度保存を選ぶと読み直します。建てた家はこのまま続けられます。";

        /// <summary>一時停止：確かめている間に、上書きする相手が変わった。</summary>
        public static string SaveChanged(ExistingSave now) =>
            (now == ExistingSave.Valid ? "保存していません。確かめている間に、別のセーブが見つかりました。" : "保存していません。確かめている間に、セーブが変わりました。") +
            "\nもう一度保存を選ぶと、改めて確かめます。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        public static string OverwriteQuestion(ExistingSave existing, string reason, Builder? saved, Builder current)
        {
            var (what, lost, after) = existing switch
            {
                ExistingSave.Valid => ("今の家とは別のセーブがあります。", House(saved!), "上書きすると、元のセーブには戻せません。"),
                ExistingSave.Rejected => ($"今あるセーブは読めません：{Short(reason)}", "読めないセーブ", "上書きすると、元のセーブには戻せません。"),
                _ => ($"{reason}。", "見つからなくなったセーブの置き場所", "後で元のセーブを戻すと、ここで保存した家と入れ替わります。"),
            };
            return $"{what}\n失うもの：{lost}\n保存するもの：{House(current)}\n{after}";
        }

        /// <summary>破棄の確認：失う物と、変わらない物。</summary>
        public static string DiscardQuestion(Builder current) => $"保存していない変更があります。\n失うもの：{House(current)} の、保存していない変更\nセーブは変わりません。捨てた変更は元に戻せません。";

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
