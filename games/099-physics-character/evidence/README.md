# 099 GRIP CLIMBER 検証記録

## Windows ビルドと撮影

Unity 6000.6.9f1 の Windows x64 プレイヤー。撮影台本は保存先をメモリに差し替え、状態機械を進めながら各区間のポーズを固定する。

ビルド GUID は `475c888f852048b6b0c8dd6204bd93df`。終了コード 0。Unity CLI のライセンス検証警告が出たが、プレイヤーは起動した。固定シード 1・1280×720・JPEG 品質 85 で同一ビルドを 2 回撮影し、6 枚の SHA-256 と画像世代が一致した。

- [公開中の画像世代と撮影記録](current.json)
- [撮影マニフェスト](runs/20261219T114906Z-b860d5a9/manifest.json)
- [タイトル](captures/45f747c5df600a0e/00-title.jpg)
- [あそびかた](captures/45f747c5df600a0e/01-howto.jpg)
- [①運搬：箱をスイッチへ](captures/45f747c5df600a0e/02-section0.jpg)
- [②登攀：壁を登れ](captures/45f747c5df600a0e/03-section1.jpg)
- [③ゴール台へ](captures/45f747c5df600a0e/04-section2.jpg)
- [クリア](captures/45f747c5df600a0e/05-result.jpg)

## 自動検証

`dev lint 099` と `dev check 099` が通過。Windows の .NET ビルドは警告 0 件。Core 10/10、App 15/15。Unity EditMode 116/116（Core 10、App 15、共通パッケージ 91）、PlayMode 31/31（実シーン 15、証跡公開 16）。

| 確認項目 | テストと結果 |
|---|---|
| 手を離すと Joint が解放される | `ReleaseFreesJoint`、`GripCreatesAndReleasesJoint` |
| 取っ手の消滅と過伸長 | `VanishedTargetReleasesWithoutException`、`OverStretchReleases`、`DestroyedTargetReleasesJoint` |
| 暴走時の復帰 | `RunawayDetectionBoundaries`、`SafeResetReleasesAllAndReturnsCheckpoint`、`RunawayBodyReturnsToCheckpoint` |
| 登攀時の胴体の上昇 | `FixedWallGripLiftsTheBody`。物理ステップ 0.02 秒で固定取っ手を掴み、胴体が高さ 1.05 m から 2.4 m 以上まで上がることを確認 |
| 進行と保存 | `SectionsInOrderAndFinish`、`PausedRunCanBeAbandonedAndRestartsFromTheEntrance`、`ResultIgnoresDuplicateGoalAndRematchStartsFresh`、`PilotCompletesInTheRealScene`、`RealKeyboardInput`、`RecordSurvivesReload` |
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
| 処理落ち | `FrameStallDropsSkippedPressReleaseAndClick` で飛ばした区間のメニュー押下・解放・クリックと、その後の操作を確認。物理操作への影響は試遊項目 |
| 入力の世代 | `TransitionRejectsQueuedConfirmFromPreviousScreen` で同一 Tick の旧画面入力を確認。リセットをまたぐ掴みボタン長押しは試遊項目 |
| 保存失敗 | `FinalWriteFailureCanBeRetriedAndReloaded` で既存記録を残し、結果画面の再試行後にベストタイム・通算回数を読み戻す |
| 完走の判定 | `PilotCompletesInTheRealScene` で結果画面・HUD、`KeyboardAndMouseCompleteThePhysicalCourse` で実シーンのゴールと保存の読み戻しを確認 |
| 復元時の不変条件 | `SignedContradictionOrOutOfRangeIsRejected` で署名済みの不正値、`EveryTruncationRejected` で途中切断を拒否 |
| 設定と実装 | `ConfigValidation` とビルド前のシーン・設定検証を実行。設定全体の上下限での物理操作は未計測 |
| 状態の複製 | 状態ハッシュに対象 ID・復帰回数・安全判定の設定を含めた。掴みの左右表示を追加。複製機能は使っていない |

## 試遊で確認すること

- `dev run 099` で人が通しプレイし、視点、手の届き方、持ち替え、音量を確認する。
- 掴んだままのチェックポイント復帰と再挑戦を試し、入力と表示が戻るかを確認する。
