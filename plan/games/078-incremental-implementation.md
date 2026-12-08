# 078 放置インクリメンタル 実装計画

## Context

- 仕様書：[078-incremental.md](078-incremental.md)。中心課題は **数値スケールに合わせ Decimal/BigNum 方針を固定**、重点は **経過時間を保存**。
  - In scope：施設 5 種、強化 10 種、時間あたり生産と購入、オフライン進行、タイトル → 遊び方 → プレイ → 結果 → 再プレイ。
  - Out of scope：オンライン同期、数千桁の無限数、大量アセット制作・実績・課金・外部ランキング。
  - 題材固有テスト：**購入前の残高検証**／**負の経過時間を拒否**／**再起動で同じ期間を二度加算しない**。
  - 完了判定：**一定目標生産量に到達**／**オフライン分を適切に計上**。
- 決定事項（2026-12-09）：
  - **数値方針**：C# の `decimal`（整数管理、上限 $10^{21}$ で飽和）＋ 1/60 秒刻みの生産端数を分母 `60` の整数 `decimal` 剰余（`0..59`）で保持。`double` / `Math.Pow` は Core で使用禁止。
  - **経過時間・オフライン進行**：`IClock`（UTC Unix 秒）を注入し、`last_saved_utc` を `save-text` で保存。負の経過時間は拒否して `last_saved_utc` を巻き戻さない。オフライン精算直後に即時保存し（保存失敗時は確定しない）、再起動時の二重加算を防ぐ。
  - **テーマ・構成**：2D 工房テーマ（仮題「ぜんまい工房」、通貨「歯車」）、施設 5 種・強化 10 種。既定の目標累計生産量は `1,000,000` 規模（設定アセットで調整可能）。

## 設計（層）

| 層 | 内容 |
|---|---|
| Core | `IncrementalConfig`（施設 5 種・強化 10 種・目標・上限・検証・指紋）、`DecimalMath`（整数検証・飽和加算・有理累乗コスト・1 対 1 文字列変換・短縮表示）、`IncrementalGame`（クリック・Tick・購入・オフライン精算・`StateHash`・`Clone`）、`IncrementalSaveCodec`（`SaveLines`） |
| App | `IClock` / `FakeClock`、`IncrementalFlow`（画面遷移・固定刻み・オートセーブ・オフライン精算＋即時保存・失敗時ロールバック）、`Intent`、`Autopilot`、`Playability` |
| Unity | `IncrementalSettingsAsset`（ScriptableObject＋ビルド前検証）、2D ステージ（`WorkshopStage` Prefab＋スプライト生成）、`PanelRenderer` HUD、入力・音・`FileSaveStore`、`IncrementalCaptureScenario` |

## セッション分割

| セッション | 内容 |
|---|---|
| 0 | `feature/game078`、`dev new 078`、`save-text`・`tile-motion` 参照、最小コミット、計画保存、`progress.csv` を「着手」 |
| 1 | `Game.Core` と EditMode テスト（題材固有 3 件・数値境界・セーブ・固定ハッシュ） |
| 2 | `Game.App` と EditMode テスト（`IncrementalFlow`・再起動二重加算防止・保存失敗注入・`Autopilot`・`Playability`） |
| 3 | `Game.Unity`（2D ステージ・HUD・入力・音・設定アセット・シーン生成・撮影台本） |
| 4 | PlayMode テスト・Editor テスト・Windows ビルド・`dev capture 078`（2 回一致）・README 整備 →「検証待ち」 |
