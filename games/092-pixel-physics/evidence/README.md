# 092. ピクセル物理（SANDLAB）— 動作証跡

- 撮影は未実施。Unity 検証（Windows 側）で `dev capture 092` を流し、
  画像世代・撮影記録・ビルド GUID をここに記録する。
- 台本（`SandCapture`）は操縦役（`Pilot`）で水をためる・木を燃やす・砂を積む・結果・
  保存再読込・一時停止を通し、失敗したら撮影自体を失敗にする。
  保存領域はメモリに差し替えるので実データは触らない。
- シード 2026。

## 更新時間の記録（参考値）

測定は `[Explicit]` の `BenchmarkTests.UpdateTiming`（Core テスト）で行う。
全セル 36,864（256×144）を 1 Tick 更新する時間。

Linux VM（.NET 9 Release、シード 2026、300 Tick、2026-12-16、Muse 環境の参考値）：

- p50 0.42 ms / p95 0.77 ms（最大は初回の JIT を含むため除く）

Windows 実機の値は Unity 検証時に測り直して置き換える。
