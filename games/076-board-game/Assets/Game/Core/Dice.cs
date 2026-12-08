using System;

namespace Game.Core
{
    /// <summary>サイコロの種類。</summary>
    public enum DieKind
    {
        /// <summary>1〜6。</summary>
        Normal,

        /// <summary>1〜3。</summary>
        Small,
    }

    /// <summary>
    /// サイコロ：乱数 1 つ（r）から出目を決める。種類の違いは r の割り方だけなので、どちらを選んでも乱数の消費は同じ。
    /// 面の数は固定（設定にしない）なので、範囲は <see cref="Face"/> の式だけで保証される。
    /// </summary>
    public static class Dice
    {
        public const int MaxFace = 6;

        public static bool IsDefined(DieKind kind) => kind == DieKind.Normal || kind == DieKind.Small;

        public static int Faces(DieKind kind) => kind switch
        {
            DieKind.Normal => 6,
            DieKind.Small => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>乱数 r（全ての uint）から 1〜<see cref="Faces"/> の出目。</summary>
        public static int Face(DieKind kind, uint r) => 1 + (int)(r % (uint)Faces(kind));
    }
}
