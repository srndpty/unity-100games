# Games100.Input

`ActionBindings` は 1 つの論理操作に割り当てたキーの押下と解放を扱う。例えば「右」に → と D があれば、→ を離しても D が有効な間は右移動を止めない。停止前の → を押したまま再開した場合も、D を新たに押せば動く。

## ActionBindings の契約

`default` で開始する。物理押下と有効保持をそれぞれ 32 ビットの集合にし、有効保持は常に物理押下の部分集合とする。番号は操作内で 0〜31。範囲外の押下・解放は状態を変更する前に `ArgumentOutOfRangeException` を送出する。符号付き整数の範囲を先に調べてから `1u` をシフトするため、checked でも負数は範囲エラーになり、31 番も使える。

| 呼び出し | 状態と戻り値 |
|---|---|
| `Press(key, enabled)` | 未押下なら物理押下に追加。enabled が true のときだけ有効にも追加し、最初の有効キーなら true。既に押下中なら何もせず false |
| `Release(key)` | そのキーだけ両集合から除き、最後の有効キーを離した場合だけ true。未押下・重複・無効キーの解放は false |
| `Invalidate()` | 有効保持だけを消す。押したままのキーをもう一度通知しても復活しない |
| `Reset()` | 両方を消す。次の押下を新規として扱う |

無効中の押下も `Press(key, false)` に通す。後から別のキーを押すとき、同じキーの再通知と区別するために必要になる。画面遷移で保持を解除したら、作品側の方向・リピート・単発の記録もその画面の仕様に従って消す。古いフォーカス区間の通知は解放も含め、呼び出し側で先に除く。

## 値型の更新

ゲームでは操作ごとの配列を一度確保する。次の例では `right`、`key`、`enabled` は作品側が決める。押下と解放は別々の通知で行う。

```csharp
var actions = new Games100.Input.ActionBindings[4];
const int right = 1;
const int key = 0;
bool enabled = true;
if (actions[right].Press(key, enabled)) { /* 右移動を開始 */ }

ref var move = ref actions[right];
if (move.Release(key)) { /* 右移動を終了 */ }
```

次は誤った使い方。配列要素をローカルにコピーして更新している。値を返すプロパティや foreach の値も同じ問題を起こす。

```csharp
var copy = actions[right];
copy.Invalidate(); // actions[right] には反映されない
```

## 組み込みと検証

Unity は `Packages/manifest.json` に `"com.games100.input": "file:../../../packages/com.games100.input"` を追加し、`testables` にも名前を記載する。利用する asmdef は `Games100.Input` を参照し、.NET は `dotnet~/Games100.Input/Games100.Input.csproj` に ProjectReference を張る。Runtime は netstandard2.1、Unity API と外部パッケージの参照はない。

026 は画面の版と時刻を、013 はリピート、021 は面の合間に保持を引き継ぐ条件を作品側に置く。物理キーを区別する通知は Unity 層が用意する。複数キーを束ねて 2 番目の通知が来ない構成では、この部品だけで別キーの入力を復元できない。

リポジトリのルートで実行する。

```powershell
dotnet test packages/com.games100.input/dotnet~/Games100.Input.Tests
dotnet test packages/com.games100.input/dotnet~/Games100.Input.Tests -c Release --filter Name=MillionOperationsMatchReference
.\dev.ps1 test 026 -Unity
```

通常は境界・複製・割り当ての単体テスト、2 キーの 4 手全探索、固定シード 5413021 の 8,192 操作を実行する。100 万操作は Explicit。HashSet の参照モデルとの照合、変異、性能は [検証表](../../plan/refactoring/phase-b5/test-matrix.md) に記録した。

## InputBoundary

時刻付き入力を受け取った画面と、処理時の画面を照合する。Flow に 1 個、readonly フィールドとして持つ。初期の Version は int の 0、下限は double.MinValue。負数を含む有限時刻を扱える。同じ時間基準の秒を渡す。

|操作|契約|
|---|---|
|Version|イベント受信時、または入力対象の HUD を描いた時点で読み、入力と組にして保存する|
|Change(time)|入力の意味が切り替わるたびに版を 1 進める。元の画面へ戻るときも呼ぶ。下限は従来値と time の大きい方|
|Restore(time)|版を保ち、フォーカス復帰などの時刻で下限を引き上げる|
|Accept(receivedVersion, eventTime)|現在版で、有限の発生時刻が下限以上のときだけ真。同時刻は有効。未描画 −1 は常に無効|
|Untimed(clock)|時刻を省略した入力に限り、既存の有限の時計と下限の大きい方を返す。時計も下限も進めない|

Change・Restore・Untimed に NaN や ±∞ を渡すと ArgumentOutOfRangeException、版が int.MaxValue のときの Change は OverflowException。いずれも状態を変更しない。Accept は非有限の明示入力を拒否する。省略の表し方は作品が判断する。

例えば受信済みの押下を次の順で処理する。AdvanceTo が決着させた場合は、その Tick 末で Change を呼んでから戻る。

```csharp
AdvanceTo(intent.Time);
if (_boundary.Accept(receivedVersion, intent.Time)) { ApplyPress(intent); }
```

解放を同じ条件で捨てると保持が残る場合がある。物理状態と解放、入力の順序、時刻補正、フォーカス状態は作品ごとに扱う。[契約比較](../../plan/refactoring/phase-b5/5e-1-survey.md) を参照。作品への導入は未実施。

通常試験に加え、履歴による 100 万操作の照合を次のコマンドで実行できる。

```powershell
dotnet test packages/com.games100.input/dotnet~/Games100.Input.Tests --filter Name=MillionBoundaryOperationsMatchHistory
```
