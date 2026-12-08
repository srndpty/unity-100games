using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>野手の守備位置（投手・捕手は守備をしない）。</summary>
    public enum Fielder
    {
        First,
        Second,
        Shortstop,
        Third,
        Left,
        Center,
        Right,
    }

    /// <summary>
    /// 球場の寸法（mm）。地面は本塁を原点に、+Y が二塁（センター）の向き、+X が一塁側（捕手から見て右）。
    /// ストライクゾーンと投球の通過点は本塁の面の座標で、X が左右（+X が一塁側）、Y が高さ。
    /// フェアは打球の向きが本塁から見て両ファウルラインの間（|X| ≤ Y、ちょうど線上はフェア）。
    /// </summary>
    public static class FieldLayout
    {
        public const int BaseDistance = 27_431;

        /// <summary>塁の対角の成分（27,431 / √2 の切り捨て）。</summary>
        public const int BaseDiagonal = 19_396;

        public const int PitcherDistance = 18_440;

        /// <summary>柵までの距離（本塁を中心とする円）。</summary>
        public const int FenceDistance = 85_000;

        public const int FenceHeight = 3_000;

        /// <summary>投手が球を離す高さ。</summary>
        public const int ReleaseHeight = 1_800;

        /// <summary>打球が出る高さ。</summary>
        public const int ContactHeight = 900;

        public const int BallRadius = 37;

        public const int ZoneHalfWidth = 250;

        public const int ZoneBottom = 500;

        public const int ZoneTop = 1_100;

        /// <summary>コースの 1 列の幅（mm）と 1 段の高さ。</summary>
        public const int CourseColumn = 167;

        public const int CourseRow = 200;

        /// <summary>コースの中心の高さ。</summary>
        public const int CourseMiddle = 800;

        /// <summary>カーソルが動ける範囲（本塁の面）。</summary>
        public const int CursorMinX = -600;

        public const int CursorMaxX = 600;

        public const int CursorMinY = 150;

        public const int CursorMaxY = 1_450;

        public static readonly Vec2i Home = Vec2i.Zero;

        public static readonly Vec2i FirstBase = new(BaseDiagonal, BaseDiagonal);

        public static readonly Vec2i SecondBase = new(0, 2 * BaseDiagonal);

        public static readonly Vec2i ThirdBase = new(-BaseDiagonal, BaseDiagonal);

        public static readonly Vec2i Mound = new(0, PitcherDistance);

        /// <summary>カーソルの初期位置（ゾーンの中心）。</summary>
        public static readonly Vec2i ZoneCenter = new(0, CourseMiddle);

        private static readonly Vec2i[] _bases = { Home, FirstBase, SecondBase, ThirdBase, Home };

        private static readonly Vec2i[] _fielders =
        {
            new(16_000, 26_000),
            new(7_000, 36_500),
            new(-7_000, 36_500),
            new(-16_000, 26_000),
            new(-24_000, 62_000),
            new(0, 70_000),
            new(24_000, 62_000),
        };

        /// <summary>野手の数。</summary>
        public const int Fielders = 7;

        /// <summary>塁の位置（0 本塁・1 一塁・2 二塁・3 三塁・4 本塁）。</summary>
        public static Vec2i Base(int index) => _bases[index];

        public static Vec2i FielderHome(Fielder fielder) => _fielders[(int)fielder];

        public static bool IsInfielder(Fielder fielder) => fielder <= Fielder.Third;

        /// <summary>全ての野手の守備位置（番号順）。</summary>
        public static IReadOnlyList<Vec2i> FielderHomes => Array.AsReadOnly(_fielders);

        /// <summary>球の中心がゾーンにかかるか（ボールの半径を含め、ちょうど端はストライク）。</summary>
        public static bool InZone(Vec2i plate) =>
            Math.Abs((long)plate.X) <= ZoneHalfWidth + BallRadius && plate.Y >= ZoneBottom - BallRadius && plate.Y <= ZoneTop + BallRadius;

        /// <summary>地面の点がフェアの向きか（|X| ≤ Y）。</summary>
        public static bool IsFair(Vec2i ground) => Math.Abs((long)ground.X) <= ground.Y;

        /// <summary>2 点の距離（mm、切り上げ）。</summary>
        public static long Distance(Vec2i a, Vec2i b) => IntMath.SqrtCeiling(Vec2i.DistanceSquared(a, b));

        /// <summary>距離を速さで進む Tick（切り上げ）。</summary>
        public static long TicksFor(long distance, int speed) => (distance + speed - 1) / speed;
    }

    /// <summary>
    /// 投球のコース：5 × 5 のマス（列・段とも -2〜2）。中の 3 × 3 がゾーン、外側の列・段はボールの狙い。
    /// 列は +が一塁側、段は +が高め。狙いの点は本塁の面の (列 × 167, 800 ＋ 段 × 200)。
    /// </summary>
    public readonly struct Course : IEquatable<Course>
    {
        public const int Reach = 2;

        public Course(int column, int row)
        {
            Column = column;
            Row = row;
        }

        public int Column { get; }

        public int Row { get; }

        public bool IsValid => Math.Abs(Column) <= Reach && Math.Abs(Row) <= Reach;

        /// <summary>ゾーンの中のコース（3 × 3）。</summary>
        public bool IsZone => Math.Abs(Column) <= 1 && Math.Abs(Row) <= 1;

        public Vec2i Target => new(Column * FieldLayout.CourseColumn, FieldLayout.CourseMiddle + (Row * FieldLayout.CourseRow));

        /// <summary>1 マス動かす（範囲の端で止まる）。</summary>
        public Course Move(int dColumn, int dRow) =>
            new(Math.Max(-Reach, Math.Min(Reach, Column + dColumn)), Math.Max(-Reach, Math.Min(Reach, Row + dRow)));

        public bool Equals(Course other) => Column == other.Column && Row == other.Row;

        public override bool Equals(object? obj) => obj is Course other && Equals(other);

        public override int GetHashCode() => unchecked((Column * 31) + Row);

        public override string ToString() => $"({Column}, {Row})";

        public static bool operator ==(Course left, Course right) => left.Equals(right);

        public static bool operator !=(Course left, Course right) => !left.Equals(right);
    }

    /// <summary>1 人の打者の能力（1〜10）。</summary>
    public readonly struct BatterData
    {
        public const int MinAbility = 1;

        public const int MaxAbility = 10;

        public BatterData(string name, int meet, int power, int speed)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Meet = meet;
            Power = power;
            Speed = speed;
        }

        public string Name { get; }

        /// <summary>ミート：カーソルの大きさ。</summary>
        public int Meet { get; }

        /// <summary>パワー：最もよい当たりの打球の速さ。</summary>
        public int Power { get; }

        /// <summary>走力：走る速さ。</summary>
        public int Speed { get; }

        public bool IsValid => Name.Length > 0 && InRange(Meet) && InRange(Power) && InRange(Speed);

        private static bool InRange(int v) => v >= MinAbility && v <= MaxAbility;
    }

    /// <summary>1 チーム：名前・3 人の打順・投手の制球（1〜10、CPU の投手のぶれ）。</summary>
    public sealed class TeamData
    {
        public const int Batters = 3;

        private readonly BatterData[] _batters;

        public TeamData(string name, int control, params BatterData[] batters)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            if (batters == null) { throw new ArgumentNullException(nameof(batters)); }
            if (batters.Length != Batters) { throw new ArgumentException($"打者は {Batters} 人（{batters.Length}）。"); }
            foreach (var b in batters)
            {
                if (!b.IsValid) { throw new ArgumentException($"打者の能力は 1〜10、名前は空でない（{b.Name}）。"); }
            }

            if (name.Length == 0) { throw new ArgumentException("チームの名前が空です。"); }
            if (control < BatterData.MinAbility || control > BatterData.MaxAbility) { throw new ArgumentException($"制球は 1〜10（{control}）。"); }
            Control = control;
            _batters = (BatterData[])batters.Clone();
        }

        public string Name { get; }

        public int Control { get; }

        public BatterData Batter(int order) => _batters[order];
    }

    /// <summary>製品の 2 チーム。0 が先攻（人）、1 が後攻（CPU）。</summary>
    public static class StandardTeams
    {
        public static TeamData Visitors() => new(
            "ホシゾラ",
            6,
            new BatterData("ハヤテ", 7, 4, 8),
            new BatterData("ゴウ", 5, 9, 4),
            new BatterData("ミナミ", 6, 6, 6));

        public static TeamData Home() => new(
            "アカツキ",
            6,
            new BatterData("ツバサ", 7, 4, 8),
            new BatterData("ダイチ", 5, 9, 4),
            new BatterData("コハル", 6, 6, 6));
    }
}
