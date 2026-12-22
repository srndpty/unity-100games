# 095 宇宙軌道シミュレーション 検証記録

2026-12-23（日本時間）に Windows で実行。保存を `SnapshotSave<T>` に載せ替えた後、同じビルドの 2 回の撮影で 22 枚すべての SHA-256 が一致した。載せ替える前の画像とも全て同じ。

| 検証 | 結果 |
|---|---|
| dev lint / check 095 | 成功 |
| dev test 095 | Core 31/31、App 182/182 |
| Unity 6000.6.9f1 EditMode | 477/477（共通パッケージを含む。ほかに Explicit 2 件） |
| PlayMode | 38/38。実シーンで 3 ミッション達成、仮想キーボード、UI Toolkit のポインターイベント、保存と再開、頂点カラーを確認 |
| StandaloneWindows64 | ビルド成功。撮影モードで起動し、メモリ上の保存領域でタイトルから結果まで進行。続けて、読めない・壊れたセーブ、書き込みの失敗、確認の画面を撮影。22 枚の JPEG の SHA-256 を照合 |

## PR #96 の再検証

- 地表の内側を通るかすり飛行を再現し、本体と 90 秒予測が同じ進入位置で停止することを確認した。地表への接線と、その上下 1 固定小数点単位、1 サブステップで惑星を横断する速度も検査した。
- 実シーンで出力先変更と音声リセットの通知を送り、旧クリップの破棄、同一フレームの通知の集約、再生成を確認した。バッチ実行では消音しており、実機の出力先切替による聴取は未実施。

## レビュー後の回帰テスト

- Core の GravityAlwaysPointsInward は距離 2896・2897・3000・4096・6000 で解析値と照合。さらに 1024 通りの位置で加速度と位置の内積が負になることを確認。VerticalEscapePredictionSurvivesFormerOverflowRange は最大推力で真上に発進し、燃料切れ後の 90 秒を毎 Tick 予測と比較した。
- App の SkippedInputsDropActionsButReleaseControls と RetryStartsNewInputEpoch で飛ばした区間の入力とリトライ境界を確認。FailedFinalSaveCanBeRetriedWithoutLosingRecords は最終課題で書き込みを失敗させ、復旧後の再試行で全記録が戻ることを確認した。
- Pilot は各達成後と完走時に別の進行役で保存を読み、再開画面・ミッション・機体・各記録・合計時間を照合。PilotRejectsChangedSaveAndPrematureFinish で途中終了と合計時間の改変を検出する。
- PlayMode の HudReportsActualThrustAndFuelExhaustion でスロットル 0% と燃料切れの実表示を確認した。予測オフでは描画側の先読み呼び出しを省く。フレーム時間の比較は未実施。

## 達成状況と最終記録

近点・遠点・離心率の境界を個別に検証。実シーンで達成時の強調と条件を外れたときの解除、全 3 行の離心率を確認。再起動相当の読み込み後にも全ミッションの達成時の機体ハッシュが一致し、再挑戦すると記録が消えることを App テストで確認した。

## 達成後の周回

周回テストでは最初の 240 Tick に毎回 Enter を送り、惑星中心から見た機体の角度変化が合計 1 周になるまで遷移しないことを確認。さらに 600 Tick 待っても周回が続き、記録時間・機体の状態が変わらず、新たな Enter で次の発射台に進む。各ミッションのクリア表示も撮影した。

## 数値積分

Windows の .NET 版 Core で半径 150、初速 √(98000/150) を固定小数点に切り捨て、無推力で 60 Hz、各 Tick 4 分割。比エネルギーの初期値に対する相対誤差の累積最大値を毎 Tick 更新した。

| 経過時間 | 1 分 | 2 分 | 3 分 | 4 分 | 5 分 |
|---|---:|---:|---:|---:|---:|
| 最大相対誤差 | 0.01411% | 0.02468% | 0.03699% | 0.04783% | 0.05999% |

楕円軌道も同じ条件で測定した。近点半径 120、半長軸 270、初速 √(98000 × (2/120 − 1/270)) とし、1 分ごとの累積最大相対誤差は 0.00766%、0.01743%、0.02533%、0.02966%、0.04066%。この 2 軌道の 5 分間についての測定値である。

5 分の基準は 0.1% 未満。半径 160 の円軌道では無推力の予測点と実測を 3,541 Tick 目で比較し、位置差が 0.01 未満であることを確認。燃料枯渇後の推力停止も Core で検証した。

## 自動検証の範囲と警告

