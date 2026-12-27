using System;
using System.Collections.Generic;
using Game.Core;
using Games100.Input;
using TileMotion;

namespace Game.App
{
    public enum AppScreen
    {
        Title,
        Playing,
        Paused,

        /// <summary>障害物に触れて試合が終わった。</summary>
        Result,
    }

    /// <summary>キーの代わりに Tick ごとの操作を決める操縦役（撮影・テスト用）。</summary>
    public interface IPilot
    {
        Command CommandFor(RunnerRun run);
    }

    /// <summary>
    /// 画面遷移と、プレイヤーの意図を Core へ渡す窓口（026 の SiegeFlow と同じ時刻の扱い）。
    /// <para>
    /// 時刻と Tick の対応：プレイを始めた（再開した）時刻を t0 とし、Tick n は区間 [t0 + (n-1)/60, t0 + n/60) を表す。
    /// 時刻 τ の押下は、τ を含む区間の Tick から効く（その前の Tick を先に進めてから押下を列に入れる）。
    /// </para>
    /// <para>
    /// 押下の列：1 Tick の操作は横（←→）と縦（ジャンプ・スライド）を 1 つずつ。列の先頭から順に取り、
    /// 同じ側の 2 つ目に当たったらそこで止めて次の Tick へ回す（押した順を崩さない。012 の知見）。
    /// </para>
    /// <para>
    /// シード：試合ごとに <c>firstSeed</c> から 1 ずつ進めた値を使う（再戦は必ず新しいシード。010 の知見）。
    /// 最高記録は起動している間だけ持つ。
    /// </para>
    /// <para>
    /// 画面と操作：操作は、受け取った時に出ていた画面にだけ効く。受け取った時の画面の版（<see cref="ScreenVersion"/>）が
    /// 当てる時と違う操作と、今の画面になる前の時刻の操作は捨てる。Tick を進める途中でぶつかっても、
    /// プレイ中に受け取った決定で結果を飛ばさない。解放の出来事は使っていないので、捨てて残る状態はない。
    /// </para>
    /// </summary>
    public sealed class RunnerFlow
    {
        /// <summary>1 フレームで進める Tick 数の上限。</summary>
        public const int MaxTicksPerFrame = 5;

        /// <summary>覚えておく押下の数の上限（連打で列が伸び続けないように、超えた分は捨てる）。</summary>
        public const int MaxPending = 8;

        /// <summary>ぶつかってから、遊ぶ操作と兼用のキーの決定を受け付けない長さ（Tick）の既定値。0.25 秒。</summary>
        public const int DefaultResultGuardTicks = 15;

        /// <summary>同じく上限。1 秒。</summary>
        public const int MaxResultGuardTicks = 60;

        private readonly RunRules _rules;
        private readonly List<RunMove> _pending = new();
        private bool _hasFocus = true;
        private double _focusedSince = double.NegativeInfinity;
        private int _nextSeed;
        private double _origin;
        private long _ticksDone;
        private double _resultSince;
        private readonly InputBoundary _boundary = new();
        private int _frameBudget = MaxTicksPerFrame;
        private FlowEvents _events;

        /// <param name="rules">検査済みの設定とチャンク。</param>
        /// <param name="firstSeed">最初の試合のシード。以後の試合は 1 ずつ進める。</param>
        /// <param name="resultGuardTicks">ぶつかってから、遊ぶ操作と兼用のキーの決定を受け付けない Tick 数。</param>
        public RunnerFlow(RunRules rules, int firstSeed, int resultGuardTicks = DefaultResultGuardTicks)
        {
            if (resultGuardTicks < 0 || resultGuardTicks > MaxResultGuardTicks)
            {
                throw new ArgumentOutOfRangeException(nameof(resultGuardTicks), resultGuardTicks, $"0〜{MaxResultGuardTicks} で指定してください。");
            }

            ResultGuardTicks = resultGuardTicks;
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _nextSeed = firstSeed;
        }

