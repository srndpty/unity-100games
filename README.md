# Unity ゲーム制作100本ノック

100本の小さなゲームを Unity で1本ずつ作り、ジャンルごとの実装課題を学ぶプロジェクトです。

**全100本完了（2026-12-20）**。古典ゲームから3D・実験的な題材まで、5フェーズを各20本制作しました。

- [プロジェクト全体の総括](plan/docs/PROJECT_RETROSPECTIVE.md)
- [全100本の仕様書](plan/INDEX.md)
- [進捗台帳](plan/progress.csv)

## 必要なもの

- Unity 6.6（Unity Hub と Unity CLI）
- .NET SDK 9
- PowerShell 7
- pre-commit

## セットアップ

```
pre-commit install
dev help
```

## 使い方

```
dev new 002          # 仕様書 plan/games/002-*.md に対応するプロジェクトを作成
dev gui 002          # Unity エディタで開く
dev test             # 全作品の Core / App テスト (Unity 不要)
dev test 002 -Unity  # Unity 上でテスト
dev lint             # 整形・静的解析の検証
dev check            # 型チェック
dev build 002        # Windows ビルド
dev run 002          # ビルドを起動
dev capture 002      # 証跡のスクリーンショットを撮る
```

1本の進め方は [ワークフロー](plan/docs/WORKFLOW.md)。自動検証後に「検証待ち」とし、人が `dev run` で試遊して動作を承認した段階で完了にする。

構成と開発ルールは [AGENTS.md](AGENTS.md) を参照。

## 作品一覧

### Phase 1　古典ゲームと盤面ロジック

| No. | 題材 | 状態 |
|---:|---|---|
| 001 | [Pong](games/001-pong/README.md) | 完了 |
| 002 | [ブロック崩し](games/002-breakout/README.md) | 完了 |
| 003 | [Snake](games/003-snake/README.md) | 完了 |
| 004 | [Space Invaders](games/004-space-invaders/README.md) | 完了 |
| 005 | [Asteroids](games/005-asteroids/README.md) | 完了 |
| 006 | [Flappy Bird](games/006-flappy-bird/README.md) | 完了 |
| 007 | [釣り](games/007-fishing/README.md) | 完了 |
| 008 | [Frogger](games/008-frogger/README.md) | 完了 |
| 009 | [Pac-Man](games/009-pacman/README.md) | 完了 |
| 010 | [マインスイーパー](games/010-minesweeper/README.md) | 完了 |
| 011 | [2048](games/011-2048/README.md) | 完了 |
| 012 | [倉庫番](games/012-sokoban/README.md) | 完了 |
| 013 | [テトリス](games/013-tetris/README.md) | 完了 |
| 014 | [ぷよぷよ](games/014-puyo-puyo/README.md) | 完了 |
| 015 | [マッチ3](games/015-match-3/README.md) | 完了 |
| 016 | [オセロ](games/016-othello/README.md) | 完了 |
| 017 | [数独](games/017-sudoku/README.md) | 完了 |
| 018 | [ソリティア](games/018-solitaire/README.md) | 完了 |
| 019 | [Lights Out](games/019-lights-out/README.md) | 完了 |
| 020 | [Qix型陣取り](games/020-qix/README.md) | 完了 |

### Phase 2　操作・アクション・スポーツ

| No. | 題材 | 状態 |
|---:|---|---|
| 021 | [マリオ型2Dアクション](games/021-platformer-2d/README.md) | 完了 |
| 022 | [精密プラットフォーマー](games/022-precision-platformer/README.md) | 完了 |
| 023 | [探索型アクション](games/023-metroidvania/README.md) | 完了 |
| 024 | [テニス](games/024-tennis/README.md) | 完了 |
| 025 | [見下ろしアクション](games/025-topdown-action/README.md) | 完了 |
| 026 | [ツインスティックSTG](games/026-twin-stick/README.md) | 完了 |
| 027 | [弾幕STG](games/027-bullet-hell/README.md) | 完了 |
| 028 | [自動攻撃サバイバー](games/028-survivors/README.md) | 完了 |
| 029 | [エンドレスランナー](games/029-endless-runner/README.md) | 完了 |
| 030 | [ステルスアクション](games/030-stealth/README.md) | 完了 |
| 031 | [リズムゲーム](games/031-rhythm-notes/README.md) | 完了 |
| 032 | [タイピングゲーム](games/032-typing/README.md) | 完了 |
| 033 | [ロープ物理パズル](games/033-rope-puzzle/README.md) | 完了 |
| 034 | [投射パズル](games/034-projectile-puzzle/README.md) | 完了 |
| 035 | [ピンボール](games/035-pinball/README.md) | 完了 |
| 036 | [ゴルフ](games/036-golf/README.md) | 完了 |
| 037 | [カートレース](games/037-kart-racing/README.md) | 完了 |
| 038 | [フライトゲーム](games/038-flight/README.md) | 完了 |
| 039 | [2D対戦格闘](games/039-fighting/README.md) | 完了 |
| 040 | [ベルトスクロールACT](games/040-beat-em-up/README.md) | 完了 |

### Phase 3　RPG・戦略・知的ゲーム

