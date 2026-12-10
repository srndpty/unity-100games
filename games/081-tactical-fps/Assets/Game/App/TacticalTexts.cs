using Game.Core;

namespace Game.App
{
    public static class TacticalTexts
    {
        public const string GameTitle = "BREACH RANGE";
        public const string GameSubtitle = "081. タクティカル FPS — 視線 Raycast × 弾道リコイル訓練場";

        public static string WeaponName(WeaponId id) => id switch
        {
            WeaponId.Pistol => "P-09 ピストル",
            WeaponId.Smg => "M-24 SMG",
            WeaponId.Rifle => "R-47 ライフル",
            _ => "不明",
        };

        public static string WeaponSummary(WeaponId id, WeaponSpec spec) => id switch
        {
            WeaponId.Pistol => $"無料 / セミオート / 反動小 / 胴{spec.BodyDamage}・頭{spec.HeadDamage}",
            WeaponId.Smg => $"${spec.Price} / 高連射 / 横ブレ中 / 胴{spec.BodyDamage}・頭{spec.HeadDamage}",
            WeaponId.Rifle => $"${spec.Price} / 高威力 / 縦反動大・静止高精度 / 胴{spec.BodyDamage}・頭{spec.HeadDamage}",
            _ => string.Empty,
        };

        public static string PhaseLabel(RoundPhase phase) => phase switch
        {
            RoundPhase.BuyPhase => "購入フェーズ",
            RoundPhase.Combat => "交戦中",
            RoundPhase.RoundEnd => "ラウンド終了",
            RoundPhase.MatchEnd => "試合終了",
            _ => string.Empty,
        };

        public static string RoundOutcomeLabel(RoundOutcome outcome) => outcome switch
        {
            RoundOutcome.PlayerWin => "ROUND WIN — 敵部隊を殲滅",
            RoundOutcome.PlayerEliminated => "ROUND LOST — 撃破された",
            RoundOutcome.TimeExpired => "ROUND LOST — 時間切れ",
            _ => string.Empty,
        };

        public static string RejectReason(ActionRejectReason reason) => reason switch
        {
            ActionRejectReason.InsufficientCredits => "クレジットが不足しています",
            ActionRejectReason.AlreadyOwned => "すでに装備しています",
            ActionRejectReason.NoPrimaryWeapon => "メイン武器を所持していません",
            ActionRejectReason.MagazineFull => "マガジンは満タンです",
            ActionRejectReason.NoReserveAmmo => "予備弾がありません",
            ActionRejectReason.EmptyMagazine => "弾切れです（R でリロード）",
            ActionRejectReason.AlreadyReloading => "リロード中です",
            ActionRejectReason.WrongPhase => "このフェーズでは実行できません",
            ActionRejectReason.PlayerDead => "撃破後は操作できません",
            ActionRejectReason.FocusLost => "ウィンドウにフォーカスがありません",
            _ => string.Empty,
        };

        public const string HowToPlayBody =
            "【ルール】\n" +
            "・小アリーナ内の CPU 3 体を全滅させるとラウンド勝利。2 ラウンド先取（BO3）で試合勝利。\n" +
            "・各ラウンド開始時の購入フェーズでクレジットを使い、SMG / ライフルを購入できます。\n" +
            "・射撃は「視線 Raycast」と「弾道（反動＋移動拡散）」に分かれています。立ち止まってタップ撃ちすると高精度です。\n" +
            "・腰高カバーは胴体下部を遮りますが、頭部は露出します。\n\n" +
            "【操作】\n" +
            "・WASD：移動　／　Left Shift：静粛歩行（足音消し・拡散軽減）\n" +
            "・マウス移動（または矢印キー）：視点回転\n" +
            "・左クリック（または Space）：射撃　／　R：リロード\n" +
            "・1 / 2：メイン・サブ切替（購入中は 1:ピストル 2:SMG 3:ライフル購入、Enter/Space で即出撃）\n" +
            "・Esc / P：一時停止";
    }
}
