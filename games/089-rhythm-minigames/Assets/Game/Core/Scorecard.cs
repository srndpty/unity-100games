using System;
using System.Collections.Generic;

namespace Game.Core
{
    public enum Grade { None, Good, Fair, Miss }

    /// <summary>評価。演奏が終わるまでは None。</summary>
    public enum Rank { None, Retry, Pass, Superb }

    /// <summary>判定・配点・空打ちの減点・評価の閾値。Unity の設定アセットから渡す。</summary>
    [Serializable]
    public sealed class RhythmRules
    {
        public const int MaxWindowMs = 200;

        public int GoodMs = 40;
        public int FairMs = 90;
        public int GoodPoints = 100;
        public int FairPoints = 50;

        /// <summary>
        /// 空打ち 1 回で引く点（配点と同じ単位）。良の半分にすると、全ての対象を含む 8 分の連打でも
        /// 1 つ取るごとに 1 回空打ちになり (100 − 50) / 100 = 50 点で合格に届かない。
        /// </summary>
        public int StrayPenalty = 50;

        /// <summary>この点数（0〜100）以上で合格。</summary>
        public int PassPercent = 60;

        /// <summary>この点数以上で見事。</summary>
        public int SuperbPercent = 85;

        public void Validate()
        {
            if (GoodMs < 1 || GoodMs >= FairMs || FairMs > MaxWindowMs)
            {
                throw new ArgumentOutOfRangeException(nameof(FairMs), $"判定窓は 1 ≤ 良 < 可 ≤ {MaxWindowMs} ms です（良 {GoodMs}・可 {FairMs}）。");
            }

            if (FairPoints < 0 || GoodPoints <= FairPoints || GoodPoints > 10000)
            {
                throw new ArgumentOutOfRangeException(nameof(GoodPoints), $"配点は 0 ≤ 可 < 良 ≤ 10000 です（良 {GoodPoints}・可 {FairPoints}）。");
            }

            if (StrayPenalty < 0 || StrayPenalty > GoodPoints)
            {
                throw new ArgumentOutOfRangeException(nameof(StrayPenalty), $"空打ちの減点は 0〜良の配点です（{StrayPenalty}）。");
            }

            if (PassPercent < 1 || PassPercent >= SuperbPercent || SuperbPercent > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(PassPercent), $"評価の閾値は 1 ≤ 合格 < 見事 ≤ 100 です（合格 {PassPercent}・見事 {SuperbPercent}）。");
            }
        }

        public RhythmRules Clone() => (RhythmRules)MemberwiseClone();

