using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core.Runtime;
using Game.Core.Save;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Reading,
        Paused,
        Result,

        /// <summary>読めない既読の記録を捨てて作り直すかの確認（タイトルから開く）。</summary>
        ReadLogConfirm,

        /// <summary>今の進行のものと分かっていないクイックセーブを上書きするかの確認（読む画面から開く）。</summary>
        QuickOverwriteConfirm,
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

    /// <summary>結果画面の結末の一覧の 1 行。</summary>
    public sealed class EndingEntry
    {
        public EndingEntry(string name, bool reached, bool current)
        {
            Name = name;
            Reached = reached;
            Current = current;
        }

        public string Name { get; }
        public bool Reached { get; }

        /// <summary>今回たどり着いた結末か。</summary>
        public bool Current { get; }
    }

    /// <summary>
    /// 画面の流れ（タイトル → 読む → 結果 → タイトル）と、読むときの文字送り・選択・既読スキップ・クイックセーブ。
    /// 実行器（<see cref="ScriptRunner"/>）を動かすのはここだけで、Unity 層には表示用の値だけを見せる。
    /// 入力は 1 本の列で順に当てる（012）。時間は Tick で数え、実時間は <see cref="UpdateFrame"/> で Tick に直す。
    /// </summary>
    public sealed class NovelFlow
    {
        public const int TitleNew = 0;
        public const int TitleContinue = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;

        /// <summary>既読の記録をつくりなおす（壊れている・無くなったときだけ出す）。</summary>
        public const int TitleRemake = 4;
        public const int RemakeCancel = 0;
        public const int RemakeYes = 1;
        public const int OverwriteCancel = 0;
        public const int OverwriteYes = 1;
        public const int PauseResume = 0;
        public const int PauseTitle = 1;

        /// <summary>確認を開いた・閉じた直後の連打を捨てる Tick。</summary>
        public const int GuardTicks = 30;

        /// <summary>案内に出す失敗の理由の字数。</summary>
        public const int MaxReason = 80;

        private const string NoQuick = "クイックセーブがありません";

        /// <summary>クイックセーブを試す前に出す。例外で抜けたときだけ残り、結末が分かれば成功か理由に替わる。</summary>
        private const string QuickUnfinished = "クイックセーブを終えられませんでした（まだ保存できていません）";

        private readonly CompiledScript _script;
        private readonly SnapshotSave<ScriptRunner> _quick;
        private readonly SaveSlot _readFile;
        private readonly FlowSettings _settings;
        private readonly Queue<(Intent Intent, int Menu, int Screen)> _intents = new();
        private readonly List<MenuItem> _titleItems = new();
        private readonly ReadOnlyCollection<MenuItem> _pauseItems;
        private readonly ReadOnlyCollection<MenuItem> _remakeItems;
        private readonly ReadOnlyCollection<MenuItem> _overwriteItems;
        private readonly ReadLog _log;
        private ScriptRunner? _runner;
        private bool _readDirty;
        private OverwriteTicket? _overwrite;
        private int _skipHeld;
        private int _skipTimer;
        private int _revealTicks;
        private bool _revealedAll;
        private double _accumulator;
        private long _guardUntil;
        private string _notice = "";
        private long _noticeUntil;
        private string _readNotice = "";
        private long _readNoticeUntil;
        private int _lastEnding = -1;

        /// <summary>決定とカーソルの意味が変わる（画面・選択肢・確認が替わる）たびに進む版。文字送りでは進まない。</summary>
        private int _menuEpoch;

        /// <summary>画面が替わるたびに進む版。確認の開閉は、開いた画面の続きとみなして数えない（開いた直後の「やめる」を効かせる）。</summary>
        private int _screenEpoch;

        public NovelFlow(CompiledScript script, ISaveStore quickStore, ISaveStore readStore, FlowSettings? settings = null)
        {
            _script = script ?? throw new ArgumentNullException(nameof(script));
            if (quickStore == null) { throw new ArgumentNullException(nameof(quickStore)); }
            if (readStore == null) { throw new ArgumentNullException(nameof(readStore)); }
            // 検証した値を外から書き換えられないよう、複製を持つ。
            _settings = settings?.Copy() ?? new FlowSettings();
            var errors = _settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException(string.Join("\n", errors), nameof(settings)); }
            _pauseItems = Array.AsReadOnly(new[] { new MenuItem("つづける", true), new MenuItem("タイトルへ", true) });
            _remakeItems = Array.AsReadOnly(new[] { new MenuItem("やめる", true), new MenuItem("つくりなおす", true) });
            _overwriteItems = Array.AsReadOnly(new[] { new MenuItem("やめる", true), new MenuItem("上書きする", true) });
            _log = new ReadLog(_script);
            _readFile = new SaveSlot(readStore);
            if (!ReadReadLog()) { ShowReadNotice($"既読の記録を読めなかったので、空から始めます：{ReadLogFailure}（元の記録は残しています）"); }
            _quick = new SnapshotSave<ScriptRunner>(quickStore, DecodeQuick);
            RefreshTitle();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面・待ち（文・選択肢）が変わるたびに増える。クリックはこの版を持って送る。</summary>
        public int Version { get; private set; }

        public long Ticks { get; private set; }

        public AudioCues Cues { get; } = new();

        /// <summary>案内の文（出していなければ空）。既読の記録の案内は別の行に持ち、クイックセーブの結果で消さない。</summary>
        public string Notice => _notice.Length == 0 ? _readNotice : _readNotice.Length == 0 ? _notice : _notice + "\n" + _readNotice;

        public bool QuitRequested { get; private set; }

        public int MenuCursor { get; private set; }

        public IReadOnlyList<MenuItem> TitleItems => _titleItems.AsReadOnly();

        public IReadOnlyList<MenuItem> PauseItems => _pauseItems;

        public IReadOnlyList<MenuItem> RemakeItems => _remakeItems;

        public IReadOnlyList<MenuItem> OverwriteItems => _overwriteItems;

        /// <summary>既読の記録を読めない理由（読めていれば空）。</summary>
        public string ReadLogFailure => _readFile.Existing == ExistingSave.Vanished ? "読めなかった記録が見つからなくなりました" : Short(_readFile.ExistingReason);

        /// <summary>クイックセーブの上書きの確認で、失うものを説明する文。</summary>
        public string OverwriteMessage { get; private set; } = "";

        public IReadOnlyList<MenuItem> MenuItems => Screen switch
        {
            FlowScreen.Paused => _pauseItems,
            FlowScreen.ReadLogConfirm => _remakeItems,
            FlowScreen.QuickOverwriteConfirm => _overwriteItems,
            _ => TitleItems,
        };

        public bool DecisionWaiting => Ticks < _guardUntil;

        public bool HasFocus { get; private set; } = true;

        // ---- 読む画面に出すもの ----

        public bool InStory => _runner != null && Screen is FlowScreen.Reading or FlowScreen.Paused or FlowScreen.QuickOverwriteConfirm;

        public bool IsChoice => InStory && _runner!.Phase == RunnerPhase.Choice;

        public string SpeakerName => InStory && !IsChoice && _runner!.Current.Speaker >= 0 ? _script.Characters[_runner.Current.Speaker].Name : "";

        /// <summary>話者の名前の色（0xRRGGBB、地の文は 0）。</summary>
        public uint SpeakerColor => InStory && !IsChoice && _runner!.Current.Speaker >= 0 ? _script.Characters[_runner.Current.Speaker].Color : 0;

        public string FullText => InStory && !IsChoice ? _runner!.Current.Text : "";

        public int VisibleChars => IsRevealed ? FullText.Length : Math.Min(FullText.Length, 1 + (_revealTicks / Math.Max(1, _settings.TicksPerChar)));

        public string VisibleText => FullText.Substring(0, VisibleChars);

        public bool IsRevealed => _revealedAll || _settings.TicksPerChar == 0 || (SkipActive && IsCurrentRead) ||
            (1 + (_revealTicks / Math.Max(1, _settings.TicksPerChar))) >= FullText.Length;

        /// <summary>今の文が既読か（既読の文は色を変えて出す）。</summary>
        public bool IsCurrentRead => InStory && !IsChoice && _log.IsRead(_runner!.Current.TextId);

        public IReadOnlyList<string> Options
        {
            get
            {
                var list = new List<string>();
                if (IsChoice)
                {
                    foreach (var o in _runner!.Current.Options) { list.Add(o.Text); }
                }

                return list.AsReadOnly();
            }
        }

        public int ChoiceCursor { get; private set; }

        public string Background => InStory ? _runner!.Background : "";

        /// <summary>立ち絵の枠の中身（空なら人物の ID が空）。</summary>
        public (string Character, string Expression) Portrait(StageSlot slot)
        {
            if (!InStory) { return ("", ""); }
            var p = _runner!.Slot(slot);
            return p.IsEmpty ? ("", "") : (_script.Characters[p.Character].Id, p.Expression);
        }

        public bool WindowHidden { get; private set; }

        public bool SkipToggled { get; private set; }

        /// <summary>スキップが効いているか（切り替えか押し続け、読む画面で枠を出しているとき）。</summary>
        public bool SkipActive => (SkipToggled || _skipHeld != 0) && Screen == FlowScreen.Reading && !WindowHidden && _runner != null;

        public int ReadCount => _log.ReadCount;

        public int TextCount => _log.TextCount;

        // ---- 結果画面 ----

        public string EndingName => _lastEnding >= 0 ? _script.Endings[_lastEnding].Name : "";

        public IReadOnlyList<EndingEntry> Endings
        {
            get
            {
                var list = new List<EndingEntry>();
                for (int i = 0; i < _script.Endings.Count; i++)
                {
                    list.Add(new EndingEntry(_script.Endings[i].Name, _log.Reached(i), i == _lastEnding && Screen == FlowScreen.Result));
                }

                return list.AsReadOnly();
            }
        }

        public int EndingsReached => _log.EndingsReached;

        /// <summary>話の状態のハッシュ（話の外なら 0）。</summary>
        public uint StoryHash => _runner?.Hash() ?? 0;

        internal ScriptRunner? Runner => _runner;

        internal ReadLog Log => _log;

        // ---- 入力 ----

        public void Enqueue(Intent intent) => _intents.Enqueue((intent, _menuEpoch, _screenEpoch));

        public void Press(InputButton button, int keySlot = 0) => Enqueue(Intent.Press(button, keySlot));

        public void Release(InputButton button, int keySlot = 0) => Enqueue(Intent.Release(button, keySlot));

        /// <summary>押して離す（テスト・操縦役）。</summary>
        public void Tap(InputButton button)
        {
            Press(button, 7);
            Release(button, 7);
        }

        /// <summary>今の画面の項目をクリックする（テスト・操縦役）。</summary>
        public void Click(int index) => Enqueue(Intent.Click(index, Version));

        /// <summary>実時間で進める。たまった入力を順に当ててから、経過時間ぶんの Tick を進める（1 フレームの上限あり）。</summary>
        public void UpdateFrame(double deltaSeconds)
        {
            FlushIntents();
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
            FlushIntents();
            for (int i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            try
            {
                while (_intents.Count > 0)
                {
                    var (intent, menu, screen) = _intents.Dequeue();
                    Apply(intent, menu, screen);
                }
            }
            finally
            {
                DropPresses();
            }
        }

        /// <summary>
        /// 保存領域の例外で抜けたとき、残りの押下を次のフレームに持ち越さない（F5 の例外の後に F9 が古いセーブへ戻さないように）。
        /// Ctrl の押し続けと解放だけは、キーの実際の状態と食い違わないように当てる。例外がなければ残りはない。
        /// </summary>
        private void DropPresses()
        {
            while (_intents.Count > 0)
            {
                var (intent, menu, screen) = _intents.Dequeue();
                if (intent.Button == InputButton.SkipHold) { Apply(intent, menu, screen); }
            }
        }

        /// <summary>フォーカスを失ったら保留の入力と押し続けのスキップを捨て、切り替えのスキップも止める（復帰しても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            _intents.Clear();
            _skipHeld = 0;
            SkipToggled = false;
            // 消えた入力が「やめる」のつもりだったかもしれないので、見ていない間に承認の選択を残さない（承認には選び直しを求める）。
            if (Screen == FlowScreen.ReadLogConfirm) { MenuCursor = RemakeCancel; }
            else if (Screen == FlowScreen.QuickOverwriteConfirm) { MenuCursor = OverwriteCancel; }
        }

        /// <summary>
        /// 既読の記録を書く（変わっていなければ書かない）。選択・結末・タイトルへ戻る・終了のときに呼ぶ。
        /// 書く前に必ず読み直して和集合にし、読めなければ書かずに既読を持ち続ける。
        /// </summary>
        public void SaveReadLog()
        {
            if (!_readDirty && _readFile.CanWrite) { return; }
            if (_readDirty) { ShowReadUnfinished(); }
            if (!ReadReadLog())
            {
                if (_readDirty) { ShowReadNotice("既読の記録を読めないので、まだ保存していません：" + ReadLogFailure); }
                return;
            }

            if (_readDirty) { WriteReadLog(confirmed: false); }
        }

        private bool WriteReadLog(bool confirmed)
        {
            ShowReadUnfinished();
            var content = NovelSaveCodec.EncodeRead(_log);
            var result = confirmed ? _readFile.WriteConfirmed(content) : _readFile.Write(content);
            if (!result.Saved)
            {
                ShowReadNotice("既読の記録を保存できませんでした：" + Short(result.Reason));
                return false;
            }

            _readDirty = false;
            _readNotice = "";
            return true;
        }

        /// <summary>待っても読めるようにならない記録だけ、捨てて作り直せる。</summary>
        private bool CanRemakeReadLog => _readFile.Existing is ExistingSave.Rejected or ExistingSave.Vanished;

        /// <summary>確かめたこの 1 回だけ、読めない既読の記録の代わりに書く。直前に読み直し、読めたら捨てずに和集合にする。</summary>
        private void RemakeReadLog()
        {
            if (_readDirty) { ShowReadUnfinished(); }
            var recovered = ReadReadLog();
            if (!recovered && !CanRemakeReadLog)
            {
                ShowReadNotice("既読の記録を読めないので、まだ保存していません：" + ReadLogFailure);
                return;
            }

            if (recovered && !_readDirty)
            {
                // 元の記録が戻り、足すものもない。1 バイトも書き換えない。
                ShowReadNotice("既読の記録を読めたので、そのまま使います");
                return;
            }

            if (WriteReadLog(confirmed: !recovered)) { ShowReadNotice(recovered ? "既読の記録を読めたので、合わせて保存しました" : "既読の記録をつくりなおしました"); }
        }

        // ---- 内部 ----

        private void Apply(Intent intent, int menu, int screen)
        {
            // フォーカスを失っている間は押下を当てはめない（喪失の通知の後に届いた入力も遷移させない）。離す入力は押している印を消すので通す。
            if (!HasFocus && intent.Pressed) { return; }
            if (intent.Button == InputButton.SkipHold)
            {
                var bit = 1 << (intent.KeySlot & 31);
                _skipHeld = intent.Pressed ? _skipHeld | bit : _skipHeld & ~bit;
                return;
            }

            if (!intent.Pressed || Suppressed(intent.Button)) { return; }
            if (intent.Button == InputButton.Click)
            {
                if (intent.Version != Version) { return; }
                Pointer(intent.Index);
                return;
            }

            // 替わる前に受け取った押下は、同じフレームに届いていても、替わった後の画面には当てない（クリックは押した画面の版で同じことをする）。
            // 一時停止・F5・F9 は、選択肢が出ても意味が変わらないので、画面が替わったときだけ捨てる。
            var stale = intent.Button is InputButton.Up or InputButton.Down or InputButton.Confirm ? menu != _menuEpoch : screen != _screenEpoch;
            if (stale) { return; }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent.Button, TitleItems.Count, ConfirmTitle);
                    if (intent.Button == InputButton.QuickLoad) { LoadQuick(); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent.Button, _pauseItems.Count, ConfirmPause); }
                    break;
                case FlowScreen.ReadLogConfirm:
                    if (intent.Button == InputButton.Cancel) { CloseRemake(); }
                    else { Menu(intent.Button, _remakeItems.Count, ConfirmRemake); }
                    break;
                case FlowScreen.QuickOverwriteConfirm:
                    if (intent.Button == InputButton.Cancel) { CancelOverwrite(); }
                    else { Menu(intent.Button, _overwriteItems.Count, ConfirmOverwrite); }
                    break;
                case FlowScreen.HowTo:
                case FlowScreen.Result:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel) { ToTitle(); }
                    break;
                case FlowScreen.Reading:
                    Reading(intent.Button);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        /// <summary>
        /// 確認を開いた・閉じた直後の連打か。確認では、捨てる決定とクリックだけを止める（既定の「やめる」はいつでも選べる）。
        /// 閉じた後は、確認で使うキー（カーソル・決定・Esc・クリック）と、話を替える・確認を開き直すキー（F5・F9）を止める。
        /// スキップは閉じると再開するので、止める操作はすぐ効かせる。止める連打で始め直さないよう、始める方は捨てる。どちらも止める時間は延ばさない。
        /// </summary>
        private bool Suppressed(InputButton button)
        {
            if (Ticks >= _guardUntil) { return false; }
            var confirming = Screen is FlowScreen.ReadLogConfirm or FlowScreen.QuickOverwriteConfirm;
            if (confirming && button != InputButton.Click && (button != InputButton.Confirm || MenuCursor == 0)) { return false; }
            switch (button)
            {
                case InputButton.SkipToggle:
                    return !SkipToggled;
                case InputButton.HideWindow:
                    return false;
                default:
                    Guard();
                    return true;
            }
        }

        private void Guard() => _guardUntil = Ticks + GuardTicks;

        private void Pointer(int index)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                case FlowScreen.Paused:
                case FlowScreen.ReadLogConfirm:
                case FlowScreen.QuickOverwriteConfirm:
                    if (index < 0 || index >= MenuItems.Count) { return; }
                    MenuCursor = index;
                    if (Screen == FlowScreen.Title) { ConfirmTitle(); }
                    else if (Screen == FlowScreen.ReadLogConfirm) { ConfirmRemake(); }
                    else if (Screen == FlowScreen.QuickOverwriteConfirm) { ConfirmOverwrite(); }
                    else { ConfirmPause(); }
                    break;
                case FlowScreen.HowTo:
                case FlowScreen.Result:
                    ToTitle();
                    break;
                case FlowScreen.Reading:
                    if (WindowHidden) { SetWindowHidden(false); return; }
                    if (IsChoice)
                    {
                        if (index >= 0 && index < _runner!.Current.Options.Count) { Choose(index); }
                    }
                    else
                    {
                        Confirm();
                    }

                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void Menu(InputButton button, int count, Action confirm)
        {
            switch (button)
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
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            var item = _titleItems[MenuCursor];
            if (!item.Enabled)
            {
                // 選べなくなるのは「つづきから」だけ。案内した後に読めるようになっているかもしれないので、選ぶたびに読み直す。
                LoadQuick();
                return;
            }

            switch (MenuCursor)
            {
                case TitleNew:
                    StartNew();
                    break;
                case TitleContinue:
                    LoadQuick();
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    // 書けなくても（例外でも）終われるようにする。
                    QuitRequested = true;
                    SaveReadLog();
                    break;
                case TitleRemake:
                    // 確認の既定は「やめる」。開いた決定の連打・長押しでは作り直さない。
                    MenuCursor = RemakeCancel;
                    SetScreen(FlowScreen.ReadLogConfirm);
                    Guard();
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }

            Cues.Choose++;
        }

        private void ConfirmRemake()
        {
            var remake = MenuCursor == RemakeYes;
            Cues.Choose++;
            CloseRemake(remake);
        }

        /// <summary>確認を閉じる。画面を先に替え、保存領域が例外を投げてもタイトルの項目をそろえる。</summary>
        private void CloseRemake(bool remake = false)
        {
            MenuCursor = TitleNew;
            SetScreen(FlowScreen.Title);
            Guard();
            try
            {
                if (remake) { RemakeReadLog(); }
            }
            finally
            {
                ReloadTitle();
            }
        }

        private void ConfirmPause()
        {
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
            Cues.Choose++;
        }

        private void Reading(InputButton button)
        {
            if (button == InputButton.HideWindow)
            {
                SetWindowHidden(!WindowHidden);
                return;
            }

            if (WindowHidden)
            {
                if (button is InputButton.Confirm or InputButton.Cancel) { SetWindowHidden(false); }
                return;
            }

            switch (button)
            {
                case InputButton.Cancel:
                    SkipToggled = false;
                    MenuCursor = PauseResume;
                    SetScreen(FlowScreen.Paused);
                    break;
                case InputButton.SkipToggle:
                    SkipToggled = !SkipToggled;
                    _skipTimer = 0;
                    break;
                case InputButton.QuickSave:
                    SaveQuick();
                    break;
                case InputButton.QuickLoad:
                    LoadQuick();
                    break;
                case InputButton.Up:
                    if (IsChoice)
                    {
                        ChoiceCursor = (ChoiceCursor + Options.Count - 1) % Options.Count;
                        Cues.Cursor++;
                    }

                    break;
                case InputButton.Down:
                    if (IsChoice)
                    {
                        ChoiceCursor = (ChoiceCursor + 1) % Options.Count;
                        Cues.Cursor++;
                    }
                    else
                    {
                        Confirm();
                    }

                    break;
                case InputButton.Confirm:
                    if (IsChoice) { Choose(ChoiceCursor); }
                    else { Confirm(); }
                    break;
                default:
                    break;
            }
        }

        /// <summary>文の待ちでの決定：表示途中なら全文を出し、出し終えていれば送る。</summary>
        private void Confirm()
        {
            if (!IsRevealed)
            {
                // 全文を出したら受付の版を進め、同じフレームの 2 回目のクリックで送らない。
                _revealedAll = true;
                Version++;
                return;
            }

            AdvanceText();
        }

        private void AdvanceText()
        {
            if (_log.MarkRead(_runner!.Current.TextId)) { _readDirty = true; }
            var r = _runner.Advance();
            if (!r.Accepted) { throw new InvalidOperationException(r.Reason); }
            Cues.Advance++;
            Moved();
        }

        private void Choose(int option)
        {
            var r = _runner!.Choose(option);
            if (!r.Accepted)
            {
                Cues.Reject++;
                return;
            }

            Cues.Choose++;
            Moved();
            SaveReadLog();
        }

        /// <summary>実行器が次の待ちへ進んだ。文字送りをやり直し、選択肢・未読・結末でスキップを止める。</summary>
        private void Moved()
        {
            Version++;
            _revealTicks = 0;
            _revealedAll = false;
            _skipTimer = 0;
            ChoiceCursor = 0;
            switch (_runner!.Phase)
            {
                case RunnerPhase.Ended:
                    _lastEnding = _runner.EndingIndex;
                    _log.MarkEnding(_lastEnding);
                    _readDirty = true;
                    SkipToggled = false;
                    Cues.Ending++;
                    SetScreen(FlowScreen.Result);
                    SaveReadLog();
                    break;
                case RunnerPhase.Choice:
                    _menuEpoch++;
                    SkipToggled = false;
                    break;
                default:
                    if (!_log.IsRead(_runner.Current.TextId)) { SkipToggled = false; }
                    break;
            }
        }

        private void TickOnce()
        {
            // 一時停止の間は時計も止める（案内の期限も減らさない、044）。
            if (Screen == FlowScreen.Paused) { return; }
            Ticks++;
            if (Ticks >= _noticeUntil) { _notice = ""; }
            if (Ticks >= _readNoticeUntil) { _readNotice = ""; }
            if (Screen != FlowScreen.Reading || _runner == null || _runner.Phase != RunnerPhase.Text) { return; }
            if (!_revealedAll) { _revealTicks++; }
            if (!SkipActive) { return; }
            if (!IsCurrentRead)
            {
                // 未読の文では止まる。押し続けのスキップは離すまで効かないだけで、文字送りは普通に進む。
                SkipToggled = false;
                return;
            }

            if (++_skipTimer >= _settings.SkipIntervalTicks)
            {
                _skipTimer = 0;
                AdvanceText();
            }
        }

        private void StartNew()
        {
            _runner = new ScriptRunner(_script);
            _lastEnding = -1;
            WindowHidden = false;
            SkipToggled = false;
            SetScreen(FlowScreen.Reading);
            Moved();
        }

        /// <summary>
        /// 今の場面をクイックセーブする。先に読み直し、読めなければ書かない。壊れている・消えた・別のセーブが現れたときは、上書きの確認を開く。
        /// </summary>
        private void SaveQuick()
        {
            if (_runner == null || _runner.Phase == RunnerPhase.Ended) { return; }
            ShowNotice(QuickUnfinished);
            _quick.Reload();
            var result = _quick.Write(NovelSaveCodec.EncodeQuick(_runner));
            if (result.Status != SaveWriteStatus.Blocked)
            {
                FinishQuick(result);
                return;
            }

            _overwrite = _quick.AskOverwrite();
            if (_overwrite == null)
            {
                RejectQuick("今あるクイックセーブを読めないので、上書きを止めました：" + Short(_quick.ExistingReason));
                return;
            }

            OverwriteMessage = _quick.Existing switch
            {
                ExistingSave.Valid => "今の進行とは別のクイックセーブがあります。上書きすると、元のセーブには戻せません。",
                ExistingSave.Rejected => $"今あるクイックセーブは読めません（{Short(_quick.ExistingReason)}）。上書きすると、元のセーブには戻せません。",
                _ => "読めなかったクイックセーブが見つからなくなりました。今の場面で新しくつくりますか？",
            };
            _notice = "";
            MenuCursor = OverwriteCancel;
            SetScreen(FlowScreen.QuickOverwriteConfirm);
            Guard();
        }

        /// <summary>確かめたこの 1 回だけ上書きする。確かめた相手と変わっていたら書かず、もう一度保存を選ぶまで確認も開かない。</summary>
        private void ConfirmOverwrite()
        {
            if (MenuCursor != OverwriteYes)
            {
                CancelOverwrite();
                return;
            }

            var ticket = _overwrite!;
            CloseOverwrite();
            ShowNotice(QuickUnfinished);
            var result = _quick.WriteConfirmed(ticket, NovelSaveCodec.EncodeQuick(_runner!));
            if (result.Status == SaveWriteStatus.Blocked) { RejectQuick(Short(result.Reason)); }
            else { FinishQuick(result); }
        }

        private void CancelOverwrite()
        {
            _quick.CancelOverwrite();
            Cues.Choose++;
            CloseOverwrite();
        }

        /// <summary>読む画面へ戻す。文字送り・選択・スキップの状態には触れないので、開く前の続きになる。</summary>
        private void CloseOverwrite()
        {
            _overwrite = null;
            SetScreen(FlowScreen.Reading);
            Guard();
        }

        private void FinishQuick(SaveWriteResult result)
        {
            if (!result.Saved)
            {
                RejectQuick(Short(result.Reason));
                return;
            }

            Cues.Save++;
            ShowNotice("クイックセーブしました");
        }

        private void RejectQuick(string reason)
        {
            Cues.Reject++;
            ShowNotice("クイックセーブできませんでした：" + reason);
        }

        /// <summary>ファイルを読み直して続ける。読めなければ今の話に触れない。引き継いだセーブは、以後は確かめずに上書きする。</summary>
        private void LoadQuick()
        {
            ScriptRunner runner;
            bool taken;
            try
            {
                _quick.Reload();
                taken = _quick.TryTake(out runner);
            }
            finally
            {
                // TryTake も読み直すことがある。タイトルの項目は、最後に読んだ結果に合わせる（ここでは読まない）。
                if (Screen == FlowScreen.Title) { RefreshTitle(); }
            }

            if (!taken)
            {
                Cues.Reject++;
                ShowNotice(QuickFailure);
                return;
            }

            _runner = runner;
            _lastEnding = -1;
            WindowHidden = false;
            SkipToggled = false;
            SetScreen(FlowScreen.Reading);
            Moved();
            Cues.Load++;
            ShowNotice("クイックロードしました");
        }

        /// <summary>クイックセーブから始められない理由（始められるなら空）。</summary>
        private string QuickFailure => _quick.Existing switch
        {
            ExistingSave.Valid => "",
            ExistingSave.Missing => NoQuick,
            ExistingSave.Vanished => "読めなかったクイックセーブが見つからなくなりました",
            _ => "クイックセーブを読めませんでした：" + Short(_quick.ExistingReason),
        };

        private bool DecodeQuick(string content, out ScriptRunner value, out string reason)
        {
            var ok = NovelSaveCodec.TryDecodeQuick(_script, content, out var runner, out var error);
            value = runner!;
            reason = error?.Message ?? "";
            return ok;
        }

        private bool DecodeRead(string content, out ReadLog value, out string reason)
        {
            var ok = NovelSaveCodec.TryDecodeRead(_script, content, out var log, out var error);
            value = log!;
            reason = error?.Message ?? "";
            return ok;
        }

        /// <summary>
        /// 既読の記録を読み、今の既読に加える（和集合なので、何度読み直しても変わらない）。書いてよい状態なら true。
        /// 読めるようになったら、読めなかったときの案内を消す（書けなかった案内は、書けるまで残す）。
        /// </summary>
        private bool ReadReadLog()
        {
            var wasBlocked = !_readFile.CanWrite;
            if (_readFile.Load<ReadLog>(DecodeRead, out var log) == ExistingSave.Valid) { _log.UnionWith(log); }
            if (!_readFile.CanWrite) { return false; }
            if (wasBlocked) { _readNotice = ""; }
            return true;
        }

        private void ReloadTitle()
        {
            try
            {
                _quick.Reload();
            }
            finally
            {
                RefreshTitle();
            }
        }

        private void RefreshTitle()
        {
            _titleItems.Clear();
            _titleItems.Add(new MenuItem("はじめから", true));
            var reason = QuickFailure;
            var canContinue = reason.Length == 0;
            _titleItems.Add(new MenuItem("つづきから", canContinue, reason));
            _titleItems.Add(new MenuItem("操作説明", true));
            _titleItems.Add(new MenuItem("終了", true));
            if (CanRemakeReadLog) { _titleItems.Add(new MenuItem("既読の記録をつくりなおす", true)); }
        }

        private void Resume()
        {
            SetScreen(FlowScreen.Reading);
        }

        private void ToTitle()
        {
            _runner = null;
            _skipHeld = 0;
            SkipToggled = false;
            WindowHidden = false;
            _lastEnding = -1;
            MenuCursor = TitleNew;
            SetScreen(FlowScreen.Title);

            // 画面を先に替え、保存領域が例外を投げても、話のない読む画面や古い項目を残さない。
            try
            {
                SaveReadLog();
            }
            finally
            {
                ReloadTitle();
            }
        }

        /// <summary>枠の表示を切り替える。戻したクリックと同じフレームの次のクリックで送らないよう、版も進める。</summary>
        private void SetWindowHidden(bool hidden)
        {
            WindowHidden = hidden;
            Version++;
        }

        private void SetScreen(FlowScreen screen)
        {
            if (!IsConfirm(Screen) && !IsConfirm(screen)) { _screenEpoch++; }
            _menuEpoch++;
            Screen = screen;
            Version++;
        }

        private static bool IsConfirm(FlowScreen screen) => screen is FlowScreen.ReadLogConfirm or FlowScreen.QuickOverwriteConfirm;

        private void ShowNotice(string text)
        {
            _notice = text;
            _noticeUntil = Ticks + _settings.NoticeTicks;
        }

        /// <summary>既読の記録を読み書きする前に出す。例外で抜けたときだけ残り、結末が分かれば理由に替わるか消える。</summary>
        private void ShowReadUnfinished() => ShowReadNotice("既読の記録を保存できませんでした：処理を終えられませんでした");

        private void ShowReadNotice(string text)
        {
            _readNotice = text;
            _readNoticeUntil = Ticks + _settings.NoticeTicks;
        }

        private static string Short(string reason) => reason.Length <= MaxReason ? reason : reason.Substring(0, MaxReason) + "…";
    }
}
