using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,

        /// <summary>遊び方。決定で試合を始める。</summary>
        HowTo,

        /// <summary>試合中（<see cref="PlayPhase"/> で細かく分ける）。</summary>
        Playing,

        /// <summary>一時停止メニュー（Esc・フォーカス喪失）。Tick も止まる。</summary>
        Paused,

        /// <summary>結果（順位）。</summary>
        Result,
    }

    /// <summary>試合中の段階。</summary>
    public enum PlayPhase
    {
        /// <summary>手番の並びを見せている（決定で飛ばせる）。</summary>
        OrderReveal,

        /// <summary>人の番：サイコロを選んで振るのを待つ。</summary>
        Choosing,

        /// <summary>CPU の番：少し待ってから振る。</summary>
        CpuThinking,

        /// <summary>直前の命令の出来事を 1 つずつ見せている。</summary>
        Animating,
    }

    /// <summary>
    /// Flow が当てた振る命令の記録（操縦役の照合用、059・069）。<see cref="Index"/> は 1 から数える通し番号。
    /// <see cref="Ticket"/> は人の意図なら当てた意図の受付番号（<see cref="PartyFlow.Enqueue"/> の戻り値）、CPU なら 0。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int match, int round, int seat, DieKind die, TurnResult result, int ticket)
        {
            Index = index;
            Match = match;
            Round = round;
            Seat = seat;
            Die = die;
            Result = result;
            Ticket = ticket;
        }

        public int Index { get; }
        public int Match { get; }
        public int Round { get; }
        public int Seat { get; }
        public DieKind Die { get; }
        public TurnResult Result { get; }

        public int Ticket { get; }

        public override string ToString() => $"#{Index} 試合 {Match} ラウンド {Round} 座席 {Seat} {Die} {Result}（受付 {Ticket}）";
    }

    /// <summary>Flow が当てたサイコロの種類の選択の記録（操縦役の照合用）。同じ種類を選び直しても記録する。</summary>
    public readonly struct DieChoiceRecord
    {
        public DieChoiceRecord(int ticket, int match, int round, DieKind die)
        {
            Ticket = ticket;
            Match = match;
            Round = round;
            Die = die;
        }

        /// <summary>当てた意図の受付番号（<see cref="PartyFlow.Enqueue"/> の戻り値）。</summary>
        public int Ticket { get; }

        public int Match { get; }

        public int Round { get; }

        public DieKind Die { get; }

        public override string ToString() => $"受付 {Ticket} 試合 {Match} ラウンド {Round} {Die}";
    }

    /// <summary>画面に反映する出来事（効果音など）。<see cref="PartyFlow.TakeEvents"/> で取り出す。</summary>
    [Flags]
    public enum FlowEvents
    {
        None = 0,
        Started = 1,
        ScreenChanged = 1 << 1,
        DieChanged = 1 << 2,
        Rolled = 1 << 3,
        Stepped = 1 << 4,
        CoinsUp = 1 << 5,
        CoinsDown = 1 << 6,
        Moved = 1 << 7,
        Rest = 1 << 8,
        Lap = 1 << 9,
        Round = 1 << 10,
        Won = 1 << 11,
        Lost = 1 << 12,
    }

    /// <summary>
    /// 画面遷移と、キーの意図を Core の命令へ渡す窓口。Core は 1 手番を一度に解決し、Flow はその出来事の列を Tick で再生して盤の写し
    /// （<see cref="View"/>）を進める。再生を終えたら写しが試合と一致することを確かめてから次の手番へ移る（一致しなければ例外）。
    /// <para>
    /// 時計：試合を始めた（再開した・早送りを切り替えた）時刻を t0、Tick の速さを r（＝ 等速の Tick × 倍率）とし、
    /// 時刻 τ までに進める Tick は floor((τ − t0) × r)。時刻 τ の意図は τ までの Tick を進めてから当てる（022・056）。
    /// 一時停止・結果では Tick は進まない（044）。
    /// </para>
    /// <para>
    /// 意図は <see cref="Enqueue"/> でためて <see cref="Advance"/> が順に当てる。押したときの受付の版（<see cref="InputVersion"/>）と違えば捨てる。
    /// 版は画面・段階・試合が変わるたびに進める。Tick を進めて段階や画面が変わったフレームは、その意図と残りの意図を捨てる（060・073）。
    /// サイコロの種類の選択では版を進めない：同じフレームの「→ の後の Space」は列の順に当たるので、選んだ種類で振る。
    /// フォーカスを失うと試合中は一時停止にして列を空にする（010）。
    /// </para>
    /// <para>シード：新しい試合は <c>firstSeed</c> から 1 ずつ進めた値。再戦も新しいシード。</para>
    /// </summary>
    public sealed class PartyFlow
    {
        public const int HumanSeat = 0;

        public const int TitleStart = 0;
        public const int TitleQuit = 1;
        public const int TitleItems = 2;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseItems = 2;

        public const int ResultRematch = 0;
        public const int ResultTitle = 1;
        public const int ResultItems = 2;

        /// <summary>1 フレームにためられる意図の上限（超えた分は捨てる）。</summary>
        public const int MaxQueuedIntents = 256;

        private readonly PartyConfig _config;
        private readonly PlayConfig _play;
        private readonly BoardLayout _board;
        private readonly Queue<(Intent Intent, int Ticket)> _queue = new();
        private readonly Queue<PartyEvent> _playback = new();
        private readonly List<CommandRecord> _log = new();
        private readonly List<DieChoiceRecord> _choices = new();
        private readonly int[] _landings = new int[Enum.GetValues(typeof(SquareKind)).Length];
        private int _logBase;
        private int _tickets;
        private int _applying;
        private int _nextSeed;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private int _wait;
        private bool _hasFocus = true;
        private string _toast = string.Empty;
        private FlowEvents _events;

        public PartyFlow(PartyConfig config, PlayConfig play, int firstSeed, BoardLayout? board = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (play == null) { throw new ArgumentNullException(nameof(play)); }
            _board = board ?? StandardBoard.Create();
            config.Validate(_board);
            play.Validate();
            _config = config.Copy();
            _play = play.Copy();
            _nextSeed = firstSeed;
            _frameBudget = _play.MaxTicksPerFrame;
            View = new BoardView();
        }

        public FlowScreen Screen { get; private set; }

        public PlayPhase Phase { get; private set; }

        public BoardLayout Board => _board;

        /// <summary>今の試合（タイトルでは null）。演出の途中では、画面より先の状態にある。描画は <see cref="View"/> を使う。</summary>
        public PartyMatch? Match { get; private set; }

        /// <summary>画面に描く盤の写し。</summary>
        public BoardView View { get; }

        /// <summary>何試合目か。</summary>
        public int MatchNumber { get; private set; }

        public int Seed { get; private set; }

        /// <summary>キー入力の受付の版。</summary>
        public int InputVersion { get; private set; }

        /// <summary>
        /// 人が選んでいるサイコロ（試合をまたいで残す）。試合中ならどの段階でも選べる（CPU の番・演出の間の先行の選択）。Core の状態は変えず、振るときに使う。
        /// </summary>
        public DieKind SelectedDie { get; private set; }

        public bool Fast { get; private set; }

        public int MenuIndex { get; private set; }

        public bool QuitRequested { get; private set; }

        /// <summary>今の試合で、1 フレームの上限を超えて飛ばした Tick の数。</summary>
        public long DroppedTicks { get; private set; }

        /// <summary>当てた振る命令の数（全試合の通し番号の最後）。</summary>
        public int Executed { get; private set; }

        public int QueuedIntents => _queue.Count;

        /// <summary>演出の残りの出来事の数。</summary>
        public int PendingPlayback => _playback.Count;

        /// <summary>今の手番の座席（試合中で演出していないときだけ。それ以外は -1）。</summary>
        public int TurnSeat => Screen == FlowScreen.Playing && (Phase == PlayPhase.Choosing || Phase == PlayPhase.CpuThinking) ? Match!.CurrentSeat : -1;

        /// <summary>人が振れるか（HUD の案内もこれで決める、016）。</summary>
        public bool CanRoll => Screen == FlowScreen.Playing && Phase == PlayPhase.Choosing;

        public PartyConfig Config => _config.Copy();

        public PlayConfig Play => _play.Copy();

        public int MenuItems => Screen switch
        {
            FlowScreen.Title => TitleItems,
            FlowScreen.Paused => PauseItems,
            FlowScreen.Result => ResultItems,
            _ => 0,
        };

        /// <summary>今の試合で各種類のマスに止まった回数（全員の合計）。演出で見せた分だけ数える。</summary>
        public int LandingsOn(SquareKind kind) => _landings[(int)kind];

        /// <summary>通し番号の命令の記録（今の試合の分だけ持つ。なければ null）。</summary>
        public CommandRecord? Find(int index)
        {
            var i = index - _logBase - 1;
            return i >= 0 && i < _log.Count ? _log[i] : null;
        }

        /// <summary>今の試合で当てたサイコロの種類の選択の記録（受付番号で探す。なければ null）。</summary>
        public DieChoiceRecord? FindChoice(int ticket)
        {
            foreach (var choice in _choices)
            {
                if (choice.Ticket == ticket) { return choice; }
            }

            return null;
        }

        /// <summary>意図をためる。受付番号（1 から数える）を返し、列があふれて捨てたら 0。</summary>
        public int Enqueue(Intent intent)
        {
            if (_queue.Count >= MaxQueuedIntents) { return 0; }
            _tickets++;
            _queue.Enqueue((intent, _tickets));
            return _tickets;
        }

        /// <summary>ためた意図を順に当て、時刻 <paramref name="now"/> までの Tick を進めてフレームを終える。1 フレームに 1 回呼ぶ。</summary>
        public void Advance(double now)
        {
            while (_queue.Count > 0)
            {
                var (intent, ticket) = _queue.Dequeue();
                if (!_hasFocus) { continue; }
                var before = InputVersion;
                AdvanceTo(intent.Time);
                if (InputVersion != before)
                {
                    // Tick を進めて段階・画面が変わった：前の状態で押した入力なので、このフレームの残りも当てない。
                    _queue.Clear();
                    break;
                }

                if (intent.Version != InputVersion) { continue; }
                _applying = ticket;
                Apply(intent);
                _applying = 0;
            }

            if (_hasFocus) { AdvanceTo(now); }
            _frameBudget = _play.MaxTicksPerFrame;
        }

        /// <summary>時計と無関係に 1 Tick 進める（撮影・テスト用）。試合中でなければ何もしない。</summary>
        public void StepTick()
        {
            if (Screen != FlowScreen.Playing) { return; }
            Step();
        }

        /// <summary>フォーカスを失うと試合中は一時停止にし、ためた意図を捨てる。戻っても自動では再開しない。</summary>
        public void SetFocus(bool focus)
        {
            if (focus == _hasFocus) { return; }
            _hasFocus = focus;
            _queue.Clear();
            if (!focus && Screen == FlowScreen.Playing) { SwitchTo(FlowScreen.Paused); }
        }

        public string TakeToast()
        {
            var toast = _toast;
            _toast = string.Empty;
            return toast;
        }

        public FlowEvents TakeEvents()
        {
            var events = _events;
            _events = FlowEvents.None;
            return events;
        }

        private void Apply(Intent intent)
        {
            switch (intent.Key)
            {
                case InputKey.Up:
                case InputKey.Down:
                    if (MenuItems > 0) { MenuIndex = (MenuIndex + (intent.Key == InputKey.Up ? MenuItems - 1 : 1)) % MenuItems; }
                    break;
                case InputKey.Confirm:
                    Confirm(intent.Time);
                    break;
                case InputKey.Back:
                    if (Screen == FlowScreen.Playing) { SwitchTo(FlowScreen.Paused); }
                    else if (Screen == FlowScreen.Paused) { Resume(intent.Time); }
                    else if (Screen == FlowScreen.HowTo) { SwitchTo(FlowScreen.Title); }
                    break;
                case InputKey.Die:
                    ChooseDie(intent.Value);
                    break;
                case InputKey.Fast:
                    if (Screen == FlowScreen.Playing)
                    {
                        Fast = !Fast;
                        Rebase(intent.Time);
                    }

                    break;
                case InputKey.Rematch:
                    if (Screen == FlowScreen.Result) { Begin(intent.Time); }
                    break;
                case InputKey.Title:
                    if (Screen == FlowScreen.Paused || Screen == FlowScreen.Result) { ToTitle(); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Key, "未定義のキーです。");
            }
        }

        private void Confirm(double time)
        {
            switch (Screen)
            {
                case FlowScreen.HowTo:
                    Begin(time);
                    break;
                case FlowScreen.Playing:
                    if (Phase == PlayPhase.Choosing)
                    {
                        RollFor(HumanSeat, SelectedDie, _applying);
                        ShowNext();
                    }

                    else if (Phase == PlayPhase.OrderReveal) { StartPlayback(); }
                    break;
                default:
                    if (MenuItems > 0) { Choose(MenuIndex, time); }
                    break;
            }
        }

        private void ChooseDie(int value)
        {
            if (!Dice.IsDefined((DieKind)value) || Screen != FlowScreen.Playing) { return; }
            _choices.Add(new DieChoiceRecord(_applying, MatchNumber, Match!.Round, (DieKind)value));
            if ((DieKind)value == SelectedDie) { return; }
            SelectedDie = (DieKind)value;
            _events |= FlowEvents.DieChanged;
        }

        private void Choose(int item, double time)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (item == TitleStart) { SwitchTo(FlowScreen.HowTo); }
                    else if (item == TitleQuit) { QuitRequested = true; }
                    break;
                case FlowScreen.Paused:
                    if (item == PauseResume) { Resume(time); }
                    else if (item == PauseTitle) { ToTitle(); }
                    break;
                case FlowScreen.Result:
                    if (item == ResultRematch) { Begin(time); }
                    else if (item == ResultTitle) { ToTitle(); }
                    break;
            }
        }

        /// <summary>振る命令を Core へ渡して記録し、出来事を演出の列に積む（見せ始めるのは呼び出し側の <see cref="ShowNext"/>）。</summary>
        private void RollFor(int seat, DieKind die, int ticket)
        {
            var match = Match!;
            var round = match.Round;
            var result = match.Roll(seat, die);
            Executed++;
            _log.Add(new CommandRecord(Executed, MatchNumber, round, seat, die, result, ticket));
            if (result != TurnResult.Done) { throw new InvalidOperationException($"手番の座席の命令が拒否された：{result}"); }
            foreach (var e in match.Events) { _playback.Enqueue(e); }
            SetPhase(PlayPhase.Animating, 0);
        }

        private void CpuRoll()
        {
            var seat = Match!.CurrentSeat;
            RollFor(seat, CpuPlayer.Choose(Match, seat, _play.CpuMistakePercent), 0);
        }

        private void Begin(double time)
        {
            Seed = _nextSeed;
            _nextSeed = unchecked(_nextSeed + 1);
            var match = PartyMatch.Create(_config, _board, Seed);
            Match = match;
            MatchNumber++;
            _logBase = Executed;
            _log.Clear();
            _choices.Clear();
            Array.Clear(_landings, 0, _landings.Length);
            View.Reset(match);
            _playback.Clear();
            foreach (var e in match.Events) { _playback.Enqueue(e); }
            DroppedTicks = 0;
            Fast = false;
            _toast = Texts.Order(match);
            _events |= FlowEvents.Started;
            SwitchTo(FlowScreen.Playing);
            SetPhase(PlayPhase.OrderReveal, _play.OrderRevealTicks);
            Rebase(time);
        }

        private void Resume(double time)
        {
            SwitchTo(FlowScreen.Playing);
            Rebase(time);
        }

        private void ToTitle()
        {
            Match = null;
            _playback.Clear();
            SwitchTo(FlowScreen.Title);
        }

        private void Rebase(double time)
        {
            _origin = time;
            _ticksDone = 0;
        }

        private void AdvanceTo(double time)
        {
            if (Screen != FlowScreen.Playing || double.IsNaN(time)) { return; }
            if (double.IsNaN(_origin))
            {
                _origin = time;
                return;
            }

            var elapsed = Math.Floor((time - _origin) * _play.TicksPerSecond * (Fast ? _play.FastMultiplier : 1));
            if (!(elapsed > _ticksDone)) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget)
            {
                DroppedTicks += target - _frameBudget - _ticksDone;
                _ticksDone = target - _frameBudget;
            }

            while (_ticksDone < target && Screen == FlowScreen.Playing)
            {
                _ticksDone++;
                _frameBudget--;
                Step();
            }
        }

        /// <summary>1 Tick：段階の待ちを数え、終わったら次へ進める。</summary>
        private void Step()
        {
            switch (Phase)
            {
                case PlayPhase.Choosing:
                    return;
                case PlayPhase.OrderReveal:
                    if (--_wait <= 0) { StartPlayback(); }
                    return;
                case PlayPhase.CpuThinking:
                    if (--_wait <= 0)
                    {
                        CpuRoll();
                        ShowNext();
                    }

                    return;
                case PlayPhase.Animating:
                    if (--_wait <= 0) { ShowNext(); }
                    return;
                default:
                    throw new InvalidOperationException($"未定義の段階 {Phase}。");
            }
        }

        private void StartPlayback()
        {
            SetPhase(PlayPhase.Animating, 0);
            ShowNext();
        }

        /// <summary>
        /// 次の出来事を写しに当てて見せる。長さ 0 の出来事は続けて当てる。尽きたら次の手番へ。
        /// CPU の考える時間も 0 なら同じ Tick に振って続けて見せる（演出の長さが全て 0 でも再帰せず、試合の終わりか人の番で止まる）。
        /// </summary>
        private void ShowNext()
        {
            while (true)
            {
                while (_playback.Count > 0)
                {
                    var e = _playback.Dequeue();
                    View.Apply(e);
                    Notice(e);
                    _wait = Duration(e.Kind);
                    if (_wait > 0) { return; }
                }

                if (!AfterPlayback()) { return; }
                CpuRoll();
            }
        }

        /// <summary>演出の後：写しを照合して次の段階へ。CPU がすぐ振る（考える時間 0）なら true。</summary>
        private bool AfterPlayback()
        {
            var match = Match!;
            if (!View.Matches(match)) { throw new InvalidOperationException("演出の後の盤の写しが試合と一致しません。"); }
            if (match.Status == MatchStatus.Finished)
            {
                _toast = Texts.Outcome(match);
                _events |= match.Ranks()[HumanSeat] == 1 ? FlowEvents.Won : FlowEvents.Lost;
                SwitchTo(FlowScreen.Result);
                return false;
            }

            if (match.CurrentSeat == HumanSeat)
            {
                SetPhase(PlayPhase.Choosing, 0);
                _toast = Texts.RollPrompt;
                return false;
            }

            SetPhase(PlayPhase.CpuThinking, _play.CpuThinkTicks);
            return _wait <= 0;
        }

        private void Notice(PartyEvent e)
        {
            var text = Texts.Describe(e, _board, _config);
            if (text.Length > 0) { _toast = text; }
            _events |= e.Kind switch
            {
                PartyEventKind.RoundStarted => FlowEvents.Round,
                PartyEventKind.Rolled => FlowEvents.Rolled,
                PartyEventKind.Stepped => FlowEvents.Stepped,
                PartyEventKind.PassedStart or PartyEventKind.Goal => FlowEvents.Lap,
                PartyEventKind.CoinsChanged when e.Value > 0 => FlowEvents.CoinsUp,
                PartyEventKind.CoinsChanged when e.Value < 0 => FlowEvents.CoinsDown,
                PartyEventKind.Moved or PartyEventKind.Swapped => FlowEvents.Moved,
                PartyEventKind.RestSet or PartyEventKind.Rested => FlowEvents.Rest,
                _ => FlowEvents.None,
            };
            if (e.Kind == PartyEventKind.Landed) { _landings[e.Extra]++; }
        }

        private int Duration(PartyEventKind kind) => kind switch
        {
            PartyEventKind.RoundStarted or PartyEventKind.Finished => _play.RoundTicks,
            PartyEventKind.Rolled => _play.RollTicks,
            PartyEventKind.Stepped => _play.StepTicks,
            PartyEventKind.Landed => _play.LandTicks,
            _ => _play.EffectTicks,
        };

        private void SetPhase(PlayPhase phase, int wait)
        {
            Phase = phase;
            _wait = wait;
            InputVersion++;
        }

        private void SwitchTo(FlowScreen screen)
        {
            if (Screen == screen) { return; }
            Screen = screen;
            MenuIndex = 0;
            InputVersion++;
            _events |= FlowEvents.ScreenChanged;
        }
    }
}
