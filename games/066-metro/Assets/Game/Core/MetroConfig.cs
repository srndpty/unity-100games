using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>駅の形。乗客の目的地は形で決まる（どの △ 駅で降りても届いたことになる）。</summary>
    public enum StationShape
    {
        Circle = 0,
        Triangle = 1,
        Square = 2,
    }

    /// <summary>
    /// 交通網の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="MetroRules.Create"/> が受け付ける。
    /// 座標は 1 マス = 1000 単位の整数。画面は 16 × 9 マス（16000 × 9000 単位）。
    /// </summary>
    [Serializable]
    public sealed class MetroConfig
    {
        public const int Shapes = 3;
        public const int MaxLines = 3;
        public const int MaxStations = 12;
        public const int FieldWidth = 16000;
        public const int FieldHeight = 9000;

        /// <summary>1 日の Tick 数（1 倍で 30 Tick/秒）。発生の速さの段階と表示に使う。</summary>
        public int TicksPerDay = 600;

        /// <summary>駅の x 座標（単位）。</summary>
        public int[] StationX = { 2500, 6500, 11500, 13500, 8000, 3000 };

        /// <summary>駅の y 座標（単位、上が正）。</summary>
        public int[] StationY = { 6000, 7200, 6800, 2800, 2600, 2200 };

        /// <summary>駅の形（<see cref="StationShape"/> の番号）。</summary>
        public int[] StationShapes = { 0, 1, 0, 2, 1, 0 };

        /// <summary>駅どうしの最小の間隔（単位）。</summary>
        public int MinSpacing = 2000;

        /// <summary>列車の速さ（単位/Tick）。最小の間隔より小さく、1 Tick で駅を飛ばさない。</summary>
        public int TrainSpeed = 60;

        /// <summary>列車の定員。</summary>
        public int TrainCapacity = 6;

        /// <summary>駅に着いてから最初の乗り降りまでの Tick。</summary>
        public int ArrivalDwell = 6;

        /// <summary>1 人の乗り降りにかかる Tick。</summary>
        public int BoardTicks = 6;

        /// <summary>この人数を超えて待つと混雑の計時が進む。</summary>
        public int CrowdThreshold = 6;

        /// <summary>混雑の計時がこの Tick に達するとゲームオーバー。</summary>
        public int CrowdLimit = 900;

        /// <summary>最初の乗客が出る Tick。</summary>
        public int FirstSpawn = 60;

        /// <summary>1 日目の発生の間隔（Tick）。実際の間隔は半分〜1.5 倍で揺らぐ。</summary>
        public int SpawnInterval = 150;

        /// <summary>1 日ごとに発生の間隔を縮める割合（%）。間隔は前の日の (100 − この値)% を切り捨てた値。</summary>
        public int SpawnDecayPercent = 10;

        /// <summary>
        /// 発生の間隔の下限（Tick）。混雑に至るよう、列車が運べる量より速くする目安：乗客 1 人は乗ると降りるで列車の時間を
        /// 2 × <see cref="BoardTicks"/> 使い、列車は最大 <see cref="MaxLines"/> 本なので、乗り降りだけから見て運べるのは 1 Tick に MaxLines ÷ (2 × BoardTicks) 人まで。
        /// 下限の間隔 × MaxLines ＜ 2 × BoardTicks を検証する。間隔は乱数で揺れ、混雑の計時が上限に届くかは別の条件なので、全てのシード・操作で終わる証明ではない
        /// （終わることは検証したシードの通しで確かめる、README）。
        /// </summary>
        public int SpawnIntervalMin = 3;

        /// <summary>星 2 の運んだ人数。</summary>
        public int TwoStarDelivered = 150;

        /// <summary>星 3 の運んだ人数。</summary>
        public int ThreeStarDelivered = 300;

        public MetroConfig Copy()
        {
            var c = (MetroConfig)MemberwiseClone();
            c.StationX = (int[])StationX.Clone();
            c.StationY = (int[])StationY.Clone();
            c.StationShapes = (int[])StationShapes.Clone();
            return c;
        }

        /// <summary>範囲の外の値を理由付きで返す（空なら正しい）。積と和は long で確かめる（041・043）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(TicksPerDay), TicksPerDay, 30, 100_000);
            Range(nameof(MinSpacing), MinSpacing, 500, FieldWidth);
            Range(nameof(TrainSpeed), TrainSpeed, 1, (long)MinSpacing - 1);
            Range(nameof(TrainCapacity), TrainCapacity, 1, 30);
            Range(nameof(ArrivalDwell), ArrivalDwell, 1, 600);
            Range(nameof(BoardTicks), BoardTicks, 1, 600);
            Range(nameof(CrowdThreshold), CrowdThreshold, 1, 100);
            Range(nameof(CrowdLimit), CrowdLimit, 1, 100_000);
            Range(nameof(FirstSpawn), FirstSpawn, 1, 100_000);
            Range(nameof(SpawnIntervalMin), SpawnIntervalMin, 2, SpawnInterval);
            Range(nameof(SpawnInterval), SpawnInterval, SpawnIntervalMin, 100_000);
            Range(nameof(SpawnDecayPercent), SpawnDecayPercent, 1, 90);
            Range(nameof(TwoStarDelivered), TwoStarDelivered, 1, ThreeStarDelivered);
            Range(nameof(ThreeStarDelivered), ThreeStarDelivered, TwoStarDelivered, 10_000_000);
            if ((long)SpawnIntervalMin * MaxLines >= 2L * BoardTicks)
            {
                e.Add($"{nameof(SpawnIntervalMin)} × {MaxLines} は 2 × {nameof(BoardTicks)} 未満（運べる量より速く出ないと終わらない：{SpawnIntervalMin}・{BoardTicks}）");
            }

            StationErrors(e);
            return e;
        }

        private void StationErrors(List<string> e)
        {
            if (StationX == null || StationY == null || StationShapes == null)
            {
                e.Add("駅のデータがありません");
                return;
            }

            var n = StationX.Length;
            if (n < Shapes || n > MaxStations) { e.Add($"駅は {Shapes}〜{MaxStations}（{n}。3 つの形を 1 つ以上ずつ置く）"); }
            if (StationY.Length != n || StationShapes.Length != n)
            {
                e.Add($"駅の x・y・形の数が違います（{n}・{StationY.Length}・{StationShapes.Length}）");
                return;
            }

            var seen = new bool[Shapes];
            var inside = new bool[n];
            for (var i = 0; i < n; i++)
            {
                inside[i] = StationX[i] >= 500 && StationX[i] <= FieldWidth - 500 && StationY[i] >= 500 && StationY[i] <= FieldHeight - 500;
                if (!inside[i]) { e.Add($"駅 {i} は画面の内側 500 単位より内に置く（{StationX[i]}, {StationY[i]}）"); }

                if (StationShapes[i] < 0 || StationShapes[i] >= Shapes)
                {
                    e.Add($"駅 {i} の形が不明（{StationShapes[i]}）");
                    continue;
                }

                seen[StationShapes[i]] = true;
                for (var j = 0; j < i; j++)
                {
                    // 間隔は画面の中の駅どうしだけ比べる（範囲外の極端な座標で差の 2 乗が long を超えない）
                    if (!inside[i] || !inside[j]) { continue; }
                    var dx = (long)StationX[i] - StationX[j];
                    var dy = (long)StationY[i] - StationY[j];
                    if ((dx * dx) + (dy * dy) < (long)MinSpacing * MinSpacing) { e.Add($"駅 {j} と駅 {i} が近すぎます（最小 {MinSpacing}）"); }
                }
            }

            for (var k = 0; k < Shapes; k++)
            {
                if (!seen[k]) { e.Add($"形 {(StationShape)k} の駅がありません"); }
            }
        }
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュに混ぜる（040）。</summary>
    public sealed class MetroRules
    {
        private readonly Vec2i[] _stations;
        private readonly StationShape[] _shapes;
        private readonly int[] _distance;

        private MetroRules(MetroConfig c)
        {
            TicksPerDay = c.TicksPerDay;
            MinSpacing = c.MinSpacing;
            TrainSpeed = c.TrainSpeed;
            TrainCapacity = c.TrainCapacity;
            ArrivalDwell = c.ArrivalDwell;
            BoardTicks = c.BoardTicks;
            CrowdThreshold = c.CrowdThreshold;
            CrowdLimit = c.CrowdLimit;
            FirstSpawn = c.FirstSpawn;
            SpawnInterval = c.SpawnInterval;
            SpawnDecayPercent = c.SpawnDecayPercent;
            SpawnIntervalMin = c.SpawnIntervalMin;
            TwoStarDelivered = c.TwoStarDelivered;
            ThreeStarDelivered = c.ThreeStarDelivered;
            var n = c.StationX.Length;
            _stations = new Vec2i[n];
            _shapes = new StationShape[n];
            for (var i = 0; i < n; i++)
            {
                _stations[i] = new Vec2i(c.StationX[i], c.StationY[i]);
                _shapes[i] = (StationShape)c.StationShapes[i];
            }

            _distance = new int[n * n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    _distance[(i * n) + j] = (int)IntMath.Sqrt(Vec2i.DistanceSquared(_stations[i], _stations[j]));
                }
            }

            Fingerprint = ComputeFingerprint();
        }

        public static MetroRules Default { get; } = Create(new MetroConfig());

        public int TicksPerDay { get; }
        public int MinSpacing { get; }
        public int TrainSpeed { get; }
        public int TrainCapacity { get; }
        public int ArrivalDwell { get; }
        public int BoardTicks { get; }
        public int CrowdThreshold { get; }
        public int CrowdLimit { get; }
        public int FirstSpawn { get; }
        public int SpawnInterval { get; }
        public int SpawnDecayPercent { get; }
        public int SpawnIntervalMin { get; }
        public int TwoStarDelivered { get; }
        public int ThreeStarDelivered { get; }

        public int StationCount => _stations.Length;

        public uint Fingerprint { get; }

        public static MetroRules Create(MetroConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new MetroRules(config);
        }

        public Vec2i Position(int station) => _stations[station];

        public StationShape ShapeOf(int station) => _shapes[station];

        /// <summary>駅どうしの直線の長さ（単位、整数の平方根で切り捨て）。区間の長さに使う。</summary>
        public int Distance(int a, int b) => _distance[(a * _stations.Length) + b];

        /// <summary>この日（0 から数えた日）の発生の間隔の中心（Tick）。</summary>
        public int IntervalOn(int day)
        {
            // 毎日 (100 − 割合)% を切り捨てで掛ける。割合が 1 以上なので、間隔が 100 未満になれば毎日 1 以上縮み、下限に着いたら止める
            long v = SpawnInterval;
            for (var d = 0; d < day && v > SpawnIntervalMin; d++)
            {
                var next = v * (100 - SpawnDecayPercent) / 100;
                v = next < v ? next : v - 1;
            }

            return v < SpawnIntervalMin ? SpawnIntervalMin : (int)v;
        }

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x4D45_5452); // "METR"
            h.Mix(TicksPerDay);
            h.Mix(MinSpacing);
            h.Mix(TrainSpeed);
            h.Mix(TrainCapacity);
            h.Mix(ArrivalDwell);
            h.Mix(BoardTicks);
            h.Mix(CrowdThreshold);
            h.Mix(CrowdLimit);
            h.Mix(FirstSpawn);
            h.Mix(SpawnInterval);
            h.Mix(SpawnDecayPercent);
            h.Mix(SpawnIntervalMin);
            h.Mix(TwoStarDelivered);
            h.Mix(ThreeStarDelivered);
            for (var i = 0; i < _stations.Length; i++)
            {
                h.Mix(_stations[i].X);
                h.Mix(_stations[i].Y);
                h.Mix((int)_shapes[i]);
            }

            return h.Value;
        }
    }
}
