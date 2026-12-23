# 092. ピクセル物理（SANDLAB）— 動作証跡

- **画像世代**：`c633404376fc79ef`（JPEG 品質 85、全 8 枚、SHA-256 の重複なし、1280×720）
- **撮影記録**：[manifest.json](runs/20261223T194333Z-282fba55/manifest.json)
- **ビルド GUID**：`9d74d8a04d6c4e3bbc10bca198bceee6`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：同じビルド（GUID は上）で 2 回撮影し（撮影記録 `20261223T194135Z-be3e54a7`・`20261223T194333Z-282fba55`）、同じ画像世代になった。レビュー対応の前のビルド（GUID `0542f3e5f0594253b4d1e4c08cfc1c68`、記録 `20261223T184213Z-8902228d`）とも 8 枚全ての SHA-256 が同じ。前の回の記録は公開で消えている。
- 保存処理の移行（B-4.3b）の前との比較：移行前のコードを同じ PC でビルドし直すと世代 `0737d2f74d5da10c` になり、01 を除く 7 枚は 1 バイトも違わない。01（あそびかた）は本文の付近の画素値だけが違い、差は最大 4/255（目では分からない。原因は特定していない）。記録の `worldHash`・`edited`・`burned` も同じ。
- 前に公開していた世代 `69a779c75eaf7c0f` は、画面の幅が 1200 px の PC で撮ったため 1200×720 だった。
- シード 2026（manifest の `Seed` は撮影の共通値で、試合のシードは記録の `seed`）。台本（`SandCapture`）は操縦役（`Pilot`）で水をためる・木を燃やす・砂を積む・結果・保存再読込・一時停止を通し、失敗したら撮影自体を失敗にする。保存領域はメモリに差し替えるので実データは触らない。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 00 | タイトル（後ろは最初のシードの初期地形：水の器・木の小屋・砂山） | ![00-title](captures/c633404376fc79ef/00-title.jpg) |
| 01 | あそびかた（反応表と目標は Core のデータから作る） | ![01-howto](captures/c633404376fc79ef/01-howto.jpg) |
| 02 | 水を器に注いで 900 セルためた | ![02-pool-water](captures/c633404376fc79ef/02-pool-water.jpg) |
| 03 | 小屋に火をつけ、初めの木と同じ数の木を燃やした | ![03-burn-wood](captures/c633404376fc79ef/03-burn-wood.jpg) |
| 04 | 砂を注いで砂山を高さ 42 まで積んだ（流れ落ちる砂の柱は数えない） | ![04-pile-sand](captures/c633404376fc79ef/04-pile-sand.jpg) |
| 05 | 目標をすべて達成した結果（自動保存済み） | ![05-result](captures/c633404376fc79ef/05-result.jpg) |
| 06 | 続けて遊ぶ → 保存してタイトル → つづきから、で読み込み直した世界 | ![06-reloaded](captures/c633404376fc79ef/06-reloaded.jpg) |
| 07 | 一時停止（保存メニュー） | ![07-pause](captures/c633404376fc79ef/07-pause.jpg) |

## 更新時間の記録

測定は `[Explicit]` の `BenchmarkTests.UpdateTiming`（Core テスト、`dotnet test -c Release --filter FullyQualifiedName~UpdateTiming`）で行う。
全セル 36,864（256×144）を 1 Tick 更新する時間（火・水・砂を足して 60 Tick 進めた後の 300 Tick）。

Windows 実機（Intel Core i9-13900KF、.NET 9 Release、シード 2026、2026-12-16）：

- p50 0.291 ms / p95 0.319 ms / 最大 1.026 ms（レビュー対応で火・水の規則を直した後）

参考：実装時の Linux VM（.NET 9 Release、シード 2026、300 Tick）：p50 0.42 ms / p95 0.77 ms。

どの値も Core のセル更新（.NET の Release）だけの時間で、Unity でのテクスチャ転送・描画を含むフレーム時間ではない。

## 保存の時間の記録

測定は `[Explicit]` の `SimulationSaveTests.SaveTiming`（App テスト）で行う。符号化と復号だけの時間で、ファイルの読み書きと Unity（Mono）の時間は含まない。
同じ PC、.NET 9 Debug、2026-12-24、各 100 回：

| 盤面 | 文字数 | 符号化 p50 / p95 | 復号 p50 / p95 |
|---|---|---|---|
| 始めた世界 | 1,471 | 0.53 / 0.82 ms | 0.83 / 2.66 ms |
| 砂と石が 1 セルごと | 147,706 | 2.28 / 3.56 ms | 7.87 / 23.66 ms |
| 火と石が 1 セルごと | 363,334 | 4.02 / 16.47 ms | 13.86 / 28.98 ms |
| 全て火 | 431,515 | 4.69 / 18.13 ms | 8.79 / 22.73 ms |
