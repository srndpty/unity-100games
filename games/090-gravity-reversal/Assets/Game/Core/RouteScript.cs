using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Game.Core
{
    /// <summary>入力の列の 1 区間：同じ入力を何 Tick 続けるか。やり直しは 1 Tick。</summary>
    public readonly struct RouteStep : IEquatable<RouteStep>
    {
        public RouteStep(bool restart, PlayerInput input, int ticks)
        {
            Restart = restart;
            Input = input;
            Ticks = ticks;
        }

        public bool Restart { get; }
        public PlayerInput Input { get; }
        public int Ticks { get; }

        public bool Equals(RouteStep other) => Restart == other.Restart && Input == other.Input && Ticks == other.Ticks;

        public override bool Equals(object? obj) => obj is RouteStep other && Equals(other);

        public override int GetHashCode() => ((Restart ? 1 : 0) * 31 * 31) + (Input.GetHashCode() * 31) + Ticks;

        public static bool operator ==(RouteStep left, RouteStep right) => left.Equals(right);

        public static bool operator !=(RouteStep left, RouteStep right) => !left.Equals(right);
    }

    /// <summary>
    /// 入力の列の書き方。空白で区切った字句を順に並べる。向きは全てローカル（画面）なので、部屋を回しても同じ列で同じ動きになる。
    /// <c>R20</c>・<c>L8</c>・<c>N10</c>（右・左・なしを Tick 数だけ）、後ろに <c>J</c> を付けるとジャンプを押したまま（<c>RJ12</c>）、
    /// <c>TU</c>・<c>TL</c>・<c>TR</c>（その 1 Tick に重力を画面の上・左・右へ切り替える。他は押さない）、<c>X</c>（やり直して、その Tick は何も押さずに進む）。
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
                switch (token)
                {
                    case "X":
                        steps.Add(new RouteStep(true, PlayerInput.None, 1));
                        continue;
                    case "TU":
                        steps.Add(new RouteStep(false, new PlayerInput(0, false, false, Turn.Up), 1));
                        continue;
                    case "TL":
                        steps.Add(new RouteStep(false, new PlayerInput(0, false, false, Turn.Left), 1));
                        continue;
                    case "TR":
                        steps.Add(new RouteStep(false, new PlayerInput(0, false, false, Turn.Right), 1));
                        continue;
                }

                var head = token[0];
                var rest = token.Substring(1);
                var jump = false;
                if (rest.Length > 0 && rest[0] == 'J')
                {
                    jump = true;
                    rest = rest.Substring(1);
                }

                int horizontal;
                switch (head)
                {
                    case 'R': horizontal = 1; break;
                    case 'L': horizontal = -1; break;
                    case 'N': horizontal = 0; break;
                    default:
                        error = $"未知の字句です: {token}";
                        return false;
                }

                if (!DataText.TryInt(rest, out var ticks) || ticks < 1 || ticks > MaxTicks)
                {
                    error = $"字句「{token}」の Tick 数は 1〜{MaxTicks.ToString(CultureInfo.InvariantCulture)} にします。";
                    return false;
                }

                steps.Add(new RouteStep(false, new PlayerInput(horizontal, jump), ticks));
            }

            if (steps.Count == 0)
            {
                error = "字句が 1 つもありません。";
                return false;
            }

            script = new RouteScript(steps.ToArray());
            return true;
        }

        /// <summary>1 Tick ずつの区間に展開する。</summary>
        public IEnumerable<RouteStep> Ticks()
        {
            foreach (var step in Steps)
            {
                for (var i = 0; i < step.Ticks; i++)
                {
                    yield return new RouteStep(step.Restart, step.Input, 1);
                }
            }
        }

        /// <summary>進行に当てる。クリアしたら残りを捨てて true。</summary>
        public bool Play(GravityRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            foreach (var step in Ticks())
            {
                if (run.Status == RunStatus.Cleared) { return true; }
                if (step.Restart) { run.Restart(); }
                run.Tick(step.Input);
            }

            return run.Status == RunStatus.Cleared;
        }

        public override string ToString()
        {
            var text = new StringBuilder();
            foreach (var step in Steps)
            {
                if (text.Length > 0) { text.Append(' '); }
                if (step.Restart)
                {
                    text.Append('X');
                    continue;
                }

                if (step.Input.Turn != Turn.None)
                {
                    text.Append(step.Input.Turn switch { Turn.Up => "TU", Turn.Left => "TL", _ => "TR" });
                    continue;
                }

                text.Append(step.Input.Horizontal switch { 1 => 'R', -1 => 'L', _ => 'N' });
                if (step.Input.Jump) { text.Append('J'); }
                text.Append(step.Ticks.ToString(CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }
    }

    /// <summary>解答（Data/Solutions.txt）。1 行に 1 部屋：<c>部屋の番号（1 から） 入力の列</c>。全ての部屋に 1 つずつ。</summary>
    public sealed class SolutionBook
    {
        private SolutionBook(RouteScript[] routes)
        {
            Routes = Array.AsReadOnly(routes);
        }

        public ReadOnlyCollection<RouteScript> Routes { get; }

        public static ParseResult<SolutionBook> Parse(string text, int rooms)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }
            var errors = new List<DataError>();
            var routes = new RouteScript?[rooms];
            var lines = DataText.Lines(text);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (DataText.IsBlankOrComment(line)) { continue; }
                var space = line.IndexOf(' ');
                if (space < 0 || !DataText.TryInt(line.Substring(0, space), out var number) || number < 1 || number > rooms)
                {
                    errors.Add(new DataError(i + 1, $"行の始めに部屋の番号（1〜{rooms.ToString(CultureInfo.InvariantCulture)}）を書きます。"));
                    continue;
                }

                if (routes[number - 1] != null)
                {
                    errors.Add(new DataError(i + 1, $"{number.ToString(CultureInfo.InvariantCulture)} 部屋目の解答が 2 つあります。"));
                    continue;
                }

                if (!RouteScript.TryParse(line.Substring(space + 1), out var route, out var error))
                {
                    errors.Add(new DataError(i + 1, error!));
                    continue;
                }

                routes[number - 1] = route;
            }

            for (var n = 0; n < rooms; n++)
            {
                if (routes[n] == null) { errors.Add(new DataError(lines.Length, $"{(n + 1).ToString(CultureInfo.InvariantCulture)} 部屋目の解答がありません。")); }
            }

            if (errors.Count > 0) { return ParseResult<SolutionBook>.Failure(errors); }
            var done = new RouteScript[rooms];
            for (var n = 0; n < rooms; n++) { done[n] = routes[n]!; }
            return ParseResult<SolutionBook>.Success(new SolutionBook(done));
        }
    }
}
