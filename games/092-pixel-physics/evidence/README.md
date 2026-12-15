# 092. ピクセル物理（SANDLAB）— 動作証跡

- **画像世代**：`527f649e3d1c9482`（JPEG 品質 85、全 8 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261215T191139Z-1bf5aae4/manifest.json)
- **ビルド GUID**：`f7a523911d454da8b931bed15378f8f8`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：同じビルド（GUID は上）で 2 回撮影し（撮影記録 `20261215T191126Z-bee23d40` と `20261215T191139Z-1bf5aae4`）、どちらも同じ画像世代になった（世代の名前は 8 枚の内容から決まる）。1 回目の記録は公開で消えている。
- シード 2026（manifest の `Seed` は撮影の共通値で、試合のシードは記録の `seed`）。台本（`SandCapture`）は操縦役（`Pilot`）で水をためる・木を燃やす・砂を積む・結果・保存再読込・一時停止を通し、失敗したら撮影自体を失敗にする。保存領域はメモリに差し替えるので実データは触らない。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 00 | タイトル（後ろは最初のシードの初期地形：水の器・木の小屋・砂山） | ![00-title](captures/527f649e3d1c9482/00-title.jpg) |
| 01 | あそびかた（反応表と目標は Core のデータから作る） | ![01-howto](captures/527f649e3d1c9482/01-howto.jpg) |
| 02 | 水を器に注いで 900 セルためた | ![02-pool-water](captures/527f649e3d1c9482/02-pool-water.jpg) |
| 03 | 小屋に火をつけ、初めの木をすべて燃やした | ![03-burn-wood](captures/527f649e3d1c9482/03-burn-wood.jpg) |
| 04 | 砂を注いで砂山を高さ 42 まで積んだ（流れ落ちる砂の柱は数えない） | ![04-pile-sand](captures/527f649e3d1c9482/04-pile-sand.jpg) |
| 05 | 目標をすべて達成した結果（自動保存済み） | ![05-result](captures/527f649e3d1c9482/05-result.jpg) |
| 06 | 続けて遊ぶ → 保存してタイトル → つづきから、で読み込み直した世界 | ![06-reloaded](captures/527f649e3d1c9482/06-reloaded.jpg) |
| 07 | 一時停止（保存メニュー） | ![07-pause](captures/527f649e3d1c9482/07-pause.jpg) |

## 更新時間の記録

測定は `[Explicit]` の `BenchmarkTests.UpdateTiming`（Core テスト、`dotnet test -c Release --filter FullyQualifiedName~UpdateTiming`）で行う。
全セル 36,864（256×144）を 1 Tick 更新する時間（火・水・砂を足して 60 Tick 進めた後の 300 Tick）。

Windows 実機（Intel Core i9-13900KF、.NET 9 Release、シード 2026、2026-12-16）：

- p50 0.280 ms / p95 0.324 ms / 最大 0.882 ms

参考：実装時の Linux VM（.NET 9 Release、シード 2026、300 Tick）：p50 0.42 ms / p95 0.77 ms。

どの値も Core のセル更新（.NET の Release）だけの時間で、Unity でのテクスチャ転送・描画を含むフレーム時間ではない。
