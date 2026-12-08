using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 塁の上の 1 人の走者。<see cref="Id"/> は試合の中で一意（0 は空き）。打順は 3 人の輪なので、塁にいる打者にまた打順が回ることがあり、
    /// 走者は打った時点の能力を持つ別の駒として数える。
    /// </summary>
    public readonly struct Runner : IEquatable<Runner>
    {
        public Runner(int id, int speed, int order)
        {
            Id = id;
            Speed = speed;
            Order = order;
        }

        public int Id { get; }

        /// <summary>走力（1〜10）。</summary>
        public int Speed { get; }

        /// <summary>打った時の打順（0〜2、表示用）。</summary>
        public int Order { get; }

        public bool IsEmpty => Id == 0;

        public bool Equals(Runner other) => Id == other.Id && Speed == other.Speed && Order == other.Order;

        public override bool Equals(object? obj) => obj is Runner other && Equals(other);

        public override int GetHashCode() => Id;

        public override string ToString() => IsEmpty ? "-" : $"#{Id}";

        public static bool operator ==(Runner left, Runner right) => left.Equals(right);

        public static bool operator !=(Runner left, Runner right) => !left.Equals(right);
    }

    /// <summary>
    /// 一・二・三塁の占有（それぞれ 0 か 1 人）。値型で、変える操作は新しい値を返す。
    /// 同じ塁に 2 人置く操作（<see cref="TryPlace"/>）は拒否し、同じ走者を 2 つの塁に置くことも拒否する。
    /// </summary>
    public readonly struct Bases : IEquatable<Bases>
    {
        private readonly Runner _first;
        private readonly Runner _second;
        private readonly Runner _third;

        private Bases(Runner first, Runner second, Runner third)
        {
            _first = first;
            _second = second;
            _third = third;
        }

        public static Bases Empty => default;

        /// <summary>塁（1〜3）の走者（いなければ空の走者）。</summary>
        public Runner this[int bag] => bag switch
        {
            1 => _first,
            2 => _second,
            3 => _third,
            _ => throw new ArgumentOutOfRangeException(nameof(bag)),
        };

        public bool Occupied(int bag) => !this[bag].IsEmpty;

        public int Count => (Occupied(1) ? 1 : 0) + (Occupied(2) ? 1 : 0) + (Occupied(3) ? 1 : 0);

        /// <summary>塁の占有のビット（一塁 1・二塁 2・三塁 4）。</summary>
        public int Mask => (Occupied(1) ? 1 : 0) | (Occupied(2) ? 2 : 0) | (Occupied(3) ? 4 : 0);

        /// <summary>空いている塁に走者を置く。塁が埋まっている・番号が範囲外・空の走者・既に別の塁にいる走者なら false（値は変わらない）。</summary>
        public bool TryPlace(int bag, Runner runner, out Bases result)
        {
            result = this;
            if (bag < 1 || bag > 3 || runner.IsEmpty || Occupied(bag)) { return false; }
            for (var b = 1; b <= 3; b++)
            {
                if (this[b].Id == runner.Id) { return false; }
            }

            result = With(bag, runner);
            return true;
        }

        /// <summary>塁を空ける。</summary>
        public Bases Without(int bag) => With(bag, default);

        public bool Equals(Bases other) => _first == other._first && _second == other._second && _third == other._third;

        public override bool Equals(object? obj) => obj is Bases other && Equals(other);

        public override int GetHashCode() => unchecked((_first.Id * 961) + (_second.Id * 31) + _third.Id);

        public override string ToString() => $"[{_first} {_second} {_third}]";

        public static bool operator ==(Bases left, Bases right) => left.Equals(right);

        public static bool operator !=(Bases left, Bases right) => !left.Equals(right);

        internal void MixInto(ref StateHash hash)
        {
            for (var b = 1; b <= 3; b++)
            {
                hash.Mix(this[b].Id);
                hash.Mix(this[b].Speed);
                hash.Mix(this[b].Order);
            }
        }

        private Bases With(int bag, Runner runner) => bag switch
        {
            1 => new Bases(runner, _second, _third),
            2 => new Bases(_first, runner, _third),
            3 => new Bases(_first, _second, runner),
            _ => throw new ArgumentOutOfRangeException(nameof(bag)),
        };
    }

    /// <summary>打席の結果の種類（進塁の規則が決まる）。</summary>
    public enum PlateResult
    {
        Strikeout,

        /// <summary>四球：打者は一塁へ、押し出しだけ。</summary>
        Walk,

        /// <summary>ゴロで一塁アウト：フォースされている走者だけ 1 つ進む。</summary>
        GroundOut,

        /// <summary>フライ・ライナーの捕球：走者は動かない。</summary>
        FlyOut,

        /// <summary>内野安打：打者は一塁、フォースされている走者だけ 1 つ進む。</summary>
        InfieldHit,

        OneBaseHit,

        TwoBaseHit,

        ThreeBaseHit,

        HomeRun,
    }

    /// <summary>進塁の解決の結果。</summary>
    public readonly struct Advance
    {
        public Advance(Bases after, IReadOnlyList<Runner> scorers, int[] finals, bool batterOut)
        {
            After = after;
            Scorers = scorers;
            Finals = Array.AsReadOnly(finals);
            BatterOut = batterOut;
        }

        public Bases After { get; }

        /// <summary>本塁に着いた走者（前の走者から順。本塁打では打者が最後）。</summary>
        public IReadOnlyList<Runner> Scorers { get; }

        /// <summary>塁（0 打者・1〜3）にいた走者の最後の塁（4 は本塁、空き・アウトの打者は -1）。</summary>
        public IReadOnlyList<int> Finals { get; }

        public bool BatterOut { get; }
    }

    /// <summary>
    /// 走者の占有と進塁（純粋関数）。前の走者（三塁）から順に行き先を決め、後ろの走者は前の走者の最後の塁を越えない（追い越しなし）。
    /// 本塁は何人でも着ける。フォースは「打者が一塁へ向かい、その塁から後ろが詰まっている」走者。
    /// 外野への安打（<see cref="PlateResult.OneBaseHit"/>〜<see cref="PlateResult.ThreeBaseHit"/>）は、各走者が少なくとも打者の塁打数だけ進み、
    /// 余裕があれば <paramref name="desired"/> の塁まで進む。
    /// </summary>
    public static class BaseRunning
    {
        public static int HitBases(PlateResult result) => result switch
        {
            PlateResult.Walk or PlateResult.InfieldHit or PlateResult.OneBaseHit => 1,
            PlateResult.TwoBaseHit => 2,
            PlateResult.ThreeBaseHit => 3,
            PlateResult.HomeRun => 4,
            _ => 0,
        };

        public static bool BatterIsOut(PlateResult result) => result is PlateResult.Strikeout or PlateResult.GroundOut or PlateResult.FlyOut;

        /// <summary>塁（1〜3）の走者がフォースされているか（打者が一塁へ向かう結果のとき、その塁から一塁までが全て埋まっている）。</summary>
        public static bool Forced(Bases bases, int bag)
        {
            for (var b = 1; b <= bag; b++)
            {
                if (!bases.Occupied(b)) { return false; }
            }

            return true;
        }

        /// <summary>
        /// 打席の結果で塁を進める。<paramref name="desired"/> は外野への安打で各塁（1〜3）の走者が狙う塁（添字 0 は使わない。null なら最小）。
        /// </summary>
        public static Advance Resolve(Bases bases, Runner batter, PlateResult result, int[]? desired = null)
        {
            if (batter.IsEmpty) { throw new ArgumentException("打者の走者が空です。", nameof(batter)); }
            var finals = new[] { -1, -1, -1, -1 };
            var hit = HitBases(result);
            var batterRuns = result is PlateResult.Walk or PlateResult.InfieldHit or PlateResult.OneBaseHit or PlateResult.TwoBaseHit or PlateResult.ThreeBaseHit or PlateResult.HomeRun;
            var forcing = batterRuns || result == PlateResult.GroundOut;
            var lead = 5;
            for (var bag = 3; bag >= 1; bag--)
            {
                if (!bases.Occupied(bag)) { continue; }
                var target = result switch
                {
                    PlateResult.Strikeout or PlateResult.FlyOut => bag,
                    PlateResult.Walk or PlateResult.GroundOut or PlateResult.InfieldHit => forcing && Forced(bases, bag) ? bag + 1 : bag,
                    PlateResult.HomeRun => 4,
                    _ => Math.Min(4, Math.Max(bag + hit, desired != null ? desired[bag] : 0)),
                };
                var minimum = result switch
                {
                    PlateResult.OneBaseHit or PlateResult.TwoBaseHit or PlateResult.ThreeBaseHit => Math.Min(4, bag + hit),
                    _ => target,
                };
                var cap = lead >= 4 ? 4 : lead - 1;
                target = Math.Min(target, cap);
                if (target < minimum || target < bag) { throw new InvalidOperationException($"進塁の解決が規則を破りました（{bag} 塁 → {target}、最小 {minimum}、前の走者 {lead}）。"); }
                finals[bag] = target;
                lead = target;
            }

            if (batterRuns)
            {
                var cap = lead >= 4 ? 4 : lead - 1;
                var target = Math.Min(hit, cap);
                if (target < Math.Min(hit, 3) && hit < 4) { throw new InvalidOperationException($"打者の進塁が規則を破りました（{hit} → {target}）。"); }
                finals[0] = target;
            }

            var after = Bases.Empty;
            var scorers = new List<Runner>();
            for (var bag = 3; bag >= 0; bag--)
            {
                var runner = bag == 0 ? batter : bases[bag];
                if (finals[bag] < 0 || runner.IsEmpty) { continue; }
                if (finals[bag] == 4)
                {
                    scorers.Add(runner);
                    continue;
                }

                if (!after.TryPlace(finals[bag], runner, out after)) { throw new InvalidOperationException($"同じ塁に 2 人の走者を置こうとしました（{finals[bag]} 塁）。"); }
            }

            return new Advance(after, scorers.AsReadOnly(), finals, BatterIsOut(result));
        }
    }
}
