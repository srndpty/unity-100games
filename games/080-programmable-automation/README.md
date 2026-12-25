# 080. プログラマブル自動化（シンクロ工房 / SynchroKobo）

命令列 DSL を決定論的シミュレータで実行し、複数ボット間の衝突（同時占有・すれ違い・配置競合）と `SYNC` 同期を解決して素材を運搬・加工・組立する 2D 自動化パズル。

## 実行環境・ビルド情報

- **Unity バージョン**: `6000.6.9f1 (8c45277fb9c5)`
- **対象プラットフォーム**: Windows (`StandaloneWindows64`)
- **入力方式**: マウス（UI Toolkit ボタン・`TextField`・スライダー）＋キーボード（`Enter`/`Space`: 開始、`Escape`: 戻る/閉じる、`F5`: 実行/停止、`←`/`→`: 1 歩戻/進）
- **起動方法**:
  - ビルド済み実行ファイル：`dev run 080`
  - ビルド作成：`dev build 080`
  - 証跡撮影：`dev capture 080`

## 採用ルール（固定仕様）

### 設備と盤面（整数グリッド `Vec2i`）

| 設備 | 挙動 |
|---|---|
| 床 (`Floor`) | 通行・一時置き可能（1 マス最大 1 アイテム） |
| 壁 (`Wall`) | 進入不可 |
| 供給口 (`IN`) | 指定品種の素材を供給。空きなら初期配置および毎サイクル末に自動補充 |
| 加工機 (`PROC`) | 対応素材を `DROP` すると即座に加工後アイテムへ変換 |
| 組立機 (`COMB`) | 1 つ目の素材を保持し、有効レシピを成す 2 つ目の素材を `DROP` すると完成品へ合成。対象外の重複 `DROP` は `CellOccupied` |
| 納品口 (`OUT`) | 期待品種を `DROP` すると納品 +1。誤品種は `WrongOutput`。全 `OUT` が目標個数に達するとクリア |

### 命令列 DSL（1 行 1 命令、`#` 以降コメント、末尾で自動ループ）

| 命令 | 略記 | 動作 |
|---|---|---|
| `UP` / `DOWN` / `LEFT` / `RIGHT` | `U` / `D` / `L` / `R` | 隣接マスへ 1 マス移動（保持アイテム同伴） |
| `GRAB` | `G` | 足元のアイテムを掴む |
| `DROP` | `P` | 保持アイテムを足元へ置く（加工・組立・納品） |
| `WAIT` | `W` | 1 サイクル待機 |
| `SYNC` | `S` | 全アクチュエータが `SYNC` に到達するまで待機し、揃ったサイクルで一斉に次命令へ進む |

### 1 サイクルの決定論的同時更新

1. 命令読出（空プログラムは暗黙の `WAIT`）
2. `SYNC` 同期判定（全員 `SYNC` なら同期成立、一部のみなら待機）
3. 移動検証・一斉移動（盤外 `OutOfBounds`・壁 `WallCollision`・同時占有 `CellConflict`・すれ違い `SwapConflict` を同時判定）
4. `GRAB` / `DROP` 実行（移動検証により全機体の足元マスが相異なる不変条件を保証）
5. 供給口補充
6. PC 更新・勝利判定・ステップ上限判定（既定 120 サイクル超過で `StepLimitExceeded`）および `ExecutionTrace` 記録

### スコアと 5 問構成

- **スコア**: クリア（★1）＋ 速度 `Cycles <= ParCycles`（+★1）＋ 手数 `TotalOps <= ParOps`（+★1）
- **5 問**: P01 基礎搬送（1 台）、P02 精錬ライン（1 台）、P03 交差レーン（2 台）、P04 二段加工リレー（2 台）、P05 同期組立工場（2 台）

## アーキテクチャ・設計境界

- **`Game.Core`**（Unity 非依存）: `ProgramParser`（DSL 解析）、`Simulator`（同時更新・衝突/同期解決）、`ExecutionTrace`（不変履歴＋`StateHash`）、`PuzzleCatalog`（5 問・参照解・段階ヒント）、`AutomationProgress`（編集中ソースと最良解を分離保存し、ロード時に最良解を再パース・再実行して改ざん検出）。
- **`Game.App`**（Unity 非依存）: `AutomationFlow`（画面遷移・事前生成トレースのカーソル再生・戻り先付きモーダル・既存のセーブの保護と復旧）、`Texts`、`Pilot`、`Playability`。
- **`Game.Unity`**: `AutomationStage`（2D Prefab 描画・衝突赤枠）、`AutomationHud`（`PanelRenderer`＋暗色 `TextField`＋パレット＋ハイライト行リスト）、`AutomationAudio`（プロシージャル矩形波）、`AutomationCaptureScenario`（9 場面証跡撮影）、`Editor/AutomationSceneBuilder`・`Editor/AutomationBuildCheck`（ビルド前検証）。
- **使用共通パッケージ**: `com.games100.int-geometry` (`Vec2i`), `com.games100.tile-motion` (`StateHash`), `com.games100.save-text` (`SaveLines`, `SnapshotSave<T>`, `ISaveStore`, `FileSaveStore`, `MemorySaveStore`)。

### セーブ

- 編集中の命令・クリア・最良の解を、クリアしたときと一覧へ戻るときに保存する（`synchro-kobo-save.txt`）。
- **既存のセーブを確かめずに失わない**（`SnapshotSave<T>` と `OverwriteTicket`）：
  - 読めない・壊れた・消えた・後から現れたセーブがある間は、保存も削除もしない。壊れた・消えたことと、読めない（ほかのプログラムが使用中・大きすぎる）ことは区別し、読めないままなら作り直せない。
  - 「作り直す」を選ぶと、まず読み直す。正常に読めたら、書かずにそのまま使う。壊れている・消えているときだけ、確認画面を開く。
  - 確認画面の既定は「やめる」。開いてから 0.5 秒は決定を受け付けない（「やめる」はすぐ効く）。決めた時点でもう一度読み直し、確かめた相手から変わっていたら書かない。許可は 1 回だけで、書き込みに失敗したら確かめ直す。
  - 遊んでいる途中で別のセーブが見つかったら、今の進行と分けて持ち、「見つかったセーブを使う」「今の進行で上書きする」を選ぶ。選ぶまで、どちらも変えない。「使う」は、決めた時に 1 回だけ読み、確かめたセーブと同じときだけ引き継ぐ（`TryTakeConfirmed`）。変わっていたら今の進行を残し、確かめ直す。
- ファイルの上限は 6,293,604 バイト（`AutomationProgress.MaxFileBytes`）。設定の上限いっぱいの下書きと最良の解を 8 台ぶん、最も長い書き方（`\uXXXX`・CRLF・UTF-32・BOM）で書いた大きさから求める。超えたファイルは中身を読まずに断り、守る。

## 未実装範囲（Out of scope）

- 汎用 3D CAD・回転アーム幾何学
- ユーザー共有問題・外部ランキング・課金・実績
- 縦長・正方形画面向けのレイアウト切替（横長 16:9 基準）
