# 096. ロールバック式オンライン対戦（ROLLBACK RALLY）

仕様書：[plan/games/096-rollback-netcode.md](../../plan/games/096-rollback-netcode.md)
実装計画：[plan/games/096-rollback-netcode-implementation.md](../../plan/games/096-rollback-netcode-implementation.md)

## 環境

- Unity：6000.6.9f1
- 対象プラットフォーム：Windows (StandaloneWindows64)
- 入力方式：キーボード＋マウス

## 起動手順

```
dev gui 096      # エディタで開く（初回は Game/Build Rollback Rally でシーン生成）
dev build 096    # Windows ビルド
dev run 096      # ビルドを起動
dev capture 096  # 証跡を evidence/ に撮る
```

対戦方法：

- **仮想相手**：1台で、遅延・ジッタ・欠損・順序入替を注入した疑似回線越しに仮想相手と対戦。
- **ホスト／参加**：UDP（localhost／LAN）。接続先 IP とポートは設定アセット（`RallySettings`）で指定する。
  ホストが待ち受け、参加側がホストへ送り始める。NAT 越えは対象外。

## 操作

| 操作 | 動作 |
|---|---|
| ↑↓ | パドル |
| Esc | メニュー |

## 採用ルール

| 項目 | 規則 |
|---|---|
| ゲーム | 2人 Pong、先に7点。入力は上／なし／下の3状態 |
| 決定論 | 整数固定小数点・60Hz。同じ入力列なら同じ状態ハッシュ |
| ロールバック | 入力遅延2 Tick、予測は直前入力の繰り返し、スナップショット128 Tick |
| 通信 | UDP。直近16 Tick分の入力を冗長送信。状態ハッシュを交換し不一致を表示 |
| 保存 | 対戦成績と疑似回線設定を1スロット |

## 設計上の選択

- **Core**（`Game.Core`）：決定論 Pong、スナップショット、入力履歴、予測とロールバック。
- **App**（`Game.App`）：画面遷移、疑似回線、仮想相手、パケット形式、保存、操縦役。
- **Unity**（`Game.Unity`）：描画、HUD（ロールバック計測）、UDP、入力、シーン生成、撮影台本。

## テスト

| 種類 | 内容 |
|---|---|
| Core | 遅延到着で同一最終状態に収束、欠損・順序入替、過去状態復元、予測外れの再シミュレーション |
| App | 疑似回線下で試合完走とハッシュ一致、パケット往復、保存往復と破損拒否 |
| PlayMode | 実シーンで操縦役通し、実入力、保存往復 |

## 未実装範囲

- マッチング、NAT 越え、チート対策、ハッシュ不一致からの自動復旧。

証跡画像はJPEG（`.jpg`）、品質85を標準とし、保存したJPEGのSHA-256をマニフェストに記録する。
