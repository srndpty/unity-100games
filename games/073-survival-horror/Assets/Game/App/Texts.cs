using System.Collections.Generic;
using Game.Core;
using TileMotion;

namespace Game.App
{
    /// <summary>画面の文。Core は文を持たず、種類と数だけを返す。</summary>
    public static class Texts
    {
        public const string Title = "宵闇館";

        public const string Subtitle = "夜明けまでに、通用口から出る";

        public const string TitlePrompt = "Enter：はじめる　Esc：終わる";

        public const string BriefingPrompt = "Enter：館に入る　T：タイトルへ";

        public const string PausePrompt = "一時停止　Enter・Esc：続ける　R：やり直す　T：タイトルへ";

        public const string ResultPrompt = "Enter・R：もう一度　T：タイトルへ";

        /// <summary>操作説明の行。</summary>
        public static readonly IReadOnlyList<string> Briefing = new[]
        {
            "書斎の銅の鍵で回廊へ、温室の銀の鍵で通用口の部屋へ。制限時間は 15 分。",
            "矢印 / WASD：歩く　左 Shift：走る（足音が遠くまで届く）",
            "J / K / Space：向いている方へ撃つ（近くの見えている敵へ少し狙いを寄せる）",
            "E：扉を開ける・閉める・鍵で開ける　R：装填　Q：回復の品を使う　Esc / P：一時停止",
            "徘徊者は遅く、音に寄ってくる。3 発で倒れるが、弾は全員分ない。",
            "追跡者は速く、目で追ってくる。倒せない。撃てば怯み、扉を閉めれば開けるまで足止めできる。",
            "触れられると突き飛ばされ、少しの間は無敵。触れた敵もしばらく立ち止まるので、その間に離れる。",
        };

        /// <summary>残り時間を「14:59」の形に（秒は切り上げ）。</summary>
        public static string Clock(long ticks)
        {
            var seconds = (ticks + Units.TickRate - 1) / Units.TickRate;
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        public static string EnemyName(EnemyKind kind) => kind == EnemyKind.Stalker ? "追跡者" : "徘徊者";

        public static string KeyName(KeyKind kind) => kind == KeyKind.Copper ? "銅の鍵" : "銀の鍵";

        public static string ItemName(ItemKind kind, KeyKind key) => kind switch
        {
            ItemKind.Ammo => "弾",
            ItemKind.Herb => "回復の品",
            _ => KeyName(key),
        };

        /// <summary>拒否の案内。</summary>
        public static string Notice(Notice notice) => notice switch
        {
            Game.Core.Notice.NoDoor => "向いた先に扉がない",
            Game.Core.Notice.Locked => "鍵がかかっている",
            Game.Core.Notice.WrongKey => "この鍵では開かない",
            Game.Core.Notice.Blocked => "何かが挟まって閉まらない",
            Game.Core.Notice.MagazineFull => "弾倉は満杯",
            Game.Core.Notice.NoReserve => "予備の弾がない",
            Game.Core.Notice.Empty => "弾切れ",
            Game.Core.Notice.Reloading => "装填中",
            Game.Core.Notice.HealthFull => "体力は満タン",
            Game.Core.Notice.NoHerb => "回復の品がない",
            Game.Core.Notice.ReserveFull => "これ以上弾を持てない",
            Game.Core.Notice.HerbsFull => "これ以上回復の品を持てない",
            _ => string.Empty,
        };

        /// <summary>
        /// 1 Tick の出来事と操作の結果から、画面の下に短く出す知らせ（なければ空）。拒否は理由を出す（同じ Tick に複数あれば、
        /// 処理した順の最初の拒否）。同じ Tick に複数あれば、操作の結果が分かるもの（拒否・鍵）を先にする。
        /// </summary>
        public static string Toast(HorrorEvents events, IReadOnlyList<ActionResult> actions)
        {
            if (actions == null) { throw new System.ArgumentNullException(nameof(actions)); }
            for (var i = 0; i < actions.Count; i++)
            {
                if (actions[i].Outcome == ActionOutcome.Refused) { return Notice(actions[i].Reason); }
            }

            if ((events & HorrorEvents.DoorUnlocked) != 0) { return "鍵で扉を開けた"; }
            if ((events & HorrorEvents.KeyPicked) != 0) { return "鍵を拾った"; }
            if ((events & HorrorEvents.Kill) != 0) { return "徘徊者が倒れた"; }
            if ((events & HorrorEvents.Healed) != 0) { return "回復の品を使った"; }
            if ((events & HorrorEvents.Reloaded) != 0) { return "装填した"; }
            return (events & HorrorEvents.Picked) != 0 ? "拾った" : string.Empty;
        }

        public static string ResultHeadline(MatchStatus status) => status switch
        {
            MatchStatus.Escaped => "脱出した",
            MatchStatus.Dead => "力尽きた",
            MatchStatus.TimeUp => "夜が明けなかった",
            _ => string.Empty,
        };

        /// <summary>結果の画面の資源の収支。</summary>
        public static IReadOnlyList<string> LedgerLines(PlayerView view)
        {
            var ledger = view.Ledger;
            return new[]
            {
                $"時間　{Clock(view.Ticks)}",
                $"弾　拾った {ledger.AmmoPicked}　撃った {ledger.ShotsFired}　当てた {ledger.Hits}　残り {view.Magazine + view.Reserve}",
                $"徘徊者を倒した {ledger.Kills}　追跡者を怯ませた {ledger.StalkerStuns}",
                $"回復の品　拾った {ledger.HerbsPicked}　使った {ledger.HerbsUsed}　受けたダメージ {ledger.DamageTaken}",
                $"鍵　拾った {ledger.KeysPicked}　使った {ledger.KeysUsed}",
            };
        }
    }
}
