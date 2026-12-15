using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>演奏のイベントの購読者。ミニゲームの規則と描画がこれを実装する。</summary>
    public interface IBeatListener
    {
        void OnBeat(in TimelineEvent e);

        void OnJudged(in Judgement judgement);
    }

    /// <summary>
    /// Beat Timeline を位置（サンプル）で進め、イベントを 1 回ずつ順に配る。位置は戻らない。
    /// 何回に分けて進めても配る列は同じ。配った位置とイベントの位置の差（配信の遅れ）を記録する。
    /// </summary>
    public sealed class Conductor
    {
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<TimelineEvent> _events;
        private readonly List<IBeatListener> _listeners = new();
        private readonly List<long> _lags = new();
        private bool _started;
        private bool _dispatching;

        public Conductor(Chart chart)
        {
            Chart = chart;
            _events = chart.Events;
            Lags = _lags.AsReadOnly();
        }

        public Chart Chart { get; }

        /// <summary>最後に進めた位置。まだ進めていなければ -1。</summary>
        public long Position { get; private set; } = -1;

        /// <summary>配ったイベントの数。</summary>
        public int Delivered { get; private set; }

        /// <summary>次に配るイベントの位置。全て配ったら <see cref="long.MaxValue"/>。</summary>
        public long NextSample => Delivered < _events.Count ? _events[Delivered].Sample : long.MaxValue;

        /// <summary>配ったイベントごとの配信の遅れ（サンプル）。</summary>
        public ReadOnlyCollection<long> Lags { get; }

        public void Subscribe(IBeatListener listener)
        {
            if (_dispatching) { throw new InvalidOperationException("配っている間は購読を変えられません。"); }
            if (!_listeners.Contains(listener)) { _listeners.Add(listener); }
        }

        public void Unsubscribe(IBeatListener listener)
        {
            if (_dispatching) { throw new InvalidOperationException("配っている間は購読を変えられません。"); }
            _listeners.Remove(listener);
        }

        /// <summary>位置まで進めて、その位置以下のイベントを配る。戻す呼び出しは何もしない。配った数を返す。</summary>
        internal int AdvanceTo(long position) => AdvanceTo(position, position);

        /// <summary>
        /// <paramref name="limit"/> 以下のイベントを配る。配信の遅れは <paramref name="observed"/>
        /// （外から見た今の位置）との差で数える。
        /// </summary>
        internal int AdvanceTo(long limit, long observed)
        {
            if (_started && limit <= Position) { return 0; }

            _started = true;
            Position = limit;
            var count = 0;
            _dispatching = true;
            try
            {
                while (Delivered < _events.Count && _events[Delivered].Sample <= limit)
                {
                    var e = _events[Delivered];
                    Delivered++;
                    count++;
                    _lags.Add(observed - e.Sample);
                    foreach (var listener in _listeners) { listener.OnBeat(in e); }
                }
            }
            finally
            {
                _dispatching = false;
            }

            return count;
        }

        internal void Announce(in Judgement judgement)
        {
            _dispatching = true;
            try
            {
                foreach (var listener in _listeners) { listener.OnJudged(in judgement); }
            }
            finally
            {
                _dispatching = false;
            }
        }
    }
}
