using TileMotion;

namespace Game.Core
{
    /// <summary>ゲームの操作に使うキー。物理キーからこれへの写しは App が行う。</summary>
    public enum GameKey { Space, F, J, Up, Down, Left, Right }

    /// <summary>
    /// ミニゲームの規則。キーを対象の種類に写し（自分の操作でないキーは null）、
    /// 演奏のイベントを購読して画面に出す状態を持つ。規則どうしは状態を共有しない。
    /// </summary>
    public abstract class Minigame : IBeatListener
    {
        protected Minigame(Chart chart) => Chart = chart;

        public abstract GameKind Kind { get; }
        public Chart Chart { get; }

        /// <summary>今の拍の番号（通し）。まだなら -1。</summary>
        public int Beat { get; private set; } = -1;

        public int Bar { get; private set; } = -1;

        public static Minigame Create(Chart chart) => chart.Kind switch
        {
            GameKind.Mimic => new MimicGame(chart),
            GameKind.Hold => new HoldGame(chart),
            GameKind.Side => new SideGame(chart),
            GameKind.Pose => new PoseGame(chart),
            _ => new OffbeatGame(chart),
        };

        /// <summary>キーの押下（down）・解放をこのゲームの対象の種類に写す。このゲームで使わなければ null。</summary>
        public abstract TargetKind? Map(GameKey key, bool down);

        public void OnBeat(in TimelineEvent e)
        {
            if (e.Kind == TimelineKind.Beat) { Beat = e.Value; }
            if (e.Kind == TimelineKind.Bar) { Bar = e.Value; }
            React(in e);
        }

        public virtual void OnJudged(in Judgement judgement)
        {
        }

        internal void MixInto(ref StateHash hash)
        {
            hash.Mix((int)Kind);
            hash.Mix(Beat);
            hash.Mix(Bar);
            MixState(ref hash);
        }

        protected abstract void React(in TimelineEvent e);

        protected abstract void MixState(ref StateHash hash);
    }

    /// <summary>真似る：合図の小節で手本を聞き、1〜2 小節後の同じ位置で Space を押す。</summary>
    public sealed class MimicGame : Minigame
    {
        public enum Phase { Idle, Listen, Repeat }

        public MimicGame(Chart chart)
            : base(chart)
        {
        }

        public override GameKind Kind => GameKind.Mimic;

        public Phase Now { get; private set; }

        /// <summary>この小節で聞いた手本の数。</summary>
        public int Heard { get; private set; }

        public override TargetKind? Map(GameKey key, bool down) => key == GameKey.Space && down ? TargetKind.Tap : null;

        protected override void React(in TimelineEvent e)
        {
            if (e.Kind == TimelineKind.Bar)
            {
                Heard = 0;
                Now = Chart.BarHasCue(e.Value) ? Phase.Listen : Chart.BarHasTarget(e.Value) ? Phase.Repeat : Phase.Idle;
            }
            else if (e.Kind == TimelineKind.Cue)
            {
                Heard++;
            }
        }

        protected override void MixState(ref StateHash hash)
        {
            hash.Mix((int)Now);
            hash.Mix(Heard);
        }
    }

    /// <summary>溜める：合図の 1 拍後に Space を押し、離す対象で離す。</summary>
    public sealed class HoldGame : Minigame
    {
        public HoldGame(Chart chart)
            : base(chart)
        {
        }

        public override GameKind Kind => GameKind.Hold;

        /// <summary>合図を聞いて、押すのを待っている。</summary>
        public bool Ready { get; private set; }

        /// <summary>押す対象を取って、離すのを待っている。</summary>
        public bool Holding { get; private set; }

        public override TargetKind? Map(GameKey key, bool down) =>
            key == GameKey.Space ? down ? TargetKind.Tap : TargetKind.Release : null;

        public override void OnJudged(in Judgement judgement)
        {
            var kind = Chart.Targets[judgement.Target].Kind;
            if (kind == TargetKind.Tap)
            {
                Ready = false;
                Holding = judgement.IsHit;
            }
            else
            {
                Holding = false;
            }
        }

