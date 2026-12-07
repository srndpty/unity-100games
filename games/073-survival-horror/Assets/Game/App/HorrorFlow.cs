using System;
using Game.Core;
using TileMotion;

namespace Game.App
{
    public enum AppScreen
    {
        Title,

        /// <summary>操作説明。決定で試合を始める。</summary>
        Briefing,

        Playing,
        Paused,

        /// <summary>試合の結果（脱出・体力 0・時間切れ）。決定で新しい試合を始める。</summary>
        Result,
    }

    /// <summary>キーの代わりに Tick ごとの入力を決める操縦役（撮影・テスト用）。人と同じく窓口（<see cref="PlayerView"/>）だけを読む。</summary>
    public interface IPilot
    {
        PlayerInput InputFor(PlayerView view);
    }

    /// <summary>
    /// 画面遷移と、プレイヤーの意図を Core へ渡す窓口（030 の WardFlow と同じ時刻の扱い）。
    /// <para>
    /// 時刻と Tick の対応：プレイを始めた（再開した）時刻を t0 とし、Tick n は区間 [t0 + (n-1)/60, t0 + n/60) を表す。
    /// 時刻 τ の入力は、τ を含む区間の Tick から効く（その前の Tick を先に進めてから入力を反映する）。
    /// 進めた Tick で画面が変わった（試合が終わった）ら、その入力と、同じフレームの残りの入力は前の画面で押したものなので当てない
    /// （061。死ぬ前に押した R が結果の画面の「やり直す」にならない）。入力で画面を移した（タイトル → 操作説明など）ときは残りも当てる。
    /// </para>
    /// <para>
    /// 1 フレームの処理量：<see cref="Apply"/> と <see cref="Advance"/> は 1 フレームで合わせて <see cref="MaxTicksPerFrame"/> Tick までしか
    /// 進めない。上限を超えた区間は飛ばすが、入力は起きた順にすべて反映する。
    /// </para>
    /// <para>シード：試合ごとに <c>firstSeed</c> から 1 ずつ進めた値を使う（再戦は必ず新しいシード）。</para>
    /// </summary>
    public sealed class HorrorFlow
    {
        /// <summary>1 フレームで進める Tick 数の上限。</summary>
        public const int MaxTicksPerFrame = 5;

        /// <summary>取り出されずにためておく聞こえた音の上限（超えたら古いものから捨てる）。</summary>
        public const int MaxHeardMarks = 64;

        private readonly HorrorConfig _config;
        private readonly Func<Mansion> _createMansion;
        private readonly HeldControls _held = new();
        private bool _hasFocus = true;
        private int _nextSeed;
        private double _origin;
        private double _resumedAt = double.NegativeInfinity;
        private long _ticksDone;
        private long _playedBase;
        private long _dropped;
        private bool _staleFrame;
        private string _toast = string.Empty;
        private readonly System.Collections.Generic.List<HeardMark> _heard = new();
        private int _frameBudget = MaxTicksPerFrame;
        private FlowEvents _events;

        /// <param name="config">設定（検証して複製する）。</param>
        /// <param name="firstSeed">最初の試合のシード。以後の試合は 1 ずつ進める。</param>
        /// <param name="createMansion">試合ごとに洋館を作る関数（既定は本番の洋館）。</param>
        public HorrorFlow(HorrorConfig config, int firstSeed, Func<Mansion>? createMansion = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();
            _config = config.Copy();
            _nextSeed = firstSeed;
            _createMansion = createMansion ?? Mansion.Manor;
        }

        public AppScreen Screen { get; private set; }

        public MansionRun? Match { get; private set; }

        /// <summary>今の試合の窓口（試合がなければ null）。画面はこれだけを読む。</summary>
        public PlayerView? View => Match?.View;

        /// <summary>設定されていれば、キー入力の代わりにこれで動かす（撮影・テスト用）。</summary>
        public IPilot? Pilot { get; set; }

        /// <summary>何試合目か（タイトルから始めた試合も再戦も 1 つずつ数える）。描画の更新の判定に使う。</summary>
        public int MatchNumber { get; private set; }

        /// <summary>
        /// 今の試合で遊んだ時間（Tick 単位の実時間）。一時停止・結果・フォーカス喪失・タイトルは含まない。
        /// 処理落ちで飛ばした区間（<see cref="DroppedTicks"/>）も含むので、試合の中の時間（<c>Match.Ticks</c>）とは
        /// 「<see cref="PlayedTicks"/> = <c>Match.Ticks</c> + <see cref="DroppedTicks"/>」の関係になる。
        /// </summary>
        public long PlayedTicks => _playedBase + _ticksDone;

