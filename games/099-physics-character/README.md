# 099. 物理演算アクションパズル（GRIP CLIMBER）

仕様書：[plan/games/099-physics-character.md](../../plan/games/099-physics-character.md)
実装計画：[plan/games/099-physics-character-implementation.md](../../plan/games/099-physics-character-implementation.md)

## 環境

- Unity：6000.6.9f1
- 対象プラットフォーム：Windows (StandaloneWindows64)
- 入力方式：キーボード＋マウス

## 起動手順

```
dev gui 099      # エディタで開く（初回は Game/Build Grip Climber でシーン生成）
dev build 099    # Windows ビルド
dev run 099      # ビルドを起動
dev capture 099  # 証跡を evidence/ に撮る
```

## 操作

| 操作 | 動作 |
|---|---|
| WASD | 移動 |
| マウス | 視点 |
| 左ボタン長押し | 左手で掴む（離すと解放） |
| 右ボタン長押し | 右手で掴む（離すと解放） |
| Space | ジャンプ |
| R | チェックポイントへ復帰 |
| Esc | メニュー |

## 採用ルール

| 項目 | 規則 |
|---|---|
| 体 | 胴体 Rigidbody 1 個＋両手の手先 Rigidbody。掴みは Joint、両手同時可 |
| コース | 1 面 3 区間：①箱を運んで圧力スイッチ→扉 ②掴み面の壁を登攀 ③ゴール台 |
| 解放 | ボタンを離すと即解放。対象消滅・過伸長でも自動解放し、操作不能な拘束を作らない |
| 復帰 | 落下・R でチェックポイントへ |
| 暴走対策 | 速度・位置の上限超過や NaN で掴み全解放＋安全リセット |
| 保存 | ベストタイムとクリア回数を 1 スロット |

## 設計上の選択

- 物理演算は **PhysX（Unity 標準）に委譲**する。決定論的な再現は保証しない。
- **Core**（`Game.Core`）：掴み状態機械、拘束の合法性、進行、暴走判定（純粋関数）。
- **App**（`Game.App`）：画面遷移、保存、操縦役（状態機械の通し）。
- **Unity**（`Game.Unity`）：Rigidbody／Joint 制御、コース、HUD、入力、シーン生成、撮影台本。
- 操縦役は物理完走ではなく状態機械の通し＋撮影ポーズまで。実プレイ完走は人間側で確認する。

## テスト

| 種類 | 内容 |
|---|---|
| Core | 手を離すと解放、対象消滅・過伸長で自動解放、暴走判定の境界値、安全リセット |
| App | 操縦役で状態機械完走、保存往復と破損拒否 |
| PlayMode | 実シーンで操縦役通し、実入力、保存往復、掴み Joint の生成・解放 |

## 未実装範囲

- オンライン協力、リアルな人体筋肉、追加ステージ。

証跡画像はJPEG（`.jpg`）、品質85を標準とし、保存したJPEGのSHA-256をマニフェストに記録する。
