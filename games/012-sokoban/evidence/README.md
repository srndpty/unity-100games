# 012 検証記録

2026-11-19実施。同日に人間の動作確認OKと完了承認を受領。

## 制作時の自動検証

| 項目 | 結果 |
|---|---|
| dev lint | 成功（全作品） |
| dev check | 成功（全作品、警告0・エラー0） |
| dev test | 成功（全作品）。012 Core 94/94、App 42/42 |
| Unity EditMode | 136/136（Core/App、Mono） |
| Unity PlayMode | 44/44（実シーン28、共通証跡公開16） |
| Windowsビルド | 成功、StandaloneWindows64 |
| ビルド起動 | dev captureで起動・全場面撮影・正常終了 |
| 証跡 | JPEG品質85、9枚 |
| 撮影再現 | 同一ビルドを2回撮影し、画像世代e9302e389bb64b99が一致 |

現在の公開分の Build GUID は `9feb59d73eaa4451b0d25a728d924780`。公開ポインタは[current.json](current.json)、実行記録は[manifest.json](runs/20261226T110144Z-3e2c7cd2/manifest.json)。このゲームは乱数を使わないので、マニフェストのシードは結果に影響しない。

全10問は、Coreテストで解答手順を再生してクリアできることを確認している。

終了ボタンは、押すと終了処理を1回呼ぶことをPlayModeテストで確認している。エディタでは `Application.Quit` が働かないため、ビルドで実際に終了する動作は自動テストの対象外。

Unityのビルドログにライセンスクライアントの検証メッセージが出たが、ビルドとPlayerの撮影起動は成功した。

## 画面証跡

### タイトル

![タイトル](captures/55347d354063b3ad/01-title.jpg)

### 面選択

カーソルの位置の面を盤面に表示する。

![面選択](captures/55347d354063b3ad/02-select.jpg)

### プレイ開始

![プレイ開始](captures/55347d354063b3ad/03-start.jpg)

### 箱押し

目標に載った箱は緑色になり、チェック印が付く。

![箱押し](captures/55347d354063b3ad/04-push.jpg)

### 1手戻す

直前の押しを取り消し、箱が目標から離れた場面。

![1手戻す](captures/55347d354063b3ad/05-undo.jpg)

### やり直し

初期盤面へ戻り、手数と押した数も0になる。

![やり直し](captures/55347d354063b3ad/06-restart.jpg)

### クリア

![クリア](captures/55347d354063b3ad/07-cleared.jpg)

### 全問クリア

第2問から第9問はクリア記録だけを用意し、第1問と最終問は解答手順を実際に再生して撮影した。

![全問クリア](captures/55347d354063b3ad/08-all-clear.jpg)

### 再プレイ

![再プレイ](captures/55347d354063b3ad/09-replay.jpg)

## 人間の確認

2026-11-19に動作確認OKと完了承認を受領。

## B-5.4c-1 の再検証

Unity EditMode 201 件、PlayMode 71 件成功。共通入力の通常 17 件を含み、Explicit の 1 件は対象外。Core 94 件と App 59 件は .NET と Mono の両方で成功。Windows ビルド `9feb59d73eaa4451b0d25a728d924780` を `20261226T110138Z-f7bc942e` と [`20261226T110144Z-3e2c7cd2`](runs/20261226T110144Z-3e2c7cd2/manifest.json) の 2 回撮影した。画像世代は `55347d354063b3ad`。2 回の SHA-256 は全 9 枚で一致し、起点の公開画像とは 8 枚が一致した。07-cleared.jpg の見出し付近だけ 56 画素に最大 2 階調の差があった。盤面と表示内容は同じ。撮影終了時の GPU 警告の原因は未確認。[入力の検証表](../../../plan/refactoring/phase-b5/test-matrix.md)
