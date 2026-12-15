using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>入力の結果。</summary>
    public enum InputResult
    {
        /// <summary>対象を取った（または離す対象が決まった）。</summary>
        Judged,

        /// <summary>空打ち（減点）。</summary>
        Stray,

        /// <summary>このゲームの操作で、何も変えなかった（溜めていないときの離しなど）。</summary>
        Ignored,

        /// <summary>このゲームで使わないキー。状態を一切変えない。</summary>
        Foreign,

        /// <summary>今の位置より前・曲の外・演奏の後の入力。状態を一切変えない。</summary>
        Rejected,
    }

    /// <summary>
    /// 1 回の演奏。Beat Timeline（<see cref="Conductor"/>）・採点・ミニゲームの規則をまとめ、
    /// 入力をサンプル順にだけ受け付ける。入力を当てる前に、その位置までのイベントと窓を過ぎたミスを配る。
    /// 配る順は位置の順（同じ位置ならタイムラインのイベントが先）なので、何回に分けて進めても同じになる。
    /// </summary>
    public sealed class Performance
    {
        private readonly List<Judgement> _judged = new();
        private readonly uint _fingerprint;

        public Performance(Chart chart, RhythmRules rules)
        {
            Chart = chart;
            Conductor = new Conductor(chart);
            Score = new Scorecard(chart, rules);
            Game = Minigame.Create(chart);
            Conductor.Subscribe(Game);

            // 譜面と規則の指紋は始めに 1 回だけ求める（位置・判定が同じでも、規則が違えば以後の判定が分かれる）。
            var fingerprint = StateHash.Start();
            fingerprint.Mix(chart.Fingerprint);
            fingerprint.Mix(rules.Fingerprint());
            _fingerprint = fingerprint.Value;
        }

        public Chart Chart { get; }
        public Conductor Conductor { get; }
        public Scorecard Score { get; }
        public Minigame Game { get; }

        /// <summary>今の位置（サンプル）。まだ進めていなければ -1。</summary>
        public long Position => Conductor.Position;

        /// <summary>曲の終わりまで進み、全ての対象の判定が決まった。</summary>
        public bool Finished => Position >= Chart.Length && Score.Complete;

        public void Subscribe(IBeatListener listener) => Conductor.Subscribe(listener);

        public void Unsubscribe(IBeatListener listener) => Conductor.Unsubscribe(listener);

        /// <summary>位置まで進めて、イベントと窓を過ぎたミスを配る。戻す呼び出しは何もしない。</summary>
        public void AdvanceTo(long position)
        {
            if (Conductor.Delivered > 0 && position <= Position) { return; }

            while (true)
            {
                var deadline = Score.NextDeadline;
                if (deadline > position) { break; }

                Conductor.AdvanceTo(deadline, position);
                Score.Advance(deadline, _judged);
                Announce();
            }

            Conductor.AdvanceTo(position, position);
        }

        /// <summary>キーの押下（<paramref name="down"/>）・解放を位置 <paramref name="sample"/> で当てる。</summary>
        public InputResult Input(GameKey key, bool down, long sample)
        {
            if (Finished || sample < Position || sample >= Chart.Length) { return InputResult.Rejected; }
            if (Game.Map(key, down) is not { } kind) { return InputResult.Foreign; }

            AdvanceTo(sample);
            var result = Score.Hit(kind, sample, _judged);
            Announce();
            return result switch
            {
                HitResult.Judged => InputResult.Judged,
                HitResult.Stray => InputResult.Stray,
                _ => InputResult.Ignored,
            };
        }

        public SyncStats Stats() => SyncStats.Of(Score, Chart.Targets.Count, Conductor.Lags);

        /// <summary>以後の判定を決める状態のハッシュ（譜面と規則の指紋・位置・判定・空打ち・コンボ・規則の状態・配ったイベントの数）。</summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(_fingerprint);
            hash.Mix(Position);
            hash.Mix(Conductor.Delivered);
            Score.MixInto(ref hash);
            Game.MixInto(ref hash);
            return hash.Value;
        }

        private void Announce()
        {
            foreach (var judgement in _judged) { Conductor.Announce(in judgement); }
            _judged.Clear();
        }
    }
}
