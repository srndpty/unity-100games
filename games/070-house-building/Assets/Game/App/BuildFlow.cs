using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,

        /// <summary>依頼を選ぶ。</summary>
        Briefs,

        HowTo,
        Editing,
        Paused,

        /// <summary>申告の結果（合格・不合格）。</summary>
        Result,

        /// <summary>既存のセーブを上書きして保存するかの確認（一時停止の「保存する」「保存してタイトルへ」から）。</summary>
        OverwriteConfirm,

        /// <summary>保存していない変更を捨ててタイトルへ戻るかの確認（一時停止・不合格の結果から）。</summary>
        DiscardConfirm,
    }

    /// <summary>App の設定（遊んで決める値ではないが、テストで変えられるように分ける）。</summary>
    [Serializable]
    public sealed class FlowSettings
    {
        /// <summary>フォーカスが戻った前後に起きたクリックを捨てる秒数（010）。</summary>
        public double FocusGuardSeconds { get; set; } = 0.25;

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            if (!double.IsFinite(FocusGuardSeconds) || FocusGuardSeconds < 0 || FocusGuardSeconds > 2) { e.Add($"フォーカスの猶予は 0〜2 秒（{FocusGuardSeconds}）"); }
            return e;
        }

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();
    }

    /// <summary>効果音の合図の累計（Unity 層は前回との差で鳴らす、039）。</summary>
    public sealed class AudioCues
    {
        public int Place { get; internal set; }
        public int Remove { get; internal set; }
        public int Undo { get; internal set; }
        public int Reject { get; internal set; }
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Pass { get; internal set; }
        public int Fail { get; internal set; }
        public int Save { get; internal set; }
    }

    /// <summary>Flow が Core へ送った命令の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが命令そのものまで照合する（059・069）。</summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, Command command, Refusal refusal, long cost)
        {
            Index = index;
            Serial = serial;
            Command = command;
            Refusal = refusal;
            Cost = cost;
        }

        public int Index { get; }

        /// <summary>何軒目の編集か。</summary>
        public int Serial { get; }

        public Command Command { get; }
        public Refusal Refusal { get; }
        public long Cost { get; }

        public override string ToString() => $"#{Index}（{Serial} 軒目）{Command} → {(Refusal == Refusal.None ? "受理" : Refusal.ToString())}（{Cost}）";
    }

    /// <summary>プレビュー：今の道具とドラッグで離したら送る命令と、その見積もり。</summary>
    public readonly struct PreviewInfo
    {
        public PreviewInfo(BuildTool tool, Command command, Plan plan)
        {
            Tool = tool;
            Command = command;
            Plan = plan;
        }

        public BuildTool Tool { get; }
        public Command Command { get; }
        public Plan Plan { get; }
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。時間で進むものはなく、意図は届いた順に当てる（<see cref="Advance"/>）。
    /// 意図を当てて画面・クリックの版が変わったら、残りの意図は前の画面で押したものとして捨てる（044・061）。
    /// </summary>
    public sealed class BuildFlow
    {
        public const int TitleStart = 0;
        public const int TitleContinue = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;

        public const int PauseResume = 0;
        public const int PauseSave = 1;
        public const int PauseSaveAndTitle = 2;
        public const int PauseTitle = 3;
        public const int PauseCount = 4;

        /// <summary>結果の 1 行目：合格なら別の依頼へ、不合格なら編集に戻る。</summary>
        public const int ResultPrimary = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        /// <summary>確認の画面（上書き・破棄）の 1 行目。開いたときはいつもここを選んでいる。</summary>
        public const int ConfirmCancel = 0;
        public const int ConfirmYes = 1;
        public const int ConfirmCount = 2;

        private double _confirmSince = double.MinValue;
        private bool _confirmationDrawn;
        private const int LogSize = 64;

        private readonly FlowSettings _settings;
        private readonly SnapshotSave<Builder> _save;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private readonly ReadOnlyCollection<CommandRecord> _logView;
        private bool _focusNotified;
        private double _focusRegainedAt = double.NaN;
        private int _dragVersion;
        private Vec2i _carryOffset;
        private FloorKind _dragFloor;
        private int _dragFurniture;

        /// <summary>今の家のうち、失っても困らない内容（始めた時点か、最後に保存できた時点のセーブの文字列）。</summary>
        private string _keptContent = "";

        /// <summary>確認を開いた画面と行、保存できたらタイトルへ戻るか。</summary>
        private FlowScreen _confirmFrom;
        private int _confirmRow;
        private bool _leaveAfterSave;
        private OverwriteTicket? _overwrite;

        public BuildFlow(HouseConfig config, ISaveStore store, FlowSettings? settings = null)
        {
            _logView = _log.AsReadOnly();
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = HouseRules.Create(config);
            _settings = settings.Copy();
            _save = new SnapshotSave<Builder>(store, Decode);
            AnnounceSave();
        }

        public HouseRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>見た目が変わるたびに増える版（HUD の描き直しの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリックの受付の版（画面が替わるたびに増える）。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>編集中の家（タイトル・依頼選びでは null）。</summary>
        public Builder? Builder { get; private set; }

        /// <summary>何軒目の編集か（新しく始める・続きから・別の依頼で増える）。</summary>
        public int Serial { get; private set; }

        public BuildTool Tool { get; private set; } = BuildTool.Floor;

        public FloorKind FloorKind { get; private set; } = FloorKind.Wood;

        /// <summary>置く家具の種類（カタログの番号）。</summary>
        public int FurnitureKind { get; private set; }

        /// <summary>置く・運ぶ家具の向き（0〜3）。</summary>
        public int Rotation { get; private set; }

        public bool Dragging { get; private set; }

        /// <summary>ドラッグを押した点と、押した時点の道具。</summary>
        public Vec2i DragStart { get; private set; }

        public BuildTool DragTool { get; private set; }

        /// <summary>運んでいる家具の番号（なければ 0）。</summary>
        public int CarryId { get; private set; }

        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        /// <summary>直近の申告の結果（結果の画面）。</summary>
        public Evaluation? LastEvaluation { get; private set; }

        /// <summary>タイトルの「続きから」で読めるセーブがある。</summary>
        public bool CanContinue => _save.Existing == ExistingSave.Valid;

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _save.Existing;

        /// <summary>「無い・読めない」と見ていたセーブが読めるようになり、まだ続きから始めても上書きしてもいない。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>始めてから・最後に保存してから、セーブに入る内容が変わった。調べるたびに符号化するので、離れるときだけ見る。</summary>
        public bool HasUnsaved => Builder != null && HouseSaveCodec.Encode(Builder) != _keptContent;

        /// <summary>確認の画面の本文と、「はい」の行の文。</summary>
        public string ConfirmMessage { get; private set; } = "";

        public string ConfirmYesText { get; private set; } = "";

        /// <summary>直近の保存が書けなかった（失敗した・既存のセーブを守って書かなかった）。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>Core へ送った命令の数（受理・拒否とも）。</summary>
        public int Executed { get; private set; }

        public Refusal LastRefusal { get; private set; }

        /// <summary>実行した命令の記録（読み取り専用の窓口。操縦役が受理を確かめる証拠なので、キャストしても書き換えられない、012）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        // ---- 入力 ----

        /// <summary>この時刻に押したクリックを受け付けるか（フォーカスが戻った前後のクリックは捨てる、010）。</summary>
        public bool AcceptsPointerAt(double time) =>
            HasFocus && !(double.IsFinite(_focusRegainedAt) && double.IsFinite(time) && Math.Abs(time - _focusRegainedAt) <= _settings.FocusGuardSeconds);

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は捨てる。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        /// <summary>1 フレームの処理：たまった意図を届いた順に当てる。</summary>
        public void Advance() => FlushIntents();

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var screen = Screen;
                var pick = PickVersion;
                try
                {
                    var intent = _intents.Dequeue();
                    var confirming = InConfirmation;
                    if (confirming && double.IsFinite(intent.Time) && intent.Time < _confirmSince) { continue; }
                    Apply(intent);
                    // 時計を持たないので、確認を開いた操作の時刻だけを使う。
                    if (!confirming && InConfirmation && double.IsFinite(intent.Time))
                    {
                        _confirmSince = Math.Max(_confirmSince, intent.Time);
                    }
                }
                catch
                {
                    // 保存領域の例外で抜けるときは、画面が替わっていなくても、残りを次の回に持ち越さない。
                    _intents.Clear();
                    throw;
                }

                // 替わる前に受け取った残りは、替わった後の画面に当てない。
                if (Screen != screen || PickVersion != pick) { _intents.Clear(); }
            }
        }

        private bool InConfirmation => Screen is FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm;

        /// <summary>確認を初めて HUD に反映した時刻。再描画やカーソル移動では更新しない。</summary>
        public void MarkConfirmationDrawn(double time)
        {
            if (!InConfirmation || _confirmationDrawn || !double.IsFinite(time)) { return; }
            _confirmationDrawn = true;
            _confirmSince = Math.Max(_confirmSince, time);
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力とドラッグを捨て、編集中なら一時停止にする（戻っても手で再開する）。
        /// 戻ったときは時刻を覚え、その前後に起きたクリック（ウィンドウを選び直すクリック）を捨てる（010）。
        /// </summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            // 起動時の最初の通知は従来どおり扱い、重複通知では復帰クリックの猶予を動かさない。
            if (_focusNotified && HasFocus == hasFocus) { return; }
            _focusNotified = true;
            if (hasFocus && !HasFocus && InConfirmation && double.IsFinite(time))
            {
                _confirmSince = Math.Max(_confirmSince, time);
            }

            HasFocus = hasFocus;
            if (hasFocus)
            {
                _focusRegainedAt = time;
                return;
            }

            _intents.Clear();
            EndDrag();
            if (Screen == FlowScreen.Editing) { Pause(); }
        }

        /// <summary>撮影とテスト：依頼を選んで新しく建て始める（依頼選びの決定と同じ）。</summary>
        public void StartBrief(int brief)
        {
            if (brief < 0 || brief >= Rules.Briefs.Count) { throw new ArgumentOutOfRangeException(nameof(brief)); }
            Begin(new Builder(Rules, brief));
        }

        /// <summary>今の道具とドラッグで、点 <paramref name="point"/> で離したら送る命令の見積もり（編集中だけ）。</summary>
        public PreviewInfo? PreviewAt(Vec2i point)
        {
            if (Screen != FlowScreen.Editing || Builder == null) { return null; }
            var tool = Dragging ? DragTool : Tool;
            var press = Dragging ? DragStart : point;
            var c = CommandFor(tool, press, point, Dragging ? CarryId : 0);
            return new PreviewInfo(tool, c, Builder.Preview(c));
        }

        /// <summary>
        /// 道具・押した点・離した点から命令を作る（描画のプレビュー・受付・操縦役が同じ関数を使う）。
        /// ドラッグ中は押した時点の床・家具の種類を使う（押した後に札を選び直しても、そのドラッグは変わらない、065）。向きは R で変えられる。
        /// </summary>
        public Command CommandFor(BuildTool tool, Vec2i press, Vec2i release, int carryId)
        {
            var house = Builder?.House ?? throw new InvalidOperationException("編集中ではありません");
            switch (tool)
            {
                case BuildTool.Floor:
                    return Command.PaintFloor(LotPoint.Cell(press), LotPoint.Cell(release), Dragging ? _dragFloor : FloorKind);
                case BuildTool.Wall:
                    {
                        var from = LotPoint.Corner(press);
                        return Command.BuildWalls(from, LotPoint.LineEnd(from, release));
                    }

                case BuildTool.Door:
                    return Command.PlaceDoor(LotPoint.NearestEdge(release));
                case BuildTool.Window:
                    return Command.PlaceWindow(LotPoint.NearestEdge(release));
                case BuildTool.Furniture:
                    if (carryId != 0)
                    {
                        var cell = LotPoint.Cell(release);
                        return Command.MoveFurniture(carryId, new Vec2i(cell.X - _carryOffset.X, cell.Y - _carryOffset.Y), Rotation);
                    }

                    return Command.PlaceFurniture(Dragging ? _dragFurniture : FurnitureKind, LotPoint.Cell(release), Rotation);
                case BuildTool.Remove:
                    {
                        var cell = LotPoint.Cell(press);
                        var id = house.OccupantAt(cell);
                        if (id != 0) { return Command.RemoveFurniture(id); }
                        var edge = LotPoint.NearestEdge(press, out var distance);
                        if (distance <= LotPoint.EdgeGrab && Lot.Contains(edge))
                        {
                            var fill = house.EdgeAt(edge);
                            if (fill is EdgeFill.Door or EdgeFill.Window) { return Command.RemoveOpening(edge); }
                            if (fill == EdgeFill.Wall)
                            {
                                var from = LotPoint.Corner(press);
                                var to = LotPoint.LineEnd(from, release);
                                if (from == to) { (from, to) = Ends(edge); }
                                return Command.RemoveWalls(from, to);
                            }
                        }

                        return Command.ClearFloor(cell, LotPoint.Cell(release));
                    }

                default:
                    throw new ArgumentOutOfRangeException(nameof(tool));
            }
        }

        // ---- 内部：入力 ----

        private static (Vec2i, Vec2i) Ends(Edge e) => e.IsVertical
            ? (new Vec2i(e.X, e.Y), new Vec2i(e.X, e.Y + 1))
            : (new Vec2i(e.X, e.Y), new Vec2i(e.X + 1, e.Y));

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.IsPointer)
            {
                if ((intent.IsPress && !AcceptsPointerAt(intent.Time)) || intent.Version != PickVersion) { return; }
            }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.Briefs:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { ToTitle(); }
                    else { Menu(intent, Rules.Briefs.Count + 1, ConfirmBrief); }
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Next) || (intent.Kind == IntentKind.Key && intent.Key is InputKey.Confirm or InputKey.Back)) { ToTitle(); }
                    break;
                case FlowScreen.Editing:
                    ApplyEditing(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                case FlowScreen.OverwriteConfirm:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { CancelConfirm(); }
                    else { Menu(intent, ConfirmCount, ConfirmOverwrite); }
                    break;
                case FlowScreen.DiscardConfirm:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { CancelConfirm(); }
                    else { Menu(intent, ConfirmCount, ConfirmDiscard); }
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyEditing(Intent intent)
        {
            var b = Builder!;
            switch (intent.Kind)
            {
                case IntentKind.Press:
                    if (Dragging) { return; }
                    Dragging = true;
                    DragStart = intent.Point;
                    DragTool = Tool;
                    _dragFloor = FloorKind;
                    _dragFurniture = FurnitureKind;
                    _dragVersion = intent.Version;
                    CarryId = 0;
                    if (Tool == BuildTool.Furniture)
                    {
                        var cell = LotPoint.Cell(intent.Point);
                        var id = b.House.OccupantAt(cell);
                        if (id != 0 && b.House.TryGetPiece(id, out var piece))
                        {
                            CarryId = id;
                            Rotation = piece.Rotation;
                            _carryOffset = new Vec2i(cell.X - piece.Origin.X, cell.Y - piece.Origin.Y);
                        }
                    }

                    Version++;
                    return;
                case IntentKind.Release:
                    if (!Dragging || _dragVersion != intent.Version) { return; }
                    var command = CommandFor(DragTool, DragStart, intent.Point, CarryId);
                    EndDrag();
                    Execute(command);
                    return;
                case IntentKind.Cancel:
                    EndDrag();
                    return;
                case IntentKind.Pick:
                    Picked(intent);
                    return;
                default:
                    break;
            }

            switch (intent.Key)
            {
                case InputKey.Back:
                    if (Dragging) { EndDrag(); }
                    else { Pause(); }
                    break;
                case InputKey.Confirm: Submit(); break;
                case InputKey.Rotate: Rotate(); break;
                case InputKey.Undo: Undo(); break;
                case InputKey.Redo: Redo(); break;
                case InputKey.ToolFloor: SelectTool(BuildTool.Floor); break;
                case InputKey.ToolWall: SelectTool(BuildTool.Wall); break;
                case InputKey.ToolDoor: SelectTool(BuildTool.Door); break;
                case InputKey.ToolWindow: SelectTool(BuildTool.Window); break;
                case InputKey.ToolFurniture: SelectTool(BuildTool.Furniture); break;
                case InputKey.ToolRemove: SelectTool(BuildTool.Remove); break;
                default: break;
            }
        }

        private void Picked(Intent intent)
        {
            switch (intent.Target)
            {
                case PickTarget.Tool when intent.Value >= (int)BuildTool.Floor && intent.Value <= (int)BuildTool.Remove:
                    SelectTool((BuildTool)intent.Value);
                    break;
                case PickTarget.Floor when intent.Value >= (int)FloorKind.Wood && intent.Value <= (int)FloorKind.Tatami:
                    FloorKind = (FloorKind)intent.Value;
                    Tool = BuildTool.Floor;
                    Cues.Cursor++;
                    Version++;
                    break;
                case PickTarget.Furniture when intent.Value >= 0 && intent.Value < Rules.Furniture.Count:
                    FurnitureKind = intent.Value;
                    Tool = BuildTool.Furniture;
                    Cues.Cursor++;
                    Version++;
                    break;
                case PickTarget.Undo: Undo(); break;
                case PickTarget.Redo: Redo(); break;
                case PickTarget.Rotate: Rotate(); break;
                case PickTarget.Submit: Submit(); break;
                case PickTarget.Requirement when Builder != null && intent.Value >= 0 && intent.Value < Builder.Brief.Requirements.Count:
                    SetNotice(Texts.Help(Builder, Builder.Evaluate().Results[intent.Value]), false);
                    Cues.Cursor++;
                    break;
                default: break;
            }
        }

        private void SelectTool(BuildTool tool)
        {
            if (Tool == tool) { return; }
            Tool = tool;
            Cues.Cursor++;
            Version++;
        }

        private void Rotate()
        {
            // 動かしている家具は、掴んだマスも家具と一緒に時計回りに回す：回転前の幅 w で (x, y) → (y, w − 1 − x)。
            // 掴んだマスが回転後の家具の中に留まり、4 回で元に戻る。
            if (Dragging && CarryId != 0 && Builder != null && Builder.House.TryGetPiece(CarryId, out var carried))
            {
                var w = Footprint.Size(Rules.Furniture[carried.Kind], Rotation).X;
                _carryOffset = new Vec2i(_carryOffset.Y, w - 1 - _carryOffset.X);
            }

            Rotation = (Rotation + 1) % 4;
            Cues.Cursor++;
            Version++;
        }

        private void EndDrag()
        {
            if (!Dragging) { return; }
            Dragging = false;
            CarryId = 0;
            Version++;
        }

        /// <summary>命令を 1 つ送り、結果を記録して音と案内にする。</summary>
        private void Execute(Command c)
        {
            var b = Builder!;
            var plan = b.Preview(c);
            var r = b.Apply(c);
            Executed++;
            LastRefusal = r;
            _log.Add(new CommandRecord(Executed, Serial, c, r, plan.Cost));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (r != Refusal.None)
            {
                Cues.Reject++;
                var text = Texts.Refusal(r);
                if (r == Refusal.OverBudget) { text += $"（{Texts.Yen(plan.Cost)} かかります。残り {Texts.Yen(b.Remaining)}）"; }
                SetNotice(text, true);
                return;
            }

            if (plan.Cost < 0 || c.Kind is CommandKind.RemoveFurniture or CommandKind.RemoveOpening) { Cues.Remove++; }
            else { Cues.Place++; }
            SetNotice(Texts.Done(c, plan.Cost, Rules), false);
        }

        private void Undo()
        {
            // 家が変わるので、押した時点の家を前提にしたドラッグ（動かす家具・撤去の対象・線の始点）は取り消す
            EndDrag();
            var b = Builder!;
            if (!b.Undo())
            {
                Cues.Reject++;
                SetNotice("取り消せる操作がありません", true);
                return;
            }

            Cues.Undo++;
            SetNotice($"取り消しました（{Texts.Done(b.LastEdit!.Command, -b.LastEdit.Cost, Rules)}）", false);
        }

        private void Redo()
        {
            EndDrag();
            var b = Builder!;
            if (!b.Redo())
            {
                Cues.Reject++;
                SetNotice("やり直せる操作がありません", true);
                return;
            }

            Cues.Undo++;
            SetNotice($"やり直しました（{Texts.Done(b.LastEdit!.Command, b.LastEdit.Cost, Rules)}）", false);
        }

        private void Submit()
        {
            EndDrag();
            LastEvaluation = Builder!.Submit();
            if (LastEvaluation.Passed) { Cues.Pass++; }
            else { Cues.Fail++; }
            MenuCursor = ResultPrimary;
            SetScreen(FlowScreen.Result);
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (intent.Target != PickTarget.Menu || intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                Version++;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Key) { return; }
            switch (intent.Key)
            {
                case InputKey.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Confirm:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            switch (MenuCursor)
            {
                case TitleStart:
                    Cues.Choose++;
                    MenuCursor = 0;
                    SetScreen(FlowScreen.Briefs);
                    break;
                case TitleContinue:
                    // 読めなかったセーブはその場で復旧できる
                    if (!_save.TryTake(out var saved))
                    {
                        AnnounceSave();
                        Cues.Reject++;
                        if (Notice.Length == 0 || !NoticeIsWarning) { SetNotice("続きのセーブがありません", true); }
                        break;
                    }

                    Cues.Choose++;
                    Begin(saved);
                    SetNotice("保存した家を読み込みました", false);
                    break;
                case TitleHowTo:
                    Cues.Choose++;
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmBrief()
        {
            Cues.Choose++;
            if (MenuCursor >= Rules.Briefs.Count) { ToTitle(); }
            else { Begin(new Builder(Rules, MenuCursor)); }
        }

        private void ConfirmPause()
        {
            switch (MenuCursor)
            {
                case PauseResume:
                    Resume();
                    break;
                case PauseSave:
                    RequestSave(leave: false);
                    break;
                case PauseSaveAndTitle:
                    RequestSave(leave: true);
                    break;
                case PauseTitle:
                    Cues.Choose++;
                    RequestTitle();
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            var passed = LastEvaluation != null && LastEvaluation.Passed;
            if (MenuCursor == ResultTitle)
            {
                // 合格した家はもう編集できないので、そのまま終える。不合格なら建てかけの家なので確かめる
                if (passed) { ToTitle(); }
                else { RequestTitle(); }
                return;
            }

            if (passed)
            {
                // 再プレイ：別の依頼（同じ依頼も選べる）を新しく建てる。
                Builder = null;
                MenuCursor = 0;
                SetScreen(FlowScreen.Briefs);
                return;
            }

            SetNotice("要件を満たすように直しましょう", false);
            SetScreen(FlowScreen.Editing);
        }

        private void Begin(Builder builder)
        {
            Builder = builder;
            Serial++;
            Tool = BuildTool.Floor;
            FloorKind = FloorKind.Wood;
            FurnitureKind = 0;
            Rotation = 0;
            LastEvaluation = null;
            Notice = "";
            SaveFailed = false;
            _keptContent = HouseSaveCodec.Encode(builder);
            SetScreen(FlowScreen.Editing);
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            Cues.Choose++;
            SetScreen(FlowScreen.Editing);
        }

        /// <summary>
        /// 家を手放してタイトルへ。家を失ってよいと決まってから（保存できた・捨てると決めた・失う変更がない）呼ぶ。
        /// 画面を先に替えるので、読み直しが例外を投げても、家のない編集・一時停止には残らない（061）。
        /// </summary>
        private void ToTitle()
        {
            Builder = null;
            LastEvaluation = null;
            MenuCursor = TitleStart;
            Notice = "";
            SetScreen(FlowScreen.Title);
            _save.Reload();
            AnnounceSave();
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            EndDrag();
            PickVersion++;
            Version++;
        }

        private void SetNotice(string text, bool warning)
        {
            Notice = text;
            NoticeIsWarning = warning;
            Version++;
        }

        // ---- 内部：セーブ ----

        /// <summary>読めない理由か、読めるようになったことを案内する。タイトルに入るたび・「続きから」で読めなかったときに呼ぶ。</summary>
        private void AnnounceSave()
        {
            if (_save.Found) { SetNotice(Texts.FoundOnTitle(_save.Stored!), false); }
            else if (_save.IsProtected) { SetNotice(Texts.CannotRead(_save.Existing, _save.ExistingReason), true); }
        }

        /// <summary>
        /// 今の家を保存する入口（「保存する」「保存してタイトルへ」）。
        /// 読めなければ書かず、壊れている・消えた・別のセーブが現れたときは上書きの確認を開く。
        /// </summary>
        private void RequestSave(bool leave)
        {
            var failed = SaveFailed;
            BeginSave();
            var content = HouseSaveCodec.Encode(Builder!);
            var result = _save.Write(content);
            if (result.Status != SaveWriteStatus.Blocked)
            {
                FinishSave(result, content, leave);
                return;
            }

            _overwrite = _save.AskOverwrite();
            if (_overwrite == null)
            {
                RejectSave(Texts.SaveBlocked(_save.ExistingReason));
                return;
            }

            // 確かめるだけで、まだ保存に失敗したわけではない
            SaveFailed = failed;
            Cues.Choose++;
            _leaveAfterSave = leave;
            OpenConfirm(FlowScreen.OverwriteConfirm, Texts.OverwriteQuestion(_save.Existing, _save.ExistingReason, _save.Stored, Builder!), leave ? "上書きしてタイトルへ" : "上書きして保存");
        }

        /// <summary>
        /// 確かめたこの 1 回だけ上書きする。確かめた相手と変わっていたら書かずに一時停止へ戻す。
        /// 確認を開き直さないので、同じ所を続けて押しても、新しい相手を確かめずに上書きしない。
        /// </summary>
        private void ConfirmOverwrite()
        {
            if (MenuCursor != ConfirmYes)
            {
                CancelConfirm();
                return;
            }

            ReturnFromConfirm();
            BeginSave();
            var content = HouseSaveCodec.Encode(Builder!);
            var result = _save.WriteConfirmed(_overwrite!, content);
            if (result.Status == SaveWriteStatus.Blocked)
            {
                RejectSave(_save.Existing == ExistingSave.Unreadable ? Texts.SaveBlocked(_save.ExistingReason) : Texts.SaveChanged(_save.Existing));
                return;
            }

            FinishSave(result, content, _leaveAfterSave);
        }

        /// <summary>書く前に、まだ保存が終わっていない印と案内を付ける。書けたか理由が分かれば替えるので、例外で抜けたときだけ残る（F27）。</summary>
        private void BeginSave()
        {
            SaveFailed = true;
            SetNotice(Texts.SaveUnfinished, true);
        }

        /// <summary>1 回の保存の結果を 1 回だけ知らせる。書けたときだけ、未保存でなくなりタイトルへ戻れる。書けなければ今の家を持ったまま留まる（061）。</summary>
        private void FinishSave(SaveWriteResult result, string content, bool leave)
        {
            if (!result.Saved)
            {
                RejectSave(Texts.SaveFailed(result.Reason));
                return;
            }

            _keptContent = content;
            SaveFailed = false;
            Cues.Save++;
            SetNotice("保存しました", false);
            if (leave) { ToTitle(); }
        }

        private void RejectSave(string text)
        {
            SaveFailed = true;
            Cues.Reject++;
            SetNotice(text, true);
        }

        /// <summary>保存せずにタイトルへ。失う変更があるときだけ確かめる。</summary>
        private void RequestTitle()
        {
            if (HasUnsaved) { OpenConfirm(FlowScreen.DiscardConfirm, Texts.DiscardQuestion(Builder!), "捨ててタイトルへ"); }
            else { ToTitle(); }
        }

        private void ConfirmDiscard()
        {
            if (MenuCursor != ConfirmYes)
            {
                CancelConfirm();
                return;
            }

            Cues.Choose++;
            ToTitle();
        }

        /// <summary>確認を開く。決定の知らせは、開くきっかけの操作を受けた側が 1 回だけ数える。</summary>
        private void OpenConfirm(FlowScreen confirm, string message, string yes)
        {
            Notice = "";
            _confirmFrom = Screen;
            _confirmationDrawn = false;
            _confirmRow = MenuCursor;
            ConfirmMessage = message;
            ConfirmYesText = yes;
            MenuCursor = ConfirmCancel;
            SetScreen(confirm);
        }

        private void CancelConfirm()
        {
            _save.CancelOverwrite();
            Cues.Choose++;
            ReturnFromConfirm();
        }

        /// <summary>確認を開いた画面の、選んでいた行へ戻す。</summary>
        private void ReturnFromConfirm()
        {
            MenuCursor = _confirmRow;
            SetScreen(_confirmFrom);
        }

        private bool Decode(string content, out Builder value, out string reason)
        {
            var ok = HouseSaveCodec.TryDecode(Rules, content, out var b, out var error);
            value = b!;
            reason = error?.Message ?? "";
            return ok;
        }
    }
}
