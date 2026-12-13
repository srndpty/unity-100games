using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Game.Core
{
    /// <summary>入力の列の 1 区間：同じ操作を何 Tick 続けるか。</summary>
    public readonly struct RouteStep : IEquatable<RouteStep>
    {
        public RouteStep(RouteAction action, PlayerInput input, int ticks)
        {
            Action = action;
            Input = input;
            Ticks = ticks;
        }

        public RouteAction Action { get; }

        /// <summary>進む区間の入力（それ以外は <see cref="PlayerInput.None"/>）。</summary>
        public PlayerInput Input { get; }

        /// <summary>続ける Tick 数（やり直しは 1）。</summary>
        public int Ticks { get; }

        public bool Equals(RouteStep other) => Action == other.Action && Input == other.Input && Ticks == other.Ticks;

        public override bool Equals(object? obj) => obj is RouteStep other && Equals(other);

        public override int GetHashCode() => ((int)Action * 31 * 31) + (Input.GetHashCode() * 31) + Ticks;

        public static bool operator ==(RouteStep left, RouteStep right) => left.Equals(right);

        public static bool operator !=(RouteStep left, RouteStep right) => !left.Equals(right);
    }

    public enum RouteAction
    {
        Forward,
        Rewind,
        Restart,
    }

    /// <summary>
    /// 入力の列の書き方。空白で区切った字句を順に並べる。
    /// <c>R20</c>・<c>L8</c>・<c>N10</c>（右・左・なしを Tick 数だけ）、後ろに <c>J</c> を付けるとジャンプを押したまま（<c>RJ12</c>）、
    /// <c>B30</c>（30 Tick 巻き戻す）、<c>X</c>（やり直して、その Tick は何も押さずに進む）。
    /// </summary>
    public sealed class RouteScript
    {
        public const int MaxTicks = 100000;

        private RouteScript(RouteStep[] steps)
        {
            Steps = Array.AsReadOnly(steps);
            long total = 0;
            foreach (var step in steps) { total += step.Ticks; }
            TotalTicks = total;
        }

        public ReadOnlyCollection<RouteStep> Steps { get; }

        /// <summary>全ての区間の Tick 数の和（やり直しは 1 と数える）。</summary>
        public long TotalTicks { get; }

        public static RouteScript Parse(string text)
        {
            if (TryParse(text, out var script, out var error)) { return script!; }
            throw new FormatException(error);
        }

        public static bool TryParse(string text, out RouteScript? script, out string? error)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }
            script = null;
            error = null;
            var steps = new List<RouteStep>();
            foreach (var token in DataText.SplitWords(text))
            {
                if (token == "X")
                {
                    steps.Add(new RouteStep(RouteAction.Restart, PlayerInput.None, 1));
                    continue;
                }

                var head = token[0];
                var rest = token.Substring(1);
                var jump = false;
                if (head != 'B' && rest.Length > 0 && rest[0] == 'J')
                {
                    jump = true;
                    rest = rest.Substring(1);
                }

                if (!DataText.TryInt(rest, out var ticks) || ticks < 1 || ticks > MaxTicks)
                {
                    error = $"字句「{token}」の Tick 数は 1〜{MaxTicks.ToString(CultureInfo.InvariantCulture)} にします。";
                    return false;
                }

                switch (head)
                {
                    case 'R': steps.Add(new RouteStep(RouteAction.Forward, new PlayerInput(1, jump), ticks)); break;
                    case 'L': steps.Add(new RouteStep(RouteAction.Forward, new PlayerInput(-1, jump), ticks)); break;
                    case 'N': steps.Add(new RouteStep(RouteAction.Forward, new PlayerInput(0, jump), ticks)); break;
                    case 'B': steps.Add(new RouteStep(RouteAction.Rewind, PlayerInput.None, ticks)); break;
                    default:
                        error = $"未知の字句です: {token}";
                        return false;
                }
            }

            if (steps.Count == 0)
            {
                error = "字句が 1 つもありません。";
                return false;
            }

            script = new RouteScript(steps.ToArray());
            return true;
        }

        /// <summary>1 Tick ずつの操作に展開する（やり直しは 1 つ）。</summary>
        public IEnumerable<RouteStep> Ticks()
        {
            foreach (var step in Steps)
            {
                for (var i = 0; i < step.Ticks; i++)
                {
                    yield return new RouteStep(step.Action, step.Input, 1);
                }
            }
        }

        /// <summary>進行に当てる。クリアしたら残りを捨てて true。</summary>
        public bool Play(RewindRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            foreach (var step in Ticks())
            {
                if (run.Status == RunStatus.Cleared) { return true; }
                switch (step.Action)
                {
                    case RouteAction.Restart:
                        run.Restart();
                        run.Tick(PlayerInput.None, false);
                        break;
                    case RouteAction.Rewind:
                        run.Tick(PlayerInput.None, true);
                        break;
                    default:
                        run.Tick(step.Input, false);
                        break;
                }
            }

            return run.Status == RunStatus.Cleared;
        }

        public override string ToString()
        {
            var text = new StringBuilder();
            foreach (var step in Steps)
            {
                if (text.Length > 0) { text.Append(' '); }
                switch (step.Action)
                {
                    case RouteAction.Restart:
                        text.Append('X');
                        continue;
                    case RouteAction.Rewind:
                        text.Append('B');
                        break;
                    default:
                        text.Append(step.Input.Horizontal switch { 1 => 'R', -1 => 'L', _ => 'N' });
                        if (step.Input.Jump) { text.Append('J'); }
                        break;
                }

                text.Append(step.Ticks.ToString(CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }
    }

    /// <summary>
    /// 解答（Data/Solutions.txt）。1 行に 1 問：<c>問題の番号（1 から） 入力の列</c>。全ての問に 1 つずつ。
    /// </summary>
    public sealed class SolutionBook
    {
        private SolutionBook(RouteScript[] routes)
        {
            Routes = Array.AsReadOnly(routes);
        }

        public ReadOnlyCollection<RouteScript> Routes { get; }

        public static ParseResult<SolutionBook> Parse(string text, int levels)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }
            var errors = new List<DataError>();
            var routes = new RouteScript?[levels];
            var lines = DataText.Lines(text);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (DataText.IsBlankOrComment(line)) { continue; }
                var space = line.IndexOf(' ');
                if (space < 0 || !DataText.TryInt(line.Substring(0, space), out var number) || number < 1 || number > levels)
                {
                    errors.Add(new DataError(i + 1, $"行の始めに問題の番号（1〜{levels.ToString(CultureInfo.InvariantCulture)}）を書きます。"));
                    continue;
                }

                if (routes[number - 1] != null)
                {
                    errors.Add(new DataError(i + 1, $"{number.ToString(CultureInfo.InvariantCulture)} 問目の解答が 2 つあります。"));
                    continue;
                }

                if (!RouteScript.TryParse(line.Substring(space + 1), out var route, out var error))
                {
                    errors.Add(new DataError(i + 1, error!));
                    continue;
                }

                routes[number - 1] = route;
            }

            for (var n = 0; n < levels; n++)
            {
                if (routes[n] == null) { errors.Add(new DataError(lines.Length, $"{(n + 1).ToString(CultureInfo.InvariantCulture)} 問目の解答がありません。")); }
            }

            if (errors.Count > 0) { return ParseResult<SolutionBook>.Failure(errors); }
            var done = new RouteScript[levels];
            for (var n = 0; n < levels; n++) { done[n] = routes[n]!; }
            return ParseResult<SolutionBook>.Success(new SolutionBook(done));
        }
    }
}
