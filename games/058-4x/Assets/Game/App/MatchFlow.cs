using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面の流れ：タイトル（始める・遊び方・終了）→ 遊び方 → 対戦（人間 = 文明 0、AI = 文明 1）→ 一時停止 → 結果（もう一度・タイトルへ）。
    /// 人間の手番では、クリック（部隊を選ぶ・動かす・攻撃する・都市を選ぶ）と HUD のボタン（生産・研究・都市を建てる・手番を終える）を命令にする。
    /// AI の手番では、設定の間隔で AI の命令を 1 つずつ当てて見せ、人間の盤の操作は捨てる。
    /// 押したときの画面の版が違うクリック・ボタンと、フォーカスが戻った直後のマウスの押下（盤でも HUD のボタンでも）は捨てる（010・044）。
    /// 観戦（タイトルの「観戦」）では両方の文明を AI が同じ間隔で進め、人間の操作は一時停止だけを受け付ける。画面は霧の無い窓口で全体を描く。
    /// </summary>
    public sealed class MatchFlow
    {
        public const int Human = 0;
        public const int Computer = 1;

        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleWatch = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;
        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;
        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        /// <summary>AI の 1 手番の命令の上限（終わらない AI を止める）。</summary>
        public const int MaxAiCommands = 400;

        private readonly GameConfig _config;
        private readonly AiSettings _ai;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<string> _log = new();
        private readonly AiPlayer?[] _ais = new AiPlayer?[Core.Match.CivCount];
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _aiTimer;
        private bool _dropNextPointer;
        private bool _pointerWhileUnfocused;

        public MatchFlow(GameConfig config, AiSettings ai, int firstSeed, FlowSettings? settings = null)
        {
            _config = config?.Copy() ?? throw new ArgumentNullException(nameof(config));
            _ai = ai?.Copy() ?? throw new ArgumentNullException(nameof(ai));
            _settings = settings?.Copy() ?? new FlowSettings();
            var errors = new List<string>(_config.Validate());
            errors.AddRange(_ai.Validate());
            errors.AddRange(_settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors)); }
            _nextSeed = firstSeed;
            Log = _log.AsReadOnly();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版：画面・手番・選択が替わるたびに進む。クリックとボタンは押したときの版で照合する。</summary>
        public int Version { get; private set; }

        public int MenuCursor { get; private set; }

        /// <summary>描き直しの版：命令（人間・AI）・選択・画面が替わるたびに進む（描画はこれが替わったときだけ盤を作り直す）。</summary>
        public int Changes { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MatchSeed { get; private set; }

        public int MatchSerial { get; private set; }

        public Match? Match { get; private set; }

        /// <summary>人間に見えている試合（画面はこれだけを読む）。</summary>
        public CivView? View { get; private set; }

        /// <summary>相手（文明 1）の AI。</summary>
        public AiPlayer? Ai => _ais[Computer];

        /// <summary>観戦中か（両方の文明を AI が進める）。再戦も観戦のまま。</summary>
        public bool Spectating { get; private set; }

        public Outcome? Outcome { get; private set; }

        public int FinishTicks { get; private set; }

        /// <summary>AI の命令が上限（<see cref="MaxAiCommands"/>）に届いて手番を打ち切った回数（統計とテスト用。0 のはず）。</summary>
        public int ForcedAiEnds { get; private set; }

        /// <summary>選んでいる自分の部隊（無ければ −1）。</summary>
        public int SelectedUnit { get; private set; } = -1;

        /// <summary>選んでいる自分の都市（無ければ −1）。</summary>
        public int SelectedCity { get; private set; } = -1;

        /// <summary>出来事の欄（新しい物が後ろ）。</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>試合を作る関数（テスト・撮影の場面。無ければシードから作る）。</summary>
        public Func<int, Match>? MatchFactory { get; set; }

        public bool IsHumanTurn => Screen == FlowScreen.Playing && Match != null && !Match.IsOver && !Spectating && Match.Active == Human;

        public bool IsAiTurn => Screen == FlowScreen.Playing && Match != null && !Match.IsOver && (Spectating || Match.Active == Computer);

        /// <summary>
        /// 意図を積む。フォーカスの無い間に届いたマウスの押下は、ウィンドウを選び直す押下なのでその場で捨て、
        /// 戻った後に捨てる物は無いと覚える（復帰の通知と押下のどちらが先に届いても、捨てるのは選び直しの 1 回だけ）。
        /// </summary>
        public void Enqueue(Intent intent)
        {
            if (intent.FromMouse && !HasFocus)
            {
                _pointerWhileUnfocused = true;
                return;
            }

            _intents.Enqueue(intent);
        }

        public void Press(InputButton button) => Enqueue(Intent.Press(button));

        public void ClickTile(int tile, bool right = false) => Enqueue(Intent.Click(tile, Version, right));

        public void Ui(UiAction action, Item item = Item.None, Tech tech = Tech.None, int index = -1) => Enqueue(Intent.Ui(action, Version, item, tech, index));

        /// <summary>1 フレーム：入力を順に当て、今の時刻までの Tick（AI の手番の歩み・決着の待ち）を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now))
            {
                _now = now;
                _origin = now;
            }

            FlushIntents();
            _now = Math.Max(_now, now);
            var target = (long)Math.Floor((_now - _origin) * FlowSettings.TickRate);
            if (target - _ticksDone > _settings.MaxTicksPerFrame) { _ticksDone = target - _settings.MaxTicksPerFrame; }
            while (_ticksDone < target)
            {
                _ticksDone++;
                TickOnce();
            }
        }

        /// <summary>時計を使わずに、入力を当ててから Tick を進める（テスト・撮影）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var screen = Screen;
                Apply(_intents.Dequeue());
                if (Screen != screen) { _intents.Clear(); }
            }
        }

        /// <summary>フォーカスを失ったら保留の入力を捨てて一時停止し、戻った直後のマウスの押下を 1 つ捨てる（戻る前に押下が届いていればそれで済み）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            if (hasFocus == HasFocus) { return; }
            HasFocus = hasFocus;
            if (hasFocus)
            {
                _dropNextPointer = !_pointerWhileUnfocused;
                return;
            }

            _pointerWhileUnfocused = false;
            _dropNextPointer = false;
            _intents.Clear();
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        // ---- 入力 ----

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.FromMouse && _dropNextPointer)
            {
                _dropNextPointer = false;
                return;
            }

            if (intent.Kind != IntentKind.Button && intent.BattleVersion != Version) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Kind == IntentKind.Button && intent.Button is InputButton.Confirm or InputButton.Cancel) { SetScreen(FlowScreen.Title); }
                    if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu) { SetScreen(FlowScreen.Title); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                case FlowScreen.Playing:
                    ApplyPlaying(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu && intent.Index >= 0 && intent.Index < count)
            {
                MenuCursor = intent.Index;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Button) { return; }
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Confirm:
                    confirm();
                    break;
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel)
            {
                if (SelectedUnit >= 0 || SelectedCity >= 0) { Select(-1, -1); }
                else { Pause(); }
                return;
            }

            // AI の手番・決着の後は、盤と手番の操作を捨てる（一時停止は上で受け付ける）
            if (!IsHumanTurn) { return; }
            var match = Match!;
            switch (intent.Kind)
            {
                case IntentKind.Button:
                    switch (intent.Button)
                    {
                        case InputButton.NextUnit:
                            NextUnit();
                            break;
                        case InputButton.EndTurn:
                        case InputButton.Confirm:
                            EndHumanTurn();
                            break;
                        case InputButton.Found:
                            if (SelectedUnit >= 0) { Command(Core.Command.Found(SelectedUnit)); }
                            break;
                    }

                    break;
                case IntentKind.Ui:
                    switch (intent.Action)
                    {
                        case UiAction.EndTurn:
                            EndHumanTurn();
                            break;
                        case UiAction.NextUnit:
                            NextUnit();
                            break;
                        case UiAction.Found:
                            if (SelectedUnit >= 0) { Command(Core.Command.Found(SelectedUnit)); }
                            break;
                        case UiAction.Produce:
                            if (SelectedCity >= 0) { Command(Core.Command.Produce(SelectedCity, intent.Item)); }
                            break;
                        case UiAction.Research:
                            Command(Core.Command.Research(intent.Tech));
                            break;
                    }

                    break;
                case IntentKind.Click:
                    ClickBoard(match, intent.Tile, intent.Right);
                    break;
            }
        }

        /// <summary>
        /// 盤のクリック：右は選択を外す。選んだ部隊があれば、見えている敵へは攻撃、行ける所へは移動。
        /// それ以外は選び直す（自分の部隊、部隊を選んだまま同じマスなら都市、自分の都市）。
        /// </summary>
        private void ClickBoard(Match match, int tile, bool right)
        {
            var view = View!;
            if (right || tile < 0 || tile >= match.Board.Count)
            {
                Select(-1, -1);
                return;
            }

            if (SelectedUnit >= 0 && match.FindUnit(SelectedUnit) is { } unit && unit.Tile != tile)
            {
                var enemy = view.UnitAt(tile) is { } u && u.Owner != Human;
                var enemyCity = view.CityAt(tile) is { } c && c.Owner != Human;
                if (enemy || enemyCity)
                {
                    Command(Core.Command.Attack(unit.Id, tile));
                    return;
                }

                if (view.Reachable(unit.Id).ContainsKey(tile))
                {
                    Command(Core.Command.Move(unit.Id, tile));
                    return;
                }
            }

            var mine = view.UnitAt(tile);
            var city = match.CityAt(tile);
            if (mine is { } m && m.Owner == Human && !(SelectedUnit == m.Id && city != null && city.Owner == Human))
            {
                Select(m.Id, -1);
                return;
            }

            if (city != null && city.Owner == Human)
            {
                Select(-1, city.Id);
                return;
            }

            Select(-1, -1);
        }

        private void Select(int unit, int city)
        {
            if (SelectedUnit == unit && SelectedCity == city) { return; }
            SelectedUnit = unit;
            SelectedCity = city;
            Cues.Cursor++;
            Version++;
            Changes++;
        }

        /// <summary>次の動ける自分の部隊を選ぶ（今の部隊の次の番号から回る）。</summary>
        public void NextUnit()
        {
            if (View == null) { return; }
            var units = View.MyUnits();
            units.Sort((a, b) => a.Id.CompareTo(b.Id));
            var start = 0;
            for (var i = 0; i < units.Count; i++)
            {
                if (units[i].Id == SelectedUnit) { start = i + 1; }
            }

            for (var k = 0; k < units.Count; k++)
            {
                var u = units[(start + k) % units.Count];
                if (u.MovesLeft > 0 && u.Id != SelectedUnit)
                {
                    Select(u.Id, -1);
                    return;
                }
            }
        }

        private void Command(Command command)
        {
            var match = Match!;
            var r = match.Apply(Human, command);
            Collect(match);
            if (r != Rejection.None)
            {
                Cues.Reject++;
                return;
            }

            // 都市を建てたらその都市を、動ききった部隊なら次の部隊を選ぶ
            if (command.Kind == CommandKind.Found && match.CityAt(match.Events.Count > 0 ? match.Events[match.Events.Count - 1].Tile : -1) is { } founded)
            {
                Select(-1, founded.Id);
            }
            else if (command.Kind is CommandKind.Move or CommandKind.Attack && (match.FindUnit(command.Unit)?.MovesLeft ?? 0) == 0)
            {
                NextUnit();
            }

            Version++;
        }

        private void EndHumanTurn()
        {
            Select(-1, -1);
            Command(Core.Command.EndTurn());
            _aiTimer = 0;
        }

        // ---- 進行 ----

        private void TickOnce()
        {
            if (Screen != FlowScreen.Playing || Match == null || !HasFocus) { return; }
            var match = Match;
            if (match.IsOver)
            {
                if (--FinishTicks <= 0) { ToResult(); }
                return;
            }

            if (!IsAiTurn) { return; }
            var civ = match.Active;
            if (_settings.AiStepTicks == 0)
            {
                for (var i = 0; i < MaxAiCommands && match.Active == civ && !match.IsOver; i++) { AiStep(match); }
                if (match.Active == civ && !match.IsOver) { ForceAiEnd(match); }
                return;
            }

            if (++_aiTimer < _settings.AiStepTicks) { return; }
            _aiTimer = 0;
            AiStep(match);
            if (_aiCommands >= MaxAiCommands && match.Active == civ && !match.IsOver) { ForceAiEnd(match); }
        }

        private int _aiCommands;

        private void AiStep(Match match)
        {
            var civ = match.Active;
            var ai = _ais[civ] ?? throw new InvalidOperationException($"文明 {civ} の AI がいません");
            var cmd = ai.Next(new CivView(match, civ));
            var r = match.Apply(civ, cmd);
            _aiCommands++;
            if (r != Rejection.None) { ai.Rejected(cmd); }
            Collect(match);
        }

        private void ForceAiEnd(Match match)
        {
            ForcedAiEnds++;
            match.EndTurn(match.Active);
            Collect(match);
        }

        /// <summary>出来事を音の合図と出来事の欄へ。手番が替わったら版を進め、人間の手番の始めに部隊を選ぶ。</summary>
        private void Collect(Match match)
        {
            Changes++;
            var turnChanged = false;
            foreach (var e in match.Events)
            {
                switch (e.Kind)
                {
                    case GameEventKind.Moved:
                        if (e.Civ == Human || match.IsVisible(Human, e.Tile)) { Cues.Move++; }
                        break;
                    case GameEventKind.Attacked:
                        if (e.Civ == Human || match.IsVisible(Human, e.Tile)) { Cues.Attack++; }
                        break;
                    case GameEventKind.UnitKilled:
                        // 見えない所で倒れた部隊は鳴らさない（出来事の文と同じ規則）
                        if (e.Civ == Human || match.IsVisible(Human, e.Tile)) { Cues.Kill++; }
                        break;
                    case GameEventKind.CityFounded:
                        if (e.Civ == Human) { Cues.Found++; }
                        break;
                    case GameEventKind.Built:
                        if (e.Civ == Human) { Cues.Built++; }
                        break;
                    case GameEventKind.TechDiscovered:
                        if (e.Civ == Human) { Cues.Tech++; }
                        break;
                    case GameEventKind.CityCaptured:
                        Cues.Capture++;
                        break;
                    case GameEventKind.TurnStarted:
                        turnChanged = true;
                        if (e.Civ == Human) { Cues.TurnStart++; }
                        break;
                    case GameEventKind.GameOver:
                        Cues.End++;
                        FinishTicks = _settings.FinishTicks;
                        break;
                }

                var text = Spectating ? Messages.DescribeSpectating(e, match) : Messages.Describe(e, match, Human);
                if (text != null) { AddLog(text); }
            }

            if (!turnChanged) { return; }
            _aiCommands = 0;
            _aiTimer = 0;
            Version++;
            if (match.Active == Human && !match.IsOver && !Spectating)
            {
                SelectedUnit = -1;
                SelectedCity = -1;
                NextUnit();
            }
        }

        private void AddLog(string text)
        {
            _log.Add(text);
            while (_log.Count > _settings.LogLines) { _log.RemoveAt(0); }
        }

        // ---- 画面 ----

        private void ConfirmTitle()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleStart:
                    StartMatch(false);
                    break;
                case TitleWatch:
                    StartMatch(true);
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                default:
                    QuitRequested = true;
                    break;
            }
        }

        private void ConfirmPause()
        {
            Cues.Choose++;
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartMatch(Spectating); }
            else { ToTitle(); }
        }

        private void StartMatch(bool spectate)
        {
            Spectating = spectate;
            MatchSeed = _nextSeed;

            // 再戦は新しいシード（起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Match = MatchFactory?.Invoke(MatchSeed) ?? Core.Match.Create(_config, MatchSeed);
            View = spectate ? CivView.Observer(Match, Human) : new CivView(Match, Human);
            _ais[Human] = spectate ? new AiPlayer(_ai) : null;
            _ais[Computer] = new AiPlayer(_ai);
            MatchSerial++;
            Outcome = null;
            FinishTicks = _settings.FinishTicks;
            _log.Clear();
            _aiCommands = 0;
            _aiTimer = 0;
            SelectedUnit = -1;
            SelectedCity = -1;
            SetScreen(FlowScreen.Playing);
            AddLog(spectate
                ? $"観戦：赤の国と青の国を AI が進めます（{_config.Turns} ターン、Esc で一時停止）"
                : $"ターン 1：あなたの番です（{_config.Turns} ターンでスコアの多い方の勝ち）");
            Cues.TurnStart++;
            if (Match.Active == Human && !spectate) { NextUnit(); }
        }

        private void ToResult()
        {
            var m = Match!;
            Outcome = m.Winner == Human ? App.Outcome.Win : m.Winner < 0 ? App.Outcome.Draw : App.Outcome.Loss;
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void ToTitle()
        {
            Match = null;
            View = null;
            _ais[Human] = null;
            _ais[Computer] = null;
            Spectating = false;
            SelectedUnit = -1;
            SelectedCity = -1;
            _log.Clear();
            MenuCursor = TitleStart;
            SetScreen(FlowScreen.Title);
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Version++;
            Changes++;
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }
    }
}
