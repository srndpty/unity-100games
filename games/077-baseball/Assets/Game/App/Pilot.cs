using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 人の席の操縦役（撮影・テスト・遊べるかの検証）：人と同じキーの意図で投げ・打つ。
    /// 打つときは矢印を押して離してカーソルを球の通過点（＋ずれ）へ寄せ、時機（＋ずれ）に Space を送る。
    /// 投げるときは 1/2/3 と矢印で球種とコースを選んで Space、ゲージの頂点（＋ずれ）でもう一度 Space。
    /// 送ったキーは全て、次の <see cref="Step"/> で Flow の記録を受付番号で引いて、狙った効き方（選択・向き・命令の受理）を確かめる。
    /// 試合が終わったら <see cref="Finish"/> で残りを照合する（069・071・073）。1 試合専用：別の試合に替わったら失敗に数えて止まる。
    /// </summary>
    public sealed class Pilot
    {
        public const int PurposePitch = 20;
        public const int PurposeBat = 21;

        private const int HeldLeft = 1;
        private const int HeldRight = 2;
        private const int HeldUp = 4;
        private const int HeldDown = 8;

        private readonly BallFlow _flow;
        private readonly PilotSkill _skill;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;
        private readonly List<Pending> _pending = new();
        private int _match = -1;
        private bool _stopped;
        private int _held;
        private HalfInning _half;
        private int _planFor = -1;
        private PilotPitch _pitch;
        private int _swingFor = -1;
        private SwingPlan _swing;

        public Pilot(BallFlow flow, PilotSkill? skill = null)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _skill = skill ?? PilotSkill.Standard;
            _failuresView = _failures.AsReadOnly();
        }

        /// <summary>送ったキーの数。</summary>
        public int Sent { get; private set; }

        /// <summary>照合を終えたキーの数（受理・失敗とも）。</summary>
        public int Verified { get; private set; }

        /// <summary>受理を照合した投球の開始・スイングの数。</summary>
        public int Pitches { get; private set; }

        public int Swings { get; private set; }

        /// <summary>受理を照合したリリース（ゲージを止めた）の数。上限で自動に投げた球は数えない。</summary>
        public int Releases { get; private set; }

        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>失敗がなく、送ったキーを全て照合した。</summary>
        public bool Clean => _failures.Count == 0 && _pending.Count == 0 && Sent == Verified;

        /// <summary>前に送ったキーを照合し、人の番なら次のキーを送る。1 フレームに 1 回、<see cref="BallFlow.Advance"/> の前に呼ぶ。</summary>
        public void Step()
        {
            Check();
            if (_stopped || _flow.Screen != FlowScreen.Playing || _flow.Game == null) { return; }
            if (_match < 0)
            {
                _match = _flow.MatchNumber;
                _half = _flow.Game.Half;
            }
            else if (_match != _flow.MatchNumber)
            {
                _stopped = true;
                _failures.Add($"1 試合専用の操縦役が別の試合（{_flow.MatchNumber}）に替わった（操作し始めた試合 {_match}）");
                return;
            }

            var game = _flow.Game;
            if (game.IsFinished) { return; }
            if (game.Half != _half)
            {
                // Flow は攻守の替わり目で押している矢印を忘れる。こちらも押し直しから始める。
                _half = game.Half;
                _held = 0;
            }

            if (_flow.HumanBats) { Bat(game); }
            else { Pitch(game); }
        }

        /// <summary>試合の後：残りを照合する（照合できなければ失敗に数える）。</summary>
        public void Finish()
        {
            Check();
            foreach (var p in _pending) { Fail(p, "届かずに試合が終わった"); }
            _pending.Clear();
        }

        private void Bat(BallGame game)
        {
            var target = FieldLayout.ZoneCenter;
            if (game.Phase == BallPhase.InFlight)
            {
                if (_swingFor != game.PitchNumber)
                {
                    _swingFor = game.PitchNumber;
                    _swing = Plan(game);
                }

                target = _swing.Aim;
            }

            var speed = game.Config.CursorSpeed;
            var want = 0;
            if (game.Phase != BallPhase.InFlight || game.SwingTick < 0)
            {
                if (game.Cursor.X < target.X - (speed / 2)) { want |= HeldRight; }
                else if (game.Cursor.X > target.X + (speed / 2)) { want |= HeldLeft; }
                if (game.Cursor.Y < target.Y - (speed / 2)) { want |= HeldUp; }
                else if (game.Cursor.Y > target.Y + (speed / 2)) { want |= HeldDown; }
            }

            foreach (var (bit, key) in _arrows)
            {
                if ((want & bit) == (_held & bit)) { continue; }
                _held ^= bit;
                var (x, y) = Steer(_held);
                var press = (want & bit) != 0;
                Send(new Pending(InputEffect.Steered, CommandKind.None, key, default, default, x, y), press ? Intent.Press(key, _flow.InputVersion) : Intent.Release(key, _flow.InputVersion));
            }

            if (_flow.CanSwing && _swingFor == game.PitchNumber && _swing.Swing && game.PhaseTick >= _swing.SwingTick)
            {
                Send(new Pending(InputEffect.Command, CommandKind.Swing, InputKey.Confirm, default, default, 0, 0), Intent.Press(InputKey.Confirm, _flow.InputVersion));
            }
        }

        private void Pitch(BallGame game)
        {
            if (_pending.Count > 0) { return; }
            if (_flow.CanStartPitch)
            {
                if (_planFor != game.PitchNumber + 1)
                {
                    _planFor = game.PitchNumber + 1;
                    _pitch = PlanPitch(game);
                }

                if (_flow.SelectedKind != _pitch.Kind)
                {
                    Send(new Pending(InputEffect.Selected, CommandKind.None, InputKey.Kind, _pitch.Kind, _flow.SelectedCourse, 0, 0), Intent.Press(InputKey.Kind, (int)_pitch.Kind, _flow.InputVersion, double.NaN));
                    return;
                }

                var course = _flow.SelectedCourse;
                if (course != _pitch.Course)
                {
                    var key = course.Column < _pitch.Course.Column ? InputKey.Right
                        : course.Column > _pitch.Course.Column ? InputKey.Left
                        : course.Row < _pitch.Course.Row ? InputKey.Up : InputKey.Down;
                    var (dx, dy) = key switch { InputKey.Right => (1, 0), InputKey.Left => (-1, 0), InputKey.Up => (0, 1), _ => (0, -1) };
                    Send(new Pending(InputEffect.Selected, CommandKind.None, key, _pitch.Kind, course.Move(dx, dy), 0, 0), Intent.Press(key, _flow.InputVersion));
                    return;
                }

                Send(new Pending(InputEffect.Command, CommandKind.StartPitch, InputKey.Confirm, _pitch.Kind, _pitch.Course, 0, 0), Intent.Press(InputKey.Confirm, _flow.InputVersion));
                return;
            }

            if (_flow.CanRelease && _planFor == game.PitchNumber && game.PhaseTick >= _pitch.ReleaseTick)
            {
                Send(new Pending(InputEffect.Command, CommandKind.Release, InputKey.Confirm, default, default, 0, 0), Intent.Press(InputKey.Confirm, _flow.InputVersion));
            }
        }

        private PilotPitch PlanPitch(BallGame game)
        {
            var random = RandomSeries.Derive(game.Seed, game.PitchNumber + 1, PurposePitch);
            var kind = (PitchKind)random.Next(3);
            var course = random.Chance(_skill.StrikePercent)
                ? new Course(random.Range(-1, 1), random.Range(-1, 1))
                : new Course(random.Chance(50) ? -2 : 2, random.Range(-1, 1));
            var tick = Math.Max(1, game.Config.GaugeRiseTicks + random.Range(-_skill.ReleaseError, _skill.ReleaseError));
            return new PilotPitch(kind, course, tick);
        }

        private SwingPlan Plan(BallGame game)
        {
            var flight = game.Flight!.Value;
            var random = RandomSeries.Derive(game.Seed, game.PitchNumber, PurposeBat);
            var swing = random.Chance(flight.IsStrike ? _skill.SwingPercent : _skill.ChasePercent);
            var aim = new Vec2i(
                IntMath.Clamp(flight.Arrival.X + random.Range(-_skill.AimError, _skill.AimError), FieldLayout.CursorMinX, FieldLayout.CursorMaxX),
                IntMath.Clamp(flight.Arrival.Y + random.Range(-_skill.AimError, _skill.AimError), FieldLayout.CursorMinY, FieldLayout.CursorMaxY));
            var tick = flight.Ticks - game.Config.SwingDelay + random.Range(-_skill.TimingError, _skill.TimingError);
            return new SwingPlan(swing, aim, 0, Math.Max(1, tick));
        }

        private void Send(Pending pending, Intent intent)
        {
            Sent++;
            var ticket = _flow.Enqueue(intent);
            if (ticket == 0)
            {
                Fail(pending, "列があふれて捨てられた");
                return;
            }

            _pending.Add(pending.With(ticket, _flow.MatchNumber));
        }

        private void Check()
        {
            if (_pending.Count == 0 || _flow.QueuedIntents > 0) { return; }
            foreach (var p in _pending)
            {
                if (_flow.Find(p.Ticket) is not InputRecord r)
                {
                    Fail(p, "届かず（当てる前に捨てられた）");
                    continue;
                }

                if (r.Match != p.Match || r.Key != p.Key || r.Effect != p.Effect || r.Command != p.Command)
                {
                    Fail(p, $"取り違え {r}");
                    continue;
                }

                if (p.Effect == InputEffect.Command && r.Refusal != Refusal.Ok)
                {
                    Fail(p, $"拒否 {r}");
                    continue;
                }

                if ((p.Effect == InputEffect.Selected || p.Command == CommandKind.StartPitch) && (r.Kind != p.Kind || r.Course != p.Course))
                {
                    Fail(p, $"取り違え {r}");
                    continue;
                }

                if (p.Effect == InputEffect.Steered && (r.SteerX != p.SteerX || r.SteerY != p.SteerY))
                {
                    Fail(p, $"向きの取り違え {r}");
                    continue;
                }

                if (p.Command == CommandKind.StartPitch) { Pitches++; }
                if (p.Command == CommandKind.Swing) { Swings++; }
                if (p.Command == CommandKind.Release) { Releases++; }
                Verified++;
            }

            _pending.Clear();
        }

        private void Fail(Pending p, string reason)
        {
            _failures.Add($"{p.Key} {p.Effect} {p.Command}: {reason}");
            Verified++;
        }

        private static (int X, int Y) Steer(int held) =>
            (((held & HeldRight) != 0 ? 1 : 0) - ((held & HeldLeft) != 0 ? 1 : 0), ((held & HeldUp) != 0 ? 1 : 0) - ((held & HeldDown) != 0 ? 1 : 0));

        private static readonly (int Bit, InputKey Key)[] _arrows =
        {
            (HeldLeft, InputKey.Left), (HeldRight, InputKey.Right), (HeldUp, InputKey.Up), (HeldDown, InputKey.Down),
        };

        private readonly struct PilotPitch
        {
            public PilotPitch(PitchKind kind, Course course, int releaseTick)
            {
                Kind = kind;
                Course = course;
                ReleaseTick = releaseTick;
            }

            public PitchKind Kind { get; }
            public Course Course { get; }
            public int ReleaseTick { get; }
        }

        private readonly struct Pending
        {
            public Pending(InputEffect effect, CommandKind command, InputKey key, PitchKind kind, Course course, int steerX, int steerY, int ticket = 0, int match = 0)
            {
                Effect = effect;
                Command = command;
                Key = key;
                Kind = kind;
                Course = course;
                SteerX = steerX;
                SteerY = steerY;
                Ticket = ticket;
                Match = match;
            }

            public InputEffect Effect { get; }
            public CommandKind Command { get; }
            public InputKey Key { get; }
            public PitchKind Kind { get; }
            public Course Course { get; }
            public int SteerX { get; }
            public int SteerY { get; }
            public int Ticket { get; }
            public int Match { get; }

            public Pending With(int ticket, int match) => new(Effect, Command, Key, Kind, Course, SteerX, SteerY, ticket, match);
        }
    }

    /// <summary>操縦役の腕前（ずれの大きさと振る割合）。</summary>
    public sealed class PilotSkill
    {
        public PilotSkill(int aimError, int timingError, int swingPercent, int chasePercent, int strikePercent, int releaseError)
        {
            AimError = aimError;
            TimingError = timingError;
            SwingPercent = swingPercent;
            ChasePercent = chasePercent;
            StrikePercent = strikePercent;
            ReleaseError = releaseError;
        }

        /// <summary>人に近い腕前（測定と遊べるかの検証の基準）。</summary>
        public static PilotSkill Standard { get; } = new(90, 3, 85, 20, 70, 3);

        public int AimError { get; }
        public int TimingError { get; }
        public int SwingPercent { get; }
        public int ChasePercent { get; }
        public int StrikePercent { get; }
        public int ReleaseError { get; }
    }
}
