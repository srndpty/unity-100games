# 078. 放置インクリメンタル（ぜんまい工房）

仕様書：[plan/games/078-incremental.md](../../plan/games/078-incremental.md)

## 環境

- Unity：6000.6.9f1
- 対象プラットフォーム：Windows (StandaloneWindows64)
- 入力方式：マウス ＋ キーボード（Input System）

## 起動手順

```
dev gui 078      # エディタで開く
dev build 078    # Windows ビルド
dev run 078      # ビルドを起動
dev capture 078  # 証跡を evidence/ に撮る（画像は captures/<画像世代>/、撮影記録は runs/）
```

## 操作

| 入力 | 動作 |
|---|---|
| 左クリック（中央の大歯車 / 生産ボタン）または `Space` | 手動生産（タイトルでは開始/続きから。結果画面では誤スキップ防止のため無効） |
| `Enter` | 手動生産（タイトルでは開始/続きから、結果画面では到達から 0.8 秒後に再プレイ） |
| `1`〜`5` または施設ボタンクリック | 施設 5 種の購入 |
| `Q`・`W`・`E`・`R`・`T`・`A`・`S`・`D`・`F`・`G` または強化ボタンクリック | 強化 10 種の購入（1 回限り） |
| `K` またはセーブボタン | 手動セーブ |
| `Esc` | 一時停止 / 再開 / 遊び方を閉じる |

## 採用ルール（固定仕様）

### 1. 数値方針（Decimal 固定・整数＋有理剰余）

- 採用型は C# の `decimal` とし、Core では `float` / `double` / `Math.Pow` を一切使用しない。
- 残高・累計生産量・価格はすべて **整数 `decimal`** とし、上限 `MaxAmount = 10^21`（10 垓）で飽和加算・飽和乗算する。
- 固定刻みは `60` Tick/秒。1 Tick の自動生産端数は **分母 `60` の整数 `decimal` 剰余（`0..59`）** で保持する。オフライン進行中に目標生産量へ到達した場合も同じ Tick 位置で生産を停止するため、オンライン放置とオフライン放置の生産量・残高・剰余が誤差ゼロで完全一致する。
- 施設価格は漸化式 `Ceiling(cost * GrowthNum / GrowthDen)`（既定 `115 / 100`）で決定論的に算出する。
- 短縮表示（`K` / `M` / `B` / `T` / `Qa` / `Qi` / `Sx`）は小数第 2 位で切り捨て表示する。実際の購入可否は短縮文字列ではなく厳密な整数 `decimal` 残高で判定し、HUD の色とボタン状態で明示する。

### 2. 施設 5 種・強化 10 種・目標

- **施設 5 種**：手回しクランク（1/s）、ぜんまいばね（8/s）、歯車プレス（55/s）、蒸気ボイラー（420/s）、永久機関コア（3,500/s）。
- **強化 10 種**：手動倍率 2 種（×2、×3）、施設別倍率 5 種（各施設 ×2、対象施設 1 以上所持で解放）、全体倍率 3 種（+25%、+50%、×2）。
- **勝利条件**：累計生産量 `TotalProduced >= GoalAmount`（既定 `1,000,000`）に到達すると結果画面へ遷移。達成後はクリック・購入・オフライン加算をすべて拒否する。

### 3. 経過時間保存とオフライン進行

- セーブは `com.games100.save-text`（`SaveLines` ＋ `FileSaveStore`）による 1 枠テキスト保存。`last_saved_utc`（UTC Unix 秒）を含む全状態を 1 対 1 の整数文字列で保存し、チェックサム・ルール指紋・不変条件（`balance <= total_produced` および未飽和時の購入費用保存則 `total_produced == balance + 施設購入費 + 強化購入費`）を検証する。
- 通常セーブ・オフライン精算とも候補状態にタイムスタンプを刻んで永続化し、書き込み成功後にのみメモリ上の保存時刻を確定する。オートセーブ失敗時は 10 秒周期を維持して毎 Tick リトライを防ぎ、結果画面での保存失敗時は画面上から再保存できる。
- `delta = nowUtcSeconds - lastSavedUtcSeconds` に対し：
  - `delta < 0`（負の経過時間）：**拒否**。生産量・残高・`last_saved_utc` を一切変更せず警告バナーを表示（時計を巻き戻してから戻す二重取りを防止）。
  - `delta > MaxOfflineSeconds`（既定 24 時間 = 86,400 秒）：上限でクランプして計上。
  - **二重加算防止**：オフライン進行を精算した直後に `last_saved_utc = nowUtcSeconds` へ更新して即座にセーブを永続化する。書き込みに失敗した場合は精算を確定させずタイトルに留まる。

## 設計上の選択

- **Game.Core**（`noEngineReferences`）：`DecimalMath`・`IncrementalConfig`・`IncrementalGame`・`IncrementalSaveCodec`。Unity API に依存せず、`StateHash` による状態ハッシュが .NET と Mono で完全一致する。
- **Game.App**（`noEngineReferences`）：`IClock` / `FakeClock`・`Intent`・`Texts`・`IncrementalFlow`・`Autopilot`・`Playability`。実時間の固定刻み変換・オートセーブ・オフライン精算時の即時保存とロールバックを担当。
- **Game.Unity**：`IncrementalSettings`（ScriptableObject、`decimal` は整数文字列で保持し検証）・`WorkshopStage`（2D スプライト Prefab）・`WorkshopHud`（`PanelRenderer`）・`WorkshopAudio`（`AudioPolicy.ShouldMute` 対応）・`WorkshopGame`・`WorkshopCaptureScenario`。ビルド前検証 `WorkshopBuildCheck` で設定と `Playability.Verify` を検査。

## テスト

| 種類 | 場所 | 実行方法 | 件数 |
|---|---|---|---|
| Core EditMode (.NET / Mono) | `Assets/Tests/Core/` | `dev test 078` / `dev test 078 -Unity` | 17 |
| App EditMode (.NET / Mono) | `Assets/Tests/App/` | `dev test 078` / `dev test 078 -Unity` | 11 |
| Editor EditMode (Mono) | `Assets/Tests/Editor/` | `dev test 078 -Unity` | 3 |
| 共通パッケージ (SaveText / TileMotion) | `packages/` | `dev test 078 -Unity` | 31 |
| Unity PlayMode (実シーン + EvidencePublisher) | `Assets/Tests/Unity/` | `dev test 078 -Unity -Mode PlayMode` | 21 |

## 未実装範囲

- オンライン同期・サーバ時刻検証
- 数千桁の無限精度 BigNum
- 転生（プレステージ）、実績、課金、外部ランキング、アセット量産

証跡画像はJPEG（`.jpg`）、品質85を標準とし、保存したJPEGのSHA-256をマニフェストに記録する。
