# 095 宇宙軌道シミュレーション 検証記録

2026-12-17（日本時間）に Windows で実行。レビュー対応後、2 回の撮影で 12 枚すべてが一致した。

| 検証 | 結果 |
|---|---|
| dev lint / check 095 | 成功 |
| dev test 095 | Core 26/26、App 18/18 |
| Unity 6000.6.9f1 EditMode | 135/135（共通パッケージを含む） |
| PlayMode | 23/23。実シーンで 3 ミッション達成、仮想キーボード、UI Toolkit のポインターイベント、保存と再開、頂点カラーを確認 |
| StandaloneWindows64 | ビルド成功。撮影モードで起動し、メモリ上の保存領域でタイトルから結果まで進行。12 枚の JPEG の SHA-256 を照合 |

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

## 試遊で確認する点

- 実マウスでのメニュー操作、噴射と姿勢制御の難易度、効果音の音量。撮影時は消音。
- バッチ実行で仮想マウスからの開始を確認できず、ボタンに押下・解放イベントを送って検証した。
- ビルド時に LicensingClient の検証警告、撮影終了時に ComputeBuffer の解放警告が出た。ビルドと撮影はいずれも正常終了した。

## 画面

[撮影記録](runs/20261216T211854Z-307c74aa/manifest.json)　ビルド GUID da2394cb7684465fa81527673b0d896f　画像世代 25c780035b9b1fe2

- [タイトル（Tick 0）](captures/25c780035b9b1fe2/00-title.jpg)
- [あそびかた（Tick 2）](captures/25c780035b9b1fe2/01-howto.jpg)
- [ミッション 1 の上昇と予測線（Tick 230）](captures/25c780035b9b1fe2/02-mission1-climb.jpg)
- [ミッション 1 の軌道（Tick 670）](captures/25c780035b9b1fe2/03-mission1-orbit.jpg)
- [ミッション 1 の周回後（Tick 1060）](captures/25c780035b9b1fe2/08-mission1-clear.jpg)
- [ミッション 2 の上昇と予測線（Tick 1279）](captures/25c780035b9b1fe2/04-mission2-climb.jpg)
- [ミッション 2 の軌道（Tick 2506）](captures/25c780035b9b1fe2/05-mission2-orbit.jpg)
- [ミッション 2 の周回後（Tick 2896）](captures/25c780035b9b1fe2/09-mission2-clear.jpg)
- [ミッション 3 の上昇と予測線（Tick 3115）](captures/25c780035b9b1fe2/06-mission3-climb.jpg)
- [ミッション 3 の軌道（Tick 6769）](captures/25c780035b9b1fe2/07-mission3-orbit.jpg)
- [ミッション 3 の周回後（Tick 7159）](captures/25c780035b9b1fe2/10-mission3-clear.jpg)
- [3 ミッション達成の結果（Tick 7160）](captures/25c780035b9b1fe2/11-result.jpg)