        public AppScreen Screen { get; private set; }

        /// <summary>画面が替わるたびに 1 進む番号。同じ種類の画面に戻っても、前とは違う値になる。</summary>
        public int ScreenVersion => _boundary.Version;

        /// <summary>
        /// ぶつかってから、遊ぶ操作と兼用のキーの決定（<see cref="IntentKind.SharedSubmit"/>）を受け付けない Tick 数。
        /// ぶつかった Tick から数え、ちょうどこの数だけ経った Tick から受け付ける。
        /// </summary>
        public int ResultGuardTicks { get; }

        public RunnerRun? Run { get; private set; }

        public RunRules Rules => _rules;

        /// <summary>起動してからの最高記録（m）。</summary>
        public long BestMeters { get; private set; }

        /// <summary>直前の試合で最高記録を更新した。</summary>
        public bool IsNewBest { get; private set; }

        /// <summary>設定されていれば、キーの代わりにこれで動かす（撮影・テスト用）。</summary>
        public IPilot? Pilot { get; set; }

        /// <summary>まだ Core へ渡していない押下の数。</summary>
        public int PendingCount => _pending.Count;

        /// <summary>操作を 1 つ当てる。</summary>
        /// <param name="intent">操作。</param>
        /// <param name="receivedOn">操作を受け取った時の <see cref="ScreenVersion"/>。当てる時の値ではない。</param>
        public void Apply(Intent intent, int receivedOn)
        {
            if (!_hasFocus || intent.Time < _focusedSince) { return; }
            AdvanceTo(intent.Time);
            if (!_boundary.Accept(receivedOn, intent.Time)) { return; }
            switch (intent.Kind)
            {
                case IntentKind.SharedSubmit when Screen == AppScreen.Result && intent.Time < _resultSince + ((double)ResultGuardTicks / Units.TickRate):
                    break;
                case IntentKind.Submit:
                case IntentKind.SharedSubmit:
                    if (Screen == AppScreen.Title || Screen == AppScreen.Result) { Begin(intent.Time); }
                    else if (Screen == AppScreen.Paused) { Resume(intent.Time); }
                    break;
                case IntentKind.TogglePause:
                    if (Screen == AppScreen.Playing) { SwitchTo(AppScreen.Paused, intent.Time); }
                    else if (Screen == AppScreen.Paused) { Resume(intent.Time); }
                    break;
                case IntentKind.Restart:
                    if (Screen == AppScreen.Paused || Screen == AppScreen.Result) { Begin(intent.Time); }
                    break;
                case IntentKind.BackToTitle:
                    if (Screen == AppScreen.Paused || Screen == AppScreen.Result)
                    {
                        Run = null;
                        SwitchTo(AppScreen.Title, intent.Time);
                    }

                    break;
                case IntentKind.Quit:
                    break;
                case IntentKind.Press:
                    // 一時停止・結果の間の押下は捨てる（再開した試合へ持ち越さない）。始めた（再開した）時刻ちょうどの押下も捨てる：
                    // Space は決定とジャンプの両方に割り当てているので、試合を始めた押下でそのまま跳ばない。
                    if (Screen == AppScreen.Playing && intent.Time > _origin && _pending.Count < MaxPending) { _pending.Add(intent.Move); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Kind, "未定義の操作です。");
            }
        }

        /// <summary>フォーカスを失うとプレイ中は一時停止する。戻っても自動では再開しない。</summary>
        public void SetFocus(bool focus, double now)
        {
            if (_hasFocus == focus) { return; }
            if (!double.IsFinite(now)) { throw new ArgumentOutOfRangeException(nameof(now)); }
            _hasFocus = focus;
            if (focus)
            {
                // 復帰後に届く古い入力を除く。結果画面の待ちの起点は動かさない。
                _focusedSince = Math.Max(_focusedSince, now);
                _boundary.Restore(now);
                return;
            }

            if (Screen == AppScreen.Playing) { SwitchTo(AppScreen.Paused, now); }
            _pending.Clear();
        }

