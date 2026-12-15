# 092. ピクセル物理（SANDLAB）— 動作証跡

- **画像世代**：`69a779c75eaf7c0f`（JPEG 品質 85、全 8 枚、SHA-256 の重複なし、同じビルドの 3 回の撮影で全て一致、1200×720）
- **撮影記録**：[manifest.json](runs/20261215T205610Z-77f76797/manifest.json)
- **ビルド GUID**：`72193ef798e348249de042b2beebbbe0`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：同じビルド（GUID は上）で 3 回撮影し（撮影記録 `20261215T205524Z-84a44ee0`・`20261215T205529Z-cae505c2`・`20261215T205610Z-77f76797`）、全て同じ画像世代になった（世代の名前は 8 枚の内容から決まる）。前の 2 回の記録は公開で消えている。
- 解像度：`dev capture` は 1280×720 を指定するが、撮影した PC の画面が幅 1200 px（縦置き）だったため、ウィンドウが 1200×720 に縮められた。前の世代 `0737d2f74d5da10c`（1280×720）とは画素が違うが、記録の `worldHash`・`edited`・`burned` は同じで、世界の中身は変わっていない。
- シード 2026（manifest の `Seed` は撮影の共通値で、試合のシードは記録の `seed`）。台本（`SandCapture`）は操縦役（`Pilot`）で水をためる・木を燃やす・砂を積む・結果・保存再読込・一時停止を通し、失敗したら撮影自体を失敗にする。保存領域はメモリに差し替えるので実データは触らない。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 00 | タイトル（後ろは最初のシードの初期地形：水の器・木の小屋・砂山） | ![00-title](captures/69a779c75eaf7c0f/00-title.jpg) |
| 01 | あそびかた（反応表と目標は Core のデータから作る） | ![01-howto](captures/69a779c75eaf7c0f/01-howto.jpg) |
| 02 | 水を器に注いで 900 セルためた | ![02-pool-water](captures/69a779c75eaf7c0f/02-pool-water.jpg) |
| 03 | 小屋に火をつけ、初めの木と同じ数の木を燃やした | ![03-burn-wood](captures/69a779c75eaf7c0f/03-burn-wood.jpg) |
| 04 | 砂を注いで砂山を高さ 42 まで積んだ（流れ落ちる砂の柱は数えない） | ![04-pile-sand](captures/69a779c75eaf7c0f/04-pile-sand.jpg) |
| 05 | 目標をすべて達成した結果（自動保存済み） | ![05-result](captures/69a779c75eaf7c0f/05-result.jpg) |
| 06 | 続けて遊ぶ → 保存してタイトル → つづきから、で読み込み直した世界 | ![06-reloaded](captures/69a779c75eaf7c0f/06-reloaded.jpg) |
| 07 | 一時停止（保存メニュー） | ![07-pause](captures/69a779c75eaf7c0f/07-pause.jpg) |

## 更新時間の記録

測定は `[Explicit]` の `BenchmarkTests.UpdateTiming`（Core テスト、`dotnet test -c Release --filter FullyQualifiedName~UpdateTiming`）で行う。
全セル 36,864（256×144）を 1 Tick 更新する時間（火・水・砂を足して 60 Tick 進めた後の 300 Tick）。

Windows 実機（Intel Core i9-13900KF、.NET 9 Release、シード 2026、2026-12-16）：

- p50 0.291 ms / p95 0.319 ms / 最大 1.026 ms（レビュー対応で火・水の規則を直した後）

参考：実装時の Linux VM（.NET 9 Release、シード 2026、300 Tick）：p50 0.42 ms / p95 0.77 ms。

どの値も Core のセル更新（.NET の Release）だけの時間で、Unity でのテクスチャ転送・描画を含むフレーム時間ではない。
