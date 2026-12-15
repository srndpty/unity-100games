using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Game.Core.Tests
{
    /// <summary>
    /// 部屋の到達範囲の探索（テスト側）。接地して止まった状態（重力・位置）を節点とし、そこからの行動
    /// （歩く・助走してから跳ぶ・重力の切り替え）を実際の <see cref="GravityRun"/> で再生して、次の止まった状態へ辺を張る。
    /// 状態は位置まで完全に一致したときだけ同じとみなす。行動の刻みは粗いので「この刻みの行動では届かない」を示すもので、
    /// 1 Tick ごとの全ての入力を尽くす証明ではない（README に範囲を書く）。
    /// </summary>
    internal sealed class Explorer
    {
        public const int SettleLimit = 400;

        private static readonly int[] _fineWalks = { 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64, 96 };
        private static readonly int[] _fineRunups = { 0, 4, 8, 16, 32 };
        private static readonly int[] _fineHolds = { 1, 6, 12, 24 };

        // 粗い刻み：通常のテストで流す（細かい刻みは Probe で確かめた。README の表）。
        private static readonly int[] _coarseWalks = { 2, 8, 24, 64 };
        private static readonly int[] _coarseRunups = { 0, 16, 32 };
        private static readonly int[] _coarseHolds = { 6, 24 };

        private readonly bool _turns;
        private readonly bool _jumps;
        private readonly int _limit;
        private readonly int[] _walks;
        private readonly int[] _runups;
        private readonly int[] _holds;

        public Explorer(bool turns = true, bool jumps = true, bool coarse = false, int limit = 40000)
        {
            _turns = turns;
            _jumps = jumps;
            _limit = limit;
            _walks = coarse ? _coarseWalks : _fineWalks;
            _runups = coarse ? _coarseRunups : _fineRunups;
            _holds = coarse ? _coarseHolds : _fineHolds;
        }

        public int Visited { get; private set; }

        /// <summary>探索が上限に届かずに尽きた（届かないことを言える）。</summary>
        public bool Exhausted { get; private set; }

        /// <summary>幅優先でゴールへの入力の列を探す（行動の数が最少のもの）。見つからなければ null。</summary>
        public string? Solve(Room room, GravityConfig config)
        {
            var start = new GravityRun(room, config);
            var startTokens = new List<string>();
            if (!Settle(start, 0, startTokens)) { throw new InvalidOperationException("始めの状態で止まらない"); }
            if (start.Status == RunStatus.Cleared) { return Join(startTokens); }

            var seen = new HashSet<(Gravity, int, int)> { Key(start) };
            var queue = new Queue<Node>();
            queue.Enqueue(new Node(start, startTokens));
            Visited = 1;
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                foreach (var action in Actions())
                {
                    var run = node.Run.Clone();
                    var tokens = new List<string>(node.Tokens);
                    if (!Apply(run, action, tokens)) { continue; }
                    if (run.Status == RunStatus.Cleared) { return Join(tokens); }
                    if (!seen.Add(Key(run))) { continue; }
                    Visited++;
                    if (Visited >= _limit)
                    {
                        Exhausted = false;
                        return null;
                    }

                    queue.Enqueue(new Node(run, tokens));
                }
            }

            Exhausted = true;
            return null;
        }

        private static (Gravity, int, int) Key(GravityRun run) => (run.Player.Gravity, run.Player.Body.X, run.Player.Body.Y);

        private static string Join(List<string> tokens) => Compress(tokens);

        private IEnumerable<Action> Actions()
        {
            foreach (var dir in new[] { -1, 1 })
            {
                foreach (var walk in _walks) { yield return new Action(ActionKind.Walk, dir, walk, 0, 0); }
            }

            if (_jumps)
            {
                foreach (var dir in new[] { -1, 0, 1 })
                {
                    foreach (var runup in _runups)
                    {
                        if (dir == 0 && runup > 0) { continue; }
                        foreach (var hold in _holds)
                        {
                            foreach (var air in new[] { -1, 0, 1 })
                            {
                                yield return new Action(ActionKind.Jump, dir, runup, hold, air);
                            }
                        }
                    }
                }
            }

            if (_turns)
            {
                yield return new Action(ActionKind.Turn, 0, 0, 0, (int)Turn.Up);
                yield return new Action(ActionKind.Turn, 0, 0, 0, (int)Turn.Left);
                yield return new Action(ActionKind.Turn, 0, 0, 0, (int)Turn.Right);
            }
        }

        /// <summary>行動を再生し、止まるまで進める。倒れた・止まらないなら false。</summary>
        private static bool Apply(GravityRun run, Action action, List<string> tokens)
        {
            switch (action.Kind)
            {
                case ActionKind.Walk:
                    if (!Hold(run, new PlayerInput(action.Dir, false), action.A, tokens)) { return false; }
                    return Settle(run, 0, tokens);
                case ActionKind.Jump:
                    if (action.A > 0 && !Hold(run, new PlayerInput(action.Dir, false), action.A, tokens)) { return false; }
                    if (!Hold(run, new PlayerInput(action.Air, true), action.B, tokens)) { return false; }
                    if (run.Status == RunStatus.Cleared) { return true; }
                    return Settle(run, action.Air, tokens);
                default:
                    run.TakeEvents();
                    run.Tick(new PlayerInput(0, false, false, (Turn)action.Air));
                    tokens.Add((Turn)action.Air switch { Turn.Up => "TU", Turn.Left => "TL", _ => "TR" });
                    if ((run.TakeEvents() & RunEvents.Turned) == 0) { return false; }
                    if (run.Status != RunStatus.Playing) { return run.Status == RunStatus.Cleared; }
                    return Settle(run, 0, tokens);
            }
        }

        private static bool Hold(GravityRun run, PlayerInput input, int ticks, List<string> tokens)
        {
            for (var i = 0; i < ticks; i++)
            {
                run.Tick(input);
                if (run.Status == RunStatus.Fallen) { return false; }
                if (run.Status == RunStatus.Cleared)
                {
                    tokens.Add(Token(input, i + 1));
                    return true;
                }
            }

            tokens.Add(Token(input, ticks));
            return true;
        }

        /// <summary>横を <paramref name="dir"/> に押したまま回り終えて接地するまで、その後は何も押さずに止まるまで進める。</summary>
        private static bool Settle(GravityRun run, int dir, List<string> tokens)
        {
            // 回転の途中は止まったとみなさない（回り終えた後と同じ位置の節点を、回転の途中で先に取らない）。
            var turnTicks = run.Config.TurnTicks;
            var air = 0;
            while (!run.Player.Grounded || run.Player.VelocityUp > 0 || run.Player.SinceTurn < turnTicks)
            {
                run.Tick(new PlayerInput(dir, false));
                air++;
                if (run.Status == RunStatus.Fallen || air > SettleLimit) { return false; }
                if (run.Status == RunStatus.Cleared) { break; }
            }

            if (air > 0) { tokens.Add(Token(new PlayerInput(dir, false), air)); }
            if (run.Status == RunStatus.Cleared) { return true; }

            var still = 0;
            while (run.Player.VelocityRight != 0 || !run.Player.Grounded)
            {
                run.Tick(PlayerInput.None);
                still++;
                if (run.Status == RunStatus.Fallen || still > SettleLimit) { return false; }
                if (run.Status == RunStatus.Cleared) { break; }
            }

            if (still > 0) { tokens.Add(Token(PlayerInput.None, still)); }
            return true;
        }

        private static string Token(PlayerInput input, int ticks)
        {
            var head = input.Horizontal switch { 1 => "R", -1 => "L", _ => "N" };
            return head + (input.Jump ? "J" : string.Empty) + ticks.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>続く同じ字句（向きとジャンプが同じ）をまとめる。</summary>
        private static string Compress(List<string> tokens)
        {
            var parsed = RouteScript.Parse(string.Join(" ", tokens));
            var text = new StringBuilder();
            RouteStep? last = null;
            var count = 0;
            void Flush()
            {
                if (last == null) { return; }
                if (text.Length > 0) { text.Append(' '); }
                var step = new RouteStep(last.Value.Restart, last.Value.Input, count);
                text.Append(RouteScriptFormat(step));
            }

            foreach (var step in parsed.Steps)
            {
                var mergeable = step.Input.Turn == Turn.None && !step.Restart;
                if (last != null && mergeable && last.Value.Input == step.Input && last.Value.Input.Turn == Turn.None)
                {
                    count += step.Ticks;
                    continue;
                }

                Flush();
                last = step;
                count = step.Ticks;
            }

            Flush();
            return text.ToString();
        }

        private static string RouteScriptFormat(RouteStep step)
        {
            if (step.Input.Turn != Turn.None) { return step.Input.Turn switch { Turn.Up => "TU", Turn.Left => "TL", _ => "TR" }; }
            return Token(step.Input, step.Ticks);
        }

        private enum ActionKind
        {
            Walk,
            Jump,
            Turn,
        }

        private readonly struct Action
        {
            public Action(ActionKind kind, int dir, int a, int b, int air)
            {
                Kind = kind;
                Dir = dir;
                A = a;
                B = b;
                Air = air;
            }

            public ActionKind Kind { get; }
            public int Dir { get; }
            public int A { get; }
            public int B { get; }
            public int Air { get; }
        }

        private sealed class Node
        {
            public Node(GravityRun run, List<string> tokens)
            {
                Run = run;
                Tokens = tokens;
            }

            public GravityRun Run { get; }
            public List<string> Tokens { get; }
        }
    }
}
