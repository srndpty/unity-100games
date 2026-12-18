# 097 オンライン協力パズルの検証記録

Unity 6000.6.9f1 の Windows x64 ビルドで撮影。固定シード 1、1280×720、JPEG 品質 85。同じビルドで 2 回撮影し、7 枚の SHA-256 がすべて一致した。7 枚は互いに異なる。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261218T184248Z-6b7f4708/manifest.json)
- ビルド GUID は `127a45cb121c542da983539f52f14165d`。ビルドは終了コード 0。Unity CLI のライセンス検証警告が出たが、生成したプレイヤーは起動し、撮影台本を完走した。

## 画面

前半は仮想相手と図書係で進み、最後の 1 枚は仮想相手と実行係を選んだ画面。青い行は仮想相手からの伝言。

- [タイトル](captures/8d3e0135441f12d6/00-title.jpg)
- [あそびかた](captures/8d3e0135441f12d6/01-howto.jpg)
- [問1：記号の順序](captures/8d3e0135441f12d6/02-puzzle1.jpg)
- [問2：ダイヤル合わせ](captures/8d3e0135441f12d6/03-puzzle2.jpg)
- [問3：同時スイッチ](captures/8d3e0135441f12d6/04-puzzle3.jpg)
- [脱出成功](captures/8d3e0135441f12d6/05-result.jpg)
- [実行係の操作盤](captures/8d3e0135441f12d6/06-operator.jpg)

## 自動検証

`dev lint 097`・`dev check 097` 通過。.NET は Core 11/11・App 20/20、Unity は EditMode 122/122・PlayMode 22/22。

| 確認項目 | テスト |
|---|---|
| 実行係への情報分離、RPC の重複と競合 | `OperatorViewDoesNotLeakAnswers`、`ViewRoundTripKeepsSecretsHidden`、`DuplicateRpcIsIgnored`、`SimultaneousConfirmResolvesOnce` |
| 切断で制限時間を止め、再参加後に途中の問題から再開 | `DisconnectPausesTimerAndReconnectRestores`、`TwoUdpPeersCompleteAllThreePuzzles` |
| 2 クライアントの完走 | `TwoUdpPeersCompleteAllThreePuzzles`。Windows の PlayMode で 127.0.0.1 の UDP を使用。ホストと参加側のソケットを別々に開き、途中で参加側を開き直して、両者の結果画面・3 扉・クリア回数を照合。遅延・ジッタ・欠損率は注入せず、無通信だけを検証 |
| 仮想相手の完走と保存 | `PilotEscapesInTheRealScene`、`RecordSurvivesReload`。結果表示とクリア回数 1 の読み戻しを確認 |
| 保存失敗と復旧 | `FailedClearSaveCanBeRetriedFromResult`。失敗通知と未保存を確認し、結果画面から再保存。新しい Flow がクリア回数 1 を読み戻す |
| 既存セーブの保護 | `UnreadableSaveIsPreservedUntilSuccessfulExplicitRetry`、`InvalidExistingSaveIsNeverOverwrittenByClearOrRetry`。起動時の読み込み失敗、破損、指紋不一致で既存記録を保持し、ロック解除後の明示的な再保存では既存 12 回に今回の 1 回を一度だけ加える |
| 処理落ち、入力の世代 | `LongFrameDropsSkippedPressesAndKeepsClockAdvancing`、`TitleInputCannotOperateTheNewMatch`。飛ばした時間帯の押下・クリックを破棄して解放を反映し、新しい試合で押し直すまで操作が効かないことを確認 |
| ホストの無応答・片方向の欠損 | `GuestDetectsSilentHostAndRecoversWhenRepliesResume`、`OneWayPacketLossStopsTimer`。App テストで Host→Guest を全損させ、Guest→Host の送信が続いても双方が切断を検出し制限時間が止まることを確認 |
| 状態の順序逆転・試合の切替 | `OutOfOrderSnapshotsCannotRewindPuzzleOrSameTickDial`、`PreviousMatchRpcAndSnapshotAreRejectedAfterRematch`。古い問題・同じ Tick 内のダイヤル状態・重複パケットを破棄し、再戦後は前試合の RPC と状態を拒否 |
| オンラインメニュー | `OnlineMenusKeepCommunicationAndGuestOperationsRunning`。メニューを開いた側のゲーム入力だけを無効にし、相手の操作・疎通・制限時間を維持 |
| 状態ハッシュ | `HashDistinguishesPuzzleSecretsAndPendingConfirmation`、`HashUsesGuestSequenceMembershipAndConnectionAge`。正解データ、確定済みの状態、受信確認と RPC 履歴の差を検出し、履歴の挿入順で値が変わらないことを確認 |
| 主要設定、音声リセット | `ConfigValidation`、`AudioResetReplacesGeneratedToneOncePerFrame` |

LAN の別端末での接続、会話しながらの操作・同時確定の感触は試遊で確認する。
