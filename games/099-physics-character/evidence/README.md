# 099 GRIP CLIMBER 検証記録

## Windows ビルドと撮影

Unity 6000.6.9f1 の Windows x64 プレイヤー。撮影台本は保存先をメモリに差し替え、状態機械を進めながら各区間のポーズを固定する。

ビルド GUID は `cf11e079daf643089fb6877d7e9c0bf3`。終了コード 0。Unity CLI のライセンス検証警告が出たが、プレイヤーは起動した。固定シード 1・1280×720・JPEG 品質 85 で同一ビルドを 2 回撮影し、6 枚の SHA-256 と画像世代が一致した。

復旧処理を共通の `TallyRecovery<T>` に移した後に撮り直した（2026-12-25）。画像世代は変わらず、全ての画像が移す前とバイト単位で同じ。

復旧メニューを共通の `RecoveryMenu` に移した後にも撮り直した（2026-12-25）。全ての画像が移す前とバイト単位で同じ。

前の世代（`b1e3d733d3ddc5f2`）とは、2 枚（あそびかた・クリア）がバイト単位で同じ。残る 4 枚は、58〜123 画素だけが最大 6（255 段階）違う。移行前のコードの起動時の保存先をメモリに替えるだけで今の画像と一致したので、差の原因は、前の撮影が起動時に本物のセーブを読んでいたこと（F16）。今は撮影の始めから読まない。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261225T020813Z-321b779e/manifest.json)
- [タイトル](captures/b9eca4e5f0f74fc8/00-title.jpg)
- [あそびかた](captures/b9eca4e5f0f74fc8/01-howto.jpg)
- [①運搬：箱をスイッチへ](captures/b9eca4e5f0f74fc8/02-section0.jpg)
- [②登攀：壁を登れ](captures/b9eca4e5f0f74fc8/03-section1.jpg)
- [③ゴール台へ](captures/b9eca4e5f0f74fc8/04-section2.jpg)
- [クリア](captures/b9eca4e5f0f74fc8/05-result.jpg)

## 自動検証

`dev lint 099` と `dev check 099` が通過。Windows の .NET ビルドは警告 0 件。Core 10/10、App 238/238（ほかに、手で流す参照モデルの照合 1 件）。Unity EditMode 590/590（Core 10、App 238、共通パッケージ 342。ほかに手で流す 3 件）、PlayMode 56/56（実シーン 35、共通の入力補助 21）。

| 確認項目 | テストと結果 |
|---|---|
| 手を離すと Joint が解放される | `ReleaseFreesJoint`、`GripCreatesAndReleasesJoint` |
| 取っ手の消滅と過伸長 | `VanishedTargetReleasesWithoutException`、`OverStretchReleases`、`DestroyedTargetReleasesJoint` |
| 暴走時の復帰 | `RunawayDetectionBoundaries`、`SafeResetReleasesAllAndReturnsCheckpoint`、`RunawayBodyReturnsToCheckpoint` |
| 登攀時の胴体の上昇 | `FixedWallGripLiftsTheBody`。物理ステップ 0.02 秒で固定取っ手を掴み、胴体が高さ 1.05 m から 2.4 m 以上まで上がることを確認 |
| 進行と保存 | `SectionsInOrderAndFinish`、`PausedRunCanBeAbandonedAndRestartsFromTheEntrance`、`ResultIgnoresDuplicateGoalAndRematchStartsFresh`、`PilotCompletesInTheRealScene`、`RealKeyboardInput`、`RecordSurvivesReload` |
| 記録の保護と復旧 | `SaveRegressionTests`・`SaveProtectionTests`・`StoreExceptionTests`・`SaveFileTests`・`SaveModelTests`。実シーンでは `HeldEnterRetriesALockedFileOnce`（一時フォルダのロックした実ファイルと実キー）、`RepeatedPointerClicksActOnce`、`LateClickOnAnOldButtonDoesNothing`、`LongReasonsKeepEveryItemUsable`、`StoreExceptionAtTheGoalStillFinishesTheRun` |
| 保存先の隔離 | `FirstReadUsesTheIsolatedStore`。最初の読み込みから差し替えた保存先を使い、差し替えを忘れてもバッチ実行ではファイルを使わない |
| ポーズ・フォーカス喪失 | `PausePreservesBodyPositionDuringClimb`、`PausePreservesCarriedBoxAndReconcilesReleasedButton`、`FocusLossDoesNotDropClimber`。実時間で待ち、剛体と Joint の保持、解放したボタンの再開時反映、物理時計の復元を確認 |
| ジャンプとゴール | `JumpCannotRepeatUntilLanding`、`GoalRequiresLandingOnTopAndRecordsOnce`。上昇中の連打、空中・側面でのゴール、着地でのクリアと二重加算を確認 |
| 箱の復帰 | `FallingBoxReleasesOnlyItsOwnGripAndDoesNotLaunchTheHand`。箱の Joint が外れ、別の取っ手の Joint が残り、箱と手が急加速しないことを確認 |
| 入力による物理完走 | `KeyboardAndMouseCompleteThePhysicalCourse`。タイトルから仮想キーボード・マウスだけで開始し、箱を両手で運搬、左右交互に持ち替え、ゴール台に移って着地する。結果画面と保存記録を照合 |

## 096〜100 の再発防止チェック

| 項目 | 結果 |
|---|---|
| 数値範囲 | `RunawayDetectionBoundaries` で位置・速度の許容境界、座標の負側、NaN・無限大を確認 |
| 移動経路 | PhysX の接触を使用。運搬・壁・ゴールの連続操作は `KeyboardAndMouseCompleteThePhysicalCourse` で確認 |
| 生成音 | `AudioResetReplacesGeneratedTone` で構成変更時の旧クリップ破棄と再生成を確認 |
| 処理落ち | `FrameStallDropsSkippedPressReleaseAndClick` で飛ばした区間の入力を確認。`ClearTimeCountsStalledFramesAndExcludesPause` で処理落ち分を含み一時停止分を除くクリアタイムと、保存したベストタイムを確認 |
| 入力の世代 | `TransitionRejectsQueuedConfirmFromPreviousScreen` で旧画面入力、`CheckpointRequiresHeldMovementKeysToBeReleased` で手動・自動復帰後に保持中の移動キーがそれぞれ離すまで無効であることを確認 |
| 保存失敗 | `FinalWriteFailureCanBeRetriedAndReloaded` で既存記録を残し、結果画面の再試行後にベストタイム・通算回数を読み戻す。読めない・壊れた・消えた・例外の場合は `SaveProtectionTests`・`StoreExceptionTests` |
| 完走の判定 | `PilotCompletesInTheRealScene` で結果画面・HUD、`KeyboardAndMouseCompleteThePhysicalCourse` で実シーンのゴールと保存の読み戻しを確認 |
| 復元時の不変条件 | `SignedContradictionOrOutOfRangeIsRejected` で署名済みの不正値、`EveryTruncationRejected` で途中切断を拒否 |
| 設定と実装 | `ConfigValidation` とビルド前のシーン・設定検証を実行。設定全体の上下限での物理操作は未計測 |
| 状態の複製 | 状態ハッシュに対象 ID・復帰回数・安全判定の設定を含めた。掴みの左右表示を追加。複製機能は使っていない |

## 完了時の確認範囲

- 仮想キーボードとマウスによる完走を確認し、2026-12-19 にユーザーの指示で完了とした。人による通し試遊と操作感の評価は未実施。
