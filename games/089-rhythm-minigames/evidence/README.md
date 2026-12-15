# 089. リズムミニゲーム集（ビート ポケット） — 動作証跡

- **画像世代**：`23104ffe938ff3cc`（JPEG 品質 85、全 18 枚、SHA-256 の重複なし、同じビルドの 2 回の撮影で全て一致）
- **撮影記録**：[manifest.json](runs/20261215T033009Z-9ecec1e5/manifest.json)
- 撮影中は DSP 時計を使わない。台本（`RhythmCaptureScenario`）が操縦役（`Pilot`、±25 ms のぶれ・シード 89）の時刻で Flow を進め、曲の決まった位置で撮る。各場面の条件（判定が出た・溜めている・休止の中・補正を反映した・測定で 10 回押した・入力が 47・まねっこの 8 と 12 小節目に案内が出ている）を確かめてから撮り、成り立たなければ撮影を失敗にする。
- **ビルド GUID**：`cf9fd9622f7c41b3938b599e88b52e7c`（Unity `6000.6.9f1` / `StandaloneWindows64`）
- 再撮影の一致：撮影記録 `20261215T032942Z-fa949576` と `20261215T033009Z-9ecec1e5` は同じビルド GUID で、18 枚の SHA-256 と記録した値が全て一致した（違いは撮影日時だけ。1 回目の記録は次の公開で消える）。前の世代 `93c68bae07e102fe` とは `10-paused.jpg` だけが違う（Esc を押した時刻まで進めてから止めるようにしたため）。

## 同期誤差（manifest の記録）

| 記録 | 値 | 意味 |
|---|---|---|
| `mimicTapOffset` | 48 件 平均 −3.9 ms 中央値 −3.5 ms 標準偏差 15.2 ms | ±25 ms のぶれで押したまねっこの打鍵のずれ（結果の画面と同じ集計） |
| `mimicDispatchLag` | 最大 22.0 ms・p95 10.0 ms（171 件） | 拍のイベントを配った位置 − イベントの位置（撮影は 1/60 秒ごとに進める） |
| `lateTapOffset` | 40 件 中央値 +60.0 ms・おそい 40 | 60 ms 遅れて押した人。反映すると補正が +60 ms になる（`calibratedOffsetMs`） |
| `measuredMedian`・`measuredOffsetMs` | +34.0 ms・35 | ずれ測定（24 回のクリック）を 40 ms 遅れて ±25 ms のぶれで押した人。中央値を 5 ms に丸めて補正を +35 ms にする |

実機の音のずれ（出力の遅れ・キーボードの遅れ）は撮影では測れない。試遊で結果の画面の値と補正の感触を確かめる。

| 画像 | 内容 |
|---|---|
| ![01-title](captures/23104ffe938ff3cc/01-title.jpg) | タイトル（打鍵音の鳴らし方も選べる） |
| ![02-select](captures/23104ffe938ff3cc/02-select.jpg) | ゲームの一覧（後ろは選んでいるゲームの絵） |
| ![03-intro](captures/23104ffe938ff3cc/03-intro.jpg) | 操作の説明（まねっこ） |
| ![04-mimic](captures/23104ffe938ff3cc/04-mimic.jpg) | まねっこ：2 回目の手本の後、自分の鳥が真似て跳ねた直後（頭の上の点は先生の合図と自分の判定） |
| ![05-result](captures/23104ffe938ff3cc/05-result.jpg) | まねっこの結果（打鍵のずれ・拍の配信の遅れ・補正の提案） |
| ![06-hold](captures/23104ffe938ff3cc/06-hold.jpg) | ためて はなす：押して溜めている途中（縮んだカエルとゲージ） |
| ![07-side](captures/23104ffe938ff3cc/07-side.jpg) | みぎ ひだり：球が左右の手元へ落ちてくる途中 |
| ![08-pose](captures/23104ffe938ff3cc/08-pose.jpg) | ポーズ：自分のロボットが向きを返した直後 |
| ![09-offbeat-rest](captures/23104ffe938ff3cc/09-offbeat-rest.jpg) | うらはく：休止の小節（拍のランプが消え、画面が暗くなる） |
| ![10-paused](captures/23104ffe938ff3cc/10-paused.jpg) | 一時停止 |
| ![11-calibrate](captures/23104ffe938ff3cc/11-calibrate.jpg) | 60 ms 遅れて押した結果（ずれを補正に反映を選んでいる） |
| ![12-calibrated](captures/23104ffe938ff3cc/12-calibrated.jpg) | 補正を +60 ms に反映した後 |
| ![13-measure](captures/23104ffe938ff3cc/13-measure.jpg) | ずれ測定：10 回押したところ（拍のランプだけを出し、補正なしで測る） |
| ![14-measured](captures/23104ffe938ff3cc/14-measured.jpg) | ずれ測定の結果（中央値から求めた補正を自動で設定） |
| ![15-entry](captures/23104ffe938ff3cc/15-entry.jpg) | 補正値の数値入力（47 と打った） |
| ![16-title-entered](captures/23104ffe938ff3cc/16-title-entered.jpg) | 入力した補正 +47 ms のタイトル |
| ![17-mimic-note](captures/23104ffe938ff3cc/17-mimic-note.jpg) | まねっこ：2 小節の手本の前の小節に出る案内（まねっこの演奏中に撮る） |
| ![18-mimic-two-bars](captures/23104ffe938ff3cc/18-mimic-two-bars.jpg) | まねっこ：2 小節の手本を点の 2 段で出し、次のテンポアップを案内している小節 |
