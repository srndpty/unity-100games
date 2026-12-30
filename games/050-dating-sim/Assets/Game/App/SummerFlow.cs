using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core.Data;
using Game.Core.Play;
using Game.Core.Save;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Playing,
        Paused,
        Result,

        /// <summary>読めないセーブを上書きして始めるかの確認（タイトルの「はじめから」で開く）。</summary>
        OverwriteConfirm,
    }

    /// <summary>遊んでいる間の段（一時停止の間も残る）。</summary>
    public enum PlayView
    {
        /// <summary>朝：行動を選ぶ。</summary>
        Morning,

        /// <summary>行動の結果（段階と能力値の増減）。</summary>
        Report,

        /// <summary>イベントの会話と選択肢。</summary>
        Scene,

        /// <summary>ED の会話。</summary>
        Ending,
    }

    /// <summary>メニューの 1 項目。</summary>
    public sealed class MenuItem
    {
        public MenuItem(string label, bool enabled, string detail = "")
        {
            Label = label;
            Enabled = enabled;
            Detail = detail;
        }

        public string Label { get; }
        public bool Enabled { get; }

        /// <summary>選べない理由など（空なら出さない）。</summary>
        public string Detail { get; }
    }

    /// <summary>能力値の 1 行（HUD の棒・ハート）。</summary>
    public sealed class StatLine
    {
        public StatLine(string id, string name, int value, int min, int max, bool isHeart)
        {
            Id = id;
            Name = name;
            Value = value;
            Min = min;
            Max = max;
            IsHeart = isHeart;
        }

        public string Id { get; }
        public string Name { get; }
        public int Value { get; }
        public int Min { get; }
        public int Max { get; }
        public bool IsHeart { get; }

        /// <summary>好感度の段階（ハート 0〜5）。</summary>
        public int Hearts => IsHeart ? Math.Min(5, (Value - Min) * 5 / Math.Max(1, Max - Min)) : 0;

        /// <summary>棒の長さ（0〜1）。</summary>
        public float Fill => (float)(Value - Min) / Math.Max(1, Max - Min);
    }

    /// <summary>
    /// 画面の流れ（タイトル → 夏休み（朝 → 結果 → イベント → … → ED）→ 結果画面 → タイトル）。
    /// 夏休み（<see cref="Summer"/>）を動かすのはここだけで、Unity 層には表示用の値だけを見せる。
    /// 入力は 1 本の列で順に当てる（012）。時間は Tick で数え、実時間は <see cref="UpdateFrame"/> で Tick に直す。
    /// 朝ごとに自動セーブ（1 枠）し、ED を読み終えたら消す。
    /// 既存のセーブを守るのは <see cref="SnapshotSave{T}"/>。読めなかった・後から現れたセーブは、確かめるまで書き換えない。
    /// 読めているセーブを「はじめから」で失う前に確かめるのは、この画面の流れが行う（<see cref="_known"/>）。
    /// 保存領域が例外を投げても、先に画面と状態を決めてあるので、そのまま遊び続けられる（例外は呼び出し側へ伝える）。
    /// </summary>
    public sealed class SummerFlow
    {
        public const int TitleNew = 0;
        public const int TitleContinue = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int OverwriteCancel = 0;
        public const int OverwriteYes = 1;

        /// <summary>遊んだ時間の上限（99:59:59）。</summary>
        public const double MaxPlaySeconds = 359999;

        /// <summary>
        /// セーブとして読むバイト数の上限。書ける最大のセーブを 1 文字 4 バイト（UTF-32）・CRLF・BOM に変換しても収まる
        /// （<c>SaveFileTests</c> で台本から計算して確かめる）。超えたら「読めない」として守る。
        /// </summary>
        public const int MaxSaveFileBytes = 64 * 1024;

        /// <summary>タイトルへ戻った直後に、決定キーの連打で「はじめから」「つづきから」を始めない Tick。方向キーを押せばすぐ選べる。</summary>
        public const int GuardTicks = 30;

        private const int MaxReasonLength = 120;

        private static readonly string[] _weekdayNames = { "月", "火", "水", "木", "金", "土", "日" };

        private readonly SummerBook _book;
        private readonly SnapshotSave<SavedMorning> _save;
        private readonly FlowSettings _settings;

        /// <summary>入力と、それを受け取ったときの <see cref="_menuEpoch"/>。</summary>
        private readonly Queue<(Intent Intent, int Epoch)> _intents = new();
        private readonly ReadOnlyCollection<MenuItem> _pauseItems;
        private readonly List<string> _reportChanges = new();
        private readonly List<string> _sceneChanges = new();

        /// <summary>会話の始めに当たったが、まだ表示に出していない能力値の増減（会話が終わったら 0 に戻す）。</summary>
        private readonly int[] _hidden;
        private Summer? _summer;
        private int _nextSeed;
        private int _line;
        private bool _choosing;
        private int _revealTicks;
        private bool _revealedAll;
        private int _background = -1;
        private int _scene = -1;
        private int _reportAction = -1;
        private int _reportOutcome = -1;
        private int _reportDay;
        private Weekday _reportWeekday;
        private int _sceneStartCollected = -1;
        private int _ending = -1;
        private double _accumulator;
        private long _noticeUntil;

        /// <summary>今の夏休みのセーブ（最後に保存した、つづきからなら引き継いだもの）を消す権限。一度も保存できていなければ null。</summary>
        private SaveOwnership? _ownSave;

        /// <summary>消せなかった、終わった夏休みのセーブを消す権限。消えるまで「つづきから」に出さない。</summary>
        private SaveOwnership? _staleSave;
        private string _staleReason = "";

        /// <summary>上書きを確かめている相手（壊れた・消えた・後から見つけたセーブ）。</summary>
        private OverwriteTicket? _overwrite;

        /// <summary>
        /// 上書きを確かめている相手が、読めている「つづきから」のセーブのとき、その中身。共通部品には守るものに見えず、券を出さない。
        /// 確認の画面の間だけ持つ。<see cref="_overwrite"/> と両方 null なら、相手は読めないセーブ（読めるまで上書きさせない）。
        /// </summary>
        private string? _known;

        /// <summary>「読めるようになりました」と知らせたセーブ。</summary>
        private string? _announced;

        /// <summary>画面が替わる・タイトルの項目の意味が替わるたびに増える。替わる前に受け取った入力は、替わった後に当てない。</summary>
        private int _menuEpoch;
        private long _guardUntil;

        public SummerFlow(SummerBook book, ISaveStore store, int firstSeed, FlowSettings? settings = null)
        {
            _book = book ?? throw new ArgumentNullException(nameof(book));
            if (store == null) { throw new ArgumentNullException(nameof(store)); }
            // 検証した値を外から書き換えられないよう、複製を持つ。
            _settings = settings?.Copy() ?? new FlowSettings();
            var errors = _settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException(string.Join("\n", errors), nameof(settings)); }
            _nextSeed = firstSeed;
            _hidden = new int[book.Stats.Count];
            _pauseItems = Array.AsReadOnly(new[] { new MenuItem("つづける", true), new MenuItem("タイトルへ", true) });
            _save = new SnapshotSave<SavedMorning>(store, Decode);
            MenuCursor = DefaultTitleItem;
        }

        public SummerBook Book => _book;

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public PlayView View { get; private set; } = PlayView.Morning;

        /// <summary>画面の版。画面・段・会話の行・選択肢が変わるたびに増える。クリックはこの版を持って送る。</summary>
        public int Version { get; private set; }

        public long Ticks { get; private set; }

        public AudioCues Cues { get; } = new();

        /// <summary>案内の文（出していなければ空）。</summary>
        public string Notice { get; private set; } = "";

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        /// <summary>遊んだ時間（遊んでいる画面でフォーカスがある間だけ数える。Tick の上限とは別、017）。</summary>
        public double PlaySeconds { get; private set; }

        /// <summary>夏休みに受け付けられた命令（行動・送る・選ぶ）の通し番号（操縦役が実行を確かめる、048）。</summary>
        public int Commands { get; private set; }

        public int MenuCursor { get; private set; }

        public IReadOnlyList<MenuItem> TitleItems => Array.AsReadOnly(new[]
        {
            new MenuItem("はじめから", true),
            new MenuItem("つづきから", CanContinue, SaveDetail()),
            new MenuItem("操作説明", true),
            new MenuItem("終了", true),
        });

        public IReadOnlyList<MenuItem> PauseItems => _pauseItems;

        /// <summary>上書きの確認の項目。読めないセーブは、読めるようになるまで上書きさせず、読み直すだけにする。</summary>
        public IReadOnlyList<MenuItem> OverwriteItems =>
            Array.AsReadOnly(new[] { new MenuItem("やめる", true), new MenuItem(CanOverwrite ? "上書きしてはじめる" : "もう一度読む", true) });

        private bool CanOverwrite => _overwrite != null || _known != null;

        /// <summary>上書きの確認の本文（どのセーブを、なぜ確かめるか）。</summary>
        public string OverwriteMessage { get; private set; } = "";

        /// <summary>今の夏休みの最後の自動セーブができていない理由。できていれば空。</summary>
        public string SaveProblem { get; private set; } = "";

        /// <summary>一時停止に添える文（セーブできていないときだけ、失うものを示す）。</summary>
        public string PauseMessage => SaveProblem.Length == 0 ? ""
            : SaveProblem + (_ownSave == null
                ? "\nこの夏休みは一度もセーブできていません。タイトルへ戻ると失われます。"
                : "\nタイトルへ戻ると、最後にセーブできた朝からになります。");

        /// <summary>能力値の詳細を開いているか（Tab）。</summary>
        public bool DetailOpen { get; private set; }

        /// <summary>遊んでいる（一時停止を含む）か。</summary>
        public bool InSummer => _summer != null && Screen is FlowScreen.Playing or FlowScreen.Paused;

        // ---- 夏休みの表示 ----

        /// <summary>表示する日。結果の段では行動した日（出来事のない日は Core が次の朝まで進んでいる）。</summary>
        public int Day => _summer == null ? 0 : InReport ? _reportDay : _summer.Day;

        public int Days => _book.Days;

        public string WeekdayName => _summer == null ? "" : _weekdayNames[(int)(InReport ? _reportWeekday : _summer.Weekday)];

        private bool InReport => InSummer && View == PlayView.Report;

        public IReadOnlyList<StatLine> Stats
        {
            get
            {
                var list = new List<StatLine>();
                if (_summer == null) { return list.AsReadOnly(); }
                foreach (var s in _book.Stats) { list.Add(new StatLine(s.Id, s.Name, _summer.Stat(s.Index) - _hidden[s.Index], s.Min, s.Max, s.IsHeart)); }
                return list.AsReadOnly();
            }
        }

        /// <summary>朝の行動の一覧（選べない行動は理由付き）。</summary>
        public IReadOnlyList<MenuItem> Actions
        {
            get
            {
                var list = new List<MenuItem>();
                if (_summer == null) { return list.AsReadOnly(); }
                foreach (var a in _book.Actions)
                {
                    var ok = _summer.CanChoose(a.Index);
                    list.Add(new MenuItem(a.Name, ok, ok ? "" : UnavailableReason(a)));
                }

                return list.AsReadOnly();
            }
        }

        /// <summary>今のメニュー（タイトル・一時停止・朝の行動・選択肢）。</summary>
        public IReadOnlyList<MenuItem> MenuItems => Screen switch
        {
            FlowScreen.Title => TitleItems,
            FlowScreen.Paused => _pauseItems,
            FlowScreen.OverwriteConfirm => OverwriteItems,
            FlowScreen.Playing when View == PlayView.Morning => Actions,
            FlowScreen.Playing when IsChoice => OptionItems(),
            _ => Array.Empty<MenuItem>(),
        };

        /// <summary>結果の見出し（「勉強 — 大成功」）。</summary>
        public string ReportTitle => InSummer && View == PlayView.Report
            ? _book.Actions[_reportAction].Name + " — " + _book.Outcomes[_reportOutcome].Name
            : "";

        /// <summary>結果の段階の番号（結果の段の外は -1）。</summary>
        public int ReportOutcome => InSummer && View == PlayView.Report ? _reportOutcome : -1;

        /// <summary>結果の能力値の増減（「学力 +6」）。</summary>
        public IReadOnlyList<string> ReportChanges => _reportChanges.AsReadOnly();

        public bool InText => InSummer && View is PlayView.Scene or PlayView.Ending;

        public bool IsChoice => InSummer && View == PlayView.Scene && _choosing;

        private SceneLine? CurrentLine
        {
            get
            {
                var lines = CurrentLines;
                return lines != null && _line < lines.Count ? lines[_line] : null;
            }
        }

        private IReadOnlyList<SceneLine>? CurrentLines => !InText ? null
            : View == PlayView.Ending ? _book.Endings[_ending].Lines
            : _book.Events[_scene].Lines;

        /// <summary>話者の人物の ID（地の文・会話の外は空）。</summary>
        public string SpeakerId => CurrentLine is { Speaker: >= 0 } l ? _book.Characters[l.Speaker].Id : "";

        public string SpeakerName => CurrentLine is { Speaker: >= 0 } l ? _book.Characters[l.Speaker].Name : "";

        /// <summary>話者の名前の色（0xRRGGBB、地の文は 0）。</summary>
        public uint SpeakerColor => CurrentLine is { Speaker: >= 0 } l ? _book.Characters[l.Speaker].Color : 0;

        /// <summary>話者の表情の ID。</summary>
        public string Face => CurrentLine is { Speaker: >= 0 } l ? _book.Characters[l.Speaker].Faces[l.Face] : "";

        public string FullText => CurrentLine?.Text ?? "";

        public int VisibleChars => IsRevealed ? FullText.Length : Math.Min(FullText.Length, 1 + (_revealTicks / Math.Max(1, _settings.TicksPerChar)));

        public string VisibleText => FullText.Substring(0, VisibleChars);

        public bool IsRevealed => _revealedAll || _settings.TicksPerChar == 0 || (1 + (_revealTicks / Math.Max(1, _settings.TicksPerChar))) >= FullText.Length;

        public IReadOnlyList<string> Options
        {
            get
            {
                var list = new List<string>();
                if (IsChoice)
                {
                    foreach (var c in _book.Events[_scene].Choices) { list.Add(c.Text); }
                }

                return list.AsReadOnly();
            }
        }

        /// <summary>今の背景の ID（夏休みの外は空）。</summary>
        public string Background => InSummer || Screen == FlowScreen.Result ? _book.Backgrounds[Math.Max(0, _background)].Id : "";

        /// <summary>今のイベント（会話の外は -1）。</summary>
        public int SceneIndex => InSummer && View == PlayView.Scene ? _scene : -1;

        // ---- 結果画面 ----

        public int EndingIndex => _ending;

        public string EndingName => _ending >= 0 ? _book.Endings[_ending].Name : "";

        /// <summary>試合の状態のハッシュ（夏休みの外は 0）。</summary>
        public uint SummerHash => _summer?.Hash() ?? 0;

        internal Summer? Summer => _summer;

        // ---- 入力 ----

        public void Enqueue(Intent intent) => _intents.Enqueue((intent, _menuEpoch));

        public void Press(InputButton button) => Enqueue(Intent.Press(button));

        /// <summary>今の画面の項目をクリックする（テスト・操縦役）。</summary>
        public void Click(int index) => Enqueue(Intent.Click(index, Version));

        /// <summary>実時間で進める。たまった入力を順に当ててから、経過時間ぶんの Tick を進める（1 フレームの上限あり）。</summary>
        public void UpdateFrame(double deltaSeconds)
        {
            // 保存領域の例外で抜けるフレームでも、時計は同じだけ進める。
            try { FlushIntents(); }
            finally { AdvanceClock(deltaSeconds); }
        }

        private void AdvanceClock(double deltaSeconds)
        {
            CountPlayTime(Math.Max(0, deltaSeconds));
            _accumulator += Math.Max(0, deltaSeconds) * _settings.TickRate;
            var ticks = (int)Math.Floor(_accumulator);
            _accumulator -= ticks;
            if (ticks > _settings.MaxTicksPerFrame)
            {
                ticks = _settings.MaxTicksPerFrame;
                _accumulator = 0;
            }

            for (int i = 0; i < ticks; i++) { TickOnce(); }
        }

        /// <summary>Tick を進める（テスト・撮影）。</summary>
        public void StepTicks(int ticks)
        {
            try { FlushIntents(); }
            finally
            {
                for (int i = 0; i < ticks; i++) { TickOnce(); }
            }
        }

        public void FlushIntents()
        {
            try
            {
                while (_intents.Count > 0)
                {
                    var (intent, epoch) = _intents.Dequeue();
                    if (epoch == _menuEpoch) { Apply(intent); }
                }
            }
            catch
            {
                // 例外の前に押した残りを、例外の後の画面に当てない。
                _intents.Clear();
                throw;
            }
        }

        /// <summary>フォーカスを失ったら保留の入力を捨て、遊んでいれば一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            _intents.Clear();
            // 消えた入力が「やめる」のつもりだったかもしれないので、見ていない間に承認の選択を残さない（承認には選び直しを求める）。
            if (Screen == FlowScreen.OverwriteConfirm) { MenuCursor = OverwriteCancel; }
            if (Screen == FlowScreen.Playing)
            {
                MenuCursor = PauseResume;
                SetScreen(FlowScreen.Paused);
            }
        }

        // ---- 内部 ----

        private void Apply(Intent intent)
        {
            // フォーカスを失っている間は当てはめない（喪失の通知の後に届いた入力も遷移させない）。
            if (!HasFocus) { return; }
            if (intent.Button == InputButton.Click && intent.Version != Version) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (intent.Button is InputButton.Up or InputButton.Down) { _guardUntil = 0; }
                    if (intent.Button == InputButton.Confirm && GuardsTitle) { return; }
                    Menu(intent, TitleItems.Count, ConfirmTitle);
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, _pauseItems.Count, ConfirmPause); }
                    break;
                case FlowScreen.OverwriteConfirm:
                    if (intent.Button == InputButton.Cancel) { CancelOverwrite(); }
                    else { Menu(intent, OverwriteItems.Count, ConfirmOverwrite); }
                    break;
                case FlowScreen.HowTo:
                case FlowScreen.Result:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Click) { ToTitle(); }
                    break;
                case FlowScreen.Playing:
                    Playing(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    break;
                case InputButton.Confirm:
                    confirm();
                    break;
                case InputButton.Click when intent.Index >= 0 && intent.Index < count:
                    MenuCursor = intent.Index;
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            var item = TitleItems[MenuCursor];
            if (!item.Enabled)
            {
                Cues.Reject++;
                if (item.Detail.Length > 0) { ShowNotice(item.Detail); }
                return;
            }

            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleNew:
                    StartNew();
                    break;
                case TitleContinue:
                    Continue();
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        /// <summary>
        /// 「はじめから」。先に読み直し、読めるようになった・後から現れたセーブがあれば「つづきから」を勧め、
        /// それでも選んだとき・「つづきから」で遊べるセーブがある・壊れている・消えた・まだ読めないときは確認へ進む。どれでもなければすぐ始める。
        /// </summary>
        private void StartNew()
        {
            Version++;
            RemoveStale();
            if (ReloadFindsAnother())
            {
                ShowFound();
                return;
            }

            if (_save.IsProtected || CanContinue)
            {
                OpenOverwrite();
                return;
            }

            StartSummer(new Summer(_book, _nextSeed), 0, null);
            AdvanceSeed();
            AutoSave();
        }

        private void OpenOverwrite()
        {
            _overwrite = _save.AskOverwrite();
            _known = _save.IsProtected ? null : _save.Content;
            OverwriteMessage = _save.Existing switch
            {
                ExistingSave.Valid when _known != null => $"今のセーブ（{MorningDetail()}）を上書きして、1 日目からはじめます。\n元のセーブは戻せません。",
                ExistingSave.Valid when IsStale(_save.Content) => "終わった夏休みのセーブが残っています。\nこのセーブを上書きします。",
                ExistingSave.Valid => $"読めるようになったセーブ（{MorningDetail()}）を上書きします。元のセーブは戻せません。",
                ExistingSave.Vanished => SaveDetail() + "\n新しくセーブを作ってはじめます。元のセーブが戻ってきても残りません。",
                ExistingSave.Unreadable => SaveDetail() + "\n読めるようになるまで、このセーブは上書きできません。",
                _ => SaveDetail() + "\nこのセーブを上書きします。元のセーブは戻せません。",
            };

            // 確認の既定は「やめる」。開いた決定の連打・長押しでは上書きしない。
            MenuCursor = OverwriteCancel;
            SetScreen(FlowScreen.OverwriteConfirm);
        }

        private void CancelOverwrite()
        {
            _save.CancelOverwrite();
            ToTitle();
        }

        /// <summary>確かめた相手に、この 1 回だけ上書きする。書けてから始め、書けなければ元のファイルを残してタイトルへ戻る。</summary>
        private void ConfirmOverwrite()
        {
            Cues.Choose++;
            if (MenuCursor != OverwriteYes)
            {
                CancelOverwrite();
                return;
            }

            if (!CanOverwrite)
            {
                ToTitle();
                if (_save.Existing == ExistingSave.Unreadable) { ShowNotStarted(_save.ExistingReason); }
                return;
            }

            var summer = new Summer(_book, _nextSeed);
            var first = SummerSaveCodec.Encode(_book, summer.Snapshot(), 0);
            string failure;
            SaveOwnership? ownership;
            try
            {
                failure = _overwrite != null ? _save.WriteConfirmed(_overwrite, first, out ownership).Reason
                    : ReplaceKnown(_known!, first, out ownership);
            }
            catch
            {
                // 相手を使い切った確認の画面を残さない。
                ShowTitle();
                throw;
            }

            if (ownership != null)
            {
                StartSummer(summer, 0, ownership);
                AdvanceSeed();
                return;
            }

            ToTitle();
            ShowNotStarted(failure);
        }

        /// <summary>読み直して、確かめた中身のまま残っているときだけ、その場で書く。書けなければ <paramref name="ownership"/> は null で、理由を返す。</summary>
        private string ReplaceKnown(string known, string text, out SaveOwnership? ownership)
        {
            ownership = null;
            _save.Reload();
            if (_save.Existing == ExistingSave.Unreadable) { return _save.ExistingReason; }
            if (_save.IsProtected || !Same(_save.Content, known)) { return "確かめている間に、既存のセーブが変わりました"; }
            return _save.Write(text, out ownership).Reason;
        }

        private void ShowNotStarted(string reason) =>
            ShowNotice($"セーブを上書きできなかったので、始めていません：{Short(reason)}（元のファイルは変えていません）");

        /// <summary>再戦は新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）。始められなかったときは進めない。</summary>
        private void AdvanceSeed() => _nextSeed = unchecked(_nextSeed * 1103515245 + 12345);

        private void Continue()
        {
            Version++;

            // 見つけたセーブは TryTake が読み直す。
            if (!_save.Found) { _save.Reload(); }
            if (_save.Existing == ExistingSave.Valid && _save.TryTake(out var saved, out var ownership))
            {
                if (!IsStale(ownership!.Content))
                {
                    // 読んだものと同じ内容は書き直さない。
                    StartSummer(saved.Summer, saved.PlaySeconds, ownership);
                    return;
                }

                // 勧めた後に、終わった夏休みへ戻っていた。再開させず、引き継いだ新しい権限で消し直す。
                _staleSave = ownership;
                RemoveStale();
            }

            Cues.Reject++;
            var reason = SaveDetail();
            if (ReloadFindsAnother()) { ShowFound(); }
            else
            {
                _menuEpoch++;
                ShowNotice(reason);
            }
        }

        private void ConfirmPause()
        {
            Cues.Choose++;
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
        }

        private void Playing(Intent intent)
        {
            // 詳細はモーダル：開いている間は Tab と Esc で閉じるだけで、背後の行動・選択・会話送りを受け付けない。
            if (DetailOpen)
            {
                if (intent.Button is InputButton.Detail or InputButton.Cancel) { SetDetail(false); }
                return;
            }

            switch (intent.Button)
            {
                case InputButton.Cancel:
                    MenuCursor = PauseResume;
                    SetScreen(FlowScreen.Paused);
                    return;
                case InputButton.Detail:
                    SetDetail(true);
                    return;
                default:
                    break;
            }

            switch (View)
            {
                case PlayView.Morning:
                    Menu(intent, _book.Actions.Count, ConfirmAction);
                    break;
                case PlayView.Report:
                    if (intent.Button is InputButton.Confirm or InputButton.Click) { AfterCommand(); }
                    break;
                case PlayView.Scene:
                case PlayView.Ending:
                    if (IsChoice) { Menu(intent, _book.Events[_scene].Choices.Count, ConfirmChoice); }
                    else if (intent.Button is InputButton.Confirm or InputButton.Click or InputButton.Down) { ConfirmText(); }
                    break;
                default:
                    throw new InvalidOperationException($"未知の段 {View}");
            }
        }

        private void ConfirmAction()
        {
            var s = _summer!;
            var a = _book.Actions[MenuCursor];
            if (!s.CanChoose(a.Index))
            {
                Cues.Reject++;
                ShowNotice(UnavailableReason(a));
                return;
            }

            // 出来事のない日は Core が次の朝まで進むので、結果の段では行動した日を出す。
            _reportDay = s.Day;
            _reportWeekday = s.Weekday;
            var r = s.ChooseAction(a.Index);
            if (!r.Accepted) { throw new InvalidOperationException(r.ToString()); }
            Commands++;
            Cues.Choose++;
            // 出来事のない日は次の朝まで進むので、行動と結果の段階は出来事から読む。
            foreach (var e in s.Events)
            {
                if (e.Kind != SummerEventKind.ActionDone) { continue; }
                _reportAction = e.Index;
                _reportOutcome = e.Value;
            }

            if (_book.Outcomes[_reportOutcome].Percent > 100) { Cues.Great++; }
            _background = a.Background >= 0 ? a.Background : 0;
            _reportChanges.Clear();
            Collect(s.Events, _reportChanges);
            CollectSceneStart(s);
            SetView(PlayView.Report);
        }

        private void ConfirmChoice()
        {
            var r = _summer!.Choose(MenuCursor);
            if (!r.Accepted)
            {
                Cues.Reject++;
                return;
            }

            Commands++;
            Cues.Choose++;
            Collect(_summer.Events, _sceneChanges);
            AfterCommand();
        }

        /// <summary>会話の決定：表示途中なら全文を出し、出し終えていれば次の行・選択肢・次の段へ。</summary>
        private void ConfirmText()
        {
            if (!IsRevealed)
            {
                // 全文を出したら受付の版を進め、同じフレームの 2 回目のクリックで送らない（046）。
                _revealedAll = true;
                Version++;
                return;
            }

            Cues.Advance++;
            var lines = CurrentLines!;
            if (_line + 1 < lines.Count)
            {
                _line++;
                ShowLine();
                return;
            }

            if (View == PlayView.Ending)
            {
                Finish();
                return;
            }

            if (_book.Events[_scene].Choices.Count > 0)
            {
                _choosing = true;
                MenuCursor = 0;
                Version++;
                return;
            }

            var r = _summer!.Continue();
            if (!r.Accepted) { throw new InvalidOperationException(r.ToString()); }
            Commands++;
            Collect(_summer.Events, _sceneChanges);
            AfterCommand();
        }

        /// <summary>命令の後：夏休みの段に合わせて、イベント・ED・次の朝へ進む。</summary>
        private void AfterCommand()
        {
            var s = _summer!;
            if (View == PlayView.Scene)
            {
                // 会話が終わったので、始めに当たった効果も能力値の表示に出す。
                if (_sceneChanges.Count > 0) { ShowNotice(string.Join("　", _sceneChanges)); }
                _sceneChanges.Clear();
                Array.Clear(_hidden, 0, _hidden.Length);
            }

            switch (s.Phase)
            {
                case Phase.Scene:
                    BeginScene(s.Scene);
                    break;
                case Phase.Ended:
                    BeginEnding(s.Ending);
                    break;
                default:
                    Morning();
                    AutoSave();
                    break;
            }
        }

        private void BeginScene(int index)
        {
            _scene = index;
            var e = _book.Events[index];
            if (e.Background >= 0) { _background = e.Background; }
            _line = 0;
            _choosing = false;
            CollectSceneStart(_summer!);
            SetView(PlayView.Scene);
            ShowLine();
        }

        private void BeginEnding(int index)
        {
            _ending = index;
            _scene = -1;
            var e = _book.Endings[index];
            if (e.Background >= 0) { _background = e.Background; }
            _line = 0;
            _choosing = false;
            Cues.Ending++;
            SetView(PlayView.Ending);
            ShowLine();
        }

        private void Morning()
        {
            _scene = -1;
            _choosing = false;
            _background = 0;
            MenuCursor = FirstAvailable();
            SetView(PlayView.Morning);
        }

        private void ShowLine()
        {
            var bg = CurrentLine?.Background ?? -1;
            if (bg >= 0) { _background = bg; }
            _revealTicks = 0;
            _revealedAll = false;
            Version++;
        }

        /// <summary>出来事から能力値の増減の文を作る。会話の中の出来事は、始まりの区切り（SceneStarted）の前後で分ける。</summary>
        private void Collect(IReadOnlyList<SummerEvent> events, List<string> into, bool afterScene = false)
        {
            var started = false;
            foreach (var e in events)
            {
                if (e.Kind == SummerEventKind.SceneStarted) { started = true; }
                if (e.Kind != SummerEventKind.StatChanged || started != afterScene) { continue; }
                var stat = _book.Stats[e.Index];
                if (stat.IsHeart && e.Value > 0) { Cues.Heart++; }
                into.Add(stat.Name + (e.Value > 0 ? " +" : " ") + e.Value);
            }
        }

        /// <summary>
        /// 会話が始まったときに当たった効果（@do）は、その会話が終わるまで能力値の表示に出さず（<see cref="_hidden"/>）、終わったときに案内する。
        /// 命令ごとに 1 回だけ集める（行動の結果の段と、その後の会話の始まりが同じ命令の出来事を読むため）。
        /// </summary>
        private void CollectSceneStart(Summer s)
        {
            if (_sceneStartCollected == Commands) { return; }
            _sceneStartCollected = Commands;
            var started = false;
            foreach (var e in s.Events)
            {
                if (e.Kind == SummerEventKind.SceneStarted) { started = true; }
                if (started && e.Kind == SummerEventKind.StatChanged) { _hidden[e.Index] += e.Value; }
            }

            Collect(s.Events, _sceneChanges, afterScene: true);
        }

        /// <summary>夏休みを始める（保存はしない）。<paramref name="ownership"/> は、引き継いだ・始める前に書けたセーブの権限。</summary>
        private void StartSummer(Summer s, double playSeconds, SaveOwnership? ownership)
        {
            _ownSave = ownership;
            if (ownership != null) { _staleSave = null; }
            (_overwrite, _known) = (null, null);
            _announced = null;
            SaveProblem = "";
            _summer = s;
            _ending = -1;
            _reportChanges.Clear();
            _sceneChanges.Clear();
            Array.Clear(_hidden, 0, _hidden.Length);
            _sceneStartCollected = -1;
            DetailOpen = false;
            PlaySeconds = playSeconds;
            SetScreen(FlowScreen.Playing);
            Morning();
        }

        private void SetDetail(bool open)
        {
            DetailOpen = open;

            // 開閉の前に押したクリックを、開閉の後の画面に通さない。
            Version++;
        }

        /// <summary>
        /// 朝の状態を書く。守っているセーブがあれば書かず、失敗と同じく案内だけ出して遊び続ける（次の朝にまた試す）。
        /// </summary>
        private void AutoSave()
        {
            var before = SaveProblem;

            // 遊んだ時間は朝の時点までを保存し、再開したらそこから数える。
            var ms = (int)Math.Min(SummerSaveCodec.MaxPlayMilliseconds, Math.Round(PlaySeconds * 1000));
            var text = SummerSaveCodec.Encode(_book, _summer!.Snapshot(), ms);

            // 例外で抜けても「保存できた」と見せないよう、先に印を立てる（F19）。
            SaveProblem = "セーブを終えられませんでした";
            SaveWriteResult result;
            SaveOwnership? ownership;
            try
            {
                // 終わった夏休みの消し残しが、読めなかった間に「別のセーブ」扱いになっていれば、先に片付ける。
                if (_save.IsProtected) { RemoveStale(); }
                result = _save.Write(text, out ownership);
            }
            catch
            {
                ShowNotice(SaveProblem);
                throw;
            }

            if (ownership != null)
            {
                _ownSave = ownership;
                _staleSave = null;
                SaveProblem = before;
                ClearProblem();
                return;
            }

            SaveProblem = (result.Status == SaveWriteStatus.Blocked ? "セーブを保留しています：" : "セーブできませんでした：") + Short(result.Reason);
            ShowNotice(SaveProblem);
        }

        /// <summary>
        /// ED を読み終えた。ここで初めてセーブを消す（読む途中で終了しても 30 日目の朝から読み直せる）。
        /// 消すのは、この夏休みが保存した・引き継いだセーブだけ。一度も保存できていなければ、保存先に何があっても触れない。
        /// </summary>
        private void Finish()
        {
            SetScreen(FlowScreen.Result);
            ClearProblem();
            if (_ownSave != null) { _staleSave = _ownSave; }
            _ownSave = null;
            if (!RemoveStale()) { ShowNotice("セーブを消せませんでした：" + _staleReason); }
        }

        /// <summary>終わった夏休みのセーブが残っていれば消す。別のセーブに替わっていれば消さずに忘れる。残っているかもしれなければ false。</summary>
        private bool RemoveStale()
        {
            if (_staleSave == null) { return true; }
            _staleReason = "消し終えられませんでした";
            var result = _save.Delete(_staleSave);
            if (result.Completed)
            {
                _staleSave = null;
                return true;
            }

            _staleReason = Short(result.Reason);

            // 終わった夏休みに戻っていたので、次に別のセーブが見えたら、前と同じ中身でも改めて知らせる（確かめずに上書きしない）。
            if (IsStale(_save.Content)) { _announced = null; }
            return false;
        }

        /// <summary>解決した失敗の案内を、期限を待たずに消す。</summary>
        private void ClearProblem()
        {
            if (SaveProblem.Length > 0 && Notice == SaveProblem) { Notice = ""; }
            SaveProblem = "";
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        private static string Short(string reason) => FailureReason.OneLine(reason, MaxReasonLength);

        private bool IsStale(string? content) => _staleSave != null && Same(content, _staleSave.Content);

        /// <summary>
        /// 最後に読んだ中身が、消せていない終わった夏休みかもしれない（読めなければ分からないので、そうとみなす）。
        /// 消す権限が残っていても、最後に読めたのが別のセーブなら false。案内・「つづきから」は、これで中身に合わせる。
        /// </summary>
        private bool MayBeStale => _staleSave != null && (_save.Content == null || IsStale(_save.Content));

        private bool CanContinue => _save.Existing == ExistingSave.Valid && !MayBeStale;

        /// <summary>タイトルで最初に選ばれている項目。遊べるセーブがあれば「つづきから」。</summary>
        private int DefaultTitleItem => CanContinue ? TitleContinue : TitleNew;

        /// <summary>
        /// 戻った直後に、今の項目のまま決定を続けて押すと、確かめずに夏休みが始まるところか。
        /// 「つづきから」も、続けた連打が朝の行動と次の朝の保存まで届くので含める。
        /// </summary>
        public bool GuardsTitle => Ticks < _guardUntil && (MenuCursor != TitleNew || !_save.IsProtected);

        private string MorningDetail() => _save.Stored == null ? "保存した朝から" : $"{_save.Stored.Summer.Day} 日目の朝から";

        /// <summary>「つづきから」の説明（何日目からか、選べない理由）。最後に読んだ結果だけから作り、読み直さない。</summary>
        private string SaveDetail()
        {
            if (MayBeStale) { return "終わった夏休みのセーブを消せていません：" + _staleReason; }
            return _save.Existing switch
            {
                ExistingSave.Valid => MorningDetail(),
                ExistingSave.Missing => "セーブがありません",
                ExistingSave.Vanished => _save.ExistingReason,
                _ => "セーブを読めませんでした：" + Short(_save.ExistingReason),
            };
        }

        private bool Decode(string content, out SavedMorning value, out string reason)
        {
            var ok = SummerSaveCodec.TryDecode(_book, content, out var summer, out var ms, out var error);
            value = ok ? new SavedMorning(summer!, ms / 1000.0) : null!;
            reason = error?.ToString() ?? "";
            return ok;
        }

        /// <summary>読み直す。読めなかった・無かったはずのセーブか、消せていない夏休みと替わったセーブが見つかり、まだ知らせていなければ true。</summary>
        private bool ReloadFindsAnother()
        {
            _save.Reload();
            var found = CanContinue && (_save.Found || _staleSave != null) ? _save.Content : null;
            var news = found != null && !Same(found, _announced);
            _announced = found;
            return news;
        }

        private ReadOnlyCollection<MenuItem> OptionItems()
        {
            var list = new List<MenuItem>();
            foreach (var o in Options) { list.Add(new MenuItem(o, true)); }
            return list.AsReadOnly();
        }

        private int FirstAvailable()
        {
            for (int a = 0; a < _book.Actions.Count; a++)
            {
                if (_summer!.CanChoose(a)) { return a; }
            }

            return 0;
        }

        private string UnavailableReason(ActionDef a)
        {
            if (_summer!.Forced) { return "疲れて動けない。今日は休むしかない"; }
            return $"{WeekdayName}曜日は選べない";
        }

        private void TickOnce()
        {
            // 一時停止の間は時計も止める（案内の期限も減らさない、044）。
            if (Screen == FlowScreen.Paused) { return; }
            Ticks++;
            if (Notice.Length > 0 && Ticks >= _noticeUntil) { Notice = ""; }
            if (Screen == FlowScreen.Playing && InText && !IsChoice && !_revealedAll) { _revealTicks++; }
        }

        private void CountPlayTime(double seconds)
        {
            if (Screen != FlowScreen.Playing || !HasFocus) { return; }
            PlaySeconds = Math.Min(MaxPlaySeconds, PlaySeconds + seconds);
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        /// <summary>先にタイトルを出してから読み直す（保存領域が例外を投げても、夏休みのない一時停止や、相手のない確認を残さない）。</summary>
        private void ToTitle()
        {
            ShowTitle();
            RemoveStale();
            if (ReloadFindsAnother()) { ShowFound(); }
            else { MenuCursor = DefaultTitleItem; }
        }

        /// <summary>見つけたセーブを「つづきから」に合わせて知らせる。続けて押した決定では、そのセーブを消さず、再開もしない。</summary>
        private void ShowFound()
        {
            MenuCursor = TitleContinue;
            _guardUntil = Ticks + GuardTicks;
            _menuEpoch++;
            ShowNotice("セーブを読めるようになりました。「つづきから」で再開できます");
        }

        private void ShowTitle()
        {
            _summer = null;
            _ending = -1;
            _scene = -1;
            _choosing = false;
            DetailOpen = false;
            _background = -1;
            (_overwrite, _known) = (null, null);
            SaveProblem = "";
            Notice = "";
            MenuCursor = DefaultTitleItem;
            _guardUntil = Ticks + GuardTicks;
            SetScreen(FlowScreen.Title);
        }

        private void SetView(PlayView view)
        {
            View = view;
            Version++;
        }

        /// <summary>画面を替える。替わる前に受け取った残りの入力は、替わった後の画面に当てない（会話送りなど、遊んでいる間の段の変化では捨てない）。</summary>
        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Version++;
            _menuEpoch++;
        }

        private void ShowNotice(string text)
        {
            Notice = text;
            _noticeUntil = Ticks + _settings.NoticeTicks;
        }

        /// <summary>セーブから作り直した朝。</summary>
        private sealed class SavedMorning
        {
            public SavedMorning(Summer summer, double playSeconds)
            {
                Summer = summer;
                PlaySeconds = playSeconds;
            }

            public Summer Summer { get; }

            public double PlaySeconds { get; }
        }
    }
}
