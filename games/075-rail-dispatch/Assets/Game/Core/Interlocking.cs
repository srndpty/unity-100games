namespace Game.Core
{
    /// <summary>
    /// 連動：進路の設定・行程の開通と予約・取り消し。
    /// 進路は「始めの信号へ向かっている列車（道筋の終わりがその信号）がいる」「この信号からの進路がまだ設定されていない」
    /// 「全てのセクションが空き」「通る単線区間に反対向きの列車がいない」のとき設定でき、全てのセクションをその列車の予約にして道筋の後ろへつなぐ。
    /// プレイヤーの命令は行程（次の駅の番線か出口まで）の単位：全ての進路を一度に設定できれば開通、できなければ列車ごとに 1 つ予約して、
    /// 全てが空いた Tick に一度に開通する（単線の途中で止まらない）。急ぎ（rush）は空いている所まで先に設定し、残りを予約する。
    /// 拒否は理由付きで、状態・版・ハッシュを変えない。
    /// </summary>
    public sealed partial class RailRun
    {
        /// <summary>進路を 1 つ設定する（行程の部品。テストと行程の開通が使う）。</summary>
        public RouteAnswer SetRoute(int route)
        {
            var answer = CheckRoute(route);
            if (answer.Result == RouteResult.Set) { Apply(route, answer.Train, false, _nextGroup++); }
            return answer;
        }

        /// <summary>今この進路を設定できるかを答える（状態は変えない）。設定できるなら <see cref="RouteResult.Set"/> と対象の列車。</summary>
        public RouteAnswer CheckRoute(int route)
        {
            if (Status != RunStatus.Running) { return new RouteAnswer(RouteResult.NotRunning); }
            if (route < 0 || route >= Layout.RouteCount) { return new RouteAnswer(RouteResult.UnknownRoute); }
            var definition = Layout.RouteAt(route);
            if (ActiveFrom(definition.From) >= 0) { return new RouteAnswer(RouteResult.AlreadySet); }
            var train = Approaching(definition.From);
            if (train < 0) { return new RouteAnswer(RouteResult.NoTrainApproaching); }
            return Conflict(definition, train);
        }

        /// <summary>
        /// 列車に行程を命じる。全ての進路を今設定できれば開通（<see cref="RouteResult.Set"/>）。他の列車のせいでできなければ予約（<see cref="RouteResult.Booked"/>、
        /// 前の予約は置き換える）。<paramref name="rush"/> なら空いている所まで先に設定して残りを予約する（<see cref="RouteResult.Advanced"/>。
        /// 満線の駅へ向けると単線の中で待ち、立ち往生の元になる）。予約・急ぎの答えの <see cref="RouteAnswer.Section"/>・<see cref="RouteAnswer.Train"/> は待つ理由。
        /// </summary>
        public RouteAnswer Dispatch(int train, int itinerary, bool rush = false)
        {
            var answer = CheckItinerary(train, itinerary);
            if (answer.Result == RouteResult.Set)
            {
                DropBooking(train);
                var group = _nextGroup++;
                foreach (var route in Layout.ItineraryAt(itinerary).Routes) { Apply(route, train, false, group); }
                return answer;
            }

            if (!answer.IsConflict) { return answer; }
            var definition = Layout.ItineraryAt(itinerary);
            var advanced = 0;
            if (rush)
            {
                var group = _nextGroup++;
                foreach (var route in definition.Routes)
                {
                    if (Conflict(Layout.RouteAt(route), train).Result != RouteResult.Set) { break; }
                    Apply(route, train, false, group);
                    advanced++;
                }
            }

            var rest = advanced == 0 ? itinerary : Layout.ItineraryTo(SignalAhead(train), definition.End);
            if (_booked[train] != rest) { DropBooking(train); }
            _booked[train] = rest;
            Version++;
            _events.Add(new RailEvent(RailEventKind.Booked, train, rest));
            return new RouteAnswer(advanced > 0 ? RouteResult.Advanced : RouteResult.Booked, answer.Section, answer.Train);
        }

        /// <summary>今この行程を全て開通できるかを答える（状態は変えない）。競合なら最初の理由。</summary>
        public RouteAnswer CheckItinerary(int train, int itinerary)
        {
            if (Status != RunStatus.Running) { return new RouteAnswer(RouteResult.NotRunning); }
            if (itinerary < 0 || itinerary >= Layout.ItineraryCount) { return new RouteAnswer(RouteResult.UnknownItinerary); }
            if (train < 0 || train >= _trains.Length || SignalAhead(train) != Layout.ItineraryAt(itinerary).From) { return new RouteAnswer(RouteResult.NotAhead); }
            foreach (var route in Layout.ItineraryAt(itinerary).Routes)
            {
                var answer = Conflict(Layout.RouteAt(route), train);
                if (answer.Result != RouteResult.Set) { return answer; }
            }

            return new RouteAnswer(RouteResult.Set, -1, train);
        }

        /// <summary>列車の予約の行程。なければ -1。</summary>
        public int BookingOf(int train) => _booked[train];

        /// <summary>
        /// 列車の予約、なければ設定済みで列車がまだ入っていない進路（道筋の後ろから全て）を取り消す。
        /// 一度に開いた組（行程・急ぎで先に開いた所）は、列車がその最初の進路に入ったら残りも取り消せない（入った列車を組の終わりまで運ぶ）。
        /// </summary>
        public CancelResult Cancel(int train)
        {
            if (Status != RunStatus.Running) { return CancelResult.NotRunning; }
            if (train < 0 || train >= _trains.Length) { return CancelResult.UnknownTrain; }
            if (_booked[train] >= 0)
            {
                DropBooking(train);
                Version++;
                return CancelResult.Booking;
            }

            var t = _trains[train];
            var removed = false;
            while (true)
            {
                var index = -1;
                for (var i = 0; i < _active.Count; i++)
                {
                    var r = Layout.RouteAt(_active[i].Route);
                    if (_active[i].Train == train && t.Path[t.Path.Count - 1] == r.Sections[r.Sections.Count - 1]) { index = i; }
                }

                if (index < 0 || _active[index].Group == _enteredGroup[train]) { break; }
                var route = Layout.RouteAt(_active[index].Route);
                t.Path.RemoveRange(t.Path.Count - route.Sections.Count, route.Sections.Count);
                foreach (var section in route.Sections) { _owner[section] = -1; }
                _active.RemoveAt(index);
                _events.Add(new RailEvent(RailEventKind.RouteCancelled, train, route.Id));
                removed = true;
            }

            if (!removed) { return CancelResult.Nothing; }
            Version++;
            return CancelResult.Route;
        }

        /// <summary>
        /// 列車がこの進路を（始めの信号へ向かっているとして）今通れるか：セクションの空きと単線の向きだけを見る（状態は変えない）。
        /// </summary>
        public RouteAnswer ConflictFor(int route, int train)
        {
            if (route < 0 || route >= Layout.RouteCount) { return new RouteAnswer(RouteResult.UnknownRoute); }
            if (train < 0 || train >= _trains.Length) { return new RouteAnswer(RouteResult.NoTrainApproaching); }
            return Conflict(Layout.RouteAt(route), train);
        }

        /// <summary>列車の道筋の終わりの信号（境界を含む）。線路の上にいなければ -1。</summary>
        public int SignalAhead(int train)
        {
            var t = _trains[train];
            if (t.Phase != TrainPhase.Running) { return -1; }
            return Layout.SignalAt(t.Path[t.Path.Count - 1], t.Heading);
        }

        /// <summary>信号の手前に向かっている列車（道筋の終わりがその信号のセクションで、同じ向き）。いなければ -1。</summary>
        public int Approaching(int signal)
        {
            var definition = Layout.SignalAt(signal);
            if (definition.IsBoundary) { return -1; }
            foreach (var train in _trains)
            {
                if (train.Phase == TrainPhase.Running && train.Heading == definition.Heading && train.Path[train.Path.Count - 1] == definition.Section)
                {
                    return train.Index;
                }
            }

            return -1;
        }

        private RouteAnswer Conflict(Route route, int train)
        {
            foreach (var section in route.Sections)
            {
                var owner = _owner[section];
                if (owner >= 0) { return new RouteAnswer(IsOccupied(section) ? RouteResult.Occupied : RouteResult.Reserved, section, owner); }
            }

            foreach (var section in route.Sections)
            {
                var group = Layout.SectionAt(section).Group;
                if (group < 0) { continue; }
                for (var s = 0; s < Layout.SectionCount; s++)
                {
                    var owner = _owner[s];
                    if (owner >= 0 && Layout.SectionAt(s).Group == group && _trains[owner].Heading != route.Heading)
                    {
                        return new RouteAnswer(RouteResult.OpposingDirection, s, owner);
                    }
                }
            }

            return new RouteAnswer(RouteResult.Set, -1, train);
        }

        private void Apply(int route, int train, bool fromBooking, int group)
        {
            var definition = Layout.RouteAt(route);
            foreach (var section in definition.Sections)
            {
                _owner[section] = train;
                _trains[train].Path.Add(section);
            }

            _active.Add(new ActiveRoute(route, train, group));
            Version++;
            _events.Add(new RailEvent(RailEventKind.RouteSet, train, route, fromBooking));
        }

        private void DropBooking(int train)
        {
            if (_booked[train] < 0) { return; }
            _events.Add(new RailEvent(RailEventKind.BookingCancelled, train, _booked[train]));
            _booked[train] = -1;
        }

        private int ActiveFrom(int signal)
        {
            for (var i = 0; i < _active.Count; i++)
            {
                if (Layout.RouteAt(_active[i].Route).From == signal) { return i; }
            }

            return -1;
        }

        /// <summary>
        /// 列車の先頭が最初のセクションに入った進路を信号から外し（信号は停止に戻る）、その組を取り消せない組にする。
        /// 移動の直後・区分解放の前に呼ぶ：速い列車が 1 Tick で最初のセクションに入って抜けても、解放の前なら体がかかっている。
        /// </summary>
        private void DropEnteredRoutes(Train train)
        {
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].Train != train.Index || !IsOccupied(Layout.RouteAt(_active[i].Route).Sections[0])) { continue; }
                _enteredGroup[train.Index] = _active[i].Group;
                _active.RemoveAt(i);
            }
        }

        /// <summary>予約を列車の番号順に見直し、全ての進路が空いた行程を一度に開通する。列車の前の信号が変わった（折り返した）予約は捨てる。</summary>
        private void ReevaluateBookings()
        {
            for (var train = 0; train < _booked.Length; train++)
            {
                var itinerary = _booked[train];
                if (itinerary < 0) { continue; }
                if (SignalAhead(train) != Layout.ItineraryAt(itinerary).From)
                {
                    DropBooking(train);
                    continue;
                }

                if (CheckItinerary(train, itinerary).Result != RouteResult.Set) { continue; }
                _booked[train] = -1;
                var group = _nextGroup++;
                foreach (var route in Layout.ItineraryAt(itinerary).Routes) { Apply(route, train, true, group); }
            }
        }
    }
}
