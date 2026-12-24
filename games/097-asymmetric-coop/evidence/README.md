# 097 オンライン協力パズルの検証記録

Unity 6000.6.9f1 の Windows x64 ビルドで撮影。固定シード 1、1280×720、JPEG 品質 85。同じビルドで 2 回（`20261224T095625Z-54f3a3d6` と公開中の `20261224T095631Z-fa187d96`）撮影し、11 枚の SHA-256 がすべて一致した。11 枚は互いに異なる。

保存処理を `TallySave<int>` へ移した後の撮影で、始めの 7 枚は移行前（画像世代 `8d3e0135441f12d6`）と SHA-256 が一致する。つくりなおしとクリックの修正（B-4.3d-1）の後も、11 枚とも変わらない。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261224T095631Z-fa187d96/manifest.json)
- ビルド GUID は `193e58b187994f348c276cca9b9e6d70`。ビルドは終了コード 0。Unity CLI のライセンス検証警告が出たが、生成したプレイヤーは起動し、撮影台本を完走した。

## 画面

前半は仮想相手と図書係で進み、7 枚目は仮想相手と実行係を選んだ画面。青い行は仮想相手からの伝言。最後の 4 枚は、壊れた記録がある状態でクリアし、つくりなおすまで。

- [タイトル](captures/dce06c6c35c71833/00-title.jpg)
- [あそびかた](captures/dce06c6c35c71833/01-howto.jpg)
- [問1：記号の順序](captures/dce06c6c35c71833/02-puzzle1.jpg)
- [問2：ダイヤル合わせ](captures/dce06c6c35c71833/03-puzzle2.jpg)
- [問3：同時スイッチ](captures/dce06c6c35c71833/04-puzzle3.jpg)
- [脱出成功](captures/dce06c6c35c71833/05-result.jpg)
- [実行係の操作盤](captures/dce06c6c35c71833/06-operator.jpg)
- [読めない記録と未保存のクリア（結果画面）](captures/dce06c6c35c71833/07-unsaved-result.jpg)
- [未保存のクリア（タイトル）](captures/dce06c6c35c71833/08-unsaved-title.jpg)
- [つくりなおしの確認](captures/dce06c6c35c71833/09-remake-question.jpg)
- [つくりなおした後](captures/dce06c6c35c71833/10-remade.jpg)

## 自動検証

`dev lint 097`・`dev check 097` 通過。.NET は Core 11/11・App 140/140、Unity は EditMode 443 件成功（ほかに、共通パッケージの明示実行テスト 2 件）・PlayMode 46/46。