        /// <summary>今の試合で、1 フレームの上限を超えて飛ばした（試合を進めなかった）Tick 数。</summary>
        public long DroppedTicks => _dropped;

        /// <summary>今の試合の設定（複製）。</summary>
        public HorrorConfig Config => _config.Copy();

        public void Apply(Intent intent)
        {
            if (!_hasFocus || _staleFrame) { return; }
            var before = Screen;
            AdvanceTo(intent.Time);
            if (Screen != before)
            {
                _staleFrame = true;
                return;
            }
            switch (intent.Kind)
            {
                case IntentKind.Submit:
                    if (Screen == AppScreen.Title) { SwitchTo(AppScreen.Briefing); }
                    else if (Screen == AppScreen.Briefing || Screen == AppScreen.Result) { Begin(intent.Time); }
                    else if (Screen == AppScreen.Paused) { Resume(intent.Time); }
                    break;
                case IntentKind.TogglePause:
                    if (Screen == AppScreen.Playing) { SwitchTo(AppScreen.Paused); }
                    else if (Screen == AppScreen.Paused) { Resume(intent.Time); }
                    break;
                case IntentKind.Restart:
                    if (Screen == AppScreen.Paused || Screen == AppScreen.Result) { Begin(intent.Time); }
                    break;
                case IntentKind.BackToTitle:
                    if (Screen == AppScreen.Paused || Screen == AppScreen.Result || Screen == AppScreen.Briefing)
                    {
                        Match = null;
                        SwitchTo(AppScreen.Title);
                    }

                    break;
                case IntentKind.Quit:
                    break;
                case IntentKind.ControlDown:
                    // 押しっぱなしのキーを一時停止・結果の後へ持ち越さないよう、プレイ中に押したものだけを数える。
                    // 再開・開始と同じ押下（R の「やり直す」と「装填」など、1 つのキーが 2 つの意図になったもの）も数えない。
                    if (Screen == AppScreen.Playing && intent.Time > _resumedAt) { _held.Press(intent.Control, intent.Key); }
                    break;
                case IntentKind.ControlUp:
                    _held.Release(intent.Control, intent.Key);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Kind, "未定義の操作です。");
            }
        }

        /// <summary>フォーカスを失うとプレイ中は一時停止し、押しているキーと押下の印を消す。戻っても自動では再開しない。</summary>
        public void SetFocus(bool focus)
        {
            _hasFocus = focus;
            if (focus) { return; }
            if (Screen == AppScreen.Playing) { SwitchTo(AppScreen.Paused); }
            _held.Clear();
        }

        /// <summary>時刻 <paramref name="now"/> までの Tick を進め、フレームを終える。1 フレームに 1 回、入力をすべて反映した後に呼ぶ。</summary>
        public void Advance(double now)
        {
            if (_hasFocus) { AdvanceTo(now); }
            EndFrame();
        }

        /// <summary>時計で進めずにフレームを終える（撮影中など、Tick を直接進めるとき）。</summary>
        public void EndFrame()
        {
            _frameBudget = MaxTicksPerFrame;
            _staleFrame = false;
        }

        /// <summary>時刻と無関係に 1 Tick 進める（撮影・テスト用）。プレイ中でなければ何もしない。</summary>
        public void StepTick()
        {
            if (Screen != AppScreen.Playing) { return; }
            _playedBase++;
            Step();
        }

        /// <summary>
        /// 前回の呼び出し以降で最後に出た知らせ（なければ空）を取り出す。Tick ごとに、その Tick の出来事と操作の結果から決めるので、
        /// 1 フレームに複数の Tick を進めても、拒否の理由が後の Tick で消えない。
        /// </summary>
        public string TakeToast()
        {
            var toast = _toast;
            _toast = string.Empty;
            return toast;
        }

        /// <summary>
        /// 前回の呼び出し以降の Tick に聞こえた音（聞こえた Tick 付き）を <paramref name="into"/> に足して空にする。
        /// 窓口の <see cref="PlayerView.Heard"/> はその Tick の音だけなので、1 フレームに数 Tick 進めると最後の Tick 以外の音を描けない。
        /// </summary>
        public void TakeHeard(System.Collections.Generic.List<HeardMark> into)
        {
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.AddRange(_heard);
            _heard.Clear();
        }

