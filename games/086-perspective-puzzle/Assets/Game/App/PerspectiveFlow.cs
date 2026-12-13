using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    public enum PerspectiveScreen
    {
        Title,
        RoomIntro,
        Playing,
        RoomClear,
        RoomFailed,
        Result,
    }

    public enum IntentKind
    {
        /// <summary>持っていなければ掴む、持っていれば離す。</summary>
        Use,
        Jump,

        /// <summary>区画を初期化する（失敗の画面ではやり直し）。</summary>
        Reset,
    }

    /// <summary>単発の操作。掴む・離すは押した時点の視点を持つ。</summary>
    public readonly struct Intent
    {
        public Intent(IntentKind kind, int yaw, int pitch)
        {
            Kind = kind;
            Yaw = yaw;
            Pitch = pitch;
        }

        public IntentKind Kind { get; }

        public int Yaw { get; }

        public int Pitch { get; }
    }

    /// <summary>1 区画の記録。</summary>
    public sealed class RoomRecord
    {
        public long Ticks { get; internal set; }

        public int Resets { get; internal set; }

        public int Grabs { get; internal set; }

        public bool Cleared { get; internal set; }

        /// <summary>この区画でヒントを開いた。</summary>
        public bool HintUsed { get; internal set; }
    }

    /// <summary>
    /// タイトル → 区画紹介 → 進行 → クリア（または失敗 → やり直し）→ 次の区画 → 結果 → 再挑戦。
    /// 一時停止は画面とは別の印で持ち、止まっている間は時計も入力も進めない。
    /// </summary>
    public sealed class PerspectiveFlow
    {
        private int _viewEpoch;

        public const int IntroTicks = 60;
        public const int ClearTicks = 90;

        /// <summary>取り出されずに溜まる結果の上限（超えたら古いものから捨てる）。</summary>
        public const int UnreadResultLimit = 64;

        private readonly PerspectiveConfig _config;
        private readonly ReadOnlyCollection<RoomDefinition> _rooms;
        private readonly InputTimeline<Intent> _timeline = new();
        private readonly List<Intent> _intents = new();
        private readonly List<ActionResult> _results = new();
        private readonly List<ActionResult> _unread = new();
        private readonly RoomRecord[] _records;
        private readonly ReadOnlyCollection<RoomRecord> _recordsView;
        private readonly ReadOnlyCollection<ActionResult> _resultsView;
        private int _transitionTicks;

        public PerspectiveFlow(PerspectiveConfig config, IReadOnlyList<RoomDefinition>? rooms = null)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            config.ThrowIfInvalid();
            _config = config.Clone();
            // 検証した後に呼び出し側が一覧を書き換えても影響しないよう、複製して持つ。
            _rooms = Array.AsReadOnly(new List<RoomDefinition>(rooms ?? RoomCatalog.Rooms).ToArray());
            if (_rooms.Count == 0)
            {
                throw new ArgumentException("区画がありません。", nameof(rooms));
            }

            foreach (var room in _rooms)
            {
                var errors = room.Validate(_config);
                if (errors.Count > 0)
                {
                    throw new ArgumentException(string.Join(" / ", errors), nameof(rooms));
                }
            }

            _records = new RoomRecord[_rooms.Count];
            _recordsView = Array.AsReadOnly(_records);
            _resultsView = _results.AsReadOnly();
            ClearRecords();
        }

        public PerspectiveScreen Screen { get; private set; }

        public bool Paused { get; private set; }

        public int RoomIndex { get; private set; }

        public int RoomCount => _rooms.Count;

        /// <summary>進行中の区画（タイトルでは null）。</summary>
        public PuzzleRoom? Room { get; private set; }

        public RoomDefinition CurrentDefinition => _rooms[RoomIndex];

        /// <summary>今の区画のヒントを開いている（区画が変わると閉じる。やり直しでは閉じない）。</summary>
        public bool HintVisible { get; private set; }

        /// <summary>見えている視点（描画・照準・掴む操作に使う）。マウスの変化はすぐ反映する。</summary>
        public int Yaw { get; private set; }

        public int Pitch { get; private set; }

        /// <summary>部屋の Tick（歩く向き）に使う視点。マウスの変化は、その時刻を含む Tick で当てる。</summary>
        public int TickYaw { get; private set; }

        public int TickPitch { get; private set; }

        /// <summary>Tick を進めた回数（試合をまたいで単調に増える）。</summary>
        public long Ticks { get; private set; }

        /// <summary>試合の番号（開始するたびに増える）。描画の更新判定に使う。</summary>
        public int Match { get; private set; }

        /// <summary>直前の Tick で処理した掴む・離すの結果。</summary>
        public IReadOnlyList<ActionResult> LastResults => _resultsView;

        public IReadOnlyList<RoomRecord> Records => _recordsView;

        /// <summary>上限で飛ばした Tick の数の累計（診断用）。</summary>
        public double DroppedTicks { get; private set; }

        /// <summary>入力を受け付けて区画が動いている。</summary>
        public bool IsPlaying => Screen == PerspectiveScreen.Playing && !Paused;

        /// <summary>時計で進む画面（紹介・進行・クリア・失敗）。</summary>
        public bool IsRunning => !Paused && Screen is PerspectiveScreen.RoomIntro or PerspectiveScreen.Playing
            or PerspectiveScreen.RoomClear or PerspectiveScreen.RoomFailed;

        public long TotalTicks
        {
            get
            {
                long total = 0;
                foreach (var record in _records)
                {
                    total += record.Ticks;
                }

                return total;
            }
        }

        /// <summary>タイトル・結果から第 1 区画を始める。</summary>
        public bool Start(double now)
        {
            if (Paused || (Screen != PerspectiveScreen.Title && Screen != PerspectiveScreen.Result))
            {
                return false;
            }

            Match++;
            ClearRecords();
            _unread.Clear();
            BeginRoom(0);
            ResetTimeline(now);
            return true;
        }

        /// <summary>Enter：タイトル・結果なら開始、一時停止なら再開、失敗ならやり直し。</summary>
        public bool Confirm(double now)
        {
            if (Paused)
            {
                return Resume(now);
            }

            if (Screen == PerspectiveScreen.RoomFailed)
            {
                return Intend(now, new(IntentKind.Reset, Yaw, Pitch));
            }

            return Start(now);
        }

        public bool Pause()
        {
            if (Paused || !IsRunning)
            {
                return false;
            }

            Paused = true;
            ResetTimeline(0);
            return true;
        }

        public bool Resume(double now)
        {
            if (!Paused)
            {
                return false;
            }

            Paused = false;
            ResetTimeline(now);
            return true;
        }

        /// <summary>フォーカスを失った：止めて、押しているキーと溜まった入力を捨てる。</summary>
        public void LoseFocus()
        {
            if (!Pause())
            {
                ResetTimeline(0);
            }
        }

        public bool ReturnToTitle()
        {
            if (!(Paused || Screen == PerspectiveScreen.Result))
            {
                return false;
            }

            Paused = false;
            Screen = PerspectiveScreen.Title;
            Room = null;
            HintVisible = false;
            RoomIndex = 0;
            _results.Clear();
            _unread.Clear();
            ResetTimeline(0);
            return true;
        }

        /// <summary>ヒントを開く・閉じる。区画があって、紹介・通過の演出中でないときだけ効く（一時停止中も可）。</summary>
        public bool ToggleHint()
        {
            if (Room == null || !(Screen is PerspectiveScreen.Playing or PerspectiveScreen.RoomFailed))
            {
                return false;
            }

            HintVisible = !HintVisible;
            if (HintVisible)
            {
                _records[RoomIndex].HintUsed = true;
            }

            return true;
        }

        /// <summary>視点をすぐ変える（操縦役とテスト用。Tick の視点も同時に変わる）。進行中だけ効く。</summary>
        public void Look(int deltaYaw, int deltaPitch)
        {
            if (!IsPlaying)
            {
                return;
            }

            Yaw = ViewAngle.NormalizeYaw(Yaw + deltaYaw);
            Pitch = ViewAngle.ClampPitch(Pitch + deltaPitch);
            TickYaw = ViewAngle.NormalizeYaw(TickYaw + deltaYaw);
            TickPitch = ViewAngle.ClampPitch(TickPitch + deltaPitch);
        }

        /// <summary>
        /// 時刻付きのマウスの視点の変化。見えている視点はすぐ変え、歩く向きにはその時刻を含む Tick から効かせる
        /// （フレームの分け方で歩いた軌跡が変わらない）。進行中だけ効く。
        /// </summary>
        public void Look(double time, int deltaYaw, int deltaPitch)
        {
            if (!IsPlaying || !double.IsFinite(time))
            {
                return;
            }

            Yaw = ViewAngle.NormalizeYaw(Yaw + deltaYaw);
            Pitch = ViewAngle.ClampPitch(Pitch + deltaPitch);
            _timeline.Look(time, deltaYaw, deltaPitch, _viewEpoch);
        }

        private void ApplyLook(int deltaYaw, int deltaPitch, int epoch)
        {
            if (epoch == _viewEpoch)
            {
                TickYaw = ViewAngle.NormalizeYaw(TickYaw + deltaYaw);
                TickPitch = ViewAngle.ClampPitch(TickPitch + deltaPitch);
            }
        }

        public void Move(double time, MoveKey key, bool down)
        {
            if (IsRunning)
            {
                _timeline.Move(time, key, down);
            }
        }

        /// <summary>単発の操作を時刻付きで溜める。溜められなければ false。</summary>
        public bool Intend(double time, Intent intent)
        {
            return IsRunning && _timeline.Command(time, intent);
        }

        /// <summary>
        /// 時刻 <paramref name="now"/> まで Tick を進める。Tick の結果で画面が変わったら、このフレームの残りの単発の操作を捨てる
        /// （移動キーの押下・解放は捨てずに次の画面へ渡す）。
        /// </summary>
        public void Advance(double now)
        {
            if (!IsRunning)
            {
                return;
            }

            var screen = Screen;
            var changed = false;
            DroppedTicks += _timeline.Advance(now, _intents.Add, (right, forward) =>
            {
                StepTick(forward, right, _intents);
                _intents.Clear();
                if (Screen != screen || !IsRunning)
                {
                    changed = true;
                    return false;
                }

                return true;
            }, ApplyLook);
            _intents.Clear();
            if (changed)
            {
                _timeline.DropPendingActions();
                SyncTickView();
            }
        }

        /// <summary>1 Tick 進める（操縦役とテストはここを直接呼ぶ）。進めなければ false。</summary>
        public bool StepTick(int forward, int right, IReadOnlyList<Intent>? intents = null)
        {
            _results.Clear();
            if (!IsRunning)
            {
                return false;
            }

            Ticks++;
            switch (Screen)
            {
                case PerspectiveScreen.RoomIntro:
                    if (--_transitionTicks <= 0)
                    {
                        Screen = PerspectiveScreen.Playing;
                    }

                    return true;
                case PerspectiveScreen.RoomClear:
                    if (--_transitionTicks <= 0)
                    {
                        if (RoomIndex == _rooms.Count - 1)
                        {
                            Screen = PerspectiveScreen.Result;
                            Room = null;
                        }
                        else
                        {
                            BeginRoom(RoomIndex + 1);
                        }
                    }

                    return true;
                case PerspectiveScreen.RoomFailed:
                    if (Contains(intents, IntentKind.Reset))
                    {
                        RestartRoom();
                    }

                    return true;
            }

            if (Contains(intents, IntentKind.Reset))
            {
                RestartRoom();
                return true;
            }

            var room = Room!;
            List<RoomCommand>? commands = null;
            var jump = false;
            var holding = room.Held >= 0;
            if (intents != null)
            {
                foreach (var intent in intents)
                {
                    if (intent.Kind == IntentKind.Jump)
                    {
                        jump = true;
                    }
                    else if (intent.Kind == IntentKind.Use)
                    {
                        commands ??= new();
                        commands.Add(new(holding ? ActionKind.Release : ActionKind.Grab, intent.Yaw, intent.Pitch));
                    }
                }
            }

            room.Step(new(forward, right, jump, TickYaw, TickPitch), commands);
            var record = _records[RoomIndex];
            record.Ticks++;
            foreach (var result in room.Results)
            {
                _results.Add(result);
                if (_unread.Count == UnreadResultLimit)
                {
                    _unread.RemoveAt(0);
                }

                _unread.Add(result);
                if (result.Accepted && result.Kind == ActionKind.Grab)
                {
                    record.Grabs++;
                }
            }

            if (room.Outcome == RoomOutcome.Cleared)
            {
                record.Cleared = true;
                Screen = PerspectiveScreen.RoomClear;
                _transitionTicks = ClearTicks;
            }
            else if (room.Outcome == RoomOutcome.Failed)
            {
                Screen = PerspectiveScreen.RoomFailed;
            }

            return true;
        }

        /// <summary>前回取り出してから処理した掴む・離すの結果を順に移す（画面の知らせと音に使う）。</summary>
        public void TakeResults(List<ActionResult> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.AddRange(_unread);
            _unread.Clear();
        }

        private static bool Contains(IReadOnlyList<Intent>? intents, IntentKind kind)
        {
            if (intents == null)
            {
                return false;
            }

            foreach (var intent in intents)
            {
                if (intent.Kind == kind)
                {
                    return true;
                }
            }

            return false;
        }

        private void BeginRoom(int index)
        {
            RoomIndex = index;
            HintVisible = false;
            Room = new(_rooms[index], _config);
            ResetView(Room.Yaw);
            Screen = PerspectiveScreen.RoomIntro;
            _transitionTicks = IntroTicks;
        }

        private void RestartRoom()
        {
            _records[RoomIndex].Resets++;
            Room = new(_rooms[RoomIndex], _config);
            ResetView(Room.Yaw);
            Screen = PerspectiveScreen.Playing;
        }

        /// <summary>視点を区画の初めに戻す。戻す前に溜まった視点の変化は当てない（世代を進める）。</summary>
        private void ResetView(int yaw)
        {
            _viewEpoch++;
            Yaw = TickYaw = yaw;
            Pitch = TickPitch = 0;
        }

        /// <summary>まだ当てていない視点の変化を捨てたとき、Tick の視点を見えている視点にそろえる。</summary>
        private void SyncTickView()
        {
            TickYaw = Yaw;
            TickPitch = Pitch;
        }

        private void ResetTimeline(double now)
        {
            _timeline.Reset(now);
            SyncTickView();
        }

        private void ClearRecords()
        {
            for (var i = 0; i < _records.Length; i++)
            {
                _records[i] = new();
            }
        }
    }
}
