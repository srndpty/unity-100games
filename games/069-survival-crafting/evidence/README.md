# 069 検証記録

2026-12-03（セッション 4 の検証と、コードレビュー対応の後の再検証）。動作承認済み。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint / check | 通過 |
| dev test | Core 61/61、App 27/27（.NET、明示実行の測定を除く） |
| Unity EditMode | 165/165（明示実行の測定 1 件を除く。Core・App・Editor・パッケージ int-geometry と tile-motion。Mono） |
| Unity PlayMode | 28/28（実シーン 12・証跡の公開 16） |
| Windows ビルド | 成功、StandaloneWindows64。ビルドの前の検証フック（`TomoshibiBuildCheck`）が設定アセットを試合と同じ規則と `Playability.Check`（素直な操縦役が 20 シードで生き延びる・焚火なしは闇に倒れる・何もしないと倒れる）で確かめて通過 |
| 壊した設定でビルドが止まる | 設定アセットの `DayTicks` を 0 にして `dev build 069` を流し、`BuildFailedException: 設定の検証に失敗しました`（`DayTicks は 300〜1000000（0）`）で止まることを確かめて戻した。範囲外・地図の変更・遊べない設定は Editor のテストでも確かめる |
| 撮影の再現 | レビュー対応の後のビルド（Build GUID `d737fa900b6540aea706e1d798f06419`）で 2 回撮影し、12 枚の SHA-256 が全て一致。1 回目 `20261203T102843Z-35ead0bc`、2 回目 `20261203T102853Z-806e4234`（1 回目の記録は次の公開で消える）。画像世代はセッション 4（Build GUID `c3915aff64324984baeb19cabbaf3de6`）と同じ |
| 証跡 | JPEG 品質 85、12 枚、1280×720。メニューと札は画面の点のクリック、試合の操作は操縦役（人と同じ意図だけを送る）。場面ごとに状態を確かめてから撮る。最新の撮影 ID は [current.json](current.json) に記録 |
| 性能 | 夜・火 3・たいまつで毎 Tick 闇を塗り直して、Core の 1 Tick p95 0.008 ms、1 フレームの描画 p95 3.7 ms（PlayMode・バッチ実行・開発機の CPU 時間。レビュー対応の後の測り直しは 0.012 ms・4.0 ms） |

撮影の台本は、1 試合目を素直な方針（昼に採集 → 斧 → 丸太・枝・木の実 → 夕方に焚火 → 夜は火のそばでくべて焼く）で 3 日生き延び、結果の画面の「もう一度」から 2 試合目を焚火を作らない方針で闇に倒れる。試合は撮影のシードで作り、実時間では進めず Tick で進めるので、毎回同じ画像になる。1 試合目の最終ハッシュ `0xDF7B2559` は App のテスト（シード 1 の素直な操縦役）と一致する。

## 画面

| タイトル | 遊び方 | はじめ |
|---|---|---|
| ![タイトル](captures/65f7a18b73adddb7/01_title.jpg) | ![遊び方](captures/65f7a18b73adddb7/02_howto.jpg) | ![はじめ](captures/65f7a18b73adddb7/03_start.jpg) |

| 材料不足の焚火の札をクリック | 昼の採集 | 斧で木を切る |
|---|---|---|
| ![拒否](captures/65f7a18b73adddb7/04_refusal.jpg) | ![採集](captures/65f7a18b73adddb7/05_gather.jpg) | ![斧](captures/65f7a18b73adddb7/06_axe.jpg) |

| 夕方に焚火 | 最初の夜（火のそば） | 一時停止 |
|---|---|---|
| ![夕](captures/65f7a18b73adddb7/07_dusk.jpg) | ![夜](captures/65f7a18b73adddb7/08_night.jpg) | ![一時停止](captures/65f7a18b73adddb7/09_pause.jpg) |

| 3 日を生き延びた | 焚火なしの夜（闇の被害） | 闇にのまれた |
|---|---|---|
| ![勝利](captures/65f7a18b73adddb7/10_won.jpg) | ![闇](captures/65f7a18b73adddb7/11_dark.jpg) | ![敗北](captures/65f7a18b73adddb7/12_lost.jpg) |
