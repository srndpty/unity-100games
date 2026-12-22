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
        Flight,
        Victory,
        Paused,
        Result,

        /// <summary>既存のセーブを上書きしてよいかを確かめる。</summary>
        OverwriteConfirm,

        /// <summary>保存していない進行を捨ててよいかを確かめる。</summary>
        DiscardConfirm,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        ThrottleUp,
        ThrottleDown,
        ThrustToggle,
        Warp1,
        Warp2,
        Warp3,
        Prediction,
        Retry,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Goal,
        Crash,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 画面遷移と入力。入力には時刻と画面の版を持たせ、同時刻は投入順に当てる。
    /// </summary>
    public sealed class OrbitFlow
    {
        /// <summary>条件を満たし続ける必要のある Tick 数（5 秒）。</summary>
        public const int HoldTicks = 300;

        private readonly OrbitConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly SaveSlot _slot;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private Spacecraft?[] _records;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _holdCount;

        /// <summary>最後に読めた既存のセーブ。「つづきから」を選ぶまで、今の進行とは関わらない。</summary>
        private SavedWorld? _saved;

        /// <summary>最後の読み込みで届いた文字列そのもの（拒否したときも。無い・読めないなら null）。</summary>
        private string? _readText;

        /// <summary>失っても困らない進行（始めた・続けた時点か、最後に保存できた時点のセーブの文字列）。</summary>
        private string _keptContent = "";

        private FlowScreen _confirmFrom;
        private int _confirmRow;
        private string _confirmYes = "";
        private string? _confirmNotice;
        private bool _leaveAfterSave;

        /// <summary>上書きの確認で説明した相手。確認を開いたときに決め、決定で読み直した相手と比べる。</summary>
        private (ExistingSave Existing, string? Text) _overwriteTarget;

        /// <summary>最後に保存できなかった理由の案内（墜落など、ほかの案内と区別する）。</summary>
        private string? _saveFailure;

        private bool _resaved;
        private bool _reread;

        public OrbitFlow(OrbitConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _records = new Spacecraft?[config.MissionCount];
            Ship = new Spacecraft(config);
            _slot = new SaveSlot(store);
            KeepCurrent();
            ReadTitleSave();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public int Mission { get; private set; }

        public Spacecraft Ship { get; private set; }

        public int ThrottlePermille { get; private set; } = 1000;

        public bool ThrustOn { get; private set; }

        public int Warp { get; private set; } = 1;

        public bool ShowPrediction { get; private set; } = true;

        internal ISaveStore Store => _store;

        /// <summary>最後の保存（自動・手動）が、失敗したか既存のセーブを守るために書かなかった。保存できるまで残る。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _slot.Existing == ExistingSave.Valid;

        public ExistingSave Existing => _slot.Existing;

        /// <summary>
        /// 無い・読めないと見ていたのに、後から読めたセーブがある（今の進行とは関わりがない）。
        /// 続きから始めるか、上書きを確かめて書けるまで守る。
        /// </summary>
        public bool FoundSave { get; private set; }

        /// <summary>達成したが、まだファイルに入っていないミッションの数。</summary>
        public int UnsavedRecords { get; private set; }

        /// <summary>今タイトルへ戻ると失う進行があるか。符号化して比べるので、離れる操作のときだけ使う。</summary>
        public bool HasUnsaved => !string.Equals(Encode(), _keptContent, StringComparison.Ordinal);

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = "";

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public int TotalFlightTicks { get; private set; }

        public VictoryLap? Lap { get; private set; }

        public int HoldCount => _holdCount;

        public OrbitConfig Config => _config.Copy();

        public int MissionCount => _records.Length;

        public Spacecraft? RecordAt(int mission) => _records[mission]?.Clone();

        private int NextMission => Array.IndexOf(_records, null);

        public bool AllCleared => NextMission < 0;

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => _reread ? Texts.RereadItems : Texts.TitleItems(_slot.Existing),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.Result => SaveFailed ? Texts.UnsavedItems : _resaved ? Texts.ResavedItems : Texts.ResultItems,
            FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm => Texts.ConfirmItems(_confirmYes),
            _ => Array.Empty<string>(),
        };

        /// <summary>先頭の行が、済んだ操作（保存の再試行・読み直し）の結果になっている。続けて押しても何も起きない。</summary>
        public bool ShowsDoneRow => _resaved || _reread;

        /// <summary>画面か項目が替わるたびに進む番号。</summary>
        public int MenuVersion => _screenVersion;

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
            if (Screen == FlowScreen.Flight)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        public void Advance(double now)
        {
            var due = (long)Math.Floor((now - _startTime) * _settings.TickRate) - _tick;
            if (due > _settings.MaxTicksPerFrame)
            {
                _startTime += (due - _settings.MaxTicksPerFrame) / (double)_settings.TickRate;
                var until = TimeOf(_tick);
                while (_queue.Count > 0 && _queue[0].Time < until)
                {
                    var input = _queue[0];
                    _queue.RemoveAt(0);
                    if (input.Kind == InputKind.Key)
                    {
                        if (input.Down)
                        {
                            var id = (input.Key, input.Source);
                            _held.Add(id);
                            _stale.Add(id);
                        }
                        else
                        {
                            Apply(input);
                        }
                    }
                }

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
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                Apply(input);
            }

            if (Screen == FlowScreen.Flight)
            {
                if (IsHeld(FlowKey.ThrottleUp))
                {
                    ThrottlePermille = Math.Min(1000, ThrottlePermille + 20);
                }

                if (IsHeld(FlowKey.ThrottleDown))
                {
                    ThrottlePermille = Math.Max(0, ThrottlePermille - 20);
                }

                if (Ship.Stopped || (Ship.Tick == 0 && (!ThrustOn || ThrottlePermille == 0)))
                {
                    _tick++;
                    return;
                }

                var turn = (IsHeld(FlowKey.Left) ? 1 : 0) - (IsHeld(FlowKey.Right) ? 1 : 0);
                for (var i = 0; i < Warp && TotalFlightTicks < int.MaxValue && !Ship.Stopped && Screen == FlowScreen.Flight; i++)
                {
                    Ship.Step(new FlightIntent(turn, ThrottlePermille, ThrustOn));
                    TotalFlightTicks++;
                    CheckMission();
                }

                if (TotalFlightTicks == int.MaxValue && Screen == FlowScreen.Flight)
                {
                    Notice = "飛行時間の上限です。保存してタイトルへ戻り、最初から開始してください。";
                }
            }
            else if (Screen == FlowScreen.Victory)
            {
                var lap = Lap!;
                var wasComplete = lap.Complete;
                lap.Advance();
                if (!wasComplete && lap.Complete)
                {
                    _events.Add(FlowEvent.Goal);
                }
            }
            else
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
        /// 確かめずに書けるときだけ保存する（達成時の自動保存）。書けなければ進行を持ったまま知らせ、確認の画面は開かない。
        /// 次に試すのは、次の達成か、プレイヤーが保存を選んだとき。
        /// 確認の画面では、答えを待っている相手と進行を変えないように、読み書きも知らせもせず false を返す。
        /// </summary>
        public bool SaveNow()
        {
            if (InConfirm)
            {
                return false;
            }

            if (!KnowsSave)
            {
                ReadSave();
            }

            return _slot.NeedsConfirm || FoundSave
                ? RejectSave(Texts.AutosaveHeld(_slot.Existing, _slot.ExistingReason))
                : Write(confirmed: false);
        }

        private void CheckMission()
        {
            if (Ship.Stopped)
            {
                _events.Add(FlowEvent.Crash);
                Notice = Ship.Crashed ? "地表に衝突しました。R でリトライ。" : "飛行範囲外です。R でリトライ。";
                ThrustOn = false;
                return;
            }

            if (Missions.Satisfied(Mission, Ship.Elements()))
            {
                _holdCount++;
                if (_holdCount >= HoldTicks)
                {
                    _records[Mission] = Ship.Clone();
                    UnsavedRecords++;
                    ThrustOn = false;
                    Notice = null;
                    Lap = new VictoryLap(Ship, _settings.LapTicks);
                    SetScreen(FlowScreen.Victory);
                    SaveNow();
                }
            }
            else
            {
                _holdCount = 0;
            }
        }

        private void ResetShip()
        {
            Ship = new Spacecraft(_config);
            ThrottlePermille = 1000;
            ThrustOn = false;
            Warp = 1;
            _holdCount = 0;
        }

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

        private void Apply(Input input)
        {
            if (input.Kind == InputKind.MenuClick)
            {
                if (Screen != FlowScreen.Flight && input.Version == _screenVersion &&
                    input.X >= 0 && input.X < CurrentItems.Length)
                {
                    Cursor = input.X;
                    ConfirmMenu();
                }

                return;
            }

            var id = (input.Key, input.Source);
            if (!input.Down)
            {
                _held.Remove(id);
                _stale.Remove(id);
                return;
            }

            if (!_held.Add(id))
            {
                return;
            }

            if (input.Version != _screenVersion)
            {
                _stale.Add(id);
                return;
            }

            if (Screen == FlowScreen.Victory)
            {
                if (input.Key == FlowKey.Confirm && Lap!.Complete)
                {
                    Lap = null;
                    if (AllCleared)
                    {
                        SetScreen(FlowScreen.Result);
                    }
                    else
                    {
                        Mission = NextMission;
                        ResetShip();
                        SetScreen(FlowScreen.Flight);
                    }
                }

                return;
            }

            if (Screen == FlowScreen.Flight)
            {
                switch (input.Key)
                {
                    case FlowKey.ThrustToggle:
                        ThrustOn = !Ship.Stopped && !ThrustOn;
                        if (ThrustOn && Ship.Tick == 0)
                        {
                            Notice = null;
                        }

                        break;
                    case FlowKey.Warp1:
                        Warp = 1;
                        break;
                    case FlowKey.Warp2:
                        Warp = 5;
                        break;
                    case FlowKey.Warp3:
                        Warp = 20;
                        break;
                    case FlowKey.Prediction:
                        ShowPrediction = !ShowPrediction;
                        break;
                    case FlowKey.Retry:
                        BeginInputEpoch();
                        ResetShip();
                        Notice = null;
                        break;
                    case FlowKey.Back:
                        SetScreen(FlowScreen.Paused);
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
                    case FlowKey.Left when InConfirm:
                    case FlowKey.Right when InConfirm:
                        // 確認の項目は横に並ぶ
                        MoveCursor(input.Key == FlowKey.Left ? -1 : 1);
                        break;
                    case FlowKey.Confirm:
                        ConfirmMenu();
                        break;
                    case FlowKey.Back:
                        if (Screen == FlowScreen.HowTo)
                        {
                            ToTitle();
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (Screen == FlowScreen.Paused)
                        {
                            SetScreen(FlowScreen.Flight);
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (InConfirm)
                        {
                            CancelConfirm();
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                }
            }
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
            if (ShowsDoneRow && Cursor == 0)
            {
                return;
            }

            _events.Add(FlowEvent.MenuConfirm);
            switch (Screen)
            {
                case FlowScreen.Title:
                    var choice = CurrentItems[Cursor];
                    if (choice == Texts.Continue)
                    {
                        LoadWorld();
                    }
                    else if (choice == Texts.Reread)
                    {
                        // 読めたら、押した行を結果に替えて残す。続けて押しても「つづきから」に当たらない
                        ToTitle();
                        _reread = HasSave;
                    }
                    else if (choice == Texts.NewGame)
                    {
                        NewWorld();
                    }
                    else
                    {
                        SetScreen(FlowScreen.HowTo);
                    }

                    break;
                case FlowScreen.HowTo:
                    ToTitle();
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Flight);
                    }
                    else if (Cursor == 3)
                    {
                        RequestTitle();
                    }
                    else
                    {
                        RequestSave(leave: Cursor == 2);
                    }

                    break;
                case FlowScreen.OverwriteConfirm:
                    if (Cursor == 0)
                    {
                        CancelConfirm();
                    }
                    else
                    {
                        ConfirmOverwrite();
                    }

                    break;
                case FlowScreen.DiscardConfirm:
                    if (Cursor == 0)
                    {
                        CancelConfirm();
                    }
                    else
                    {
                        Discard();
                    }

                    break;
                case FlowScreen.Result:
                    if (SaveFailed)
                    {
                        if (Cursor == 0)
                        {
                            RequestSave(leave: false);
                        }
                        else
                        {
                            RequestTitle();
                        }

                        break;
                    }

                    if (Cursor == CurrentItems.Length - 1)
                    {
                        ToTitle();
                    }
                    else
                    {
                        NewWorld();
                    }

                    break;
            }
        }

        private void NewWorld()
        {
            _records = new Spacecraft?[_config.MissionCount];
            Mission = 0;
            TotalFlightTicks = 0;
            Notice = _slot.NeedsConfirm || FoundSave ? Texts.HoldingFromStart : null;
            ResetShip();
            KeepCurrent();
            SetScreen(FlowScreen.Flight);
        }

        private void LoadWorld()
        {
            ToTitle();
            if (_saved == null)
            {
                Notice ??= "セーブデータがありません。";
                return;
            }

            // 読んだものをそのまま今の進行にして手放す（可変の機体を、既存のセーブの写しと共有しない）
            _records = _saved.Records;
            Mission = _saved.Mission;
            Ship = _saved.Ship;
            TotalFlightTicks = _saved.FlightTicks;
            _saved = null;
            FoundSave = false;
            Warp = 1;
            ThrustOn = false;
            ThrottlePermille = 1000;
            _holdCount = 0;
            Notice = null;
            KeepCurrent();
            _events.Add(FlowEvent.Loaded);
            SetScreen(AllCleared ? FlowScreen.Result : FlowScreen.Flight);
        }

        // ---- 既存のセーブ ----

        /// <summary>
        /// 既存のセーブを読み直す（書かない・今の進行を変えない）。前に「無い・読めない」と見たセーブが読めたら <see cref="FoundSave"/> を立てる。
        /// </summary>
        private void ReadSave()
        {
            var notReadBefore = _slot.Existing == ExistingSave.Missing || _slot.NeedsConfirm;
            _saved = null;
            _readText = null;
            if (_slot.Load<SavedWorld>(Decode, out var saved) == ExistingSave.Valid)
            {
                _saved = saved;
            }

            FoundSave = _saved != null && (FoundSave || notReadBefore);
        }

        private bool Decode(string content, out SavedWorld value, out string reason)
        {
            _readText = content;
            var ok = SaveCodec.TryDecode(
                content, _config, out var records, out var mission, out var ship, out var flightTicks, out reason);
            value = ok ? new SavedWorld(records!, mission, ship!, flightTicks) : null!;
            return ok;
        }

        /// <summary>既存のセーブが、起動から読めていたか、自分で続けた・書いたもの。読み直しも確認も要らない（単一ライターの前提）。</summary>
        private bool KnowsSave => _slot.Existing == ExistingSave.Valid && !FoundSave;

        /// <summary>タイトルに入るたびに読み直し、読めない理由か、読めるようになったことを知らせる。</summary>
        private void ReadTitleSave()
        {
            ReadSave();
            Notice = _slot.NeedsConfirm ? Texts.CannotRead(_slot.Existing, _slot.ExistingReason)
                : FoundSave ? Texts.FoundOnTitle(_saved!)
                : null;
        }

        /// <summary>タイトルへ。今の進行は、保存したか、捨てると確かめたもの。</summary>
        private void ToTitle()
        {
            KeepCurrent();
            ReadTitleSave();
            SetScreen(FlowScreen.Title);
        }

        // ---- 今の進行の保存 ----

        /// <summary>今の進行のうち、保存の対象（達成・次の再開点・合計時間）。達成の演出中は次の発射台、墜落後はその発射台から再開する。</summary>
        private SavedWorld Checkpoint()
        {
            var next = Screen == FlowScreen.Victory && !AllCleared;
            return new SavedWorld(
                _records, next ? NextMission : Mission, Ship.Stopped || next ? new Spacecraft(_config) : Ship, TotalFlightTicks);
        }

        private string Encode()
        {
            var world = Checkpoint();
            return SaveCodec.Encode(_config, world.Records, world.Mission, world.Ship, world.FlightTicks);
        }

        /// <summary>今の進行を、失っても困らないものとして覚える。</summary>
        private void KeepCurrent()
        {
            _keptContent = Encode();
            UnsavedRecords = 0;
            SaveFailed = false;
        }

        /// <summary>
        /// 手動の保存（「保存する」「保存してタイトルへ」「保存を再試行」）。読めなければ書かず、
        /// 壊れている・消えた・別のセーブが現れたときは上書きの確認を開く。
        /// </summary>
        private void RequestSave(bool leave)
        {
            var before = (_slot.Existing, _readText);
            if (!KnowsSave)
            {
                ReadSave();
            }

            if ((_slot.Existing, _readText) != before && Notice == _saveFailure)
            {
                // 前に保存できなかったときと相手が変わったので、その理由はもう当てはまらない
                Notice = null;
            }

            if (_slot.Existing == ExistingSave.Unreadable)
            {
                RejectSave(Texts.SaveBlocked(_slot.ExistingReason));
            }
            else if (_slot.NeedsConfirm || FoundSave)
            {
                _leaveAfterSave = leave;
                _overwriteTarget = (_slot.Existing, _readText);
                OpenConfirm(
                    FlowScreen.OverwriteConfirm,
                    Texts.OverwriteQuestion(_slot.Existing, _slot.ExistingReason, _saved, Checkpoint()),
                    leave ? "上書きしてタイトルへ" : "上書きして保存");
            }
            else
            {
                FinishManualSave(Write(confirmed: false), leave);
            }
        }

        /// <summary>
        /// 確かめたこの 1 回だけ上書きする。直前に読み直し、確認を開いたときの相手と変わっていたら書かずに元の画面へ戻す。
        /// 確認を開き直さないので、続けて押しても、新しい相手を確かめずに上書きしない。
        /// </summary>
        private void ConfirmOverwrite()
        {
            ReadSave();
            ReturnFromConfirm();
            if ((_slot.Existing, _readText) != _overwriteTarget)
            {
                RejectSave(_slot.Existing == ExistingSave.Unreadable ? Texts.SaveBlocked(_slot.ExistingReason) : Texts.SaveChanged);
                return;
            }

            FinishManualSave(Write(confirmed: _slot.NeedsConfirm), _leaveAfterSave);
        }

        /// <summary>今の進行を 1 回だけ書き、結果を 1 回だけ知らせる。書けたときだけ、未保存でなくなる。</summary>
        private bool Write(bool confirmed)
        {
            var content = Encode();
            var result = confirmed ? _slot.WriteConfirmed(content) : _slot.Write(content);
            if (!result.Saved)
            {
                return RejectSave(Texts.SaveFailed(result.Reason));
            }

            FoundSave = false;
            KeepCurrent();
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool RejectSave(string notice)
        {
            SaveFailed = true;
            Notice = _saveFailure = notice;
            _events.Add(FlowEvent.SaveFailed);
            return false;
        }

        private void FinishManualSave(bool saved, bool leave)
        {
            if (!saved)
            {
                return;
            }

            if (leave)
            {
                ToTitle();
            }
            else if (Screen == FlowScreen.Result)
            {
                Notice = "全ミッションの記録を保存しました。";
                Cursor = 0;
                _resaved = true;
                BeginInputEpoch();
            }
            else
            {
                Notice = "保存しました。";
            }
        }

        /// <summary>保存せずにタイトルへ。失う進行があるときだけ確かめる。</summary>
        private void RequestTitle()
        {
            if (HasUnsaved)
            {
                OpenConfirm(FlowScreen.DiscardConfirm, Texts.DiscardQuestion(UnsavedRecords, Checkpoint()), "捨ててタイトルへ");
            }
            else
            {
                ToTitle();
            }
        }

        private void Discard()
        {
            ToTitle();
            Notice ??= "今回の進行は保存していません。";
        }

        private bool InConfirm => Screen is FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm;

        private void OpenConfirm(FlowScreen confirm, string message, string yes)
        {
            _confirmFrom = Screen;
            _confirmRow = Cursor;
            _confirmYes = yes;
            ConfirmMessage = message;
            _confirmNotice = Notice;
            Notice = null;
            SetScreen(confirm);
        }

        /// <summary>確認を開いた画面の、選んでいた行へ戻す。</summary>
        private void ReturnFromConfirm()
        {
            SetScreen(_confirmFrom);
            Cursor = _confirmRow;
        }

        /// <summary>確認をやめる。確認を開く前の案内（まだ有効な、保存できない理由など）も戻す。</summary>
        private void CancelConfirm()
        {
            ReturnFromConfirm();
            Notice = _confirmNotice;
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            _resaved = false;
            _reread = false;
            Cursor = 0;
            BeginInputEpoch();
        }

        private void BeginInputEpoch()
        {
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
