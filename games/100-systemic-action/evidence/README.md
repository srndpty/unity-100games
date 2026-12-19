# 100 ELEMENT SHRINE 検証記録

## Windows ビルドと撮影

Unity 6000.6.9f1 の Windows x64 プレイヤーを起動して撮影した。台本は記録先をメモリに差し替え、ユニティちゃん、火・水・風・電気の作用、扉の開放、2解法を記録した結果画面を撮る。

- [画像世代と撮影記録](current.json)
- [撮影記録](runs/20261219T211755Z-1878d2af/manifest.json)
- [タイトル](captures/1649ed1be99a88d8/00-title.jpg)
- [あそびかた](captures/1649ed1be99a88d8/01-howto.jpg)
- [祠の入口](captures/1649ed1be99a88d8/02-entrance.jpg)
- [足元から前方へ風を放つ](captures/1649ed1be99a88d8/02b-free-wind.jpg)
- [金属箱から通電](captures/1649ed1be99a88d8/03-electric.jpg)
- [水で板が浮き上がる](captures/1649ed1be99a88d8/04-water.jpg)
- [橋を渡ると開いた扉の先に祭壇が見える](captures/1649ed1be99a88d8/05-open.jpg)
- [橋が燃える](captures/1649ed1be99a88d8/06-burning.jpg)
- [風で板が動く](captures/1649ed1be99a88d8/07-wind.jpg)
- [水路を通電し、浮いた板を渡る](captures/1649ed1be99a88d8/08-floating.jpg)
- [祭壇に到達、2解法を記録](captures/1649ed1be99a88d8/09-result.jpg)

同一ビルドで2回撮影し、JPEG 11枚の SHA-256 が一致した。Unity CLI はライセンスクライアントの検証メッセージをエラーとして報告した。Unity エディターのビルド結果は Success で、生成物を起動して撮影した。

## 自動検証

`dev lint 100`、`dev check 100`、`dev test 100` が通過。Windows の .NET は Core 13/13・App 16/16、Unity EditMode は 120/120、PlayMode は 30/30（実シーン 14、証跡公開 16）。

| 項目 | テストと結果 |
|---|---|
| 素材の作用 | `WoodBurnsMetalDoesNot`、`WaterExtinguishesAndWoodFloats`、`ElectricConductsThroughMetalAndWaterNotWood`、`WindSpreadsFireAndMovesLightObjects` |
| 作用通知 | `ImpactsReportNoChangeAndActualChainSource`。無効な作用の理由と連鎖元を確認 |
| 照準と演出 | `AimRejectsBlockedDistantAndInactiveTargets`、`CastEffectsAreConsumedOnceAndClearedWithRun`。遮蔽・距離・消滅で照準を拒否し、演出が重複せず再戦で消えることを確認 |
| 操作の追加 | `PauseRestartClearsShrineAndPendingPresentation`、`JumpFromGroundAndIgnoreASecondPressInMidair`、`EmptyWindCastDoesNotChangeMaterials`。やり直しで仕掛けが戻り、開始時は接地した待機姿勢で、空中で再ジャンプせず、空撃ちは演出だけが発生することを確認 |
| 2段階の通電 | `ShrineSolutionA_BridgeAndMetalContact`、`ShrineSolutionB_BurnBridgeFloatPlankWaterConduct`。箱または水路を通電し、対岸の接点を起動して扉を開く。箱を通電した直後は扉・水路・反射板に電気が流れない |
| 循環と設定値 | `ChainDoesNotRunAwayInCycle`、`ConfigValidation` |
| 物理・属性の同期 | `BurningChangesVisualAndBurnedOutHides`。燃焼の表示を読み、燃え尽き時に衝突を持つ GameObject が無効になることを確認 |
| 2 解法の通し | `KeyboardCompletesBothPhysicalRoutes`。物理ステップ 0.02 秒の実シーンで、橋を渡ったあとに燃やす場合、橋を燃やして板を渡る場合、橋を残して板を渡る場合を検証。足場の記録、結果画面、保存内容を照合 |
| 復帰と詰みの案内 | `FallingDiscardsPendingCrossingAndRestartRestoresFooting`。渡河中の記録を破棄し、両方の足場が焼失した際にやり直しを案内する。再挑戦で足場は初期状態に戻る |
| 風での延焼と板の焼失 | `WindSpreadsFireAndMovesLightObjects`、`WetBridgeResistsFireFromTorchInWind`、`DousedPlankSurvivesButBurnedOutPlankLosesItsLift`。火だけでは広がらず、風で燃焼中の木から延焼し、濡れた木には着火しない。焼失した板はリフトの条件から外れる |
| 元素の発動時刻 | `CastTimingDoesNotDependOnFrameGrouping`。フレームをまとめても着火直前の Tick は燃焼に含まれず、燃え尽きた後の水で橋が復活しないことを確認 |
| タイトル復帰 | `ReturningToTitleRestoresInitialScene`。橋を焼き、扉を開け、プレイヤーと金属箱を移動した後、タイトルと「あそびかた」が初期状態に戻ることを確認 |
| 処理落ち | `StalledFrameDropsOldMenuOperation`。飛ばした区間の押下・解放・クリックが遅れて発火しないことを確認 |
| 途中終了と復帰入力 | `AbandonedRunDoesNotKeepMechanismState`、`FallingRequiresHeldMovementToBeReleased`。再挑戦で仕掛けが初期化され、落下復帰で保持していた移動キーが離すまで無効であることを確認 |
| 生成音 | `AudioResetReplacesGeneratedTone`。出力構成変更時に古いクリップが破棄され、新しいクリップが作られることを確認 |
| 保存失敗と復元 | `RecordsDistinctRoutesAndRetriesFailedFinalSave`、`SignedContradictoryRouteRecordIsRejected`、`EveryTruncationRejected`。最終書き込みの失敗からの再試行、解法の重複、通算と解法の矛盾を確認 |

## 096〜100 の再発防止チェック

処理落ち、保存失敗、完走、復元の不変条件、主な設定境界を上記のテストで確認した。状態ハッシュには燃焼残り時間、浮遊、風による移動、連鎖先の並びを追加した。フォーカス喪失時は物理を止める。入力順の全組み合わせと設定範囲全体での物理操作は未計測。

2026-12-20 に人による試遊と動作承認を確認した。
