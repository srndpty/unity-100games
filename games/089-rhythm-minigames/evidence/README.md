# 089. リズムミニゲーム集（ビート ポケット） — 動作証跡

- **画像世代**：`efde2dcef7c61350`（JPEG 品質 85、全 12 枚、SHA-256 の重複なし）
- **撮影記録**：[manifest.json](runs/20261214T175212Z-7733f956/manifest.json)
- 撮影中は DSP 時計を使わない。台本（`RhythmCaptureScenario`）が操縦役（`Pilot`、±25 ms のぶれ・シード 89）の時刻で Flow を進め、曲の決まった位置で撮る。各場面の条件（判定が出た・溜めている・休止の中・補正を反映した）を確かめてから撮り、成り立たなければ撮影を失敗にする。
- 再撮影の一致・PlayMode の確認はセッション 4 で行う。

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
