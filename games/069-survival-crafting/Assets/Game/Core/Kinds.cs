namespace Game.Core
{
    /// <summary>品目。素材 5 種（枝・草・石・丸太・木の実）と、クラフトでできる持ち物。置く物（火）と背負い袋は品目ではない。</summary>
    public enum ItemKind
    {
        None = 0,
        Twig = 1,
        Grass = 2,
        Stone = 3,
        Log = 4,
        Berry = 5,
        Axe = 6,
        Pickaxe = 7,
        Rope = 8,
        Torch = 9,
        RoastBerry = 10,
        Skewer = 11,
    }

    /// <summary>採集できる物（地図のマスに 1 つ）。</summary>
    public enum NodeKind
    {
        None = 0,

        /// <summary>枝の茂み。通れる。採ると再生まで空。</summary>
        TwigBush = 1,

        /// <summary>草むら。通れる。採ると再生まで空。</summary>
        GrassTuft = 2,

        /// <summary>小石。通れる。1 回で無くなる。</summary>
        Pebble = 3,

        /// <summary>木。通れない。斧で切ると切り株（通れる・何もない）。</summary>
        Tree = 4,

        /// <summary>大岩。通れない。つるはしで割ると無くなる。</summary>
        Boulder = 5,

        /// <summary>実の茂み。通れる。採ると次に実るまで空。</summary>
        BerryBush = 6,
    }

    /// <summary>置く火の種類。マスに置くと通れない。</summary>
    public enum FireKind
    {
        None = 0,
        Campfire = 1,
        Hearth = 2,
        Brazier = 3,
    }

    /// <summary>1 日の区間。危険があるのは夜だけ。夕は暗く描くが危険はない（予告）。</summary>
    public enum DayPhase
    {
        Day = 0,
        Dusk = 1,
        Night = 2,
    }

    /// <summary>レシピの完成品の種類。</summary>
    public enum RecipeOutput
    {
        /// <summary>品目を所持品に加える。</summary>
        Item = 0,

        /// <summary>前のマスに火を置く。</summary>
        Fire = 1,

        /// <summary>所持品の枠を増やす（物として持たない）。</summary>
        Backpack = 2,
    }

    /// <summary>向き（4 方向）。</summary>
    public enum Facing
    {
        Down = 0,
        Up = 1,
        Left = 2,
        Right = 3,
    }

    public static class Kinds
    {
        /// <summary>品目の数（None を含む配列の長さ）。</summary>
        public const int ItemSlots = 12;

        /// <summary>火の種類の数（None を除く）。</summary>
        public const int FireCount = 3;

        /// <summary>採集物の種類の数（None を除く）。</summary>
        public const int NodeCount = 6;

        public static bool IsItem(ItemKind k) => k >= ItemKind.Twig && k <= ItemKind.Skewer;

        public static bool IsMaterial(ItemKind k) => k >= ItemKind.Twig && k <= ItemKind.Berry;

        public static bool IsFire(FireKind k) => k >= FireKind.Campfire && k <= FireKind.Brazier;

        public static bool IsNode(NodeKind k) => k >= NodeKind.TwigBush && k <= NodeKind.BerryBush;

        /// <summary>通れない採集物（残っている間）。</summary>
        public static bool IsSolidNode(NodeKind k) => k == NodeKind.Tree || k == NodeKind.Boulder;

        /// <summary>採っても無くならず、時間で戻る採集物。</summary>
        public static bool Regrows(NodeKind k) => k == NodeKind.TwigBush || k == NodeKind.GrassTuft || k == NodeKind.BerryBush;

        /// <summary>採集物から採れる品目。</summary>
        public static ItemKind YieldOf(NodeKind k) => k switch
        {
            NodeKind.TwigBush => ItemKind.Twig,
            NodeKind.GrassTuft => ItemKind.Grass,
            NodeKind.Pebble => ItemKind.Stone,
            NodeKind.Tree => ItemKind.Log,
            NodeKind.Boulder => ItemKind.Stone,
            NodeKind.BerryBush => ItemKind.Berry,
            _ => ItemKind.None,
        };

        /// <summary>採集に要る道具（要らなければ None）。</summary>
        public static ItemKind ToolFor(NodeKind k) => k switch
        {
            NodeKind.Tree => ItemKind.Axe,
            NodeKind.Boulder => ItemKind.Pickaxe,
            _ => ItemKind.None,
        };
    }
}
