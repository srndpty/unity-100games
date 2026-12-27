# 013 検証記録

2026-11-19実施。同日に人間の完了承認を受領。

## 自動検証

| 項目 | 結果 |
|---|---|
| dev lint | 成功（全作品） |
| dev check | 成功（全作品、警告0・エラー0） |
| dev test | 成功（全作品）。013 Core 80/80、App 55/55 |
| Unity EditMode | 135/135（Core/App、Mono） |
| Unity PlayMode | 35/35（実シーン19、共通証跡公開16） |
| Windowsビルド | 成功、StandaloneWindows64 |
| ビルド起動 | dev captureで起動・全場面撮影・正常終了 |
| 証跡 | JPEG品質85、9枚 |
| 撮影再現 | 同一ビルドを2回撮影し、画像世代e8f32410a1a454e5が一致 |

前回の Build GUID は `1644e3ff6c734947af318ad7ce576eae`。シード：1。公開ポインタは[current.json](current.json)。

同じシードと入力列の最終盤面は、固定のハッシュ値と照合するテストが dotnet（.NET）と Unity EditMode（Mono）の両方で通っている。

終了ボタンは、押すと終了処理を1回呼ぶことをPlayModeテストで確認している。エディタでは `Application.Quit` が働かないため、ビルドで実際に終了する動作は自動テストの対象外。

Unityのビルドログにライセンスクライアントの検証メッセージが出たが、ビルドとPlayerの撮影起動は成功した。

## 画面証跡

### タイトル

![タイトル](captures/e8f32410a1a454e5/01-title.jpg)

### プレイ開始

![プレイ開始](captures/e8f32410a1a454e5/02-start.jpg)

### プレイ中

薄く表示しているのがハードドロップの着地点。

![プレイ中](captures/e8f32410a1a454e5/03-playing.jpg)

### ホールド

![ホールド](captures/e8f32410a1a454e5/04-hold.jpg)

### ライン消去の演出

![ライン消去の演出](captures/e8f32410a1a454e5/05-clearing.jpg)

### ライン消去後

消した段の上のブロックが下へ詰まった場面。

![ライン消去後](captures/e8f32410a1a454e5/06-cleared.jpg)

### 一時停止

![一時停止](captures/e8f32410a1a454e5/07-paused.jpg)

### 結果

![結果](captures/e8f32410a1a454e5/08-result.jpg)

### 再プレイ

![再プレイ](captures/e8f32410a1a454e5/09-replay.jpg)

## 人間の確認

2026-11-19に完了承認を受領。

## B-5.4a の再検証

Unity EditMode 172 件、PlayMode 46 件成功（共通分を含む）。Windows ビルド `e0eb494a0765456889129ba90992e307` を `20261226T072006Z-0fc20ffd` と `20261226T072012Z-7543dfeb` の 2 回撮影した。画像世代は `e8f32410a1a454e5`。全 9 枚の SHA-256 は 2 回とも起点の公開画像と一致した。[入力の検証表](../../../plan/refactoring/phase-b5/test-matrix.md)

## B-5.4b の再検証

Unity EditMode 189 件、PlayMode 46 件成功（EditMode は Games100.Input.Tests の 17 件を含む）。Windows ビルド `1644e3ff6c734947af318ad7ce576eae` を `20261226T074526Z-3c9a83e5` と `20261226T074533Z-fc7a0b29` の 2 回撮影した。画像世代は `e8f32410a1a454e5`。全 9 枚の SHA-256 は 2 回とも起点の公開画像と一致した。[入力の検証表](../../../plan/refactoring/phase-b5/test-matrix.md)

## B-5.5d の検証

Windows ビルド `e365f143fa724375aa0754e0cf275e20` を `20261227T044228Z-12bdbfce` と `20261227T044235Z-fcc0cd14` の 2 回撮影し、全 9 枚で SHA-256 が相互に一致し、変更前の公開画像とも一致した。最新の記録は [current.json](current.json) から参照できる。
