# 076 検証記録

2026-12-08（セッション 3 の Playable。最初の試遊の前の撮影。再撮影の一致・壊した設定でビルドが止まることなどはセッション 4 で確かめる）。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint / check | 通過 |
| dev test | Core 50/50、App 24/24（.NET。ほかに測定 `PartyProbe` は `[Explicit]`） |
| Unity EditMode | 148 通過・1 スキップ（Core・App・Editor 4・パッケージ int-geometry・tile-motion。スキップは `[Explicit]` の測定。Mono） |
| Unity PlayMode | 20/20（実シーン 4・証跡の公開 16） |
| Windows ビルド | 成功、StandaloneWindows64。ビルド前の検証フック（`KorokoroBuildCheck`）が設定アセットの値で、設定の検証・`Playability`（検証のシード 7601〜7608 を操縦役が Flow を通したキーで結果まで遊び、送ったキーを全て照合、全ての種類のマスに誰かが止まる）・Stage Prefab と盤の一致を確かめて通過 |
| 撮影 | Build GUID `04fbc4941fe54713a56befe70c6c8631`、撮影 ID `20261208T114512Z-846d772b`。12 枚の中に同じ SHA-256 はない |

## 撮影

- 試合のシード 7601（撮影中は実時間で進めず、台本が Tick を進める）。タイトル・遊び方・手番の順は台本がキーの意図を送り、人の席は操縦役が期待値で種類を選んで振る（最初の番だけ台本が → で小さいサイコロを選んで見せる）。CPU は Flow の CPU。
- 場面は「条件が成り立った最初の Tick」で撮る。1 Tick に当てる出来事は 1 つ。
- JPEG 品質 85、12 枚、1280×720。最新の撮影 ID は [current.json](current.json)。

## 画面

| タイトル | 遊び方 | 手番の順の発表 |
|---|---|---|
| ![タイトル](captures/949e7b1bcb065f9f/01_title.jpg) | ![遊び方](captures/949e7b1bcb065f9f/02_howto.jpg) | ![手番の順](captures/949e7b1bcb065f9f/03_order.jpg) |

| 小さいサイコロを選ぶ | 振った | 1 マスずつ進む |
|---|---|---|
| ![選ぶ](captures/949e7b1bcb065f9f/04_choose.jpg) | ![振った](captures/949e7b1bcb065f9f/05_rolled.jpg) | ![進む](captures/949e7b1bcb065f9f/06_moving.jpg) |

| 入れ替えのマス | 進むのマス | 寄付のマス |
|---|---|---|
| ![入れ替え](captures/949e7b1bcb065f9f/07_swap.jpg) | ![進む](captures/949e7b1bcb065f9f/08_move.jpg) | ![寄付](captures/949e7b1bcb065f9f/09_donate.jpg) |

| 休み（振らずに次の人へ） | スタートを通過 | 結果 |
|---|---|---|
| ![休み](captures/949e7b1bcb065f9f/10_rested.jpg) | ![通過](captures/949e7b1bcb065f9f/11_lap.jpg) | ![結果](captures/949e7b1bcb065f9f/12_result.jpg) |