| 確認項目 | テスト |
|---|---|
| 実行係への情報分離、RPC の重複と競合 | `OperatorViewDoesNotLeakAnswers`、`ViewRoundTripKeepsSecretsHidden`、`DuplicateRpcIsIgnored`、`SimultaneousConfirmResolvesOnce` |
| 切断で制限時間を止め、再参加後に途中の問題から再開 | `DisconnectPausesTimerAndReconnectRestores`、`TwoUdpPeersCompleteAllThreePuzzles` |
| 2 クライアントの完走 | `TwoUdpPeersCompleteAllThreePuzzles`。Windows の PlayMode で 127.0.0.1 の UDP を使用。ホストと参加側のソケットを別々に開き、途中で参加側を開き直して、両者の結果画面・3 扉・クリア回数を照合。遅延・ジッタ・欠損率は注入せず、無通信だけを検証 |
| 仮想相手の完走と保存 | `PilotEscapesInTheRealScene`、`RecordSurvivesReload`。結果表示とクリア回数 1 の読み戻しを確認 |
| 保存失敗と復旧 | `FailedClearSaveCanBeRetriedFromResult`。失敗通知と未保存を確認し、結果画面から再保存。新しい Flow がクリア回数 1 を読み戻す |
| 既存セーブの保護 | `UnreadableSaveIsPreservedUntilSuccessfulExplicitRetry`、`InvalidExistingSaveIsNeverOverwrittenByClearOrRetry`。起動時の読み込み失敗、破損、指紋不一致で既存記録を保持し、復旧後の再保存では既存 12 回に今回の 1 回を一度だけ加える |
| 連続した失敗・復旧・つくりなおし | `SaveRetryTests`・`RemakeTests`・`SaveContractTests`。60 シードの乱択で、失敗・復旧・破損・消失・つくりなおし・画面の行き来を混ぜ、素朴に数えた回数とファイルの中身を照合 |
| 決定の持ち越し | `MashingConfirmAfterASuccessfulRetryDoesNothingElse`、`HoldingConfirmRetriesOnce`、`SecondInputInTheSameFrameIsDropped`、`HeldOrMashedConfirmNeverPassesTheQuestion`。PlayMode の `RetryItemStaysInPlaceAfterSuccess`・`RepeatedClicksNeverPassTheRemakeQuestion` で項目の位置も確認（クリックは見えている項目の位置から Flow に送る）。`PointerClicksOnTheFinishedItemDoNothingElse`・`PointerClicksNeverPassTheRemakeQuestion` は UI Toolkit のポインタイベントから Button、進行役、Flow までを通す |
| 未保存がないまま読めなくなったときの復旧 | `SaveReloadTests`、`LockedFileIsReadFromTheTitleWithoutAnyClear`（実ファイル。通常・BOM 付き・追加項目付きのどれも、読み直しの前後でバイト列が一致し、書き込みも削除も 0 回） |
| つくりなおしの確認中に戻った記録 | `RestoredRemakeTests`。未保存がなければ、通常・BOM 付き・追加項目付きの実ファイルが 1 バイトも変わらない。読むたびに違う結果でも、確認の後の 1 回の読み直しだけで決める |
| 描き直す前のボタン | `ButtonsDrawnBeforeAnOperationNeverWork`、PlayMode の `LateClickOnAnOldButtonDoesNothing`。項目の意味が変わった後は、古いボタンのどれを押しても効かない |
| 保存形式と大きさ | `SaveFileTests`。移行前のコードが書いた文字列と 1 文字も違わず、上限 1 バイト超・BOM・最大の文字数を実ファイルで確認 |
| 保存先の隔離 | `FirstReadUsesTheIsolatedStore`。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る |
| 実ファイルのロック | `LockedFileIsMergedAfterTheLockIsReleased`、`HeldEnterRetriesALockedFileOnce`（失敗の注入ではなく、専用の一時フォルダのファイルを開いたままにする） |
| 処理落ち、入力の世代 | `LongFrameDropsSkippedPressesAndKeepsClockAdvancing`、`TitleInputCannotOperateTheNewMatch`。飛ばした時間帯の押下・クリックを破棄して解放を反映し、新しい試合で押し直すまで操作が効かないことを確認 |
| ホストの無応答・片方向の欠損 | `GuestDetectsSilentHostAndRecoversWhenRepliesResume`、`OneWayPacketLossStopsTimer`。App テストで Host→Guest を全損させ、Guest→Host の送信が続いても双方が切断を検出し制限時間が止まることを確認 |
| 状態の順序逆転・試合の切替 | `OutOfOrderSnapshotsCannotRewindPuzzleOrSameTickDial`、`PreviousMatchRpcAndSnapshotAreRejectedAfterRematch`。古い問題・同じ Tick 内のダイヤル状態・重複パケットを破棄し、再戦後は前試合の RPC と状態を拒否 |
| オンラインメニュー | `OnlineMenusKeepCommunicationAndGuestOperationsRunning`。メニューを開いた側のゲーム入力だけを無効にし、相手の操作・疎通・制限時間を維持 |
| 状態ハッシュ | `HashDistinguishesPuzzleSecretsAndPendingConfirmation`、`HashUsesGuestSequenceMembershipAndConnectionAge`。正解データ、確定済みの状態、受信確認と RPC 履歴の差を検出し、履歴の挿入順で値が変わらないことを確認 |
| 主要設定、音声リセット | `ConfigValidation`、`AudioResetReplacesGeneratedToneOncePerFrame` |

LAN の別端末での接続、会話しながらの操作・同時確定の感触は試遊で確認する。
