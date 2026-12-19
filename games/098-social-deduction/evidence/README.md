# 098 正体隠匿対戦 検証記録

Unity 6000.6.9f1 の Windows x64 ビルドで撮影。固定シード 1、1280×720、JPEG 品質 85。同じビルドで 2 回撮影し、JPEG 5 枚の SHA-256 がすべて一致した。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261219T100330Z-415d63f0/manifest.json)
- ビルド GUID は `317f5c91d8c3433cbb30a9138480dead`。ビルドは終了コード 0。Unity CLI のライセンス検証警告が出たが、生成したプレイヤーは起動し、撮影台本を完走した。

## 画面

撮影台本（`DeductionCapture`）は保存領域をメモリに差し替え、AI 対戦を決着まで進めながら撮る。固定シード 1 の通しプレイで 5 枚を撮影した。

- [タイトル](captures/28b358e61c222f44/00-title.jpg)
- [あそびかた](captures/28b358e61c222f44/01-howto.jpg)
- [行動](captures/28b358e61c222f44/02-Action.jpg)
- [会議](captures/28b358e61c222f44/03-Meeting.jpg)
- [結果](captures/28b358e61c222f44/05-result.jpg)

## 自動検証

`dev lint 098`・`dev check 098` 通過。.NET は Core 13/13・App 19/19、Unity は EditMode 63/63（Core 13・App 19・`SaveText` 21・`TileMotion` 10）・PlayMode 23/23（`DeductionSceneTests` 7・`EvidencePublisherTests` 16）。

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
| 描画（頂点カラー・シェーダー）・音声リセット | `BoardIsDrawnWithVertexColors`、`AudioResetReplacesGeneratedToneOncePerFrame` |
| 設定検証・フォルダ識別子 | `ConfigValidation`、`IdMatchesProjectFolder` |

## 096〜100 の再発防止チェック（PR 前）

| 項目 | 判定 | 根拠・メモ |
|---|---|---|
| **数値範囲** | 不足 | `ConfigValidation` は `PlayerCount` と `MeetingTicks` のみ確認。他項目の上下限・長時間経過・外部入力の極端値は未検証 |
| **移動経路** | 該当なし | 部屋番号（0〜5）の離散移動であり、連続移動や衝突掃引を持たない |
| **生成音** | 既存テストで足りる | `AudioResetReplacesGeneratedToneOncePerFrame` で音声構成変更時の古いクリップ破棄と再生成を確認済み |
| **処理落ち** | 確認済み | 飛ばした区間の単発操作・クリックを破棄し、押下と解放の保持状態を順に反映。補正の二重適用と区間終端の入力も回帰テストで確認 |
| **入力の世代** | 不足 | `DeductionFlow` に `_screenVersion` と `_stale` は実装されているが、同一 Tick の追加入力や押しっぱなしの負例テストがない |
| **保存失敗** | 不足 | `DeductionFlow` に `_savePending`・`_saveReadNotice` による保護と再保存は実装されているが、失敗・復旧・既存セーブ保護のテストがない |
| **完走の判定** | 既存テストで足りる | `PilotFinishesMatchInTheRealScene` で結果画面と HUD 本文を、`RecordSurvivesReload` で `MemorySaveStore` からの読み戻しを確認（ただし `Pilot.Finish` 自体は保存領域を直接照合しない） |
| **復元時の不変条件** | 不足 | `SaveCodec` は `0..MaxWins` とチェックサム・指紋を検査するが、正しいチェックサムを付けた範囲外値や指紋不一致のテストがない |
| **設定と実装** | 不足 | `DeductionConfig.Validate` と `Playability.Check` はあるが、全項目の上下限や `DeductionSettings` との突き合わせは未検証 |
| **状態の複製** | 不足 | `HashTracksTaskProgressAndVoteTargets` と `HashTracksSeenActionsRegardlessOfInsertOrder` で状態ハッシュを、`HudUpdatesPartialTaskAndEqualLengthLog` で HUD を確認。権威状態を復元する複製は未検証 |

## 今後の確認項目

- LAN の別端末でのホスト／参加接続と切断・再参加。実通信の検証は localhost で行い、結果の欠落・遅延・重複は App の回帰テストで再現した。
- 会議・投票フェーズの実プレイ（定型文発言・投票・追放・時間調整・キルクールダウン・音量）。
- 行動画面の左上 HUD 下にある空の丸角領域や、6 部屋の番号・名称表示の分かりやすさ。