| No. | 題材 | 状態 |
|---:|---|---|
| 041 | [コマンドRPG](games/041-jrpg/README.md) | 完了 |
| 042 | [ハクスラARPG](games/042-action-rpg-loot/README.md) | 完了 |
| 043 | [伝統的ローグライク](games/043-traditional-roguelike/README.md) | 完了 |
| 044 | [デッキ構築ローグライト](games/044-deckbuilder/README.md) | 完了 |
| 045 | [モンスター収集RPG](games/045-monster-collector/README.md) | 完了 |
| 046 | [ビジュアルノベル](games/046-visual-novel/README.md) | 完了 |
| 047 | [ポイント＆クリックADV](games/047-point-click/README.md) | 完了 |
| 048 | [脱出ゲーム](games/048-escape-room/README.md) | 完了 |
| 049 | [推理・証拠照合](games/049-deduction/README.md) | 完了 |
| 050 | [育成・恋愛SLG](games/050-dating-sim/README.md) | 完了 |
| 051 | [タクティカルRPG](games/051-tactical-rpg/README.md) | 完了 |
| 052 | [タワーディフェンス](games/052-tower-defense/README.md) | 完了 |
| 053 | [サッカー](games/053-soccer/README.md) | 完了 |
| 054 | [リーチ麻雀](games/054-riichi-mahjong/README.md) | 完了 |
| 055 | [囲碁](games/055-go/README.md) | 完了 |
| 056 | [ボンバーマン](games/056-bomberman/README.md) | 完了 |
| 057 | [ターン制砲撃対戦](games/057-worms/README.md) | 完了 |
| 058 | [4Xストラテジー](games/058-4x/README.md) | 完了 |
| 059 | [RTS](games/059-rts/README.md) | 完了 |
| 060 | [MOBA](games/060-moba/README.md) | 完了 |

### Phase 4　経営・生活・シミュレーション・競技

| No. | 題材 | 状態 |
|---:|---|---|
| 061 | [農場経営](games/061-farming/README.md) | 完了 |
| 062 | [協力料理アクション](games/062-co-op-cooking/README.md) | 完了 |
| 063 | [レストラン経営](games/063-restaurant/README.md) | 完了 |
| 064 | [ショップ経営](games/064-shopkeeper/README.md) | 完了 |
| 065 | [都市開発](games/065-city-builder/README.md) | 完了 |
| 066 | [交通経営](games/066-metro/README.md) | 完了 |
| 067 | [工場自動化](games/067-factory/README.md) | 完了 |
| 068 | [コロニー運営](games/068-colony/README.md) | 完了 |
| 069 | [サバイバルクラフト](games/069-survival-crafting/README.md) | 完了 |
| 070 | [建築サンドボックス](games/070-house-building/README.md) | 完了 |
| 071 | [生態系シミュレーション](games/071-ecosystem/README.md) | 完了 |
| 072 | [生活シミュレーション](games/072-life-sim/README.md) | 完了 |
| 073 | [サバイバルホラー](games/073-survival-horror/README.md) | 完了 |
| 074 | [配送・物流計画](games/074-delivery-routing/README.md) | 完了 |
| 075 | [鉄道運行管理](games/075-rail-dispatch/README.md) | 完了 |
| 076 | [すごろく](games/076-board-game/README.md) | 完了 |
| 077 | [野球](games/077-baseball/README.md) | 完了 |
| 078 | [放置インクリメンタル](games/078-incremental/README.md) | 完了 |
| 079 | [回路設計パズル](games/079-circuit-puzzle/README.md) | 完了 |
| 080 | [プログラマブル自動化](games/080-programmable-automation/README.md) | 完了 |

### Phase 5　3D・高度技術・実験的ゲーム

| No. | 題材 | 状態 |
|---:|---|---|
| 081 | [タクティカルFPS](games/081-tactical-fps/README.md) | 完了 |
| 082 | [スノーボード](games/082-snowboarding/README.md) | 完了 |
| 083 | [3Dプラットフォーマー](games/083-platformer-3d/README.md) | 完了 |
| 084 | [写真撮影](games/084-photography/README.md) | 完了 |
| 085 | [ポータルパズル](games/085-portal/README.md) | 完了 |
| 086 | [遠近法パズル](games/086-perspective-puzzle/README.md) | 完了 |
| 087 | [ルール書換パズル](games/087-rule-rewrite/README.md) | 完了 |
| 088 | [時間巻き戻しパズル](games/088-time-rewind/README.md) | 完了 |
| 089 | [リズム天国型](games/089-rhythm-minigames/README.md) | 完了 |
| 090 | [重力反転アクション](games/090-gravity-reversal/README.md) | 完了 |
| 091 | [ボクセル世界](games/091-voxel-world/README.md) | 完了 |
| 092 | [ピクセル物理](games/092-pixel-physics/README.md) | 完了 |
| 093 | [音響定位パズル](games/093-audio-navigation/README.md) | 完了 |
| 094 | [物理工作](games/094-physics-construction/README.md) | 完了 |
| 095 | [宇宙軌道シミュレーション](games/095-orbital-mechanics/README.md) | 完了 |
| 096 | [ロールバック式オンライン対戦](games/096-rollback-netcode/README.md) | 完了 |
| 097 | [オンライン協力パズル](games/097-asymmetric-coop/README.md) | 完了 |
| 098 | [正体隠匿対戦](games/098-social-deduction/README.md) | 完了 |
| 099 | [物理演算アクションパズル](games/099-physics-character/README.md) | 完了 |
| 100 | [システミック・アクション](games/100-systemic-action/README.md) | 完了 |
