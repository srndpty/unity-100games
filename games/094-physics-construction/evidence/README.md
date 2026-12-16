# 094. 物理工作（CONTRAPTION）— 動作証跡

- **画像世代**：`25228abab6b22af8`（JPEG 品質 85、全 9 枚、SHA-256 の重複なし、1280×720）
- **撮影記録**：[manifest.json](runs/20261216T192212Z-1edf3f82/manifest.json)
- **ビルド GUID**：`1745631ab74d48fd9fe520e1d21eac0d`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 地面に 1m ごとの濃淡と 5m ごとの杭、実行中の HUD に「ゴールまで残り」を足した（試遊で、カメラがコアを追うので平地では進んでいるか分からないと指摘）。画面下の部品の札をクリックしても選べるようにし、編集画面の案内文を変えた。
- レビュー対応（溝の壁の衝突、バネを 1 Tick に 1 回、達成の演出の間は物理を止める など）の後に撮り直した。
- 再レビュー対応（保存の失敗の立て直し、実行時間の上限、斜めの拘束のバネ）で、結果の画面の「課題達成！」が消えた（保存できていれば知らせを残さない）。画像の変化は 08 だけ。
- PR のレビュー（メニューのクリックをフォーカス復帰の受付に通す、音声構成の変更で音を作り直す）の後に撮り直し、画像世代は変わらなかった（撮影 `20261216T192212Z-1edf3f82`）。
- 再撮影の一致：撮影 `20261216T185401Z-bdd7b3be` の後、ビルドの出力（`Builds/`）を消してビルドし直し、撮影 `20261216T185441Z-aff247be` を撮った。2 回とも画像世代 `25228abab6b22af8`（9 枚の SHA-256 が全て一致）。ビルド GUID は 2 回とも同じだった（同じ中身からは同じ GUID になる）。
- 撮影台本（`ContraptionCapture`）は保存領域をメモリに差し替え、操縦役で 3 課題を通す。操縦役は課題ごとに見本（`SampleDesigns`）を編集の入力（数字キーとセルのクリック）で組み、→ を押し続けて実行する。
- 通しの記録：実行の合計 1,240 Tick（約 21 秒。達成の後の演出の待ちは数えない）。3 課題とも 1 回目の実行で達成。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 00 | タイトル | ![00-title](captures/25228abab6b22af8/00-title.jpg) |
| 01 | あそびかた（部品 8 種とコスト、操作） | ![01-howto](captures/25228abab6b22af8/01-howto.jpg) |
| 02 | 課題 1（平地）：車輪 2 組の車を組んだ編集画面。白い線が接続グラフの辺 | ![02-challenge1-edit](captures/25228abab6b22af8/02-challenge1-edit.jpg) |
| 03 | 課題 1 の実行中（180 Tick） | ![03-challenge1-run](captures/25228abab6b22af8/03-challenge1-run.jpg) |
| 04 | 課題 2（坂）：少し長い車を組んだ編集画面 | ![04-challenge2-edit](captures/25228abab6b22af8/04-challenge2-edit.jpg) |
| 05 | 課題 2 の実行中（300 Tick、坂を登る途中） | ![05-challenge2-run](captures/25228abab6b22af8/05-challenge2-run.jpg) |
| 06 | 課題 3（溝）：車輪 3 組の長い車体を組んだ編集画面 | ![06-challenge3-edit](captures/25228abab6b22af8/06-challenge3-edit.jpg) |
| 07 | 課題 3 の実行中（260 Tick、前の車輪が溝の上で、残りの 2 組が支える） | ![07-challenge3-run](captures/25228abab6b22af8/07-challenge3-run.jpg) |
| 08 | 3 課題を達成した結果 | ![08-result](captures/25228abab6b22af8/08-result.jpg) |

## テスト結果（2026-12-17）

| 種類 | 結果 |
|---|---|
| Core（dotnet） | 24/24 |
| App（dotnet） | 22/22 |
| EditMode（Unity、パッケージのテストを含む） | 77/77 |
| PlayMode（Unity） | 24/24 |
