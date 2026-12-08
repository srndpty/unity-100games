using System;

namespace Game.Core
{
    /// <summary>画面の時計の設定（遊んで決める値なので設定アセットに出す）。Core の試合は Tick だけで進み、これは App の Flow が使う。</summary>
    [Serializable]
    public sealed class ClockConfig
    {
        /// <summary>等速（速さ 1）で 1 秒に進める Tick（ゲームの秒）。</summary>
        public int TicksPerSecond = 4;

        /// <summary>選べる速さの倍率（1〜3 のキーと速さのボタン）。最初は等速の 1（試合の始めの速さで、遊べるかの検証もこの速さで回す）。</summary>
        public int[] Speeds = { 1, 4, 16 };

        public const int DefaultMaxTicksPerFrame = 32;

        /// <summary>1 フレームで進める Tick の上限（処理落ちしたら超えた区間を飛ばす）。</summary>
        public int MaxTicksPerFrame = DefaultMaxTicksPerFrame;

        public const int MaxSpeeds = 4;

        public ClockConfig Copy() => new() { TicksPerSecond = TicksPerSecond, Speeds = (int[])Speeds.Clone(), MaxTicksPerFrame = MaxTicksPerFrame };

        /// <summary>範囲外なら理由付きで例外。</summary>
        public void Validate()
        {
            if (TicksPerSecond < 1 || TicksPerSecond > 60) { throw new ArgumentException($"TicksPerSecond {TicksPerSecond} は 1〜60。"); }
            if (Speeds == null || Speeds.Length < 1 || Speeds.Length > MaxSpeeds) { throw new ArgumentException($"Speeds は 1〜{MaxSpeeds} 個。"); }
            for (var i = 0; i < Speeds.Length; i++)
            {
                if (Speeds[i] < 1 || Speeds[i] > 64) { throw new ArgumentException($"Speeds[{i}] {Speeds[i]} は 1〜64。"); }
                if (i == 0 && Speeds[i] != 1) { throw new ArgumentException($"Speeds[0] {Speeds[0]} は等速の 1。"); }
                if (i > 0 && Speeds[i] <= Speeds[i - 1]) { throw new ArgumentException("Speeds は小さい順に重ならずに並べる。"); }
            }

            if (MaxTicksPerFrame < 1 || MaxTicksPerFrame > 1000) { throw new ArgumentException($"MaxTicksPerFrame {MaxTicksPerFrame} は 1〜1000。"); }
        }
    }
}
