# 014 検証記録

2026-11-19実施。人間のプレイ確認を受け、同日に完了承認を受領した。

## 制作時の自動検証

| 項目 | 結果 |
|---|---|
| dev lint | 成功（全作品） |
| dev check | 成功（全作品、警告0・エラー0） |
| dev test | 成功（全作品）。014 Core 87/87、App 47/47 |
| Unity EditMode | 134/134（Core/App、Mono） |
| Unity PlayMode | 37/37（実シーン21、共通証跡公開16） |
| Windowsビルド | 成功、StandaloneWindows64 |
| ビルド起動 | dev captureで起動・全場面撮影・正常終了 |
| 証跡 | JPEG品質85、11枚 |
| 撮影再現 | 同一ビルドを2回撮影し、画像世代861e6587f065edfeが一致。レビュー対応後に再ビルドして撮影した画像も同じ世代 |

前回の Build GUID は `5d9a67e25f4244199698f151db0f98f5`。シード：1。公開ポインタは[current.json](current.json)。

同じシードと入力列の最終盤面は、固定のハッシュ値と照合するテストが dotnet（.NET）と Unity EditMode（Mono）の両方で通っている。

意図的な2連鎖は、PlayModeテストで実際のキー入力（左へ移動して下キーを押し続ける）から成立することを確かめている。

終了ボタンは、押すと終了処理を1回呼ぶことをPlayModeテストで確認している。エディタでは `Application.Quit` が働かないため、ビルドで実際に終了する動作は自動テストの対象外。

Unityのビルドログにライセンスクライアントの検証メッセージが出たが、ビルドとPlayerの撮影起動は成功した。

## 画面証跡

### タイトル

![タイトル](captures/861e6587f065edfe/01-title.jpg)

### プレイ開始

![プレイ開始](captures/861e6587f065edfe/02-start.jpg)

### プレイ中

![プレイ中](captures/861e6587f065edfe/03-playing.jpg)

### 一時停止

![一時停止](captures/861e6587f065edfe/04-paused.jpg)

### 1連鎖目

ペアを置いて4個つながり、消える演出の途中の場面。

![1連鎖目](captures/861e6587f065edfe/05-chain-1.jpg)

### 2連鎖目

1連鎖目の消去で落ちた胞子がつながった場面。

![2連鎖目](captures/861e6587f065edfe/06-chain-2.jpg)

### 攻撃の予告

2連鎖の攻撃が CPU の予告に届いた場面。

![攻撃の予告](captures/861e6587f065edfe/07-attack.jpg)

### 枯れ胞子の着弾

![枯れ胞子の着弾](captures/861e6587f065edfe/08-garbage.jpg)

### 勝利

![勝利](captures/861e6587f065edfe/09-win.jpg)

### 敗北

![敗北](captures/861e6587f065edfe/10-lose.jpg)

### 再戦

![再戦](captures/861e6587f065edfe/11-replay.jpg)

## B-5.4c-1 の再検証

Unity EditMode 198 件、PlayMode 52 件成功。共通入力の通常 17 件を含み、Explicit の 1 件は対象外。Core 87 件と App 63 件は .NET と Mono の両方で成功。Windows ビルド `5d9a67e25f4244199698f151db0f98f5` を `20261226T110039Z-dd070701` と `20261226T110045Z-84a46e88` の 2 回撮影した。画像世代は `861e6587f065edfe`。2 回の SHA-256 は全 11 枚で一致し、起点の公開画像とは 11 枚が一致した。撮影終了時の GPU 警告の原因は未確認。[入力の検証表](../../../plan/refactoring/phase-b5/test-matrix.md)

## B-5.5d の検証

Windows ビルド `6eb7d6392edd46338807d47796ac421b` を `20261227T044248Z-2d486c48` と `20261227T044255Z-b4505e44` の 2 回撮影し、全 11 枚で SHA-256 が相互に一致し、変更前の公開画像とも一致した。最新の記録は [current.json](current.json) から参照できる。
