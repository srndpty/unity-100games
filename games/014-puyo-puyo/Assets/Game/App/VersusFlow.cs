using System;
using Game.Core;
using Games100.Input;

namespace Game.App
{
    public enum AppScreen
    {
        Title,
        Playing,
        Paused,
        Result,
    }

    public enum PlayerAction
    {
        Left,
        Right,
        SoftDrop,
        RotateClockwise,
        RotateCounterClockwise,
    }

    public enum IntentKind
    {
        Press,
        Release,
        Submit,
        Pause,
        Restart,
        Title,
        Quit,
    }

    public readonly struct Intent
    {
        public Intent(IntentKind kind, PlayerAction action = default, int key = 0)
        {
            Kind = kind;
            Action = action;
            Key = key;
        }

        public IntentKind Kind { get; }
        public int Key { get; }

        public PlayerAction Action { get; }
    }

    /// <summary>画面遷移と、プレイヤーの操作を Core へ渡す窓口。実時間を固定 Tick へ変換する。</summary>
    public sealed class VersusFlow
    {
        public const int MaxTicksPerFrame = 5;

        private readonly ActionBindings[] _keys = new ActionBindings[(int)PlayerAction.RotateCounterClockwise + 1];
        private readonly SporeConfig _config;
        private readonly ShiftRepeater _repeater;
        private readonly int _cpuIntervalTicks;
        private readonly int _cpuMistakePercent;
        private CpuController? _cpu;
        private int _nextSeed;
        private double _elapsedTicks;
        private double _accountedTicks;
        private double _timeError;
        private bool _hasFocus = true;
        private FieldEvents _playerEvents;
        private FieldEvents _cpuEvents;

        public VersusFlow(SporeConfig config, int cpuIntervalTicks, int cpuMistakePercent, int repeatDelayTicks, int repeatIntervalTicks, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();
            _config = config.Copy();
            _repeater = new ShiftRepeater(repeatDelayTicks, repeatIntervalTicks);
            _cpuIntervalTicks = cpuIntervalTicks;
            _cpuMistakePercent = cpuMistakePercent;
            _nextSeed = seed;
            MatchFactory = matchSeed => new VersusMatch(_config, matchSeed);

            // 不正な CPU 設定は試合の開始を待たずに起動時に拒否する。
            _ = new CpuController(_config, seed, cpuIntervalTicks, cpuMistakePercent);
        }

        public AppScreen Screen { get; private set; }

        public int ScreenVersion { get; private set; }
        public VersusMatch? Match { get; private set; }

        /// <summary>遊んでいる試合のシード。</summary>
        public int MatchSeed { get; private set; }

        /// <summary>試合の作り方。撮影とテストが決まった盤面やペア列を渡すときに差し替える。</summary>
        public Func<int, VersusMatch> MatchFactory { get; set; }

        /// <summary>Unity の列を処理する。古い押下も物理状態だけ記録し、解放は必ず通す。</summary>
        public void ApplyReceived(Intent intent, int receivedOn)
        {
            var current = receivedOn == ScreenVersion;
            switch (intent.Kind)
            {
                case IntentKind.Press: Press(intent.Action, intent.Key, current); break;
                case IntentKind.Release: Release(intent.Action, intent.Key); break;
                case IntentKind.Submit when current: Submit(); break;
                case IntentKind.Pause when current: TogglePause(); break;
                case IntentKind.Restart when current: Restart(); break;
                case IntentKind.Title when current: BackToTitle(); break;
            }
        }

        /// <summary>決定。タイトルと結果画面では試合を始め、一時停止中は再開する。</summary>
        public void Submit()
        {
            if (!_hasFocus) { return; }
            switch (Screen)
            {
                case AppScreen.Title:
                case AppScreen.Result:
                    Begin();
                    break;
                case AppScreen.Paused:
                    Resume();
                    break;
            }
        }

        public void TogglePause()
        {
            if (!_hasFocus) { return; }
            if (Screen == AppScreen.Playing) { Pause(); }
            else if (Screen == AppScreen.Paused) { Resume(); }
        }

        /// <summary>新しいシードで試合をやり直す。一時停止中と結果画面でだけ受け付ける。</summary>
        public void Restart()
        {
            if (_hasFocus && (Screen == AppScreen.Paused || Screen == AppScreen.Result)) { Begin(); }
        }

        /// <summary>タイトルへ戻る。一時停止中と結果画面でだけ受け付ける。</summary>
        public void BackToTitle()
        {
            if (!_hasFocus || (Screen != AppScreen.Paused && Screen != AppScreen.Result)) { return; }
            ResetInput();
            Match = null;
            _cpu = null;
            SwitchTo(AppScreen.Title);
        }

        /// <summary>操作内のキー番号で記録し、回転も最初の有効な押下でだけ実行する。</summary>
        public void Press(PlayerAction action, int key = 0) => Press(action, key, true);

        private void Press(PlayerAction action, int key, bool current)
        {
            if (!_hasFocus || (uint)action >= _keys.Length) { return; }
            if (!_keys[(int)action].Press(key, current && Screen == AppScreen.Playing)) { return; }
            switch (action)
            {
                case PlayerAction.Left:
                    _repeater.Press(ShiftDirection.Left);
                    Perform(GameCommand.MoveLeft);
                    break;
                case PlayerAction.Right:
                    _repeater.Press(ShiftDirection.Right);
                    Perform(GameCommand.MoveRight);
                    break;
                case PlayerAction.SoftDrop:
                    Perform(GameCommand.SoftDropOn);
                    break;
                case PlayerAction.RotateClockwise:
                    Perform(GameCommand.RotateClockwise);
                    break;
                case PlayerAction.RotateCounterClockwise:
                    Perform(GameCommand.RotateCounterClockwise);
                    break;
            }
        }

