using System;

namespace Game.Core
{
    /// <summary>
    /// 課題ごとの見本の機械。操縦役・テスト・撮影が同じ見本を使う。
    /// 行の文字列は上の行から書き、1 文字が 1 マス（左端が x = 0、最後の行が y = 0）。
    /// </summary>
    public static class SampleDesigns
    {
        private static readonly string[][] _rows =
        {
            // 課題 1：車輪 2 組の小さな車。接地するのは車輪だけ。
            new[] { "wwwwCw", "wwwwww", "OO  OO" },
            // 課題 2：少し長い車。木材を地面に擦ると坂を登れない。
            new[] { "wwwwCww", "wwwwwww", "OO   OO" },
            // 課題 3：車輪 3 組の長い車体。前の車輪が溝の上でも、残りの 2 組で支える。
            new[] { "wwwwCwwwww", "wwwwwwwwww", "OO  OO  OO" },
        };

        public static Machine For(int challenge) => Parse(_rows[challenge]);

        /// <summary>
        /// 行の文字列から機械を作る。C コア、w 木材、I 鉄材、O 車輪、S バネ、B 風船、W おもり、
        /// P プロペラ、空白は空き。
        /// </summary>
        public static Machine Parse(string[] rows)
        {
            if (rows.Length > Machine.Height)
            {
                throw new ArgumentException("行が多すぎます。", nameof(rows));
            }

            var machine = new Machine();
            for (var row = 0; row < rows.Length; row++)
            {
                if (rows[row].Length > Machine.Width)
                {
                    throw new ArgumentException("列が多すぎます。", nameof(rows));
                }

                var y = rows.Length - 1 - row;
                for (var x = 0; x < rows[row].Length; x++)
                {
                    var part = PartOf(rows[row][x]);
                    if (part != Part.Empty)
                    {
                        machine.Place(x, y, part);
                    }
                }
            }

            return machine;
        }

        private static Part PartOf(char symbol) => symbol switch
        {
            'C' => Part.Core,
            'w' => Part.Wood,
            'I' => Part.Iron,
            'O' => Part.Wheel,
            'S' => Part.Spring,
            'B' => Part.Balloon,
            'W' => Part.Weight,
            'P' => Part.Propeller,
            ' ' => Part.Empty,
            _ => throw new ArgumentException($"知らない部品の記号です：{symbol}", nameof(symbol)),
        };
    }
}
