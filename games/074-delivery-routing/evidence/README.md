# 074 検証記録

2026-12-07（セッション 3：Playable。自動検証と撮影まで。PlayMode の追加・壊した設定でビルドが止まること・撮影の再現・性能はセッション 4 で確かめる）。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint / check | 通過 |
| dev test | Core 43/43、App 17/17（.NET。ほかに測定 `RoutingProbe` 2 件は `[Explicit]`） |
| Unity EditMode | 130 通過・2 スキップ（Core・App・パッケージ int-geometry・tile-motion。スキップは `[Explicit]` の測定。Mono） |
| Unity PlayMode | 24/24（実シーン 8・証跡の公開 16） |
| Windows ビルド | 成功、StandaloneWindows64。ビルド前の検証フック（`HakobiBuildCheck`）が設定アセットの値で設定の検証と `Playability`（検証のシード 7001〜7012 で盤が配送可能、操縦役が最適化後の案をクリックの意図で組んで出発し星 2 以上、送った意図を全て照合）を回して通過 |
| 証跡 | JPEG 品質 85、9 枚、1280×720。撮影のシード 1。撮影中は実時間で進めず、台本が Tick を進める。積みすぎの案は台本が HUD の札をクリックして作り、出発する案は操縦役が初期ルート（最安挿入）と同じ案を組む。最新の撮影 ID は [current.json](current.json) |

撮影のシード 1 では初期ルートがそのまま最適値（624 km）なので、結果の比較の 4 つの案が同じ総距離になる。最適化の改善が見える盤の撮影はセッション 4 で検討する。

## 画面

| タイトル | 遊び方 | 計画（空） |
|---|---|---|
| ![タイトル](captures/f9b312eaf1b08988/01_title.jpg) | ![遊び方](captures/f9b312eaf1b08988/02_howto.jpg) | ![計画](captures/f9b312eaf1b08988/03_planning.jpg) |

| 積みすぎ（12/10） | 一時停止 | 出発できる案 |
|---|---|---|
| ![積みすぎ](captures/f9b312eaf1b08988/04_overload.jpg) | ![一時停止](captures/f9b312eaf1b08988/05_pause.jpg) | ![出発できる案](captures/f9b312eaf1b08988/06_ready.jpg) |

| 再生中 | 結果（あなたの案） | 結果（最適値の地図） |
|---|---|---|
| ![再生中](captures/f9b312eaf1b08988/07_playback.jpg) | ![結果](captures/f9b312eaf1b08988/08_result.jpg) | ![最適値](captures/f9b312eaf1b08988/09_result_exact.jpg) |