        /// <summary>キーを離す。</summary>
        public void Release(PlayerAction action, int key = 0)
        {
            if (!_hasFocus || (uint)action >= _keys.Length || !_keys[(int)action].Release(key)) { return; }
            switch (action)
            {
                case PlayerAction.Left:
                    _repeater.Release(ShiftDirection.Left);
                    break;
                case PlayerAction.Right:
                    _repeater.Release(ShiftDirection.Right);
                    break;
                case PlayerAction.SoftDrop:
                    Perform(GameCommand.SoftDropOff);
                    break;
            }
        }

        /// <summary>プレイヤーの盤面へ操作を渡す。プレイ中でなければ受け付けない。</summary>
        public bool Perform(GameCommand command)
        {
            if (!_hasFocus || Screen != AppScreen.Playing) { return false; }
            var accepted = Match!.Player.Apply(command);
            Collect();
            return accepted;
        }

        /// <summary>フォーカスを失うと一時停止する。戻っても自動では再開しない。</summary>
        public void SetFocus(bool focus)
        {
            if (_hasFocus == focus) { return; }
            _hasFocus = focus;
            if (focus) { return; }
            if (Screen == AppScreen.Playing) { Pause(); }
            for (var i = 0; i < _keys.Length; i++) { _keys[i].Reset(); }
        }

        /// <summary>実時間を進める。処理落ちしても1回で進める Tick 数には上限がある。</summary>
        public void Advance(double seconds)
        {
            // 待ち時間を設定し直したフレームの経過時間には操作より前の時間が入っているので、長押しの計測に数えない。
            var repeats = !_repeater.TakeRestarted();
            if (Screen != AppScreen.Playing || !double.IsFinite(seconds) || seconds <= 0) { return; }

            // 小さい時間の加算でも Tick を取りこぼさないよう、累積の丸め誤差を補償する。
            var elapsed = seconds * SporeConfig.TickRate;
            if (!double.IsFinite(elapsed)) { elapsed = MaxTicksPerFrame; }
            var whole = Math.Floor(elapsed);
            var increment = Math.Min(whole, MaxTicksPerFrame) + (elapsed - whole) - _timeError;
            var total = _elapsedTicks + increment;
            _timeError = (total - _elapsedTicks) - increment;
            _elapsedTicks = total;
            var accounted = Math.Floor(total);
            var count = (int)Math.Min(MaxTicksPerFrame, accounted - _accountedTicks);
            _accountedTicks = accounted;
            for (var i = 0; i < count && Screen == AppScreen.Playing; i++) { Step(repeats); }
        }

        /// <summary>1 Tick 進める。プレイ中でなければ何もしない。</summary>
        public void StepTick() => Step(repeats: true);

        /// <summary>前回の呼び出し以降にプレイヤーの盤面で起きた出来事を取り出す。</summary>
        public FieldEvents TakePlayerEvents()
        {
            var events = _playerEvents;
            _playerEvents = FieldEvents.None;
            return events;
        }

        /// <summary>前回の呼び出し以降に CPU の盤面で起きた出来事を取り出す。</summary>
        public FieldEvents TakeCpuEvents()
        {
            var events = _cpuEvents;
            _cpuEvents = FieldEvents.None;
            return events;
        }

        private void Step(bool repeats)
        {
            if (Screen != AppScreen.Playing) { return; }
            var shift = repeats ? _repeater.Tick() : null;
            if (shift != null) { Perform(shift == ShiftDirection.Left ? GameCommand.MoveLeft : GameCommand.MoveRight); }
            _cpu!.Tick(Match!.Cpu);
            Match.Tick();
            Collect();
        }

        private void SwitchTo(AppScreen screen)
        {
            Screen = screen;
            ScreenVersion++;
        }

        private void Begin()
        {
            MatchSeed = _nextSeed;
            _nextSeed = unchecked(_nextSeed + 1);
            Match = MatchFactory(MatchSeed);
            _cpu = new CpuController(_config, Match.CpuSeed, _cpuIntervalTicks, _cpuMistakePercent);
            SwitchTo(AppScreen.Playing);
            ResetInput();
            _playerEvents = FieldEvents.None;
            _cpuEvents = FieldEvents.None;
            Collect();
        }

        private void Pause()
        {
            SwitchTo(AppScreen.Paused);
            ResetInput();
        }

        private void Resume()
        {
            SwitchTo(AppScreen.Playing);
            ResetInput();
        }

        // 押しっぱなしのキーを次の画面へ持ち越さない。
        private void ResetInput()
        {
            for (var i = 0; i < _keys.Length; i++) { _keys[i].Invalidate(); }
            _repeater.Clear();
            Match?.Player.Apply(GameCommand.SoftDropOff);
            _elapsedTicks = 0;
            _accountedTicks = 0;
            _timeError = 0;
        }

        private void Collect()
        {
            _playerEvents |= Match!.Player.TakeEvents();
            _cpuEvents |= Match.Cpu.TakeEvents();
            if (!Match.IsOver || Screen != AppScreen.Playing) { return; }
            SwitchTo(AppScreen.Result);
            ResetInput();
        }
    }
}
