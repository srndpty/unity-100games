# 075 撮影記録

2026-12-08（セッション 3 の試遊を受けた作り直し：操作を「列車 → 行き先の番線」に変えた後の撮影）。検証の全体（性能など）はセッション 4 で記録する。

- 運行のシード 7501（撮影中は実時間で進めず、台本が Tick を進める）。最初の指示と予約の場面は台本が列車の体と行き先の◆の画面の点をクリックし、残りは操縦役がクリックの意図で指示して、送った意図を全て照合する。やり直しでは D 駅の列車を発たせ忘れる操縦役と、C 駅の列車 3 を Shift の急ぎで単線へ送るクリックで立ち往生を作る。
- JPEG 品質 85、12 枚、1280×720。最新の撮影 ID は [current.json](current.json)。同じビルドで 2 回撮り、同じ画像世代（`abe8042fc71187ac`）になることを確かめた。

## 画面

| タイトル | 遊び方（行き違いの予定つき） | 運行の始め（指示待ち） |
|---|---|---|
| ![タイトル](captures/abe8042fc71187ac/01_title.jpg) | ![遊び方](captures/abe8042fc71187ac/02_howto.jpg) | ![運行の始め](captures/abe8042fc71187ac/03_start.jpg) |

| 列車を選ぶ（行き先の◆） | 行き先まで一度に開通 | 開けない行き先は橙の◆ |
|---|---|---|
| ![選ぶ](captures/abe8042fc71187ac/04_select.jpg) | ![開通](captures/abe8042fc71187ac/05_route_set.jpg) | ![橙](captures/abe8042fc71187ac/06_choose.jpg) |

| 予約（橙の線路） | 空いた Tick に開通 | 行き違い |
|---|---|---|
| ![予約](captures/abe8042fc71187ac/07_booked.jpg) | ![開通](captures/abe8042fc71187ac/08_opened.jpg) | ![行き違い](captures/abe8042fc71187ac/09_crossing.jpg) |

| 完走の結果 | 急ぎで単線へ送る | 立ち往生の敗北 |
|---|---|---|
| ![完走](captures/abe8042fc71187ac/10_result_won.jpg) | ![急ぎ](captures/abe8042fc71187ac/11_rush.jpg) | ![立ち往生](captures/abe8042fc71187ac/12_result_deadlock.jpg) |
