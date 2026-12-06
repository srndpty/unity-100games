using System;
using TileMotion;

namespace Game.Core
{
    public enum MatchStatus
    {
        Playing,

        /// <summary>通用口に着いた。</summary>
        Escaped,

        /// <summary>体力が 0 になった。</summary>
        Dead,

        /// <summary>制限時間が尽きた。</summary>
        TimeUp,
    }

    /// <summary>
    /// 画面に反映する出来事（Tick ごとに積み、<see cref="MansionRun.TakeEvents"/> で取り出す）。
    /// プレイヤーが見た・聞いた・自分でしたことだけを積む（見えない敵の出来事は積まない）。
    /// </summary>
    [Flags]
    public enum HorrorEvents
    {
        None = 0,

        /// <summary>自分の足音。</summary>
        Step = 1,

        Gunshot = 1 << 1,

        /// <summary>弾倉が空で撃てなかった。</summary>
        Empty = 1 << 2,

        /// <summary>弾が敵に当たった。</summary>
        Hit = 1 << 3,

        /// <summary>徘徊者を倒した。</summary>
        Kill = 1 << 4,

        Damaged = 1 << 5,

        Healed = 1 << 6,

        /// <summary>弾か回復の品を拾った。</summary>
        Picked = 1 << 7,

        KeyPicked = 1 << 8,

        DoorOpened = 1 << 9,

        DoorClosed = 1 << 10,

        DoorUnlocked = 1 << 11,

        ReloadStarted = 1 << 12,

        Reloaded = 1 << 13,

        /// <summary>操作を受け付けなかった（理由は <see cref="MansionRun.Notice"/>）。</summary>
        Refused = 1 << 14,

        /// <summary>見えている敵が追い始めた。</summary>
        Spotted = 1 << 15,

        /// <summary>敵の足音・扉の音が聞こえた。</summary>
        Heard = 1 << 16,

        Escaped = 1 << 17,

        Died = 1 << 18,

        TimeUp = 1 << 19,
    }

    /// <summary>直前の Tick に受け付けなかった操作の理由（案内に出す）。</summary>
    public enum Notice
    {
        None,

        /// <summary>向いた先に扉がない。</summary>
        NoDoor,

        /// <summary>鍵がかかっていて、合う鍵を持っていない。</summary>
        Locked,

        /// <summary>鍵を持っているが、この扉の鍵ではない。</summary>
        WrongKey,

        /// <summary>扉に何かが挟まっていて閉められない。</summary>
        Blocked,

        /// <summary>弾倉が満杯で装填しない。</summary>
        MagazineFull,

        /// <summary>予備の弾がなくて装填できない。</summary>
        NoReserve,

        /// <summary>弾倉が空。</summary>
        Empty,

        /// <summary>構えが整う前に撃とうとした。</summary>
        NotReady,

        /// <summary>装填中で撃てない。</summary>
        Reloading,

        /// <summary>体力が満タンで回復しない。</summary>
        HealthFull,

        /// <summary>回復の品を持っていない。</summary>
        NoHerb,

        /// <summary>予備の弾が上限で拾えない。</summary>
        ReserveFull,

        /// <summary>回復の品が上限で拾えない。</summary>
        HerbsFull,
    }

    /// <summary>
    /// 資源の台帳（重点「資源収支を管理」）。拾った・撃った・当てた・使った・受けた数を数える。
    /// 「始めの弾 + 拾った弾 − 撃った弾 = 弾倉 + 予備」「始めの回復 + 拾った − 使った = 持っている数」が毎 Tick 成り立つ。
    /// </summary>
    public struct ResourceLedger
    {
        public int AmmoPicked { get; internal set; }

        public int ShotsFired { get; internal set; }

        /// <summary>敵に当たった弾の数（追跡者も数える）。</summary>
        public int Hits { get; internal set; }

        /// <summary>倒した徘徊者の数。</summary>
        public int Kills { get; internal set; }

        /// <summary>追跡者を怯ませた回数。</summary>
        public int StalkerStuns { get; internal set; }

        public int HerbsPicked { get; internal set; }

        public int HerbsUsed { get; internal set; }

        /// <summary>回復で戻った体力の合計。</summary>
        public int HealthRestored { get; internal set; }

        public int DamageTaken { get; internal set; }

        public int KeysPicked { get; internal set; }

        public int KeysUsed { get; internal set; }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(AmmoPicked);
            hash.Mix(ShotsFired);
            hash.Mix(Hits);
            hash.Mix(Kills);
            hash.Mix(StalkerStuns);
            hash.Mix(HerbsPicked);
            hash.Mix(HerbsUsed);
            hash.Mix(HealthRestored);
            hash.Mix(DamageTaken);
            hash.Mix(KeysPicked);
            hash.Mix(KeysUsed);
        }
    }
}
