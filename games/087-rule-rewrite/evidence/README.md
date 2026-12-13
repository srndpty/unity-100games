# 087. ルール書換パズル（RULEWRIGHT） — 動作証跡

- **画像世代**：`205a8b17b4920690`（JPEG 品質 85、全 10 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261213T154522Z-e96685d4/manifest.json)
- **ビルド GUID**：`3e4421e107d142aeb9c2c65cced71a99`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：撮影記録 `20261213T154513Z-5a4a7b38` と `20261213T154522Z-e96685d4` は同じビルド GUID で、10 枚の SHA-256 と記録した値（`level1Hash` 46585981 など）が全て一致した（1 回目の記録は次の公開で消える）。
- 乱数は使わない。台本（`RuleCaptureScenario`）が解答手順と決めた手を Flow に送り、Tick で進めて撮る。各場面の条件（規則が成り立った・崩れた・変身した・行き詰まった）を確かめてから撮り、成り立たなければ撮影を失敗にする。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 01 | タイトル（後ろは 1 問目の始めの盤） | ![01-title](captures/205a8b17b4920690/01-title.jpg) |
| 02 | 遊び方 | ![02-howto](captures/205a8b17b4920690/02-howto.jpg) |
| 03 | 問題の一覧（選んだ問題の始めの盤を左に描く） | ![03-select](captures/205a8b17b4920690/03-select.jpg) |
| 04 | 1 問目の始め（STAR IS GOAL が欠けていて、文字が暗い） | ![04-level1-start](captures/205a8b17b4920690/04-level1-start.jpg) |
| 05 | GOAL を押して STAR IS GOAL ができた（文字が明るくなり、一覧に出る） | ![05-rule-made](captures/205a8b17b4920690/05-rule-made.jpg) |
| 06 | 1 問目のクリア | ![06-result](captures/205a8b17b4920690/06-result.jpg) |
| 07 | 2 問目で WALL IS SOLID を崩した（文字が暗くなり、一覧から消える） | ![07-rule-broken](captures/205a8b17b4920690/07-rule-broken.jpg) |
| 08 | 8 問目で WALL IS STAR を作り、壁が星に変わった | ![08-transform](captures/205a8b17b4920690/08-transform.jpg) |
| 09 | 4 問目で BOT が熱い床で溶けて行き詰まった | ![09-stuck](captures/205a8b17b4920690/09-stuck.jpg) |
| 10 | 戻した後の一時停止 | ![10-paused](captures/205a8b17b4920690/10-paused.jpg) |
