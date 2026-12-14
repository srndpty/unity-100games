# 089. リズムミニゲーム集（ビート ポケット） — 動作証跡

- **画像世代**：`efde2dcef7c61350`（JPEG 品質 85、全 12 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261214T203206Z-ef4e1841/manifest.json)
- 撮影中は DSP 時計を使わない。台本（`RhythmCaptureScenario`）が操縦役（`Pilot`、±25 ms のぶれ・シード 89）の時刻で Flow を進め、曲の決まった位置で撮る。各場面の条件（判定が出た・溜めている・休止の中・補正を反映した）を確かめてから撮り、成り立たなければ撮影を失敗にする。
- **ビルド GUID**：`1a122fbfdcad4ca98b3b1db4fc8f804c`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：撮影記録 `20261214T203153Z-c0ca0de7` と `20261214T203206Z-ef4e1841` は同じビルド GUID で、12 枚の SHA-256 と記録した値が全て一致した（違いは撮影日時だけ。1 回目の記録は次の公開で消える）。

## 同期誤差（manifest の記録）

| 記録 | 値 | 意味 |
|---|---|---|
| `mimicTapOffset` | 48 件 平均 −3.9 ms 中央値 −3.5 ms 標準偏差 15.2 ms | ±25 ms のぶれで押したまねっこの打鍵のずれ（結果の画面と同じ集計） |
| `mimicDispatchLag` | 最大 22.0 ms・p95 10.0 ms（171 件） | 拍のイベントを配った位置 − イベントの位置（撮影は 1/60 秒ごとに進める） |
| `lateTapOffset` | 40 件 中央値 +60.0 ms・おそい 40 | 60 ms 遅れて押した人。反映すると補正が +60 ms になる（`calibratedOffsetMs`） |

実機の音のずれ（出力の遅れ・キーボードの遅れ）は撮影では測れない。試遊で結果の画面の値と補正の感触を確かめる。

| 画像 | 内容 |
|---|---|
| ![01-title](captures/efde2dcef7c61350/01-title.jpg) | タイトル |
| ![02-select](captures/efde2dcef7c61350/02-select.jpg) | ゲームの一覧（後ろは選んでいるゲームの絵） |
| ![03-intro](captures/efde2dcef7c61350/03-intro.jpg) | 操作の説明（まねっこ） |
| ![04-mimic](captures/efde2dcef7c61350/04-mimic.jpg) | まねっこ：2 回目の手本の後、自分の鳥が真似て跳ねた直後（頭の上の点は先生の合図と自分の判定） |
| ![05-result](captures/efde2dcef7c61350/05-result.jpg) | まねっこの結果（打鍵のずれ・拍の配信の遅れ・補正の提案） |
| ![06-hold](captures/efde2dcef7c61350/06-hold.jpg) | ためて はなす：押して溜めている途中（縮んだカエルとゲージ） |
| ![07-side](captures/efde2dcef7c61350/07-side.jpg) | みぎ ひだり：球が左右の手元へ落ちてくる途中 |
| ![08-pose](captures/efde2dcef7c61350/08-pose.jpg) | ポーズ：自分のロボットが向きを返した直後 |
| ![09-offbeat-rest](captures/efde2dcef7c61350/09-offbeat-rest.jpg) | うらはく：休止の小節（拍のランプが消え、画面が暗くなる） |
| ![10-paused](captures/efde2dcef7c61350/10-paused.jpg) | 一時停止 |
| ![11-calibrate](captures/efde2dcef7c61350/11-calibrate.jpg) | 60 ms 遅れて押した結果（ずれを補正に反映を選んでいる） |
| ![12-calibrated](captures/efde2dcef7c61350/12-calibrated.jpg) | 補正を +60 ms に反映した後 |