        protected override void React(in TimelineEvent e)
        {
            if (e.Kind == TimelineKind.Cue) { Ready = true; }
        }

        protected override void MixState(ref StateHash hash)
        {
            hash.Mix(Ready);
            hash.Mix(Holding);
        }
    }

    /// <summary>左右：1 拍前の合図の側を F（左）・J（右）で打つ。</summary>
    public sealed class SideGame : Minigame
    {
        public SideGame(Chart chart)
            : base(chart)
        {
        }

        public override GameKind Kind => GameKind.Side;

        /// <summary>最後に来た合図の側（まだなければ null）。</summary>
        public TargetKind? Incoming { get; private set; }

        /// <summary>最後に打ち返した側（まだなければ null）。</summary>
        public TargetKind? Returned { get; private set; }

        public override TargetKind? Map(GameKey key, bool down) => !down ? null : key switch
        {
            GameKey.F => TargetKind.Left,
            GameKey.J => TargetKind.Right,
            _ => null,
        };

        public override void OnJudged(in Judgement judgement)
        {
            if (judgement.IsHit) { Returned = Chart.Targets[judgement.Target].Kind; }
        }

        protected override void React(in TimelineEvent e)
        {
            if (e.Kind == TimelineKind.Cue) { Incoming = e.CueKind; }
        }

        protected override void MixState(ref StateHash hash)
        {
            hash.Mix(Incoming is { } incoming ? (int)incoming : -1);
            hash.Mix(Returned is { } returned ? (int)returned : -1);
        }
    }

    /// <summary>ポーズ：1 小節前の合図と同じ向きの矢印を押す。</summary>
    public sealed class PoseGame : Minigame
    {
        public PoseGame(Chart chart)
            : base(chart)
        {
        }

        public override GameKind Kind => GameKind.Pose;

        /// <summary>最後に見せた向き（合図）。</summary>
        public TargetKind? Called { get; private set; }

        /// <summary>最後に取った向き。</summary>
        public TargetKind? Posed { get; private set; }

        public override TargetKind? Map(GameKey key, bool down) => !down ? null : key switch
        {
            GameKey.Up => TargetKind.Up,
            GameKey.Down => TargetKind.Down,
            GameKey.Left => TargetKind.PoseLeft,
            GameKey.Right => TargetKind.PoseRight,
            _ => null,
        };

        public override void OnJudged(in Judgement judgement)
        {
            if (judgement.IsHit) { Posed = Chart.Targets[judgement.Target].Kind; }
        }

        protected override void React(in TimelineEvent e)
        {
            if (e.Kind == TimelineKind.Cue) { Called = e.CueKind; }
        }

        protected override void MixState(ref StateHash hash)
        {
            hash.Mix(Called is { } called ? (int)called : -1);
            hash.Mix(Posed is { } posed ? (int)posed : -1);
        }
    }

    /// <summary>裏拍：表拍のクリックの間、8 分の裏で Space を押す。休止の間も拍は続く。</summary>
    public sealed class OffbeatGame : Minigame
    {
        public OffbeatGame(Chart chart)
            : base(chart)
        {
        }

        public override GameKind Kind => GameKind.Offbeat;

        public bool Resting { get; private set; }
        public int Bpm { get; private set; }

        public override TargetKind? Map(GameKey key, bool down) => key == GameKey.Space && down ? TargetKind.Tap : null;

        protected override void React(in TimelineEvent e)
        {
            switch (e.Kind)
            {
                case TimelineKind.Tempo:
                    Bpm = e.Value;
                    break;
                case TimelineKind.RestBegin:
                    Resting = true;
                    break;
                case TimelineKind.RestEnd:
                    Resting = false;
                    break;
                default:
                    break;
            }
        }

        protected override void MixState(ref StateHash hash)
        {
            hash.Mix(Resting);
            hash.Mix(Bpm);
        }
    }
}