        /// <summary>前回の呼び出し以降に起きた出来事を取り出す。</summary>
        public FlowEvents TakeEvents()
        {
            var events = _events;
            _events = FlowEvents.None;
            return events;
        }

        private void Step()
        {
            var match = Match!;
            var input = Pilot != null ? Pilot.InputFor(match.View) : _held.Take();
            match.Tick(input);
            var events = match.TakeEvents();
            _events |= (FlowEvents)((long)events << FlowEventsShift);
            var toast = Texts.Toast(events, match.View.Actions);
            if (toast.Length > 0) { _toast = toast; }
            var heard = match.View.Heard;
            for (var i = 0; i < heard.Count; i++)
            {
                if (_heard.Count == MaxHeardMarks) { _heard.RemoveAt(0); }
                _heard.Add(new HeardMark(match.Ticks, heard[i].Kind, heard[i].Angle));
            }
            if (match.IsOver) { SwitchTo(AppScreen.Result); }
        }

        private void AdvanceTo(double time)
        {
            if (Screen != AppScreen.Playing || !double.IsFinite(time)) { return; }
            var elapsed = Math.Floor((time - _origin) * Units.TickRate);
            if (elapsed <= _ticksDone) { return; }

            // このフレームの残りの上限を超える区間は、手前を飛ばして直前の Tick だけを進める。
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget)
            {
                _dropped += target - _frameBudget - _ticksDone;
                _ticksDone = target - _frameBudget;
            }
            while (_ticksDone < target && Screen == AppScreen.Playing)
            {
                _ticksDone++;
                _frameBudget--;
                Step();
            }
        }

        private void Begin(double time)
        {
            Match = new MansionRun(_config, _createMansion(), _nextSeed);
            _nextSeed = unchecked(_nextSeed + 1);
            MatchNumber++;
            _playedBase = 0;
            _ticksDone = 0;
            _dropped = 0;
            _toast = string.Empty;
            _heard.Clear();
            _events |= FlowEvents.Started;
            Resume(time);
        }

        private void Resume(double time)
        {
            SwitchTo(AppScreen.Playing);
            _playedBase += _ticksDone;
            _origin = time;
            _resumedAt = time;
            _ticksDone = 0;
        }

        private void SwitchTo(AppScreen screen)
        {
            if (Screen != screen) { _events |= FlowEvents.ScreenChanged; }
            Screen = screen;
            _held.Clear();
        }

        private const int FlowEventsShift = 2;
    }

    /// <summary>聞こえた音の印（聞こえた Tick と、種類・向き）。</summary>
    public readonly struct HeardMark
    {
        public HeardMark(long tick, SoundKind kind, int angle)
        {
            Tick = tick;
            Kind = kind;
            Angle = angle;
        }

        public long Tick { get; }

        public SoundKind Kind { get; }

        public int Angle { get; }

        public override string ToString() => $"{Tick}:{Kind}@{Angle}";
    }

    /// <summary>画面に反映する出来事。試合の出来事（<see cref="HorrorEvents"/>）に、試合の開始と画面の切り替えを足したもの。</summary>
    [Flags]
    public enum FlowEvents : long
    {
        None = 0,
        Started = 1,
        ScreenChanged = 1 << 1,
        Step = (long)HorrorEvents.Step << 2,
        Gunshot = (long)HorrorEvents.Gunshot << 2,
        Empty = (long)HorrorEvents.Empty << 2,
        Hit = (long)HorrorEvents.Hit << 2,
        Kill = (long)HorrorEvents.Kill << 2,
        Damaged = (long)HorrorEvents.Damaged << 2,
        Healed = (long)HorrorEvents.Healed << 2,
        Picked = (long)HorrorEvents.Picked << 2,
        KeyPicked = (long)HorrorEvents.KeyPicked << 2,
        DoorOpened = (long)HorrorEvents.DoorOpened << 2,
        DoorClosed = (long)HorrorEvents.DoorClosed << 2,
        DoorUnlocked = (long)HorrorEvents.DoorUnlocked << 2,
        ReloadStarted = (long)HorrorEvents.ReloadStarted << 2,
        Reloaded = (long)HorrorEvents.Reloaded << 2,
        Refused = (long)HorrorEvents.Refused << 2,
        Spotted = (long)HorrorEvents.Spotted << 2,
        Heard = (long)HorrorEvents.Heard << 2,
        Escaped = (long)HorrorEvents.Escaped << 2,
        Died = (long)HorrorEvents.Died << 2,
        TimeUp = (long)HorrorEvents.TimeUp << 2,
    }
}
