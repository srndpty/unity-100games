# 098 正体隠匿対戦 検証記録

Unity 6000.6.9f1 の Windows x64 ビルドで撮影。固定シード 1、1280×720、JPEG 品質 85。同じビルドで 2 回撮影し、JPEG 5 枚の SHA-256 がすべて一致した（1 回目は `20261225T020718Z-655aa9d8`）。保存処理の移行（B-4.4a）の前の画像ともバイト単位で同じ。

復旧メニューを共通の `RecoveryMenu` に移した後にも撮り直した（2026-12-25）。全ての画像が移す前とバイト単位で同じ。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261225T020726Z-3296e7eb/manifest.json)
- ビルド GUID は `4a05c29f9fc8466a8e49bae7ad96a298`。ビルドは終了コード 0。Unity CLI のライセンス検証警告が出たが、生成したプレイヤーは起動し、撮影台本を完走した。

## 画面

撮影台本（`DeductionCapture`）は保存領域をメモリに差し替え、AI 対戦を決着まで進めながら撮る。固定シード 1 の通しプレイで 5 枚を撮影した。

- [タイトル](captures/28b358e61c222f44/00-title.jpg)
- [あそびかた](captures/28b358e61c222f44/01-howto.jpg)
- [行動](captures/28b358e61c222f44/02-Action.jpg)
- [会議](captures/28b358e61c222f44/03-Meeting.jpg)
- [結果](captures/28b358e61c222f44/05-result.jpg)

## 自動検証

`dev lint 098`・`dev check 098` 通過。.NET は Core 13/13・App 287/287（ほかに手で流す 1 件）、Unity は EditMode 655/655（ほかに手で流す 3 件）・PlayMode 51/51。

| 確認項目 | テスト |
|---|---|
| 秘密情報の権限分離（ビュー・パケット） | `OnlyOwnRoleIsInView`、`ViewRoundTripKeepsRoleSecret` |
| 実 UDP での役職非公開（127.0.0.1） | `GuestViewDoesNotRevealImpostor`。PlayMode で正規の参加者だけにビューが届くこと、第三のソケットからの操作・ビューを両端で拒否することを確認 |
| 会議・投票 FSM、二重投票拒否、同点解決 | `ReportStartsMeeting`、`DuplicateVoteRejected`、`TieVoteEjectsNobody` |
| 勝敗・キル条件 | `EjectingImpostorWinsForCrew`、`CrewTaskCompletionWins`、`ImpostorKillNeedsSameRoomAndCooldown`、`LivingCrewCanFinishAfterLosingCrewMember` |
| 通信パケットの往復、旧試合・順序逆転の拒否 | `ActionRoundTrip`、`GarbageRejected`、`RematchRejectsPreviousActionsAndResults` |
| 初回参加と再戦時の勝敗記録 | `HostWaitsForGuestBeforeAdvancingOrApplyingInput` で参加前 4,000 Tick の状態不変と操作拒否を確認。`DroppedFinalViewsAreCountedOnceAfterRematches` で 2 試合分の結果欠落から復元し、遅延・重複を再加算しないことを確認 |
| 妨害者の初回キル | `ImpostorCanLandFirstKillAcrossSeeds` で 64 シードから人間が妨害者になる試合を選び、会議なしで初回キルを実行 |
| 処理落ちの入力 | `FrameStallDropsActionsAndKeepsOrderedKeyState`、`FrameStallDropsMenuClickButKeepsInputAtNewBoundary` |
| AI の投票とログ上限 | `AiVotingVariesWithSeedAndCanEjectAnotherImpostor`、`AiVotesOnlyForLivingPlayers`、`RepeatedMeetingSpeechFitsInOneView` |
| 画面遷移・フォーカス喪失 | `TitleToMatchAndPause`、`FocusLossPauses` |
| 保存往復と途中切断拒否 | `RoundTrip`、`EveryTruncationRejected` |
| 操縦役の完走と保存・実入力 | `PilotFinishesMatch`、`PlayabilityCheck`、`PilotFinishesMatchInTheRealScene`、`RealKeyboardInput`、`RecordSurvivesReload` |
| 保存の失敗・復旧と通信の共存 | `SaveRegressionTests`・`SaveProtectionTests`・`StoreExceptionTests`・`NetRecordTests`・`SaveFileTests`・`SaveModelTests`、PlayMode の `RealUdpMatchSurvivesStoreExceptions` など |
| 描画（頂点カラー・シェーダー）・音声リセット | `BoardIsDrawnWithVertexColors`、`AudioResetReplacesGeneratedToneOncePerFrame` |
| 設定検証・フォルダ識別子 | `ConfigValidation`、`IdMatchesProjectFolder` |

## 096〜100 の再発防止チェック（PR 前）

| 項目 | 判定 | 根拠・メモ |
|---|---|---|
| **数値範囲** | 不足 | `ConfigValidation` は `PlayerCount` と `MeetingTicks` のみ確認。他項目の上下限・長時間経過・外部入力の極端値は未検証 |
| **移動経路** | 該当なし | 部屋番号（0〜5）の離散移動であり、連続移動や衝突掃引を持たない |
| **生成音** | 既存テストで足りる | `AudioResetReplacesGeneratedToneOncePerFrame` で音声構成変更時の古いクリップ破棄と再生成を確認済み |
| **処理落ち** | 確認済み | 飛ばした区間の単発操作・クリックを破棄し、押下と解放の保持状態を順に反映。補正の二重適用と区間終端の入力も回帰テストで確認 |
| **入力の世代** | 確認済み | メニューは `SaveProtectionTests`（同じ Tick・連打・長押し・フォーカス喪失・古いボタン）と `NetRecordTests`（受信で画面や項目が変わる場合） |
| **保存失敗** | 確認済み | 失敗・保留・破損・例外と復旧、既存の記録の保護を `SaveProtectionTests`・`StoreExceptionTests`・`SaveModelTests` で確認 |
| **完走の判定** | 既存テストで足りる | `PilotFinishesMatchInTheRealScene` で結果画面と HUD 本文を、`RecordSurvivesReload` で `MemorySaveStore` からの読み戻しを確認（ただし `Pilot.Finish` 自体は保存領域を直接照合しない） |
| **復元時の不変条件** | 確認済み | 正しいチェックサムを付けた範囲外・欠落の拒否を `SaveFileTests` の `InvalidRecordIsKept` で確認 |
| **設定と実装** | 不足 | `DeductionConfig.Validate` と `Playability.Check` はあるが、全項目の上下限や `DeductionSettings` との突き合わせは未検証 |
| **状態の複製** | 不足 | `HashTracksTaskProgressAndVoteTargets` と `HashTracksSeenActionsRegardlessOfInsertOrder` で状態ハッシュを、`HudUpdatesPartialTaskAndEqualLengthLog` で HUD を確認。権威状態を復元する複製は未検証 |

## 今後の確認項目

- LAN の別端末でのホスト／参加接続と切断・再参加。実通信の検証は localhost で行い、結果の欠落・遅延・重複は App の回帰テストで再現した。
- 会議・投票フェーズの実プレイ（定型文発言・投票・追放・時間調整・キルクールダウン・音量）。
- 行動画面の左上 HUD 下にある空の丸角領域や、6 部屋の番号・名称表示の分かりやすさ。
