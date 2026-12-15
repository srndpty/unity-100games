# 091. ボクセル世界（CHUNKFIELD）— 動作証跡

- **画像世代**：`9ec0743c2e1c290f`（JPEG 品質 85、全 8 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261215T154723Z-61662ac7/manifest.json)
- **ビルド GUID**：`565b33aec7504d5b8999f2bb2524fbf1`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：同じビルド（GUID は上）で 2 回撮影し（撮影記録 `20261215T154656Z-ef7fa8c3` と `20261215T154723Z-61662ac7`）、どちらも同じ画像世代になった（世代の名前は 8 枚の内容から決まる）。1 回目の記録は次の公開で消える。
- シード 2026。台本（`VoxelCapture`）は操縦役（`Pilot`）で掘る・境界に置く・20 個置く・保存再読込を通し、失敗したら撮影自体を失敗にする。保存領域はメモリに差し替えるので実データは触らない。
- 撮影の終わりの記録：掘った 3・置いた 20・世界のハッシュ `a0b032e3`（App テスト `PilotEndsWithFixedHashes` の固定値と同じ）・可視面 16,246。
- 操縦役は置けると予告された Tick にだけ置き（`VoxelRun.PlaceRefusal`）、断られた操作が 1 つでもあれば失敗にする。並べる 20 個は地面と見分けられるよう原木にする。

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 00 | タイトル（後ろは最初のシードの世界。エディタの Scene ビューと同じ） | ![00-title](captures/9ec0743c2e1c290f/00-title.jpg) |
| 01 | あそびかた | ![01-howto](captures/9ec0743c2e1c290f/01-howto.jpg) |
| 02 | スポーン地点 | ![02-spawn](captures/9ec0743c2e1c290f/02-spawn.jpg) |
| 03 | 真下を掘った穴 | ![03-mine-down](captures/9ec0743c2e1c290f/03-mine-down.jpg) |
| 04 | チャンク境界の列に置いて穴から出た | ![04-boundary-place](captures/9ec0743c2e1c290f/04-boundary-place.jpg) |
| 05 | 後ろへ歩きながら原木を 20 個置いた（列の横の斜め上から） | ![05-place-line](captures/9ec0743c2e1c290f/05-place-line.jpg) |
| 06 | 保存して読み込み直した世界 | ![06-reloaded](captures/9ec0743c2e1c290f/06-reloaded.jpg) |
| 07 | 一時停止（保存メニュー） | ![07-pause](captures/9ec0743c2e1c290f/07-pause.jpg) |

## メッシュ生成時間の記録

測定は `[Explicit]` の `BenchmarkTests.MeshGenerationTime`（Core テスト、`dotnet test -c Release --filter Name=MeshGenerationTime`）で行う。

Windows 実機（Intel Core i9-13900KF、.NET 9 Release、シード 2026、2026-12-16）：

- 全 32 チャンク生成（20 回）：p50 5.24 ms、p95 7.08 ms
- 1 チャンク再生成（編集時、100 回）：p50 0.229 ms、p95 0.289 ms

参考：実装時の Linux VM（CPU 制限あり、.NET 9 Release、シード 2026）での値。

- 世界：64×32×64、可視面 16,226（頂点 64,904、三角形 32,452）
- ブロック数：草 3,054 / 土 9,162 / 石 35,130 / 原木 146 / 葉 1,630 / 砂 4,168
- 全 32 チャンク生成（20 回）：p50 6.0 ms、p95 20.0 ms（初回含む最大値）
- 1 チャンク再生成（編集時、100 回）：p50 0.21 ms、p95 0.33 ms

編集で汚れるのは最大 4 チャンクなので、1 回の掘る・置くでの再生成は
この環境でも 1 ms 程度に収まる。
