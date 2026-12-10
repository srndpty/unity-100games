# 081. タクティカル FPS — BREACH RANGE

- **Unity バージョン**：`6000.6.9f1`（3D URP）
- **対象プラットフォーム**：Windows（`StandaloneWindows64`、16:9 横長固定）
- **状態**：検証待ち（試遊は `./dev.ps1 run 081`）

## 起動手順

```powershell
# ビルドして起動
./dev.ps1 build 081
./dev.ps1 run 081

# Core / App テスト（.NET）
./dev.ps1 lint 081
./dev.ps1 check 081
./dev.ps1 test 081

# Unity EditMode / PlayMode テスト
./dev.ps1 test 081 -Unity
./dev.ps1 test 081 -Unity -Mode PlayMode

# 証跡撮影
./dev.ps1 capture 081
```

## 操作

| 入力 | 動作 |
|---|---|
| `W / A / S / D` | 移動 |
| `Left Shift`（押し続け） | 静粛歩行（足音消し・移動拡散軽減） |
| マウス移動（補助：矢印キー） | 視点回転（Yaw / Pitch） |
| 左クリック（補助：`Space`） | 射撃（ピストルはセミオート、SMG / ライフルはフルオート） |
| `R` | リロード |
| `1 / 2` | メイン / サブ武器切替（購入中は `1`:ピストル / `2`:SMG / `3`:ライフル購入） |
| `Enter / Space` | タイトル開始・購入完了（即出撃） |
| `Esc / P` | 一時停止（マウスロック解除） |

## 採用ルール（固定仕様）

- **試合形式**：BO3（2 ラウンド先取・最大 3 ラウンド）。1 試合 = 1 シード（`RandomSeries` をプレイヤー拡散・敵拡散・敵 AI で分離）。
- **空間・時間**：60 Tick/秒の固定刻み。3D 整数座標（1m = 256 単位）。16 × 16 マスの小アリーナにフル壁（高さ 2.5m）と腰高カバー（高さ 1.1m）を配置。
- **武器 3 種**：
  - `P-09 ピストル`：無料・セミオート・装弾 12（予備無限）・胴 28 / 頭 70・反動小
  - `M-24 SMG`：`$1000`・フルオート高連射・装弾 24（予備 72）・胴 20 / 頭 48・横ブレ中
  - `R-47 ライフル`：`$2200`・フルオート・装弾 20（予備 60）・胴 36 / 頭 100・静止高精度だが縦反動と走り撃ち拡散が大
- **経済**：初期 `$800`、ラウンド勝利 `+$1500`、敗北 `+$1100`、撃破 `+$200`。生存時はメイン武器を持ち越し、倒されるとピストルへ戻る。
- **勝敗と敗北後遮断**：敵 3 体全滅でラウンド勝利、プレイヤー HP 0 または 60 秒経過で敗北（同 Tick は敗北優先）。`Combat` 以外および死亡後は射撃・リロードを完全に拒否する。

## 設計上の選択

- **射撃判定の二段階分離（中心課題）**：
  - `SightRaycast`：3D 整数スラブ法（Liang–Barsky）による純粋な幾何学的見通し判定。HUD の照準ターゲット表示と敵 AI の視覚に使用。
  - `Ballistics`：`RecoilState`（武器固有の連射反動パターンと減衰）＋移動/静止拡散＋決定論的乱数から実弾道方向を生成し、遮蔽物優先（$t_{\text{wall}} \le t_{\text{enemy}}$ で遮蔽命中）で頭部・胴体の部位別命中を解決。
- **敵 AI の知覚と戦術 FSM の分離**：
  - `EnemyPerception`（視覚・発砲音/足音の聴覚・被弾・味方コールアウト）と `EnemyBrain`（`Patrol` / `Investigate` / `Engage` / `TakeCover` / `Flank` / `Dead` の 6 状態 FSM）を分離。
- **情報境界**：`PlayerView` はカメラ視錐台（水平半角 52°・垂直半角 36°）内かつ遮蔽物なし（`SightRaycast.HasClearLineOfSight`）の敵のみを公開し、HUD・Unity 描画・自動操縦 `TacticalPilot` が同じ窓口を読む。`TacticalMatch.Enemies` も不変構造体 `EnemySnapshot` のみを公開する。
- **固定 Tick と入力合成仕様**：`TacticalFlow.Advance` は 1 Tick（`1/60` 秒）未満のフレームで受けた視点回転量（`YawDelta` / `PitchDelta`）と単発射撃押下（`FirePressed`）を次 Tick 実行まで蓄積・合算し、最初の 1 Tick で消費する。セミオート武器の連続発射ラッチは `FireHeld == false` の Tick で解除される。購入フェーズ出撃（`Space`）や一時停止解除時に押下中の射撃キーは、一度解放されるまで射撃入力へ流さない。

## 未実装範囲（Out of scope）

- 5 対 5 オンライン対戦、ヒーロー固有能力、しゃがみ姿勢、爆弾設置/解除、セーブ機能、複数マップ。

## 検証結果

- **Core テスト（.NET / Mono）**：11/11 合格（遮蔽越し命中不可・腰高カバー部位判定・視線/弾道分離・弾数/リロード整合・敗北後攻撃不可・武器 3 種反動差・AI 知覚と観測同値性・`PlayerView` 視錐台境界・拒否命令の原子性・決定論/Clone/設定検証・固定ハッシュ `0x2891981C` の .NET/Mono 一致）
- **App テスト（.NET / Mono）**：11/11 合格（画面遷移・フォーカス喪失停止・非有限時間拒否・サブ Tick 入力蓄積・セミオート押下解放・不変 `TacticalRules` 隔離・命令事後条件照合・`MatchId` リセットと実発砲追跡・操縦役複数ラウンド完走の固定ハッシュ `0x3FC21EA7` の .NET/Mono 一致・`Playability` 全 3 武器検証）
- **Unity EditMode**：92/92 合格（共通パッケージテスト含む）
- **Unity PlayMode**：20/20 合格（実シーン起動・キーボード操作・`Space` 出撃誤射抑止・操縦役完走 992 Tick・p50 = `0.164ms`・p95 = `0.427ms`・タイトル復帰一致・`ArenaStageView` と `ArenaMap` 照合）
- **Windows ビルド & 証跡撮影**：成功、同一ビルド 2 回撮影で画像世代 `192b00686029dd9f`（9 枚・JPEG 品質 85）の SHA-256 完全一致を確認。詳細は [evidence/README.md](evidence/README.md)。
