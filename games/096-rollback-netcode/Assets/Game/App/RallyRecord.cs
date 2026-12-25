using System;

namespace Game.App
{
    /// <summary>
    /// 疑似回線の設定の、書き換えられない写し。全て 0（default）も正しい設定なので、
    /// 指定がないことは null（<see cref="Nullable{T}"/>）で表す。
    /// </summary>
    public readonly struct LinkValue
    {
        public LinkValue(int delayTicks, int jitterTicks, int lossPermille, int reorderPermille)
        {
            DelayTicks = delayTicks;
            JitterTicks = jitterTicks;
            LossPermille = lossPermille;
            ReorderPermille = reorderPermille;
        }

        public int DelayTicks { get; }

        public int JitterTicks { get; }

        public int LossPermille { get; }

        public int ReorderPermille { get; }

        public static LinkValue Of(LinkSettings settings) =>
            new(settings.DelayTicks, settings.JitterTicks, settings.LossPermille, settings.ReorderPermille);

        /// <summary>呼ぶたびに新しい設定を作る。書き換えても、記録には効かない。</summary>
        public LinkSettings ToSettings() => new()
        {
            DelayTicks = DelayTicks,
            JitterTicks = JitterTicks,
            LossPermille = LossPermille,
            ReorderPermille = ReorderPermille,
        };
    }

    /// <summary>
    /// 1 つのファイルに一緒に入る、勝敗の数と疑似回線の設定。通算にも、足していない差分にも使う。
    /// 設定は数ではないので足さず、指定した側の値をそのまま残す。
    /// </summary>
    public readonly struct RallyRecord
    {
        public RallyRecord(int wins, int losses, LinkValue? link = null)
        {
            Wins = wins;
            Losses = losses;
            Link = link;
        }

        public int Wins { get; }

        public int Losses { get; }

        /// <summary>疑似回線の設定。指定していなければ null。</summary>
        public LinkValue? Link { get; }

        /// <summary>1 試合ぶんの差分。設定は指定しないので、足しても元の設定が残る。</summary>
        public static RallyRecord OfMatch(bool won) => won ? new(1, 0) : new(0, 1);

        /// <summary>
        /// 勝敗は別々に上限で止まる足し算。設定は、後の <paramref name="b"/> が指定していればそれを、なければ <paramref name="a"/> を残す。
        /// 括り方には依らず、default を足しても変わらない。両方が設定を指定したときだけ順序で変わるので、必ず古い方を先に渡す
        /// （<see cref="SaveText.TallySave{T}"/> は、読めた記録 → 未保存の分 → 新しい差分の順に渡す）。
        /// 引数だけから決まり、例外を出さない（保存の受理が、合算の失敗で取り消されない）。
        /// </summary>
        public static RallyRecord Merge(RallyRecord a, RallyRecord b) =>
            new(Add(a.Wins, b.Wins), Add(a.Losses, b.Losses), b.Link ?? a.Link);

        private static int Add(int a, int b) => (int)Math.Clamp((long)a + b, 0, SaveCodec.MaxResults);
    }
}
