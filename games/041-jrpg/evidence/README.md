# 041 検証記録

2026-11-26 実施。自動検証を一通り通し、状態を「検証待ち」として記録した。レビュー対応（ダメージ式・重みと報酬の合計・セーブ I/O）の後に再撮影した。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint | 成功 |
| dev check | 成功（警告 0） |
| dev test | 成功。Core 22/22、App 7/7 |
| Unity EditMode | 91/91（IntGeometry 52、TileMotion 10、Core 22、App 7。Mono） |
| Unity PlayMode | 24/24（実シーン E2E 8、共通の証跡公開 16） |
| Windows ビルド | 成功、StandaloneWindows64 |
| ビルド起動 | dev capture で起動・全 15 場面撮影・正常終了 |
| 証跡 | JPEG 品質 85、15 枚 |
| 撮影再現 | 同一ビルド `b7c30a0ec8af4102b734d3b61b9c168e` の連続 2 回で 15 枚すべての SHA-256 が完全一致。画像世代 `fe9cf2cce37ade99`。撮影 ID `20261125T202042Z-cdd01810` と `20261125T202115Z-206b6e10` |
| 固定ハッシュ | 操縦役のシード 1 完走（2,448 Tick・218 歩・14 戦、データ指紋 `0xAF9AE773`）の最終状態ハッシュ `0x87AC4C76` が .NET・Mono・実機撮影の 3 環境で一致 |
| 性能 | フィールド定常進行 180 Tick：Core の Step p95 0.000 ms、描画の更新 p95 0.017 ms。描画フレームの GC 割り当て増分は 24 フレーム中 0 フレーム（4096 バイトを割り当てた確認フレームは 5368 バイトとして検出）。Unity エディタのバッチ実行、Mono、`ProfilerRecorder` の「GC Allocated In Frame」 |

撮影の台本（`EmberlockCaptureScenario`）は隔離したセーブ領域（メモリ）を使い、シード 1 と Tick 進行だけで全 16 場面を決定的に撮影する。

上の表は、完成した時点の記録として残している。

## 保存領域を共通版に替えた後（2026-12-25）

独自の保存領域を `com.games100.save-text` に替え、読めない・壊れたセーブを教会の「いのる」で無断で上書きしないようにした。保存形式とゲームの規則は変えていない。

| 項目 | 結果 |
|---|---|
| dev test | 成功。Core 22/22、App 196/196 |
| Unity EditMode | 677/677（ほかに、手で流す全件の照合 2 件を飛ばす。パッケージ 459・Core 22・App 196） |
| Unity PlayMode | 31/31（実シーン 10、共通の仮想キーボード 21） |
| Windows ビルド | 成功 |
| 撮影再現 | 同一ビルド `28cb32f9791c43068ef27bcac85d1074` の 2 回の撮影で 16 枚の SHA-256 が一致した。公開しているのは 2 回目（撮影 ID `20261225T044844Z-cb50055a`、画像世代 `3d9c4df9edf6ccb6`、[最新の記録](current.json)）。画像の重複はない |
| 前の画像との比較 | 前の世代 `fe9cf2cce37ade99` の 15 枚とバイト単位で一致した。増えたのは上書きの確認（16）だけ。レビュー対応の前のビルド `5ec3ad5aa2ab4721b90e93b2b992326b` の 16 枚とも一致した |
| 保存先 | 撮影の最初に、隔離した保存先から読んだことを台本が確かめた |
| 保存形式 | 修正の前後のコードで同じ状態を書いた 336 ファイルがバイト単位で一致し、5,863 件の読み込みの判定（受理・拒否の理由）も一致した |

## 保存と入力の修正（B-4.5a-4、F24、2026-12-26、レビュー対応済み）

画面が替わる前に受け取ったキーを、替わった後の画面に当てないようにした。保存形式とゲームの規則は変えていない。

| 項目 | 結果 |
|---|---|
| dev lint / check | 成功 |
| dev test | Core 22/22、App 268/268 |
| Unity EditMode | 755/755（ほかに手動の 2 件を飛ばす。パッケージ 465・Core 22・App 268） |
| Unity PlayMode | 32/32（実シーン 11、共通の仮想キーボード 21） |
| Windows ビルド | 成功（Build GUID `ccbb7dcc7b96411381809dabfbc014bc`） |
| 変異 | 10 通りを全て検出 |
| 撮影再現 | 同一ビルドの 2 回の撮影で 16 枚の SHA-256 が一致した。公開しているのは 2 回目（撮影 ID `20261225T174607Z-1bbbf250`、[最新の記録](current.json)）。画像の重複はない |
| 前の画像との比較 | 前の公開画像（世代 `3d9c4df9edf6ccb6`）の 16 枚とバイト単位で一致した。世代は変わらない |

## 画面

| 01. タイトル | 02. あそびかた | 03. 灯守りの町（フィールド） |
|---|---|---|
| ![タイトル](captures/3d9c4df9edf6ccb6/01_title.jpg) | ![あそびかた](captures/3d9c4df9edf6ccb6/02_howto.jpg) | ![灯守りの町](captures/3d9c4df9edf6ccb6/03_town_field.jpg) |

| 04. よろず屋（購入・即時装備差分） | 05. 灯の教会（セーブ完了） | 06. 坑道 B1F（宝箱取得） |
|---|---|---|
| ![よろず屋](captures/3d9c4df9edf6ccb6/04_shop_equip.jpg) | ![教会セーブ](captures/3d9c4df9edf6ccb6/05_church_save.jpg) | ![宝箱取得](captures/3d9c4df9edf6ccb6/06_dungeon_chest.jpg) |

| 07. 通常戦闘（コマンド選択） | 08. 呪文ダメージ演出 | 09. レベルアップ表示 |
|---|---|---|
| ![戦闘コマンド](captures/3d9c4df9edf6ccb6/07_battle_command.jpg) | ![呪文ダメージ](captures/3d9c4df9edf6ccb6/08_battle_spell_hit.jpg) | ![レベルアップ](captures/3d9c4df9edf6ccb6/09_level_up.jpg) |

| 10. MP 不足グレーアウトと拒否表示 | 11. 全滅後の教会復帰（所持金半減） | 12. 焔鎖の魔将ヴァルグ戦 |
|---|---|---|
| ![MP不足](captures/3d9c4df9edf6ccb6/10_battle_mp_shortage.jpg) | ![全滅教会復帰](captures/3d9c4df9edf6ccb6/11_wipeout_church.jpg) | ![ボス戦](captures/3d9c4df9edf6ccb6/12_boss_valug.jpg) |

| 13. エンディング | 14. 冒険の記録（リザルト） | 15. 破損セーブ検知タイトル |
|---|---|---|
| ![エンディング](captures/3d9c4df9edf6ccb6/13_ending.jpg) | ![リザルト](captures/3d9c4df9edf6ccb6/14_result.jpg) | ![破損セーブ検知](captures/3d9c4df9edf6ccb6/15_title_corrupt_save.jpg) |

| 16. セーブの上書きの確認 |
|---|
| ![上書きの確認](captures/3d9c4df9edf6ccb6/16_church_overwrite.jpg) |
