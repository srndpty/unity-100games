# 075 撮影記録

2026-12-08（セッション 3：最初の試遊の前の撮影）。検証の全体（撮影の再現・性能など）はセッション 4 で記録する。

- 運行のシード 7501（撮影中は実時間で進めず、台本が Tick を進める）。最初の進路と競合・待ちは台本が信号の灯の画面の点をクリックし、残りは操縦役がクリックの意図で設定して、送った意図を全て照合する。やり直しでは D 駅の列車を発たせ忘れる操縦役と、C 駅の列車 3 を単線へ送るクリックで立ち往生を作る。
- JPEG 品質 85、12 枚、1280×720。最新の撮影 ID は [current.json](current.json)。

## 画面

| タイトル | 遊び方 | 運行の始め |
|---|---|---|
| ![タイトル](captures/decced668f8d0a14/01_title.jpg) | ![遊び方](captures/decced668f8d0a14/02_howto.jpg) | ![運行の始め](captures/decced668f8d0a14/03_start.jpg) |

| 始点を選ぶ（行き先の候補） | 進路を開通 | 競合で拒否 |
|---|---|---|
| ![始点](captures/decced668f8d0a14/04_select.jpg) | ![開通](captures/decced668f8d0a14/05_route_set.jpg) | ![拒否](captures/decced668f8d0a14/06_refused.jpg) |

| Shift で待ちに積む | 解放で待ちが開く | 行き違い |
|---|---|---|
| ![待ち](captures/decced668f8d0a14/07_queued.jpg) | ![開く](captures/decced668f8d0a14/08_opened.jpg) | ![行き違い](captures/decced668f8d0a14/09_crossing.jpg) |

| 完走の結果 | 単線へうっかり送る | 立ち往生の敗北 |
|---|---|---|
| ![完走](captures/decced668f8d0a14/10_result_won.jpg) | ![単線へ](captures/decced668f8d0a14/11_careless.jpg) | ![立ち往生](captures/decced668f8d0a14/12_result_deadlock.jpg) |
