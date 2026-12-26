# 082. スノーボード — 動作証跡

- **画像世代**：`2cc70d84f1aaf813`（JPEG 品質 85、全 9 枚、同一ビルド 2 回撮影で SHA-256 完全一致）
- **撮影記録**：[manifest.json](runs/20261226T061709Z-fa26181d/manifest.json)
- **ビルド GUID**：`83d70b199fdf4f27a23d47b0a46d2258`（Unity `6000.6.9f1` / `StandaloneWindows64`）

## スクリーンショット一覧

| # | 場面 | 画像 |
|---|---|---|
| 01 | タイトル画面 | ![01-title](captures/2cc70d84f1aaf813/01-title.jpg) |
| 02 | 緩斜面滑走 | ![02-sliding](captures/2cc70d84f1aaf813/02-sliding.jpg) |
| 03 | カービング旋回中 | ![03-carving](captures/2cc70d84f1aaf813/03-carving.jpg) |
| 04 | キッカー離陸・ジャンプ | ![04-kicker-launch](captures/2cc70d84f1aaf813/04-kicker-launch.jpg) |
| 05 | Indy Grab 成立（保留得点表示） | ![05-trick-indy-grab](captures/2cc70d84f1aaf813/05-trick-indy-grab.jpg) |
| 06 | クリーン着地（得点確定） | ![06-clean-landing](captures/2cc70d84f1aaf813/06-clean-landing.jpg) |
| 07 | Backflip 回転中 | ![07-trick-backflip](captures/2cc70d84f1aaf813/07-trick-backflip.jpg) |
| 08 | 着地失敗・転倒（保留得点消滅） | ![08-bad-landing-wipeout](captures/2cc70d84f1aaf813/08-bad-landing-wipeout.jpg) |
| 09 | ゴール完走・結果画面 | ![09-result-clear](captures/2cc70d84f1aaf813/09-result-clear.jpg) |

## B-5.3b の入力検証（2026-12-26）

- .NET の Core・App、Unity の EditMode・PlayMode の順で、合格は 20・13、148・48 件。Unity は共通テストを含む。操作の再現手順と変異は [検証表](../../../plan/refactoring/phase-b5/test-matrix.md) に記載した。
- Windows ビルド `83d70b199fdf4f27a23d47b0a46d2258` で `20261226T061703Z-96e0044e` と [`20261226T061709Z-fa26181d`](runs/20261226T061709Z-fa26181d/manifest.json) を撮影。9 枚の SHA-256 が一致した。画像世代は `2cc70d84f1aaf813`。
- 旧画像は 1200×720、今回の標準撮影は 1280×720。修正後の同じビルドを 1200×720 でも撮影し、旧世代の 9 枚すべてと SHA-256 が一致した。
