using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。判定は Core の値から作り、文言だけをここに置く。</summary>
    public static class Texts
    {
        public static string ToolName(ToolKind tool) => tool switch
        {
            ToolKind.ReleaseHerbivore => "草食を放つ",
            ToolKind.ReleaseCarnivore => "肉食を放つ",
            ToolKind.CullHerbivore => "草食を間引く",
            ToolKind.CullCarnivore => "肉食を間引く",
            ToolKind.Plant => "植える",
            _ => "焼く",
        };

        public static string ToolName(Intervention iv) => iv.Kind switch
        {
            InterventionKind.ReleaseHerbivore => ToolName(ToolKind.ReleaseHerbivore),
            InterventionKind.ReleaseCarnivore => ToolName(ToolKind.ReleaseCarnivore),
            InterventionKind.Cull => ToolName(iv.Target == Animal.Herbivore ? ToolKind.CullHerbivore : ToolKind.CullCarnivore),
            InterventionKind.Plant => ToolName(ToolKind.Plant),
            _ => ToolName(ToolKind.Burn),
        };

        /// <summary>道具の短い説明（HUD の札の下・遊び方）。</summary>
        public static string ToolHint(ToolKind tool) => tool switch
        {
            ToolKind.ReleaseHerbivore => "クリックした草地に大人の草食を 1 頭",
            ToolKind.ReleaseCarnivore => "クリックした草地に大人の肉食を 1 頭",
            ToolKind.CullHerbivore => "ドラッグした範囲の草食を全て除く",
            ToolKind.CullCarnivore => "ドラッグした範囲の肉食を全て除く",
            ToolKind.Plant => "ドラッグした範囲の草を増やす",
            _ => "ドラッグした範囲の草を 0 にする（しばらく育たない）",
        };

        public static string RefusalText(Refusal r) => r switch
        {
            Refusal.Finished => "試合は終わっています",
            Refusal.OutOfMap => "地図の外です",
            Refusal.TooLarge => "範囲が大きすぎます",
            Refusal.Blocked => "岩や水の上には放てません",
            Refusal.Occupied => "そのマスには同じ種がいます",
            Refusal.NoUsesLeft => "もう使えません（回数切れ）",
            Refusal.Nothing => "範囲に対象がいません（何も変わりません）",
            Refusal.NoMoreIds => "これ以上個体を増やせません",
            _ => "使えません",
        };

        public static string SpeciesName(Species s) => s switch
        {
            Species.Grass => "植物",
            Species.Herbivore => "草食",
            _ => "肉食",
        };

        public static string RegrowName(int level) => level switch
        {
            0 => "遅い",
            1 => "ふつう",
            _ => "速い",
        };

        public static string SpeedName(GameSpeed speed) => speed switch
        {
            GameSpeed.Stopped => "停止",
            GameSpeed.Normal => "1 倍",
            GameSpeed.Fast => "4 倍",
            _ => "16 倍",
        };

        /// <summary>結果の見出しの説明。</summary>
        public static string OutcomeText(Ecosystem eco)
        {
            if (eco.Outcome == Outcome.Won) { return $"{eco.Day} 日間、3 種が共存しました"; }
            var gone = "";
            foreach (var s in new[] { Species.Grass, Species.Herbivore, Species.Carnivore })
            {
                if (eco.ExtinctAt(s) == eco.FinishedAt) { gone += (gone.Length > 0 ? "と" : "") + SpeciesName(s); }
            }

            return $"{eco.Day} 日目に{gone}が絶滅しました";
        }
    }
}
