namespace Game.Core
{
    /// <summary>
    /// 連動：進路の設定・待ち・取り消し。
    /// 進路は「始めの信号へ向かっている列車（道筋の終わりがその信号）がいる」「この信号からの進路がまだ設定されていない」
    /// 「全てのセクションが空き」「通る単線区間に反対向きの列車がいない」のとき設定でき、全てのセクションをその列車の予約にして道筋の後ろへつなぐ。
    /// 拒否は理由付きで、状態・版・ハッシュを変えない。
    /// </summary>
    public sealed partial class RailRun
    {
        /// <summary>進路を設定する。競合で設定できず <paramref name="queue"/> なら待ちに積む（信号ごとに 1 つ）。</summary>
        public RouteAnswer SetRoute(int route, bool queue = false)
        {
            var answer = CheckRoute(route);
            if (answer.Result == RouteResult.Set)
            {
                Apply(route, answer.Train, false);
                return answer;
            }

            if (!answer.IsConflict || !queue) { return answer; }
            var signal = Layout.RouteAt(route).From;
            if (_pending[signal] >= 0) { return new RouteAnswer(RouteResult.AlreadyQueued, answer.Section, answer.Train); }
            _pending[signal] = route;
            Version++;
            _events.Add(new RailEvent(RailEventKind.RouteQueued, Approaching(signal), route));
            return new RouteAnswer(RouteResult.Queued, answer.Section, Approaching(signal));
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

        /// <summary>信号の待ちの進路、なければ設定済みで列車が入っていない進路を取り消す。</summary>
        public CancelResult Cancel(int signal)
        {
            if (Status != RunStatus.Running) { return CancelResult.NotRunning; }
            if (signal < 0 || signal >= Layout.SignalCount) { return CancelResult.UnknownSignal; }
            if (_pending[signal] >= 0)
            {
                _events.Add(new RailEvent(RailEventKind.QueueCancelled, Approaching(signal), _pending[signal]));
                _pending[signal] = -1;
                Version++;
                return CancelResult.Queue;
            }

            var index = ActiveFrom(signal);
            if (index < 0) { return CancelResult.Nothing; }
            var active = _active[index];
            var route = Layout.RouteAt(active.Route);
            var train = _trains[active.Train];
            if (train.Path[train.Path.Count - 1] != route.Sections[route.Sections.Count - 1]) { return CancelResult.NotLast; }

            train.Path.RemoveRange(train.Path.Count - route.Sections.Count, route.Sections.Count);
            foreach (var section in route.Sections) { _owner[section] = -1; }
            _active.RemoveAt(index);
            Version++;
            _events.Add(new RailEvent(RailEventKind.RouteCancelled, train.Index, route.Id));
            return CancelResult.Route;
        }

        /// <summary>
        /// 列車がこの進路を（始めの信号へ向かっているとして）今通れるか：セクションの空きと単線の向きだけを見る（状態は変えない）。
        /// 先の信号の進路を続けて設定できるかを、手前の進路を設定する前に確かめるのに使う。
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

        private void Apply(int route, int train, bool fromQueue)
        {
            var definition = Layout.RouteAt(route);
            foreach (var section in definition.Sections)
            {
                _owner[section] = train;
                _trains[train].Path.Add(section);
            }

            _active.Add(new ActiveRoute(route, train));
            if (_pending[definition.From] >= 0 && !fromQueue)
            {
                _events.Add(new RailEvent(RailEventKind.QueueCancelled, train, _pending[definition.From]));
            }

            _pending[definition.From] = -1;
            Version++;
            _events.Add(new RailEvent(RailEventKind.RouteSet, train, route, fromQueue));
        }

        private int ActiveFrom(int signal)
        {
            for (var i = 0; i < _active.Count; i++)
            {
                if (Layout.RouteAt(_active[i].Route).From == signal) { return i; }
            }

            return -1;
        }

        /// <summary>列車の体が最初のセクションに入った進路は、信号から外す（信号は停止に戻る）。</summary>
        private void DropEnteredRoutes()
        {
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var first = Layout.RouteAt(_active[i].Route).Sections[0];
                if (IsOccupied(first)) { _active.RemoveAt(i); }
            }
        }

        /// <summary>待ちの進路を信号の番号順に見直す。向かう列車がいなくなった待ちは捨てる。</summary>
        private void ReevaluatePending()
        {
            for (var signal = 0; signal < _pending.Length; signal++)
            {
                var route = _pending[signal];
                if (route < 0) { continue; }
                var train = Approaching(signal);
                if (train < 0)
                {
                    _pending[signal] = -1;
                    _events.Add(new RailEvent(RailEventKind.QueueCancelled, -1, route));
                    continue;
                }

                if (Conflict(Layout.RouteAt(route), train).Result == RouteResult.Set) { Apply(route, train, true); }
            }
        }
    }
}