- 実マウスでのメニュー操作、噴射と姿勢制御の難易度、効果音の音量。撮影時は消音。
- バッチ実行で仮想マウスからの開始を確認できず、ボタンに押下・解放イベントを送って検証した。
- ビルド時に LicensingClient の検証警告、撮影終了時に ComputeBuffer の解放警告が出た。ビルドと撮影はいずれも正常終了した。

## 保存の移行（Phase B-4.3a）

- 移行前のコードで書いた 3 種のセーブ（新規・飛行中・全達成）を読み、同じ文字列に符号化できることを確認した。
- 同じ操縦を「保存できる・書けない・読めない・保留」の 4 条件で通し、毎 Tick の機体・画面・合計時間が一致した。
- 守りを壊した 31 通りのうち、30 通りを App のテストが検出した。残りの 1 つ（確認の相手の固定だけを外す）は、確認中の `SaveNow` を止める守りがあると結果が変わらない。両方を外せば検出する。`SnapshotSave<T>` に載せ替えた後は、作品側から見える 22 通りを全て検出した。共通に移った守りの変異はパッケージ側にある。
- レビューの指摘（確認の相手の固定、読み直しの後の連打、やめた後の失敗の理由）を直した。12・13・20 番の画像は行の位置を保つための余白で変わり、21 番を足した。ほかの 18 枚は直す前と一致した。
- 既存の 12 枚（00〜11）は、前の世代 250126fd375758ec と SHA-256 が変わった。画素の差は最大 8/255 で、見た目は同じ。移行前のコード（保存先だけメモリに差し替え）を同じ PC で撮ると、12 枚とも今回の画像と一致したので、差は撮影の環境によるもので、移行によるものではない。環境の何が変わったかは調べていない。

## 画面

[撮影記録](runs/20261222T182754Z-139439f1/manifest.json)　ビルド GUID e0a7117955484c92bc691329f3323e1a　画像世代 fdb8d5df2c0626b3

- [タイトル（Tick 0）](captures/fdb8d5df2c0626b3/00-title.jpg)
- [あそびかた（Tick 2）](captures/fdb8d5df2c0626b3/01-howto.jpg)
- [ミッション 1 の上昇と予測線（Tick 230）](captures/fdb8d5df2c0626b3/02-mission1-climb.jpg)
- [ミッション 1 の軌道（Tick 670）](captures/fdb8d5df2c0626b3/03-mission1-orbit.jpg)
- [ミッション 1 の周回後（Tick 1060）](captures/fdb8d5df2c0626b3/08-mission1-clear.jpg)
- [ミッション 2 の上昇と予測線（Tick 1279）](captures/fdb8d5df2c0626b3/04-mission2-climb.jpg)
- [ミッション 2 の軌道（Tick 2506）](captures/fdb8d5df2c0626b3/05-mission2-orbit.jpg)
- [ミッション 2 の周回後（Tick 2896）](captures/fdb8d5df2c0626b3/09-mission2-clear.jpg)
- [ミッション 3 の上昇と予測線（Tick 3115）](captures/fdb8d5df2c0626b3/06-mission3-climb.jpg)
- [ミッション 3 の軌道（Tick 6769）](captures/fdb8d5df2c0626b3/07-mission3-orbit.jpg)
- [ミッション 3 の周回後（Tick 7159）](captures/fdb8d5df2c0626b3/10-mission3-clear.jpg)
- [3 ミッション達成の結果（Tick 7160）](captures/fdb8d5df2c0626b3/11-result.jpg)
- [タイトル：壊れたセーブ（Tick 0）](captures/fdb8d5df2c0626b3/12-broken.jpg)
- [タイトル：セーブを読めない（Tick 0）](captures/fdb8d5df2c0626b3/13-unreadable.jpg)
- [達成したが自動保存を保留（Tick 1058）](captures/fdb8d5df2c0626b3/14-autosave-held.jpg)
- [一時停止：未保存の達成（Tick 1060）](captures/fdb8d5df2c0626b3/15-paused-unsaved.jpg)
- [上書きの確認（Tick 1062）](captures/fdb8d5df2c0626b3/16-overwrite.jpg)
- [破棄の確認（Tick 1066）](captures/fdb8d5df2c0626b3/17-discard.jpg)
- [タイトル：後から読めたセーブ（Tick 1068）](captures/fdb8d5df2c0626b3/18-found.jpg)
- [結果：保存できていない（Tick 7157）](captures/fdb8d5df2c0626b3/19-result-unsaved.jpg)
- [結果：保存し直した（Tick 7158）](captures/fdb8d5df2c0626b3/20-result-saved.jpg)
- [タイトル：読み直せた（Tick 1）](captures/fdb8d5df2c0626b3/21-reread.jpg)
