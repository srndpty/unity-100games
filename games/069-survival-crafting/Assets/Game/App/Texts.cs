using System.Text;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文言（拒否の理由・品目・区間・結果）。</summary>
    public static class Texts
    {
        public static string Refusal(Reject r) => r switch
        {
            Reject.Finished => "もう終わっています",
            Reject.UnknownRecipe => "そのレシピはありません",
            Reject.MissingInput => "材料が足りません",
            Reject.NoSpace => "持ち物がいっぱいです",
            Reject.NeedsFire => "燃えている火の近くで作ります",
            Reject.FrontBlocked => "前に置く場所がありません",
            Reject.AlreadyOwned => "もう持っています",
            Reject.EmptySlot => "空の枠です",
            Reject.SlotChanged => "持ち物が変わりました",
            Reject.NotUsable => "使い道がありません",
            Reject.NotHungry => "お腹がいっぱいです",
            Reject.NoFireNearby => "くべる火が近くにありません",
            Reject.FireFull => "火はもう十分です",
            Reject.TorchLit => "もうたいまつを持っています",
            Reject.NothingHere => "採れる物がありません",
            Reject.NeedsTool => "道具が要ります（木は斧・大岩はつるはし）",
            Reject.AlreadyGathering => "もう採っています",
            _ => r.ToString(),
        };

        public static string Item(ItemKind k) => k switch
        {
            ItemKind.Twig => "枝",
            ItemKind.Grass => "草",
            ItemKind.Stone => "石",
            ItemKind.Log => "丸太",
            ItemKind.Berry => "木の実",
            ItemKind.Axe => "斧",
            ItemKind.Pickaxe => "つるはし",
            ItemKind.Rope => "縄",
            ItemKind.Torch => "たいまつ",
            ItemKind.RoastBerry => "焼き実",
            ItemKind.Skewer => "串焼き",
            _ => "",
        };

        public static string Node(NodeKind k) => k switch
        {
            NodeKind.TwigBush => "枝の茂み",
            NodeKind.GrassTuft => "草むら",
            NodeKind.Pebble => "小石",
            NodeKind.Tree => "木",
            NodeKind.Boulder => "大岩",
            NodeKind.BerryBush => "実の茂み",
            _ => "",
        };

        public static string Fire(FireKind k) => k switch
        {
            FireKind.Campfire => "焚火",
            FireKind.Hearth => "石のかまど",
            FireKind.Brazier => "かがり台",
            _ => "",
        };

        public static string Phase(DayPhase p) => p switch
        {
            DayPhase.Day => "昼",
            DayPhase.Dusk => "夕",
            _ => "夜",
        };

        public static string Cause(LossCause c) => c switch
        {
            LossCause.Starved => "飢えて倒れました",
            LossCause.Darkness => "闇にのまれました",
            _ => "",
        };

        /// <summary>レシピの材料の文（例「枝 2・石 1」）。</summary>
        public static string Inputs(Recipe recipe)
        {
            var sb = new StringBuilder();
            foreach (var (item, count) in recipe.Inputs)
            {
                if (sb.Length > 0) { sb.Append('・'); }
                sb.Append(Item(item)).Append(' ').Append(count);
            }

            return sb.ToString();
        }

        /// <summary>レシピの条件の文（空なら条件なし）。</summary>
        public static string Condition(Recipe recipe) =>
            recipe.NeedsFire ? "火の近く" : recipe.Output == RecipeOutput.Fire ? "前に置く" : recipe.Output == RecipeOutput.Backpack ? "枠 ＋4" : "";

        /// <summary>数字キーの表示（1〜9, 0）。</summary>
        public static string Key(int recipe) => recipe == 9 ? "0" : (recipe + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
