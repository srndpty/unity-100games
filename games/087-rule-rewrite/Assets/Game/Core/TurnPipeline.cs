using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>1 手の段が読み書きする状態の部分。</summary>
    [Flags]
    public enum Facet
    {
        None = 0,
        /// <summary>方向キーの入力。</summary>
        Input = 1 << 0,
        /// <summary>文字ブロックの位置。</summary>
        TextLayout = 1 << 1,
        /// <summary>物の位置。</summary>
        Positions = 1 << 2,
        /// <summary>物の種類（名詞）。</summary>
        Kinds = 1 << 3,
        /// <summary>物が残っているか。</summary>
        Existence = 1 << 4,
        /// <summary>成り立っている文の集合。</summary>
        Rules = 1 << 5,
        /// <summary>名詞ごとの特性と変身先。</summary>
        Resolution = 1 << 6,
        /// <summary>勝ち・行き詰まり。</summary>
        Outcome = 1 << 7,
    }

    public enum TurnOutcome
    {
        Playing,
        Won,
        /// <summary>操作できる物が 1 つもない。</summary>
        Stuck,
    }

    public enum DestroyCause
    {
        Sink,
        Melt,
        Defeat,
    }

    public readonly struct Destroyed
    {
        public Destroyed(Piece piece, DestroyCause cause)
        {
            Piece = piece;
            Cause = cause;
        }

        public Piece Piece { get; }
        public DestroyCause Cause { get; }
    }

    public readonly struct Transformed
    {
        public Transformed(int pieceId, int fromNoun, int toNoun)
        {
            PieceId = pieceId;
            FromNoun = fromNoun;
            ToNoun = toNoun;
        }

        public int PieceId { get; }
        public int FromNoun { get; }
        public int ToNoun { get; }
    }

    /// <summary>1 手で起きたこと（効果音と演出用）。</summary>
    public sealed class TurnReport
    {
        internal TurnReport(bool moved, bool rulesChanged, TurnOutcome outcome, List<Destroyed> destroyed, List<Transformed> transformed)
        {
            Moved = moved;
            RulesChanged = rulesChanged;
            Outcome = outcome;
            Destroyed = destroyed.AsReadOnly();
            Transformed = transformed.AsReadOnly();
        }

        public static TurnReport None { get; } = new(false, false, TurnOutcome.Playing, new List<Destroyed>(), new List<Transformed>());

        public bool Moved { get; }
        public bool RulesChanged { get; }
        public TurnOutcome Outcome { get; }
        public ReadOnlyCollection<Destroyed> Destroyed { get; }
        public ReadOnlyCollection<Transformed> Transformed { get; }
    }

    /// <summary>規則の実行の切替。探索で「文字を動かせない盤」を試すときだけ変える。</summary>
    public sealed class EngineOptions
    {
        public static EngineOptions Default { get; } = new(false);
        public static EngineOptions FixedText { get; } = new(true);

        private EngineOptions(bool textFixed)
        {
            TextFixed = textFixed;
        }

        /// <summary>文字ブロックを押せず、通れなくする。</summary>
        public bool TextFixed { get; }
    }

    /// <summary>段が作業する 1 手の途中の状態。</summary>
    internal sealed class TurnContext
    {
        public TurnContext(Board board, WordBook words, RuleSet rules, Resolution resolution, Direction? input, EngineOptions options)
        {
            Width = board.Width;
            Height = board.Height;
            Pieces = new List<Piece>(board.Pieces);
            Words = words;
            Rules = rules;
            Resolution = resolution;
            Input = input;
            Options = options;
        }

        public int Width { get; }
        public int Height { get; }
        public List<Piece> Pieces { get; }
        public WordBook Words { get; }
        public RuleSet Rules { get; set; }
        public Resolution Resolution { get; set; }
        public Direction? Input { get; }
        public EngineOptions Options { get; }
        public TurnOutcome Outcome { get; set; }
        public bool Moved { get; set; }
        public List<Destroyed> Destroyed { get; } = new();
        public List<Transformed> Transformed { get; } = new();

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public Trait TraitsOf(Piece p)
        {
            if (p.Glyph.IsText) { return Options.TextFixed ? Trait.Stop : Trait.Push; }
            return Resolution.TraitsOf(p.Glyph);
        }
    }

    /// <summary>1 手の段。読む・前の手の値として読む・書く状態の部分を宣言する。</summary>
    internal interface IStage
    {
        string Name { get; }

        /// <summary>この手の最終の値を読む部分。書く段は全てこの段より前にある。</summary>
        Facet Reads { get; }

        /// <summary>前の手の値として読む部分。書く段は全てこの段より後にある。</summary>
        Facet ReadsPrevious { get; }

        Facet Writes { get; }

        void Run(TurnContext context);
    }

    /// <summary>
    /// 1 手の段の列。順序はこの列だけが決め、パーサ・解決器・各段は互いを知らない。
    /// <see cref="Validate"/> は各段の宣言から順序の誤りを理由付きで拒否する。
    /// </summary>
    public sealed class TurnPipeline
    {
        private readonly IStage[] _stages;

        private TurnPipeline(IStage[] stages)
        {
            _stages = stages;
            StageNames = Array.AsReadOnly(Array.ConvertAll(stages, s => s.Name));
        }

        /// <summary>移動 → 再解析 → 性質の再評価 → 変身 → 相互作用 → 勝敗。</summary>
        public static TurnPipeline Turn { get; } = Build(new IStage[]
        {
            new MoveStage(), new ParseStage(), new ResolveStage(), new TransformStage(), new InteractStage(), new JudgeStage(),
        });

        /// <summary>問題の始めに 1 回だけ当てる、移動のない列。</summary>
        public static TurnPipeline Settle { get; } = Build(new IStage[]
        {
            new ParseStage(), new ResolveStage(), new TransformStage(), new InteractStage(), new JudgeStage(),
        });

        public ReadOnlyCollection<string> StageNames { get; }

        /// <summary>段の名前の列から作る（検証のテスト用）。誤りがあれば例外。</summary>
        public static TurnPipeline FromNames(IEnumerable<string> names)
        {
            if (names == null) { throw new ArgumentNullException(nameof(names)); }
            var stages = new List<IStage>();
            foreach (string name in names)
            {
                stages.Add(name switch
                {
                    MoveStage.StageName => new MoveStage(),
                    ParseStage.StageName => new ParseStage(),
                    ResolveStage.StageName => new ResolveStage(),
                    TransformStage.StageName => new TransformStage(),
                    InteractStage.StageName => new InteractStage(),
                    JudgeStage.StageName => new JudgeStage(),
                    _ => throw new ArgumentException($"未知の段です: {name}", nameof(names)),
                });
            }

            return Build(stages.ToArray());
        }

        /// <summary>段の宣言から順序を検証し、誤りの理由を返す（空なら正しい）。</summary>
        public static IReadOnlyList<string> Validate(IEnumerable<string> names)
        {
            if (names == null) { throw new ArgumentNullException(nameof(names)); }
            try
            {
                FromNames(names);
                return Array.Empty<string>();
            }
            catch (InvalidOperationException e)
            {
                return e.Message.Split('\n');
            }
        }

        private static TurnPipeline Build(IStage[] stages)
        {
            var errors = new List<string>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < stages.Length; i++)
            {
                var s = stages[i];
                if (!names.Add(s.Name)) { errors.Add($"段 {s.Name} が重複しています。"); }

                for (int j = 0; j < stages.Length; j++)
                {
                    if (j == i) { continue; }
                    var shared = stages[j].Writes & s.Reads;
                    if (j > i && shared != Facet.None)
                    {
                        errors.Add($"段 {s.Name} は {shared} の今の手の値を読むが、書く段 {stages[j].Name} が後にあります。");
                    }

                    var previous = stages[j].Writes & s.ReadsPrevious;
                    if (j < i && previous != Facet.None)
                    {
                        errors.Add($"段 {s.Name} は {previous} を前の手の値として読むが、書く段 {stages[j].Name} が前にあります。");
                    }
                }
            }

            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
            return new TurnPipeline(stages);
        }

        internal void Run(TurnContext context)
        {
            foreach (var s in _stages)
            {
                s.Run(context);
            }
        }
    }

    internal sealed class MoveStage : IStage
    {
        public const string StageName = "Move";

        public string Name => StageName;
        public Facet Reads => Facet.Input;
        public Facet ReadsPrevious => Facet.TextLayout | Facet.Positions | Facet.Kinds | Facet.Existence | Facet.Resolution;
        public Facet Writes => Facet.TextLayout | Facet.Positions;

        /// <summary>
        /// Controlled の物が全て 1 マス動く。進む向きの先頭の物から順に（同じ位置なら番号の順に）解く。
        /// 押せる物（Push、文字）は連鎖して押され、連鎖の先が通れない物（Stop で Push でない）か盤の端なら、誰も動かない。
        /// </summary>
        public void Run(TurnContext c)
        {
            if (c.Input is not Direction dir) { return; }
            int dx = Directions.Dx(dir);
            int dy = Directions.Dy(dir);
            var movers = new List<int>();
            foreach (var p in c.Pieces)
            {
                if (!p.Glyph.IsText && (c.TraitsOf(p) & Trait.Controlled) != 0) { movers.Add(p.Id); }
            }

            var index = new Dictionary<int, int>();
            for (int i = 0; i < c.Pieces.Count; i++) { index[c.Pieces[i].Id] = i; }

            movers.Sort((a, b) =>
            {
                var pa = c.Pieces[index[a]];
                var pb = c.Pieces[index[b]];
                int fa = (pa.X * dx) + (pa.Y * dy);
                int fb = (pb.X * dx) + (pb.Y * dy);
                return fa != fb ? fb.CompareTo(fa) : a.CompareTo(b);
            });

            foreach (int id in movers)
            {
                var p = c.Pieces[index[id]];
                if (TryEnter(c, index, p.X + dx, p.Y + dy, dx, dy))
                {
                    c.Pieces[index[id]] = p.At(p.X + dx, p.Y + dy);
                    c.Moved = true;
                }
            }
        }

        /// <summary>そのマスに入れるか。入れるなら、そのマスの押せる物を先へ押す（失敗した経路では何も変えない）。</summary>
        private static bool TryEnter(TurnContext c, Dictionary<int, int> index, int x, int y, int dx, int dy)
        {
            if (!c.Contains(x, y)) { return false; }

            List<int>? pushed = null;
            for (int i = 0; i < c.Pieces.Count; i++)
            {
                var p = c.Pieces[i];
                if (p.X != x || p.Y != y) { continue; }
                var t = c.TraitsOf(p);
                if ((t & Trait.Push) != 0)
                {
                    (pushed ??= new List<int>()).Add(i);
                }
                else if ((t & Trait.Stop) != 0)
                {
                    return false;
                }
            }

            if (pushed == null) { return true; }
            if (!TryEnter(c, index, x + dx, y + dy, dx, dy)) { return false; }

            foreach (int i in pushed)
            {
                c.Pieces[i] = c.Pieces[i].At(x + dx, y + dy);
            }

            c.Moved = true;
            return true;
        }
    }

    internal sealed class ParseStage : IStage
    {
        public const string StageName = "Parse";

        public string Name => StageName;
        public Facet Reads => Facet.TextLayout;
        public Facet ReadsPrevious => Facet.None;
        public Facet Writes => Facet.Rules;

        public void Run(TurnContext c)
        {
            c.Rules = RuleParser.Parse(new Board(c.Width, c.Height, c.Pieces));
        }
    }

    internal sealed class ResolveStage : IStage
    {
        public const string StageName = "Resolve";

        public string Name => StageName;
        public Facet Reads => Facet.Rules;
        public Facet ReadsPrevious => Facet.None;
        public Facet Writes => Facet.Resolution;

        public void Run(TurnContext c)
        {
            c.Resolution = PropertyResolver.Resolve(c.Rules, c.Words);
        }
    }

    internal sealed class TransformStage : IStage
    {
        public const string StageName = "Transform";

        public string Name => StageName;
        public Facet Reads => Facet.Resolution;
        public Facet ReadsPrevious => Facet.Existence;
        public Facet Writes => Facet.Kinds;

        /// <summary>X IS Y の X の物を Y に変える。1 手に 1 回だけ（Y IS Z があっても続けて変わらない）。</summary>
        public void Run(TurnContext c)
        {
            for (int i = 0; i < c.Pieces.Count; i++)
            {
                var p = c.Pieces[i];
                if (p.Glyph.IsText) { continue; }
                int to = c.Resolution.TransformOf(p.Glyph.Noun);
                if (to < 0) { continue; }
                c.Pieces[i] = p.As(Glyph.Thing(to));
                c.Transformed.Add(new Transformed(p.Id, p.Glyph.Noun, to));
            }
        }
    }

    internal sealed class InteractStage : IStage
    {
        public const string StageName = "Interact";

        public string Name => StageName;
        public Facet Reads => Facet.Positions | Facet.Kinds | Facet.Resolution;
        public Facet ReadsPrevious => Facet.None;
        public Facet Writes => Facet.Existence;

        /// <summary>
        /// 同じマスの物どうしで、沈む（Sink）→ 溶ける（Hot と Melt）→ 壊れる（Defeat と Controlled）の順に消す。
        /// 文字ブロックは消えない。各段はその段の始めの残りだけを見るので、マスや物を見る順に依らない。
        /// </summary>
        public void Run(TurnContext c)
        {
            Remove(c, DestroyCause.Sink, (cell, p) =>
                cell.Count >= 2 && cell.Exists(q => (c.TraitsOf(q) & Trait.Sink) != 0));
            Remove(c, DestroyCause.Melt, (cell, p) =>
                (c.TraitsOf(p) & Trait.Melt) != 0 && cell.Exists(q => (c.TraitsOf(q) & Trait.Hot) != 0));
            Remove(c, DestroyCause.Defeat, (cell, p) =>
                (c.TraitsOf(p) & Trait.Controlled) != 0 && cell.Exists(q => (c.TraitsOf(q) & Trait.Defeat) != 0));
        }

        private static void Remove(TurnContext c, DestroyCause cause, Func<List<Piece>, Piece, bool> doomed)
        {
            var cells = new Dictionary<int, List<Piece>>();
            foreach (var p in c.Pieces)
            {
                if (p.Glyph.IsText) { continue; }
                int k = (p.Y * c.Width) + p.X;
                if (!cells.TryGetValue(k, out var list)) { cells[k] = list = new List<Piece>(); }
                list.Add(p);
            }

            var gone = new HashSet<int>();
            foreach (var p in c.Pieces)
            {
                if (p.Glyph.IsText) { continue; }
                if (doomed(cells[(p.Y * c.Width) + p.X], p))
                {
                    gone.Add(p.Id);
                    c.Destroyed.Add(new Destroyed(p, cause));
                }
            }

            if (gone.Count > 0) { c.Pieces.RemoveAll(p => gone.Contains(p.Id)); }
        }
    }

    internal sealed class JudgeStage : IStage
    {
        public const string StageName = "Judge";

        public string Name => StageName;
        public Facet Reads => Facet.Positions | Facet.Kinds | Facet.Existence | Facet.Resolution;
        public Facet ReadsPrevious => Facet.None;
        public Facet Writes => Facet.Outcome;

        /// <summary>Controlled の物と Win の物が同じマスにあれば（同じ物でもよい）勝ち。Controlled の物がなければ行き詰まり。</summary>
        public void Run(TurnContext c)
        {
            var winCells = new HashSet<int>();
            foreach (var p in c.Pieces)
            {
                if (!p.Glyph.IsText && (c.TraitsOf(p) & Trait.Win) != 0) { winCells.Add((p.Y * c.Width) + p.X); }
            }

            bool any = false;
            foreach (var p in c.Pieces)
            {
                if (p.Glyph.IsText || (c.TraitsOf(p) & Trait.Controlled) == 0) { continue; }
                any = true;
                if (winCells.Contains((p.Y * c.Width) + p.X))
                {
                    c.Outcome = TurnOutcome.Won;
                    return;
                }
            }

            c.Outcome = any ? TurnOutcome.Playing : TurnOutcome.Stuck;
        }
    }

    /// <summary>1 手（または始め）を段の列で解いた結果。</summary>
    public sealed class TurnResult
    {
        internal TurnResult(Board board, RuleSet rules, Resolution resolution, TurnReport report)
        {
            Board = board;
            Rules = rules;
            Resolution = resolution;
            Report = report;
        }

        public Board Board { get; }
        public RuleSet Rules { get; }
        public Resolution Resolution { get; }
        public TurnReport Report { get; }
        public TurnOutcome Outcome => Report.Outcome;
        public bool HasControlled => Report.Outcome != TurnOutcome.Stuck;
    }

    /// <summary>段の列を盤に当てる入口。</summary>
    public static class RuleEngine
    {
        /// <summary>問題の始めの盤に規則を当てる（変身・相互作用・勝敗まで）。</summary>
        public static TurnResult Settle(Board board, WordBook words, EngineOptions? options = null)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            var c = new TurnContext(board, words, RuleSet.Empty, PropertyResolver.Resolve(RuleSet.Empty, words), null, options ?? EngineOptions.Default);
            TurnPipeline.Settle.Run(c);
            return Finish(c, board, RuleSet.Empty);
        }

        /// <summary>1 手を解く。<paramref name="current"/> は前の手の結果（盤・規則・性質）。</summary>
        public static TurnResult Turn(TurnResult current, Direction direction, WordBook words, EngineOptions? options = null)
        {
            if (current == null) { throw new ArgumentNullException(nameof(current)); }
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            var c = new TurnContext(current.Board, words, current.Rules, current.Resolution, direction, options ?? EngineOptions.Default);
            TurnPipeline.Turn.Run(c);
            return Finish(c, current.Board, current.Rules);
        }

        private static TurnResult Finish(TurnContext c, Board before, RuleSet rulesBefore)
        {
            var board = new Board(c.Width, c.Height, c.Pieces);
            bool changed = !board.Equals(before);
            var report = new TurnReport(changed && c.Moved, !c.Rules.Equals(rulesBefore), c.Outcome, c.Destroyed, c.Transformed);
            return new TurnResult(board, c.Rules, c.Resolution, report);
        }
    }
}
