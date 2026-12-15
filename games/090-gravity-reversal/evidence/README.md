# 090. 重力反転アクション（TILTROOM） — 動作証跡

- **画像世代**：`e57d9ef220b964a0`（JPEG 品質 85、全 12 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261215T113106Z-3670070d/manifest.json)
- **ビルド GUID**：`91a7b05aaf7f4d719f5a60feb0d97fc2`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：撮影記録 `20261215T113039Z-915da75f` と `20261215T113106Z-3670070d` は同じビルド GUID で、12 枚の SHA-256 と記録した値（5 部屋の最終ハッシュ・Tick の合計）が撮影時刻を除いて全て一致した（1 回目の記録は次の公開で消える）。
- 乱数は使わない。台本（`GravityCaptureScenario`）が解答の入力の列を操縦役（`Pilot`）で Flow に送り、Tick で進めて撮る。各場面の条件（カメラが回っている途中・天井や壁に立った・断られた・倒れた）を確かめてから撮り、成り立たなければ撮影を失敗にする。
- 撮影の最後に 5 部屋を解答で解き、最終の状態のハッシュを記録した（manifest の `hash1`〜`hash5`）。.NET と Mono のテストで固定した値と一致する。

| 部屋 | 最終ハッシュ |
|---|---|
| 1 | 1995724858 = 0x76F4583A |
| 2 | 792445280 = 0x2F3BC160 |
| 3 | 4208747251 = 0xFADC62F3 |
| 4 | 702125225 = 0x29D994A9 |
| 5 | 1278306890 = 0x4C316A4A |

5 部屋の Tick の合計は 968（レビュー対応で回転の途中に自機を止めたので、切り替え 10 回 × 15 Tick 延びた）。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 01 | タイトル（後ろは 1 部屋目の始め） | ![01-title](captures/e57d9ef220b964a0/01-title.jpg) |
| 02 | 遊び方 | ![02-howto](captures/e57d9ef220b964a0/02-howto.jpg) |
| 03 | 部屋の一覧（後ろは 3 部屋目の始め） | ![03-select](captures/e57d9ef220b964a0/03-select.jpg) |
| 04 | 1 部屋目の始め（床はトゲ） | ![04-room1-start](captures/e57d9ef220b964a0/04-room1-start.jpg) |
| 05 | 重力を上へ切り替えた直後（カメラが回っている途中。回り終えるまで自機は始めの位置で止まる） | ![05-turning](captures/e57d9ef220b964a0/05-turning.jpg) |
| 06 | 天井に立った（重力がいつも画面の下になる） | ![06-ceiling](captures/e57d9ef220b964a0/06-ceiling.jpg) |
| 07 | 1 部屋目のクリア（時間・切り替えた回数・倒れた回数） | ![07-result](captures/e57d9ef220b964a0/07-result.jpg) |
| 08 | 2 部屋目で右の壁を床にして立つ（画面の右に見えるのは元の天井のトゲ） | ![08-wall](captures/e57d9ef220b964a0/08-wall.jpg) |
| 09 | 3 部屋目で天井から跳んでトゲを越える（逆さのジャンプ） | ![09-inverted-jump](captures/e57d9ef220b964a0/09-inverted-jump.jpg) |
| 10 | 4 部屋目の灰色の床の上では重力を切り替えられない（理由を表示） | ![10-locked](captures/e57d9ef220b964a0/10-locked.jpg) |
| 11 | 1 部屋目でトゲに触れて倒れた（少しして部屋の始めに戻る） | ![11-fallen](captures/e57d9ef220b964a0/11-fallen.jpg) |
| 12 | 一時停止 | ![12-paused](captures/e57d9ef220b964a0/12-paused.jpg) |