        /// <summary>時刻 <paramref name="now"/> までの Tick を進め、フレームを終える。1 フレームに 1 回、入力をすべて反映した後に呼ぶ。</summary>
        public void Advance(double now)
        {
            if (_hasFocus) { AdvanceTo(now); }
            EndFrame();
        }

        /// <summary>時計で進めずにフレームを終える（撮影中など、Tick を直接進めるとき）。</summary>
        public void EndFrame() => _frameBudget = MaxTicksPerFrame;

        /// <summary>時刻と無関係に 1 Tick 進める（撮影・テスト用）。プレイ中でなければ何もしない。</summary>
        public void StepTick()
        {
            if (Screen != AppScreen.Playing) { return; }
            Step();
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
            var run = Run!;
            run.Step(Pilot?.CommandFor(run) ?? TakeCommand());
            _events |= (FlowEvents)((int)run.TakeEvents() << 1);
            if (!run.IsOver) { return; }
            IsNewBest = run.Meters > BestMeters;
            if (IsNewBest) { BestMeters = run.Meters; }
            SwitchTo(AppScreen.Result, LastTickTime);
        }

        /// <summary>列の先頭から、横と縦を 1 つずつ取る。同じ側の 2 つ目で止める。</summary>
        private Command TakeCommand()
        {
            var steer = Steer.None;
            var leap = Leap.None;
            while (_pending.Count > 0)
            {
                var move = _pending[0];
                if (move == RunMove.Left || move == RunMove.Right)
                {
                    if (steer != Steer.None) { break; }
                    steer = move == RunMove.Left ? Steer.Left : Steer.Right;
                }
                else
                {
                    if (leap != Leap.None) { break; }
                    leap = move == RunMove.Jump ? Leap.Jump : Leap.Slide;
                }

                _pending.RemoveAt(0);
            }

            return new Command(steer, leap);
        }

        private void AdvanceTo(double time)
        {
            if (Screen != AppScreen.Playing || !double.IsFinite(time)) { return; }
            var elapsed = ElapsedTicks(time);
            if (elapsed <= _ticksDone) { return; }

            // このフレームの残りの上限を超える区間は、手前を飛ばして直前の Tick だけを進める。
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && Screen == AppScreen.Playing)
            {
                _ticksDone++;
                _frameBudget--;
                Step();
            }
        }

        /// <summary>始めた（再開した）時刻から <paramref name="time"/> までに終わった Tick の数。</summary>
        private double ElapsedTicks(double time) => Math.Floor((time - _origin) * Units.TickRate);

        /// <summary>最後に進めた Tick の終わりの時刻。</summary>
        private double LastTickTime => _origin + ((double)_ticksDone / Units.TickRate);

        private void Begin(double time)
        {
            Run = new RunnerRun(_rules, _nextSeed);
            _nextSeed = unchecked(_nextSeed + 1);
            IsNewBest = false;
            _events |= FlowEvents.Started;
            Resume(time);
        }

        private void Resume(double time)
        {
            SwitchTo(AppScreen.Playing, time);
            _origin = time;
            _ticksDone = 0;
        }

        private void SwitchTo(AppScreen screen, double since)
        {
            _boundary.Change(since);
            Screen = screen;
            if (screen == AppScreen.Result) { _resultSince = since; }
            _pending.Clear();
        }
    }

    /// <summary>画面に反映する出来事。試合の出来事（<see cref="RunEvents"/>）に、試合の開始を足したもの。</summary>
    [Flags]
    public enum FlowEvents
    {
        None = 0,
        Started = 1,
        Steered = (int)RunEvents.Steered << 1,
        Jumped = (int)RunEvents.Jumped << 1,
        Slid = (int)RunEvents.Slid << 1,
        Landed = (int)RunEvents.Landed << 1,
        Crashed = (int)RunEvents.Crashed << 1,
        SpedUp = (int)RunEvents.SpedUp << 1,
    }
}
