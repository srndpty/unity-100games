using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Play,
        Paused,
        StageClear,
        Result,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        Slow,
        Ping,
        Assist,
        Debug,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Collision,
        Ping,
        StageClear,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 画面遷移と入力。入力には起きた時刻と受け取った時点の画面の版を持たせ、
    /// その時刻を含む Tick に当てる。押下・解放は画面が変わっても渡し、
    /// 単発の操作だけを古い画面のものとして捨てる。同時刻の入力は投入順に当てる。
    /// </summary>
    /// <summary>受け付けた反響ピン 1 回の記録：鳴らした Tick・問・向きと、返りの音（遅れと大きさ）。</summary>
    public readonly struct PingRecord
    {
        public PingRecord(long tick, int stage, int yaw, EchoReturn echo)
        {
            Tick = tick;
            Stage = stage;
            Yaw = yaw;
            Echo = echo;
        }

        public long Tick { get; }

        public int Stage { get; }

        public int Yaw { get; }

        public EchoReturn Echo { get; }
    }

    public sealed class EchoFlow
    {
        private readonly EchoConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<PingRecord> _pingsForSound = new();
        private readonly List<PingRecord> _pingLog = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private int _nextSeed;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _pendingYaw;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _stageClearWait = -1;
        private int _lastCollisions;

        public EchoFlow(EchoConfig config, FlowSettings settings, ISaveStore store, int firstSeed)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _nextSeed = firstSeed;
            HasSave = store.TryRead(out _, out _) == SaveReadStatus.Loaded;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public EchoRun? Run { get; private set; }

        public bool HasSave { get; private set; }

        public string? Notice { get; private set; }

        /// <summary>補助表示（方向と距離）。既定はオフ。</summary>
        public bool Assist { get; private set; }

        /// <summary>音響モデルの数値表示。</summary>
        public bool DebugCues { get; private set; }

        public long Tick => _tick;

        public int TickRate => _settings.TickRate;

        /// <summary>ゆっくり歩くキーを押しているか（足音を小さくする）。</summary>
        public bool Slow => IsHeld(FlowKey.Slow);

        /// <summary>受け付けた反響ピンの記録（試合ごとに 0 から）。操縦役が返りの音を「聞く」ために読む。</summary>
        public IReadOnlyList<PingRecord> PingLog => _pingLog;

        /// <summary>問をクリアしたときの自動保存の成功数・失敗数（試合ごとに 0 から）。</summary>
        public int AutoSaves { get; private set; }

        public int AutoSaveFailures { get; private set; }

        public EchoConfig Config => _config.Copy();

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(HasSave),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.StageClear => Texts.StageClearItems,
            FlowScreen.Result => Texts.ResultItems,
            _ => Array.Empty<string>(),
        };

        public void Start(double now)
        {
            _startTime = now;
            _tick = 0;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Key,
                Key = key,
                Down = down,
                Source = source,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>マウス視点の回転量（yaw 単位）。Tick の中で累積する。</summary>
        public void Look(double time, int yawDelta)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Look,
                X = yawDelta,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void MenuClick(double time, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.MenuClick,
                X = index,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void FocusLost()
        {
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _pendingYaw = 0;
            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        /// <summary>
        /// 音声の出力が作り直された。音を手掛かりに進むので、遊んでいる間なら一時停止にして知らせる
        /// （ためた入力・押している状態はフォーカス喪失と同じく捨てる）。
        /// </summary>
        public void AudioReset()
        {
            var playing = Screen == FlowScreen.Play;
            FocusLost();
            if (playing)
            {
                Notice = "音声の出力が変わったので一時停止しました。";
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        /// <summary>
        /// 時刻まで Tick を進める。1 フレームに進めるのは上限まで。超えた区間は時計の原点だけを
        /// ずらして飛ばし（Tick の番号は実際に進めた分だけ）、飛ばした区間の押下・視点・クリックは当てず、
        /// 解放は当てて押している状態を保つ（092 の SandFlow と同じ）。
        /// </summary>
        public void Advance(double now)
        {
            var due = (long)Math.Floor((now - _startTime) * _settings.TickRate) - _tick;
            if (due > _settings.MaxTicksPerFrame)
            {
                _startTime += (due - _settings.MaxTicksPerFrame) / (double)_settings.TickRate;
                SkipInputsBefore(TimeOf(_tick));
                due = _settings.MaxTicksPerFrame;
            }

            for (var i = 0; i < due; i++)
            {
                StepOneTick();
            }
        }

        public void StepOneTick()
        {
            var tickEnd = TimeOf(_tick + 1);
            var ping = false;
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                ping |= Apply(input);
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                // クリアした Tick に Core は次の問の開始位置へ移る。クリア画面までの待ちでは Core を進めない
                // （押しているキーで歩かせず、次の問の時計も進めない。自動保存と同じ状態のまま渡す）。
                if (_stageClearWait <= 0)
                {
                    StepRun(ping);
                }

                _pendingYaw = 0;

                if (_stageClearWait > 0)
                {
                    _stageClearWait--;
                    if (_stageClearWait == 0)
                    {
                        _stageClearWait = -1;
                        SetScreen(Run.Finished ? FlowScreen.Result : FlowScreen.StageClear);
                    }
                }
            }
            else if (Screen != FlowScreen.Play)
            {
                MenuRepeat();
            }

            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        /// <summary>
        /// 前に取り出してから受け付けた反響ピン（Ping の出来事と同じ順）。受け付けた時点の問・向き・返りを持つので、
        /// 1 フレームに数回鳴っても、同じ Tick に次の問へ移っても、それぞれの返りを正しく扱える。
        /// </summary>
        public List<PingRecord> TakePings()
        {
            var taken = new List<PingRecord>(_pingsForSound);
            _pingsForSound.Clear();
            return taken;
        }

        private void StepRun(bool ping)
        {
            var run = Run!;
            var intent = new MoveIntent(
                Axis(FlowKey.Up, FlowKey.Down),
                Axis(FlowKey.Right, FlowKey.Left),
                _pendingYaw,
                IsHeld(FlowKey.Slow),
                ping);
            run.Step(intent);
            if (run.TotalCollisions > _lastCollisions)
            {
                _lastCollisions = run.TotalCollisions;
                _events.Add(FlowEvent.Collision);
            }

            if (run.PingThisTick is { } accepted)
            {
                // Step の後の Run は、同じ Tick にゴールへ着くと次の問の初期状態になっている。受け付けた時点の値を使う。
                var record = new PingRecord(_tick, accepted.Stage, accepted.Yaw, accepted.Echo);
                _events.Add(FlowEvent.Ping);
                _pingsForSound.Add(record);
                _pingLog.Add(record);
            }

            if (run.JustClearedStage)
            {
                _events.Add(FlowEvent.StageClear);
                if (SaveNow())
                {
                    AutoSaves++;
                }
                else
                {
                    AutoSaveFailures++;
                }

                _stageClearWait = Math.Max(1, _settings.StageClearDelayTicks);
            }
        }

        private void SkipInputsBefore(double until)
        {
            while (_queue.Count > 0 && _queue[0].Time < until)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind != InputKind.Key)
                {
                    // 視点とクリックは飛ばした区間の分を当てない。
                    continue;
                }

                var id = (input.Key, input.Source);
                if (input.Down)
                {
                    // 押したことは覚えるが、離して押し直すまで効かせない。
                    _held.Add(id);
                    _stale.Add(id);
                }
                else
                {
                    _held.Remove(id);
                    _stale.Remove(id);
                }
            }
        }

        public bool SaveNow()
        {
            if (Run == null)
            {
                return false;
            }

            if (!_store.TryWrite(SaveCodec.Encode(Run, _config), out var failure))
            {
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            HasSave = true;
            Notice = "保存しました。";
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private int Axis(FlowKey positive, FlowKey negative) =>
            (IsHeld(positive) ? 1 : 0) - (IsHeld(negative) ? 1 : 0);

        private bool IsHeld(FlowKey key)
        {
            foreach (var (heldKey, source) in _held)
            {
                if (heldKey == key && !_stale.Contains((heldKey, source)))
                {
                    return true;
                }
            }

            return false;
        }

        private void SortQueue() => _queue.Sort((a, b) =>
        {
            var byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Seq.CompareTo(b.Seq);
        });

        private bool Apply(Input input)
        {
            switch (input.Kind)
            {
                case InputKind.Look:
                    if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        _pendingYaw += input.X;
                    }

                    return false;
                case InputKind.MenuClick:
                    if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length)
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    return false;
                default:
                    return ApplyKey(input);
            }
        }

        private bool ApplyKey(Input input)
        {
            var id = (input.Key, input.Source);
            if (!input.Down)
            {
                _held.Remove(id);
                _stale.Remove(id);
                return false;
            }

            if (!_held.Add(id))
            {
                return false;
            }

            if (input.Version != _screenVersion)
            {
                _stale.Add(id);
                return false;
            }

            if (Screen == FlowScreen.Play)
            {
                switch (input.Key)
                {
                    case FlowKey.Back:
                        SetScreen(FlowScreen.Paused);
                        break;
                    case FlowKey.Ping:
                        return true;
                    case FlowKey.Assist:
                        Assist = !Assist;
                        Notice = Assist ? "補助表示を出しました。" : null;
                        break;
                    case FlowKey.Debug:
                        DebugCues = !DebugCues;
                        break;
                }
            }
            else
            {
                switch (input.Key)
                {
                    case FlowKey.Up:
                    case FlowKey.Down:
                        _menuHeldDirection = input.Key == FlowKey.Up ? -1 : 1;
                        MoveCursor(_menuHeldDirection);
                        break;
                    case FlowKey.Confirm:
                        ConfirmMenu();
                        break;
                    case FlowKey.Back:
                        if (Screen == FlowScreen.HowTo)
                        {
                            SetScreen(FlowScreen.Title);
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (Screen == FlowScreen.Paused)
                        {
                            SetScreen(FlowScreen.Play);
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                }
            }

            return false;
        }

        private void MoveCursor(int delta)
        {
            var items = CurrentItems;
            if (items.Length == 0)
            {
                return;
            }

            Cursor = (Cursor + delta + items.Length) % items.Length;
            _menuRepeatTick = 0;
            _events.Add(FlowEvent.MenuMove);
        }

        private void MenuRepeat()
        {
            if (_menuHeldDirection == 0)
            {
                return;
            }

            var key = _menuHeldDirection < 0 ? FlowKey.Up : FlowKey.Down;
            if (!IsHeld(key))
            {
                _menuHeldDirection = 0;
                return;
            }

            _menuRepeatTick++;
            if (_menuRepeatTick >= _settings.RepeatDelayTicks &&
                (_menuRepeatTick - _settings.RepeatDelayTicks) % _settings.RepeatIntervalTicks == 0)
            {
                var items = CurrentItems;
                if (items.Length > 0)
                {
                    Cursor = (Cursor + _menuHeldDirection + items.Length) % items.Length;
                    _events.Add(FlowEvent.MenuMove);
                }
            }
        }

        private void ConfirmMenu()
        {
            _events.Add(FlowEvent.MenuConfirm);
            switch (Screen)
            {
                case FlowScreen.Title:
                    var choice = CurrentItems[Cursor];
                    if (choice == "つづきから")
                    {
                        LoadWorld();
                    }
                    else if (choice == "最初から")
                    {
                        NewWorld();
                    }
                    else
                    {
                        SetScreen(FlowScreen.HowTo);
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else if (Cursor == 1)
                    {
                        SaveNow();
                    }
                    else if (SaveNow())
                    {
                        Run = null;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.StageClear:
                    Notice = null;
                    SetScreen(FlowScreen.Play);
                    break;
                case FlowScreen.Result:
                    if (Cursor == 0)
                    {
                        NewWorld();
                    }
                    else
                    {
                        Run = null;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void ResetRecords()
        {
            _pingLog.Clear();
            _pingsForSound.Clear();
            AutoSaves = 0;
            AutoSaveFailures = 0;
        }

        private void NewWorld()
        {
            ResetRecords();
            Run = new EchoRun(_config, _nextSeed);
            _nextSeed++;
            _lastCollisions = 0;
            _stageClearWait = -1;
            Notice = null;
            SetScreen(FlowScreen.Play);
        }

        private void LoadWorld()
        {
            var status = _store.TryRead(out var content, out var failure);
            if (status != SaveReadStatus.Loaded)
            {
                Notice = status == SaveReadStatus.Missing
                    ? "セーブデータがありません。"
                    : $"セーブデータを読めません：{failure}";
                HasSave = false;
                return;
            }

            if (!SaveCodec.TryDecode(content, _config, out var run, out var reason))
            {
                Notice = $"セーブデータを読めません：{reason}";
                return;
            }

            ResetRecords();
            Run = run;
            _lastCollisions = run!.TotalCollisions;
            _stageClearWait = -1;
            Notice = null;
            _events.Add(FlowEvent.Loaded);
            SetScreen(run.Finished ? FlowScreen.Result : FlowScreen.Play);
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Cursor = 0;
            _screenVersion++;
            _stale.Clear();
            foreach (var id in _held)
            {
                _stale.Add(id);
            }

            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        private enum InputKind
        {
            Key,
            Look,
            MenuClick,
        }

        private struct Input
        {
            public double Time;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public int X;
            public int Version;
            public long Seq;
        }
    }
}
