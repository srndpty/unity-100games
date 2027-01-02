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
        Result,

        /// <summary>読めない成績をつくりなおすかの確認と、その結果。</summary>
        RemakeConfirm,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        Button1,
        Button2,
        Button3,
        Button4,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Door,
        Goal,
        Saved,
        SaveFailed,
    }

    public enum MatchMode
    {
        VirtualLibrarian,
        VirtualOperator,
        Host,
        Guest,
    }

    /// <summary>
    /// 画面遷移と対戦の進行。Host／仮想相手モードは権威セッションを持ち、
    /// Guest モードは RPC を送ってビューを受け取る。
    /// </summary>
    public sealed class CoopFlow
    {
        /// <summary>方向を飛ばした後、続けて押した方向を選び直しとみなさない長さ。</summary>
        private const int UncertainTicks = 30;

        private readonly CoopConfig _config;
        private readonly FlowSettings _settings;
        private readonly TallySave<int> _records;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private readonly Queue<byte[]> _outgoing = new();
        private double _startTime;
        private double _confirmSince = double.MinValue;

        /// <summary>方向を飛ばしたので、キーの承認を止めている。この時刻以後の方向で選び直したら解く。</summary>
        private double? _uncertainAt;

        /// <summary>この確認で当てた最後の方向の時刻。これより古い曖昧な方向は、選び直した後なので印を残さない。</summary>
        private double _lastDirection = double.MinValue;

        /// <summary>この確認で「はい」への決定とみなして捨てた、遅れて届いた決定の時刻。これより前の方向が後から届いたら、取消だったかもしれない。</summary>
        private double _lateConfirmAt = double.MinValue;

        /// <summary>今の <see cref="Advance"/> の終わり。ここまでの結果は、まだ描かれていない。</summary>
        private double _frameEnd = double.MinValue;

        /// <summary>この時刻までに押し始めた承認のクリックは、曖昧な決定の結果を見ずに押したものとして効かせない。</summary>
        private double _unseenUntil = double.MinValue;

        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _seed;
        private long _rpcSequence;
        private int _aiCooldown;
        private int _lastPuzzle;
        private bool _recorded;
        private string? _notice;

        /// <summary>直近の書き込みが失敗した理由（表示だけに使う。未保存かどうかは <see cref="_records"/> が持つ）。</summary>
        private string? _writeFailure;

        /// <summary>この画面で行った保存・読み直し・つくりなおしの結果の表示（まだなら null）。選んでも何も起きない項目に出す。</summary>
        private string? _outcome;

        private FlowScreen _remakeFrom;
        private RoleView _guestView = new();
        private Guid _matchId;
        private Guid _guestId;
        private long _snapshotSequence;
        private long _lastAcknowledged;
        private long _lastSnapshotTick;

        public CoopFlow(CoopConfig config, FlowSettings settings, ISaveStore store, int seed = 2026)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallySave<int>(
                store, 0, clears => SaveCodec.Encode(_config, clears), DecodeClears, SaveCodec.Merge);

            _seed = seed;
            Session = new CoopSession(config, _seed);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public bool UsesUdp => (Screen is FlowScreen.Play or FlowScreen.Paused || OnResult) &&
            Mode is MatchMode.Host or MatchMode.Guest;

        /// <summary>結果画面か、そこから開いた確認。相手への応答は続ける。</summary>
        private bool OnResult => Screen == FlowScreen.Result ||
            (Screen == FlowScreen.RemakeConfirm && _remakeFrom == FlowScreen.Result);

        public int NetworkAttempt { get; private set; }

        private bool GuestCanPlay => _guestView.PartnerConnected &&
            _tick - _lastSnapshotTick <= _config.DisconnectTicks;

        public void FailTransport(string message) => Notice = message;

        public MatchMode Mode { get; private set; } = MatchMode.VirtualLibrarian;

        public CoopSession Session { get; private set; }

        public int Clears => _records.Total;

        /// <summary>画面か項目が変わるたびに進む版。</summary>
        public int MenuVersion => _screenVersion;

        /// <summary>保存の項目（再試行・読みなおし・つくりなおし）が出ている。</summary>
        public bool ShowsSaveItems => FirstSaveItem != null || OffersRemake;

        /// <summary>つくりなおしの確認の本文。選んだ後は結果に変わる。</summary>
        public string RemakeBody => _outcome switch
        {
            null => Texts.RemakeQuestion(Clears),
            Texts.SavedItem => Texts.Remade(Clears),
            Texts.ReadItem => Texts.Reread(Clears),
            _ => Texts.RemakeFailed(
                _records.HasUnsaved,
                _records.CanRemake ? Texts.RemakeItem : _records.HasUnsaved ? Texts.RetryItem : Texts.RereadItem),
        };

        public int SelectedDial { get; private set; }

        public string? Notice
        {
            get
            {
                if (Screen is FlowScreen.Play or FlowScreen.Paused)
                {
                    return _notice ?? ReadNotice;
                }

                var save = Texts.SaveNotice(_records.HasUnsaved, IsProtected ? Clears : null, _writeFailure, ReadNotice);
                if (save == null || _notice == null)
                {
                    return save ?? _notice;
                }

                return OnResult ? save + "\n" + _notice : save;
            }
            private set => _notice = value;
        }

        private bool IsProtected =>
            _records.Existing is ExistingSave.Unreadable or ExistingSave.Rejected or ExistingSave.Vanished;

        private string? ReadNotice => IsProtected
            ? Texts.ReadNotice(_records.ExistingReason, _records.Existing == ExistingSave.Vanished)
            : null;

        public long Tick => _tick;

        public CoopConfig Config => _config.Copy();

        public Role MyRole => Mode is MatchMode.VirtualOperator or MatchMode.Guest
            ? Role.Operator
            : Role.Librarian;

        public RoleView View => Mode == MatchMode.Guest
            ? _guestView
            : Session.ViewFor(MyRole);

        /// <summary>仮想相手モードで相手が伝えてくる手がかり（実行係のときだけ）。</summary>
        public string PartnerHint =>
            Mode == MatchMode.VirtualOperator
                ? "相手：" + Texts.HintLine(Session.ViewFor(Role.Librarian))
                : string.Empty;

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => WithSaveItems(Texts.TitleItems),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.Result => WithSaveItems(Texts.ResultItems),
            FlowScreen.RemakeConfirm => _outcome == null ? Texts.RemakeItems : new[] { Texts.Return, _outcome },
            _ => Array.Empty<string>(),
        };

        /// <summary>結果を示すだけで、選んでも何も起きない項目か。</summary>
        public bool IsDone(int index) => Screen == FlowScreen.RemakeConfirm
            ? _outcome != null && index == 1
            : SaveItemAt(index) == SaveItem.Done;

        public void Start(double now)
        {
            // 原点が替わる。進行や確認内容は保ち、以前の時計の操作だけを切り離す。
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
            _confirmSince = Screen == FlowScreen.RemakeConfirm ? now : double.MinValue;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _lateConfirmAt = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
            _startTime = now;
            _tick = 0;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0) =>
            Key(time, key, down, source, 0);

        /// <summary><paramref name="device"/> は端末の接続の番号。同じキーでも、端末が違えば別の押下として扱う。</summary>
        public void Key(double time, FlowKey key, bool down, int source, long device)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Kind = InputKind.Key,
                Key = key,
                Down = down,
                Source = source,
                Device = device,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <param name="time">押した時刻と成立した時刻が同じクリックの時刻。</param>
        /// <param name="menuVersion">押したボタンを描いた時の <see cref="MenuVersion"/>。描き直す前の古いボタンは効かない。</param>
        /// <param name="index">項目の番号。</param>
        public void MenuClick(double time, int menuVersion, int index) =>
            MenuClick(time, menuVersion, index, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void MenuClick(double completedAt, int menuVersion, int index, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            _queue.Add(new Input
            {
                Time = completedAt,
                PressedAt = pressedAt,
                Kind = InputKind.MenuClick,
                X = index,
                Version = menuVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>操作盤ボタンのクリック（0〜3）。</summary>
        public void ButtonClick(double time, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.ButtonClick,
                X = index,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>画面と進行を保ち、まだ当てていない入力と、押しているキーを全て忘れる。</summary>
        public void ResetInput()
        {
            // 同じ確認が残る間は、捨てる入力に含まれる選択の曖昧さだけを引き継ぐ。
            foreach (var input in _queue)
            {
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); }
            }

            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        public void FocusLost()
        {
            ResetInput();
            if (Screen == FlowScreen.RemakeConfirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen == FlowScreen.Play && !UsesUdp)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind is InputKind.MenuClick or InputKind.ButtonClick);

        public List<byte[]> TakeOutgoing()
        {
            var taken = new List<byte[]>(_outgoing);
            _outgoing.Clear();
            return taken;
        }

        /// <summary>現在の試合・参加に対応する UDP パケットを受け取る。</summary>
        public bool ReceivePacket(byte[] data, out byte[]? reply)
        {
            reply = null;
            if (!UsesUdp || !PacketCodec.TryDecodeLink(data, out var match, out var guest, out var sequence, out var payload))
            {
                return false;
            }

            if (Mode == MatchMode.Host)
            {
                if (!PacketCodec.TryDecodeRpc(payload, out var rpc) || rpc.From != Role.Operator ||
                    !AcceptGuest(match, guest, sequence, rpc.Kind))
                {
                    return false;
                }

                if (sequence > _lastAcknowledged && sequence <= _snapshotSequence)
                {
                    _lastAcknowledged = sequence;
                    Session.ConfirmGuestConnection();
                    if (!OnResult)
                    {
                        Notice = null;
                    }
                }

                if (rpc.Kind != RpcKind.Heartbeat && Session.GuestConnected)
                {
                    Session.Apply(rpc);
                }

                _outgoing.Clear();
                reply = CreateSnapshot();
                return true;
            }

            if (OnResult || guest != _guestId || match == Guid.Empty ||
                (_matchId != Guid.Empty && match != _matchId) || sequence <= _snapshotSequence ||
                !PacketCodec.TryDecodeView(payload, out var view) || view?.Role != Role.Operator)
            {
                return false;
            }

            _matchId = match;
            _snapshotSequence = sequence;
            _lastSnapshotTick = _tick;
            _guestView = view;
            Notice = null;
            CheckFinished(view);
            return true;
        }

        private bool AcceptGuest(Guid match, Guid guest, long sequence, RpcKind kind)
        {
            if (match == _matchId)
            {
                return guest == _guestId && sequence > 0 && sequence <= _snapshotSequence;
            }

            if (match != Guid.Empty || kind != RpcKind.Heartbeat || sequence != 0)
            {
                return false;
            }

            if (guest != _guestId)
            {
                if (Session.GuestConnected || Session.Finished)
                {
                    return false;
                }

                Session.ResetDisconnectedGuestSequences();
                _guestId = guest;
                _lastAcknowledged = _snapshotSequence;
            }

            return true;
        }

        private byte[] CreateSnapshot() => PacketCodec.EncodeLink(
            _matchId, _guestId, ++_snapshotSequence, PacketCodec.EncodeView(Session.ViewFor(Role.Operator)));

        public void Advance(double now)
        {
            _frameEnd = now;
            var target = (long)Math.Floor((now - _startTime) * _settings.TickRate);
            var steps = 0;
            while (_tick < target && steps < _settings.MaxTicksPerFrame)
            {
                StepOneTick();
                steps++;
            }

            if (_tick < target)
            {
                var skip = target - _tick;
                _startTime += skip / (double)_settings.TickRate;
                var boundary = TimeOf(_tick);
                while (_queue.Count > 0 && _queue[0].Time < boundary)
                {
                    var input = _queue[0];
                    _queue.RemoveAt(0);
                    if (input.Kind is InputKind.UncertainDirection or InputKind.LateConfirm || CancelsInSkip(input, boundary) ||
                        (input.Kind == InputKind.Key && !input.Down))
                    {
                        Apply(input);
                    }
                }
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

            if (Screen == FlowScreen.Play || (Screen == FlowScreen.Paused && UsesUdp))
            {
                PlayTick();
            }

            if (Screen != FlowScreen.Play)
            {
                MenuRepeat();
            }

            _tick++;
            if (Mode == MatchMode.Guest && _tick - _lastSnapshotTick > _config.DisconnectTicks)
            {
                _guestView.PartnerConnected = false;
            }
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        private bool DecodeClears(string content, out int clears, out string reason) =>
            SaveCodec.TryDecode(content, _config, out clears, out reason);

        /// <summary>
        /// 保存の試行 1 回につき 1 回だけ呼ぶ。保存したと知らせるのは、実際に書けたときだけ。
        /// 元の記録を読めて未保存もなければ、書けなくても失うものはないので失敗とも知らせない
        /// （次のクリアで書けなければ、そのときに知らせる）。
        /// </summary>
        /// <returns>失うものが残っていない。</returns>
        private bool Report(SaveWriteResult result)
        {
            var settled = !_records.HasUnsaved && !IsProtected;

            // 読めずに書かなかった理由は _records が持つので、ここには書き込みの失敗だけを残す
            _writeFailure = !settled && result.Status == SaveWriteStatus.Failed ? result.Reason : null;
            if (result.Saved)
            {
                _events.Add(FlowEvent.Saved);
            }
            else if (!settled)
            {
                _events.Add(FlowEvent.SaveFailed);
            }

            return settled;
        }

        private void RetrySave()
        {
            _outcome = Report(_records.Save()) ? Texts.SavedItem : null;
            RenewMenu();
        }

        /// <summary>未保存のクリアがないときの復旧。読むだけでファイルには触れないので、保存の成否は知らせない。</summary>
        private void Reread()
        {
            _outcome = _records.ReloadIfProtected() == ExistingSave.Valid ? Texts.ReadItem : Texts.NotReadItem;
            RenewMenu();
        }

        private void OpenRemake()
        {
            _remakeFrom = Screen;
            SetScreen(FlowScreen.RemakeConfirm);
        }

        /// <summary>確認の間に元の記録が戻っていて、未保存のクリアもなければ、書かずにそのまま使う。</summary>
        private void Remake()
        {
            try
            {
                var result = _records.RemakeUnlessRestored();
                _outcome = !Report(result) ? Texts.NotSavedItem : result.Saved ? Texts.SavedItem : Texts.ReadItem;
            }
            finally
            {
                // 例外で確認に留まるときも、残りの入力で再試行しない。
                RenewMenu();
            }
        }

        /// <summary>まだ終わっていなければ、続きの項目に戻す（続けて押した決定で試合を始めない）。</summary>
        private void CloseRemake()
        {
            SetScreen(_remakeFrom);
            var first = FirstSaveItem != null;
            Cursor = OffersRemake ? MenuItemCount + (first ? 1 : 0) : first ? MenuItemCount : 0;
        }

        private int MenuItemCount => Screen == FlowScreen.Title ? Texts.TitleItems.Length : Texts.ResultItems.Length;

        private bool HasSaveItems => Screen is FlowScreen.Title or FlowScreen.Result;

        /// <summary>
        /// ふだんの項目のすぐ後ろの項目。やり直しが済んでも結果の表示として同じ場所に残し、続けて押した決定が
        /// 隣の項目に効かないようにする。
        /// </summary>
        private SaveItem? FirstSaveItem =>
            !HasSaveItems ? null
            : _records.HasUnsaved ? SaveItem.Retry
            : _records.Existing == ExistingSave.Unreadable ? SaveItem.Reread
            : _outcome != null ? SaveItem.Done
            : null;

        private bool OffersRemake => HasSaveItems && _records.CanRemake;

        private SaveItem? SaveItemAt(int index)
        {
            var first = FirstSaveItem;
            index -= MenuItemCount;
            if (first != null && index == 0)
            {
                return first;
            }

            return OffersRemake && index == (first != null ? 1 : 0) ? SaveItem.Remake : null;
        }

        private string[] WithSaveItems(string[] menu)
        {
            var labels = new List<string>(menu);
            switch (FirstSaveItem)
            {
                case SaveItem.Retry:
                    labels.Add(Texts.RetryItem);
                    break;
                case SaveItem.Reread:
                    labels.Add(Texts.RereadItem);
                    break;
                case SaveItem.Done:
                    labels.Add(_outcome!);
                    break;
            }

            if (OffersRemake)
            {
                labels.Add(Texts.RemakeItem);
            }

            return labels.ToArray();
        }

        private void PlayTick()
        {
            if (Mode == MatchMode.Guest)
            {
                if (_tick % 10 == 0)
                {
                    SendRpc(RpcKind.Heartbeat, 0, 0);
                }

                return;
            }

            if (Mode is MatchMode.VirtualLibrarian or MatchMode.VirtualOperator)
            {
                // 仮想相手は常時接続として扱う。
                Session.ConfirmGuestConnection();
                AiAct();
            }

            Session.Advance();
            if (Mode == MatchMode.Host && _guestId != Guid.Empty && (_tick % 6 == 0 || Session.Finished))
            {
                _outgoing.Clear();
                _outgoing.Enqueue(CreateSnapshot());
            }

            if (Session.Puzzle != _lastPuzzle)
            {
                _lastPuzzle = Session.Puzzle;
                _events.Add(FlowEvent.Door);
            }

            CheckFinished(Session.ViewFor(MyRole));
        }

        private void CheckFinished(RoleView view)
        {
            if (!view.Finished || _recorded)
            {
                return;
            }

            _recorded = true;
            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
            if (view.Won)
            {
                Report(_records.Record(1));
                RenewMenu();
            }
        }

        /// <summary>仮想相手が正しい操作を少し遅れて行う。</summary>
        private void AiAct()
        {
            if (--_aiCooldown > 0 || Session.Finished)
            {
                return;
            }

            _aiCooldown = 40;
            var partnerRole = MyRole == Role.Librarian ? Role.Operator : Role.Librarian;
            var partnerView = Session.ViewFor(partnerRole);
            var hostView = Session.ViewFor(Role.Librarian);
            Rpc? action = null;
            switch (Session.Puzzle)
            {
                case 0 when partnerRole == Role.Operator:
                    action = new Rpc(
                        partnerRole, ++_rpcSequence, RpcKind.PressSymbol,
                        hostView.SymbolOrder[Session.SymbolProgress], 0);
                    break;
                case 1:
                    if (partnerRole == Role.Operator)
                    {
                        for (var dial = 0; dial < 3; dial++)
                        {
                            if (Session.DialCurrent[dial] != hostView.DialTarget[dial])
                            {
                                action = new Rpc(
                                    partnerRole, ++_rpcSequence, RpcKind.TurnDial, dial, 1);
                                break;
                            }
                        }

                        action ??= new Rpc(partnerRole, ++_rpcSequence, RpcKind.Confirm, 0, 0);
                    }
                    else if (View.PartnerConfirm || DialsMatch(hostView))
                    {
                        action = new Rpc(partnerRole, ++_rpcSequence, RpcKind.Confirm, 0, 0);
                    }

                    break;
                case 2:
                    var progress = Session.SwitchProgress[(int)partnerRole];
                    if (progress < 4)
                    {
                        action = new Rpc(
                            partnerRole, ++_rpcSequence, RpcKind.PressSwitch,
                            partnerView.MySwitchOrder[progress], 0);
                    }

                    break;
            }

            if (action.HasValue)
            {
                Session.Apply(action.Value);
            }
        }

        private bool DialsMatch(RoleView hostView)
        {
            for (var i = 0; i < 3; i++)
            {
                if (Session.DialCurrent[i] != hostView.DialTarget[i])
                {
                    return false;
                }
            }

            return true;
        }

        private void SendRpc(RpcKind kind, int arg, int delta)
        {
            var rpc = new Rpc(MyRole, ++_rpcSequence, kind, arg, delta);
            if (Mode == MatchMode.Guest)
            {
                if (kind == RpcKind.Heartbeat || GuestCanPlay)
                {
                    _outgoing.Enqueue(PacketCodec.EncodeLink(
                        _matchId, _guestId, _snapshotSequence, PacketCodec.EncodeRpc(rpc)));
                }
            }
            else if (Mode != MatchMode.Host || Session.GuestConnected)
            {
                Session.Apply(rpc);
            }
        }

        private void PressButton(int index)
        {
            var view = View;
            if (view.Puzzle == 0)
            {
                SendRpc(RpcKind.PressSymbol, index, 0);
            }
            else if (view.Puzzle == 2)
            {
                SendRpc(RpcKind.PressSwitch, index, 0);
            }
        }

        private void StartMatch(MatchMode mode)
        {
            Mode = mode;
            NetworkAttempt++;
            _outgoing.Clear();
            _seed++;
            Session = new CoopSession(_config, _seed);
            _matchId = mode == MatchMode.Host ? Guid.NewGuid() : Guid.Empty;
            _guestId = mode == MatchMode.Guest ? Guid.NewGuid() : Guid.Empty;
            _snapshotSequence = 0;
            _lastAcknowledged = 0;
            _lastSnapshotTick = _tick;
            _rpcSequence = 0;
            _guestView = new RoleView { Role = Role.Operator, PartnerConnected = false };
            if (mode == MatchMode.Guest)
            {
                SendRpc(RpcKind.Heartbeat, 0, 0);
            }
            _lastPuzzle = 0;
            _recorded = false;
            _aiCooldown = 40;
            SelectedDial = 0;
            Notice = mode switch
            {
                MatchMode.Host => "UDP 待ち受け中。相手の参加を待っています。",
                MatchMode.Guest => "UDP 接続中…",
                _ => null,
            };
            SetScreen(FlowScreen.Play);
        }

        private bool IsHeld(FlowKey key)
        {
            foreach (var id in _held)
            {
                if (id.Key == key && !_stale.Contains(id))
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

        /// <summary>
        /// 端末が採用しない古い方向が確認に届いた。選択は動かさないが、何を選んだつもりか分からないので、選び直すまでキーの承認を止める。
        /// </summary>
        public void UncertainDirection(double time) => AddLate(time, InputKind.UncertainDirection);

        /// <summary>
        /// 端末が採用しない古い決定が確認に届いた。押した時に「やめる」を選んでいたと分かるときだけ取消にし、承認にはしない。
        /// </summary>
        public void LateConfirm(double time) => AddLate(time, InputKind.LateConfirm);

        private void AddLate(double time, InputKind kind)
        {
            if (!double.IsFinite(time) || Screen != FlowScreen.RemakeConfirm || time < _confirmSince) { return; }
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Kind = kind,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        private void MarkUncertain(Input input)
        {
            if (input.Version == _screenVersion && input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
                if (input.Time <= _lateConfirmAt)
                {
                    DoubtSelection(input);
                    Cursor = 0;
                }
            }
        }

        /// <summary>取消を取りこぼしたかもしれない。結果が描かれる前のクリックでも方向でも承認させず、選び直しを求める。</summary>
        private void DoubtSelection(Input input)
        {
            RefuseEarlierClicks(input);
            _uncertainAt = Math.Max(_unseenUntil, _uncertainAt ?? _unseenUntil);
        }

        private void ApplyLateConfirm(Input input)
        {
            if (input.Version != _screenVersion) { return; }
            if (_uncertainAt.HasValue || input.Time <= _lastDirection)
            {
                // 押した時に何を選んでいたか分からない。
                DoubtSelection(input);
                Cursor = 0;
            }
            else if (Cursor == 0)
            {
                ConfirmMenu();
            }
            else
            {
                _lateConfirmAt = Math.Max(input.Time, _lateConfirmAt);
            }
        }

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 確認への方向で選び直しを受け付け、曖昧な選択への決定は「やめる」へ戻すだけにして止める。
        /// 取消と明示的なクリックは止めない。
        /// </summary>
        private bool NeedsReselection(Input input)
        {
            if (Screen != FlowScreen.RemakeConfirm) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right)
            {
                _lastDirection = Math.Max(input.Time, _lastDirection);
                if (input.Time <= _lateConfirmAt) { DoubtSelection(input); }
                if (input.Time >= _uncertainAt && input.Time > _unseenUntil) { _uncertainAt = null; }
                return false;
            }

            if (Cursor == 0 || input.Key != FlowKey.Confirm || !_uncertainAt.HasValue) { return false; }
            RefuseEarlierClicks(input);
            // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
            _uncertainAt = _unseenUntil;
            MoveCursor(-1);
            return true;
        }

        /// <summary>
        /// 飛ばした区間で受けた確認への入力が、取消として成り立つか。承認は成り立たせない。
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（30 Tick の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private bool CancelsInSkip(Input input, double until)
        {
            if (Screen != FlowScreen.RemakeConfirm || input.Version != _screenVersion || input.PressedAt < _confirmSince) { return false; }
            if (input.Kind == InputKind.MenuClick) { return input.X == 0; }
            if (!input.Down || _held.Contains((input.Key, input.Source, input.Device))) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right)
            {
                _uncertainAt = until + (UncertainTicks / (double)_settings.TickRate);
                return false;
            }

            if (input.Key != FlowKey.Confirm) { return input.Key == FlowKey.Back; }
            if (_uncertainAt.HasValue)
            {
                // 何を選んだ決定か分からないので、確認を残す。押している途中のクリックも承認にしない。
                RefuseEarlierClicks(input);
                return false;
            }

            return Cursor == 0;
        }

        private void Apply(Input input)
        {
            if (input.Kind == InputKind.UncertainDirection)
            {
                MarkUncertain(input);
                return;
            }

            if (input.Kind == InputKind.LateConfirm)
            {
                ApplyLateConfirm(input);
                return;
            }

            // 受信版が合っても発生時刻が古い押下は保持に入れない。解放は版・時刻を問わず通す。
            if (Screen == FlowScreen.RemakeConfirm && (input.Kind == InputKind.MenuClick || input.Down) &&
                (input.Version != _screenVersion || input.PressedAt < _confirmSince ||
                 (input.Kind == InputKind.MenuClick && input.X != 0 && input.PressedAt <= _unseenUntil)))
            {
                return;
            }

            if (input.Kind == InputKind.MenuClick)
            {
                if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                    input.X >= 0 && input.X < CurrentItems.Length)
                {
                    Cursor = input.X;
                    ConfirmMenu();
                }

                return;
            }

            if (input.Kind == InputKind.ButtonClick)
            {
                if (Screen == FlowScreen.Play && input.Version == _screenVersion &&
                    input.X is >= 0 and <= 3)
                {
                    PressButton(input.X);
                }

                return;
            }

            var id = (input.Key, input.Source, input.Device);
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

            if (NeedsReselection(input)) { return; }

            if (Screen == FlowScreen.Play)
            {
                if (Mode == MatchMode.Guest && !GuestCanPlay && input.Key != FlowKey.Back)
                {
                    return;
                }

                switch (input.Key)
                {
                    case FlowKey.Button1:
                        PressButton(0);
                        break;
                    case FlowKey.Button2:
                        PressButton(1);
                        break;
                    case FlowKey.Button3:
                        PressButton(2);
                        break;
                    case FlowKey.Button4:
                        PressButton(3);
                        break;
                    case FlowKey.Left:
                        SelectedDial = (SelectedDial + 2) % 3;
                        break;
                    case FlowKey.Right:
                        SelectedDial = (SelectedDial + 1) % 3;
                        break;
                    case FlowKey.Up:
                        SendRpc(RpcKind.TurnDial, SelectedDial, 1);
                        break;
                    case FlowKey.Down:
                        SendRpc(RpcKind.TurnDial, SelectedDial, -1);
                        break;
                    case FlowKey.Confirm:
                        SendRpc(RpcKind.Confirm, 0, 0);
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
                        else if (Screen == FlowScreen.RemakeConfirm)
                        {
                            CloseRemake();
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                    case FlowKey.Left when Screen == FlowScreen.RemakeConfirm:
                        MoveCursor(-1);
                        break;
                    case FlowKey.Right when Screen == FlowScreen.RemakeConfirm:
                        MoveCursor(1);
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
            if (IsDone(Cursor))
            {
                return;
            }

            _events.Add(FlowEvent.MenuConfirm);
            switch (SaveItemAt(Cursor))
            {
                case SaveItem.Retry:
                    RetrySave();
                    return;
                case SaveItem.Reread:
                    Reread();
                    return;
                case SaveItem.Remake:
                    OpenRemake();
                    return;
            }

            switch (Screen)
            {
                case FlowScreen.Title:
                    if (Cursor == 4)
                    {
                        SetScreen(FlowScreen.HowTo);
                    }
                    else
                    {
                        StartMatch((MatchMode)Cursor);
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
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Result:
                    if (Cursor == 0)
                    {
                        StartMatch(Mode);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.RemakeConfirm:
                    if (Cursor == 1)
                    {
                        Remake();
                    }
                    else
                    {
                        CloseRemake();
                    }

                    break;
            }
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Cursor = 0;
            _outcome = null;
            RenewMenu();
        }

        /// <summary>画面か項目の意味が変わった。それより前に押した入力は効かせず、押したままのキーは押し直しを求める。</summary>
        private void RenewMenu()
        {
            // 結果表示を含め、項目の意味が替わった Tick の末から次の操作を受け付ける。
            if (Screen == FlowScreen.RemakeConfirm) { _confirmSince = TimeOf(_tick + 1); }
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _lateConfirmAt = double.MinValue;
            _screenVersion++;
            _stale.Clear();
            foreach (var id in _held)
            {
                _stale.Add(id);
            }

            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        /// <summary>タイトルと結果画面で、ふだんの項目の後ろに足す項目。</summary>
        private enum SaveItem
        {
            Retry,
            Reread,
            Done,
            Remake,
        }

        private enum InputKind
        {
            Key,
            UncertainDirection,
            LateConfirm,
            MenuClick,
            ButtonClick,
        }

        private struct Input
        {
            public double Time;

            /// <summary>クリックを押し始めた時刻。キーは <see cref="Time"/> と同じ。</summary>
            public double PressedAt;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public long Device;
            public int X;
            public int Version;
            public long Seq;
        }
    }
}