        /// <summary>判定と採点を決める全ての値の指紋。</summary>
        public uint Fingerprint()
        {
            var hash = TileMotion.StateHash.Start();
            hash.Mix(GoodMs);
            hash.Mix(FairMs);
            hash.Mix(GoodPoints);
            hash.Mix(FairPoints);
            hash.Mix(StrayPenalty);
            hash.Mix(PassPercent);
            hash.Mix(SuperbPercent);
            return hash.Value;
        }
    }

    /// <summary>5 種で共通の判定。窓の両端を含み、整数のサンプルで比べる。</summary>
    public static class Judge
    {
        public static Grade Of(long delta, RhythmRules rules)
        {
            var distance = Math.Abs(delta);
            if (distance <= Clock.Ms(rules.GoodMs)) { return Grade.Good; }
            return distance <= Clock.Ms(rules.FairMs) ? Grade.Fair : Grade.None;
        }
    }

    /// <summary>対象の判定が決まった出来事。</summary>
    public readonly struct Judgement
    {
        public Judgement(int target, Grade grade, long delta, bool early)
        {
            Target = target;
            Grade = grade;
            Delta = delta;
            Early = early;
        }

        public int Target { get; }
        public Grade Grade { get; }

        /// <summary>押した位置 − 対象の位置（サンプル）。ミスは 0（早離しのミスは実際のずれ）。</summary>
        public long Delta { get; }

        /// <summary>離す対象を窓より早く離したミス。</summary>
        public bool Early { get; }

        public bool IsHit => Grade is Grade.Good or Grade.Fair;
    }

    /// <summary>押下の結果。</summary>
    public enum HitResult { Judged, Stray, Ignored }

    /// <summary>1 回の演奏の採点。対象ごとの判定・空打ち・コンボ（譜面の順）・点数。</summary>
    public sealed class Scorecard
    {
        private readonly Chart _chart;
        private readonly RhythmRules _rules;
        private readonly Grade[] _grades;
        private readonly long[] _deltas;
        private readonly long _fair;
        private int _missCursor;
        private int _comboCursor;

        public Scorecard(Chart chart, RhythmRules rules)
        {
            rules.Validate();
            _chart = chart;
            _rules = rules.Clone();
            _grades = new Grade[chart.Targets.Count];
            _deltas = new long[chart.Targets.Count];
            _fair = Clock.Ms(_rules.FairMs);
        }

        public int Strays { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int Determined { get; private set; }
        public bool Complete => Determined == _grades.Length;

        public Grade GradeOf(int target) => _grades[target];

        public long DeltaOf(int target) => _deltas[target];

        public int Count(Grade grade)
        {
            var n = 0;
            foreach (var g in _grades) { n += g == grade ? 1 : 0; }
            return n;
        }

        /// <summary>配点の和から空打ちの減点を引いた値（0 未満にしない）。</summary>
        public long Net
        {
            get
            {
                long earned = 0;
                foreach (var g in _grades)
                {
                    earned += g == Grade.Good ? _rules.GoodPoints : g == Grade.Fair ? _rules.FairPoints : 0;
                }

                return Math.Max(0, earned - ((long)Strays * _rules.StrayPenalty));
            }
        }

        /// <summary>0〜100 の点数（切り捨て）。</summary>
        public int Percent => (int)(Net * 100 / ((long)_grades.Length * _rules.GoodPoints));

        public Rank Rank =>
            !Complete ? Rank.None : Percent >= _rules.SuperbPercent ? Rank.Superb : Percent >= _rules.PassPercent ? Rank.Pass : Rank.Retry;

        /// <summary>次に窓を過ぎてミスが決まる位置。未判定の対象がなければ <see cref="long.MaxValue"/>。</summary>
        public long NextDeadline
        {
            get
            {
                for (var i = _missCursor; i < _grades.Length; i++)
                {
                    if (_grades[i] == Grade.None) { return _chart.Targets[i].Sample + _fair + 1; }
                }

                return long.MaxValue;
            }
        }

        /// <summary>
        /// 種類 <paramref name="kind"/> の押下（離し）を位置 <paramref name="sample"/> で当てる。
        /// 先に <see cref="Advance"/> でその位置まで進めておく（窓を過ぎた対象はもうミス）。
        /// </summary>
        public HitResult Hit(TargetKind kind, long sample, List<Judgement> sink)
        {
            if (kind == TargetKind.Release) { return Release(sample, sink); }

            var best = -1;
            var bestDistance = long.MaxValue;
            var targets = _chart.Targets;
            for (var i = _missCursor; i < targets.Count; i++)
            {
                var target = targets[i];
                if (target.Sample - sample > _fair) { break; }
                if (target.Kind != kind || _grades[i] != Grade.None) { continue; }

                var distance = Math.Abs(sample - target.Sample);
                if (distance <= _fair && distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            if (best < 0)
            {
                Strays++;
                return HitResult.Stray;
            }

            Decide(best, Judge.Of(sample - targets[best].Sample, _rules), sample - targets[best].Sample, false, sink);
            return HitResult.Judged;
        }

        /// <summary>窓を過ぎた（対象の位置 + 可の窓 &lt; 位置）未判定の対象をミスにする。</summary>
        public void Advance(long position, List<Judgement> sink)
        {
            var targets = _chart.Targets;
            while (_missCursor < targets.Count && targets[_missCursor].Sample + _fair < position)
            {
                if (_grades[_missCursor] == Grade.None) { Decide(_missCursor, Grade.Miss, 0, false, sink); }
                _missCursor++;
            }
        }

        internal void MixInto(ref TileMotion.StateHash hash)
        {
            hash.Mix(_grades.Length);
            for (var i = 0; i < _grades.Length; i++)
            {
                hash.Mix((int)_grades[i]);
                hash.Mix(_deltas[i]);
            }

            hash.Mix(Strays);
            hash.Mix(Combo);
            hash.Mix(MaxCombo);
        }

        private HitResult Release(long sample, List<Judgement> sink)
        {
            // 押す対象を取っていて、まだ離していない（決まっていない）離す対象が「溜めている」対象。
            var targets = _chart.Targets;
            for (var i = _missCursor; i < targets.Count; i++)
            {
                var target = targets[i];
                if (target.Kind != TargetKind.Release || _grades[i] != Grade.None) { continue; }
                if (_grades[target.Partner] is not (Grade.Good or Grade.Fair)) { return HitResult.Ignored; }

                var delta = sample - target.Sample;
                if (delta < -_fair)
                {
                    Decide(i, Grade.Miss, delta, true, sink);
                    return HitResult.Judged;
                }

                var grade = Judge.Of(delta, _rules);
                if (grade == Grade.None) { return HitResult.Ignored; }

                Decide(i, grade, delta, false, sink);
                return HitResult.Judged;
            }

            return HitResult.Ignored;
        }

        private void Decide(int index, Grade grade, long delta, bool early, List<Judgement> sink)
        {
            _grades[index] = grade;
            _deltas[index] = delta;
            Determined++;
            sink.Add(new Judgement(index, grade, delta, early));

            // 押す対象のミスは、組の離す対象も同時にミスにする。
            var target = _chart.Targets[index];
            if (grade == Grade.Miss && target.Kind == TargetKind.Tap && target.Partner >= 0 && _grades[target.Partner] == Grade.None)
            {
                Decide(target.Partner, Grade.Miss, 0, false, sink);
            }

            while (_comboCursor < _grades.Length && _grades[_comboCursor] != Grade.None)
            {
                if (_grades[_comboCursor] == Grade.Miss) { Combo = 0; }
                else { MaxCombo = Math.Max(MaxCombo, ++Combo); }
                _comboCursor++;
            }
        }
    }
}
