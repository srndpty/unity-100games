# 071 検証記録

2026-12-04（セッション 3：Playable）。状態は「着手」。PlayMode・撮影の再現・性能はセッション 4 で確かめる。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint / check | 通過 |
| dev test | Core 40/40、App 23/23（.NET） |
| Unity EditMode | 133 通過・4 スキップ（`[Explicit]` の測定。Mono） |
| Windows ビルド | 成功、StandaloneWindows64。ビルドの前の検証フック（`YuragiBuildCheck`）が設定アセットを `YuragiSettings.Validate` と `Playability.Check` で確かめて通過 |
| 証跡 | JPEG 品質 85、13 枚。メニュー・札・ボタンは画面の点のクリック、介入は操縦役（人と同じ意図だけを送る）と台本のドラッグ。場面ごとに状態を確かめてから撮る |

台本は 2 試合を撮る。1 試合目（シード 1）は操縦役が 40 日間介入して共存させ、途中で拒否（水の上に放つ）・間引くドラッグのプレビュー・草食の山・波・一時停止を撮る。2 試合目（シード 3）は「設定を変える」から始め、植えると焼くを予定してから当て、介入せずに草食が 22 日目に絶えるまで進める。

## 画面

| タイトル | 遊び方 | 開始前の設定 |
|---|---|---|
| ![タイトル](captures/c71919fd93a5d834/01_title.jpg) | ![遊び方](captures/c71919fd93a5d834/02_howto.jpg) | ![設定](captures/c71919fd93a5d834/03_setup.jpg) |

| はじめ | 水の上に放つ（拒否） | 間引くドラッグのプレビュー |
|---|---|---|
| ![はじめ](captures/c71919fd93a5d834/04_start.jpg) | ![拒否](captures/c71919fd93a5d834/05_refused.jpg) | ![間引く](captures/c71919fd93a5d834/06_drag_cull.jpg) |

| 草食の山（8 日目） | 波（26 日目） | 一時停止 |
|---|---|---|
| ![山](captures/c71919fd93a5d834/07_boom.jpg) | ![波](captures/c71919fd93a5d834/08_waves.jpg) | ![一時停止](captures/c71919fd93a5d834/09_pause.jpg) |

| 共存して勝利 | 植える・焼くの予定 | 予定を当てた後 |
|---|---|---|
| ![勝利](captures/c71919fd93a5d834/10_result_won.jpg) | ![予定](captures/c71919fd93a5d834/11_planned.jpg) | ![当てた後](captures/c71919fd93a5d834/12_applied.jpg) |

| 草食が絶えて敗北 |
|---|
| ![敗北](captures/c71919fd93a5d834/13_result_lost.jpg) |

撮影記録は [current.json](current.json) が指す（`20261203T163521Z-456b04e2`）。
