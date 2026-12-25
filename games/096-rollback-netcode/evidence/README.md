# 096 ロールバック式オンライン対戦 検証記録

2026-12-18 と 19（日本時間）に Windows、Unity 6000.6.9f1 で検証した。下の表は、保存処理の移行（B-4.4b、2026-12-25）の後に流し直した結果。

| 検証 | 結果 |
|---|---|
| `dev lint 096` / `dev check 096` | 成功 |
| `dev test 096` | Core 16/16、App 314/314（ほかに手で流す 1 件） |
| Unity EditMode | 759/759（共通パッケージを含む。ほかに手で流す 3 件） |
| Unity PlayMode | 48/48。実シーンで操縦役の完走、キーボード、保存読み戻しと復旧操作、実 UDP で保存の例外が出る通し、頂点カラー、音声リセット、最初の読み込みが隔離した保存先であることを確認 |
| StandaloneWindows64 | ビルド成功。撮影モードで起動し、タイトルから結果まで進行 |

## 同期とロールバック

- Windows ビルドで、60 Hz、入力遅延 2 Tick、疑似回線遅延 6 Tick、ジッタ最大 3 Tick、欠損・順序入替各 10% の仮想相手戦を完走した。ハッシュ照合は 861 回、不一致 0 件。ロールバック 2018 回、最大 11 Tick、予測外れ 2018 回。
- Windows の localhost 上で、.NET 側のホストと参加側を別々の UDP ソケットで接続した。1 点先取に設定し、送信を一定間隔で 10% 間引いた。両側で勝敗が確定し、確定 Tick 125 のハッシュは両側とも `D67F08DD`。ハッシュ照合は両側とも 5 回で不一致 0 件。
- `DelayedInputsConvergeToSameFinalState`、`LossAndReorderDoNotBreak`、`SnapshotRestoreReproducesFuture` で遅延後の収束、欠損と順序入替、復元後の再現を確認した。整数シミュレーションの判定基準はハッシュの完全一致。

## 再発防止チェック

- `FastBallTestsPaddleEdgeAtTheCrossing` で、最大速度のボールがパドルの面を横切るときの端と、その上下 1 固定小数点単位を確認。交差計算で符号付き 32 ビットに収まる高さの積と、64 ビットが必要な反射速度の積を分けた。
- `InputInSkippedIntervalDoesNotFireLater` で、処理落ちで飛ばした区間のキー解放・Esc・時刻補正を確認。 `ResultSurvivesFailedSaveAndReplayClearsHeldInput` で、旧試合の押下と遷移 Tick の追加入力を新試合で無効にし、最終保存の失敗表示と保存領域の復旧後の読み戻しを確認した。
- `HostWaitsForGuestAndBothConfirmTheSameResult` で、参加前は Tick が進まず、Esc メニュー中も通信が進み、両側で同じ勝敗を確定することを確認。 `PilotFinishesMatchInTheRealScene` と `RecordSurvivesReload` で、結果 HUD と記録の読み戻しを確認した。
- `AudioResetReplacesGeneratedToneOncePerFrame` で、出力先変更・音声リセット通知の同一フレームでの集約、旧クリップの破棄、再生成を確認した。音の聴取は試遊で確認する。

- `OpponentDisplayCorrectsWithoutJumpingAndIgnoresFramePartition` で、相手パドルの表示が巻き戻し後の座標へ 35 ms で半分まで追従し、同じ経過時間ならフレーム分割によらず同じ座標になることを確認した。

## レビュー対応の回帰テスト

- `LateInputIsConfirmedOnlyWhenApplied` で 128 Tick 前の復元、129 Tick 前の一致・不一致、失敗後の確定禁止を確認。 `InputHistoryRemainsBoundedInALongMatch` は 60,000 Tick の入力履歴容量を確認した。
- `BurstLossUsesOnlyTheProductionPacketWindow` でパケット 15 個の連続欠損からの回復と、16・17 個での中断を確認。 `DisconnectWhileWaitingForFinalHashEndsWithoutSaving` と `HashMismatchCannotSaveAResult` で切断、試合中・最終照合の不一致による保存禁止を確認した。
- `LateInputCancelsThePredictedWinningPoint` で予測上の決着が取り消されることを確認。 `SameInputsSameHash` は固定入力列のハッシュを .NET と Mono で照合した。
- `ThreeMatchesAndEitherPeerRestartRejectOldPackets` で片側ずつの再起動を挟んだ 3 試合、先行再戦、前々試合のパケット拒否を確認。 `TransportFailureBoundsPendingPacketsAndAllowsRetry` では開設失敗通知を注入し、送信枠と再試行を確認した。
- `ResultSurvivesFailedSaveAndReplayClearsHeldInput` で結果メニューの「保存を再試行」を操作し、警告の解除と勝敗数の読み戻しを確認した。

## 最終レビュー対応

- `HeldMovementSurvivesSkippedTime` で処理落ちの前から押している場合と、飛ばした区間で押した場合を確認した。既存テストで区間内の解放・Esc・時計補正も確認した。
- `UnreadableSaveIsReportedAndProtected` でロック、破損、設定指紋不一致の通知を確認した。ロックの解除後は、起動し直さなくても元の成績に足して保存する。破損・指紋不一致のままなら書かない。

## 試遊と制約

- `dev run 096` で操作感と音量を確認する。通信の自動検証は localhost UDP ソケットまで行った。Windows プレイヤー同士の LAN 対戦と再戦は未実施。
- 冗長送信と巻き戻しで復元できなかった対戦は、同期失敗として中断する。ビルド時に Unity LicensingClient の検証警告、撮影終了時に ComputeBuffer の解放警告が出た。いずれも正常終了した。

## 画面

同じ最終ビルドで 2 回撮影し、1280×720 の JPEG 5 枚（品質 85）の SHA-256 が一致した。ビルド GUID `7fe585a8e2a048f9ac9144635a0b8be5`、画像世代 `97ee566dfcecb51c`。[撮影記録](runs/20261225T020546Z-1cdb9f15/manifest.json)

前の世代 `f1e009a3f9f3f706`（2026-12-18）とは、「あそびかた」の文字の縁の数画素だけが違い、ほかの 4 枚は同じ。保存先の隔離（B-4.3d-2）の前のコードを空の保存先で撮っても今の画像と同じになるので、隔離による差ではない。旧世代がなぜ違うかは確かめていない。

保存処理の移行（B-4.4b）の後も、5 枚とも移行前（ビルド GUID `392618e3704a436c8e88d7ba49bc4152`）の画像とバイト単位で同じ。

復旧メニューを共通の `RecoveryMenu` に移した後にも撮り直した（2026-12-25）。全ての画像が移す前とバイト単位で同じ。

- [タイトル](captures/97ee566dfcecb51c/00-title.jpg)
- [あそびかた](captures/97ee566dfcecb51c/01-howto.jpg)
- [ラリー中とロールバック計測](captures/97ee566dfcecb51c/02-rally.jpg)
- [中盤のスコア](captures/97ee566dfcecb51c/03-midgame.jpg)
- [試合結果](captures/97ee566dfcecb51c/04-result.jpg)
