# Games100 Test Support

PlayMode で実際の Input System と UI Toolkit を通すための補助。導入先で Unity.InputSystem を用意し、manifest の dependencies と testables に `com.games100.test-support` を登録する。テスト asmdef から `Games100.TestSupport` を参照し、`Game.Unity.Tests` 名前空間を使う。`autoReferenced: false` と `UNITY_INCLUDE_TESTS` は維持している。

## 仮想キーボード

SetUp で `new TestKeyboard()` を作り、TearDown で Dispose する。同時に使えるのは 1 台。追加した Keyboard だけを除去し、フォーカス関連の設定を復元する。InputTestFixture による Input System 全体の初期化は行わない。Mouse は作成した側で解除する。

- `Hold(params Key[] keys)` は全キー状態のイベントをキューに入れる。引数なしで全解放。時刻指定には `HoldAt(double time, params Key[] keys)`、1 フレーム押して離す操作には `yield return keyboard.Tap(key)`。
- `yield return keyboard.Overlap(first, second, releaseFirst: true)` は先頭だけ、両方、後のキーだけ、空の順に送り、各状態の後に 1 フレーム待つ。false なら 3 番目は先頭だけ。同じキーは最初の MoveNext で ArgumentException。破棄済みでの開始は ObjectDisposedException。途中でデバイスがなくなったら以後の送信をやめる。他のキーも保持する列や時刻指定には Hold / HoldAt を使う。
- 列挙子を途中で Dispose すると、まだ接続中なら空状態を一度送る。反映は次の入力更新。Unity の StopCoroutine では finally が呼ばれない場合がある。テストを中断した場合は TearDown 側からもキーボードを破棄する。

## 通知をそのまま比較する

```csharp
// _trace はフィクスチャのフィールド。中断に備え、TearDown でも Dispose する。
using var trace = _trace = new ButtonTrace(a => a.name.StartsWith("Right", StringComparison.Ordinal));
yield return _keyboard.Overlap(Key.RightArrow, Key.D, releaseFirst: true);
CollectionAssert.AreEqual(expected, trace.Events);
```

`ButtonTrace(Func<InputAction, bool> include)` は開始・実行・取消を `Right1.ActionStarted` の形式で受信順に記録する。`IReadOnlyList<string> Events` は現在の記録。重複も残る。`Clear()` はこの記録だけを空にする。`Dispose()` は購読を外し、繰り返し呼べる。述語で例外が発生したら記録を止め、次の Events・Clear・Dispose のいずれかで元の例外を再送出する。

名前だけでは同名の別 Action を区別できない。特定のインスタンスだけを見るなら `a => ReferenceEquals(a, target)`、単独 Button 全体を見るなら `a => a.type == InputActionType.Button && a.actionMap == null`。対象を期待名だけに絞ると別名の余計な通知を見逃す。期待列は作品側に置く。

## ボタンへの直接送信

```csharp
PointerEvents.Down(button);
yield return _keyboard.Tap(Key.T);
PointerEvents.Up(button);
```

Down と Up はそれぞれ送信時の worldBound.center に左ボタンのイベントを送る。`Click(button)` は両方を続けて送る。待機は行わない。null は ArgumentNullException、未接続・破棄後にパネルから外れたボタンは InvalidOperationException。中断時に Up を補うと決定が成立し得るため、要素を切り離すかテスト用シーンを破棄する。座標変換やヒットテストまで検査する場合は仮想 Mouse の経路を残す。

検証は `dev test 027 -Unity -Mode PlayMode`。TestKeyboardTests、InputSequenceTests、PointerEventsTests の 3 クラスを XML で確認する。

## 発生時刻を指定した追加端末

既存の TestKeyboard でバッチ時のフォーカス設定を管理したまま、EventDevices で別々の端末を追加できる。既存の端末の有効状態と設定は変更しない。追加すると current が替わり得るので、確認には返された参照を使う。

```csharp
using var inputs = new EventDevices();
var direction = inputs.AddKeyboard();
var answer = inputs.AddKeyboard();
inputs.Stroke(direction, recent, Key.DownArrow);
inputs.Stroke(answer, earlier, Key.Enter);
yield return null;
```

- Keys(device, time, params Key[]) は全状態を登録し、キーなしで全解放。Stroke は同じ秒に押下と解放を順に登録する。入力更新は呼び出し側で行う。
- AddMouse() の戻り値に Left(mouse, position, down, time) で位置と左ボタンの全状態を送る。Click(mouse, position, time) は押下と解放。座標はスクリーン座標、時刻は InputState.currentTime と同じ基準。マウスの時刻省略は Input System の既定（-1）。状態イベントの結合や古い時刻の破棄は Input System に従う。
- using で追加分だけを破棄する。強制停止に備え、コルーチンではフィールドにも控えて TearDown でも Dispose する。二重破棄は安全。他の所有者の端末は送信先にできない。
- PointerEvents.Down / Up の要素・パネル座標指定、Cancel、CaptureOut、Submit は UI Toolkit への直接送信。接続済みボタンの中央を検査する既存のボタン指定とは別に、取り外した要素への遅配も検査できる。仮想 Mouse のイベントは発生しない。

## 入力の観測と更新後の予約

- `PointerTrace(button)` はそのボタンで観測した Down、Up、clicked、Cancel、CaptureOut を受信順に記録する。別ボタンには別の観測を作る。捕捉の自動解除が混ざることがある。直接配送には引き続き `PointerEvents` を使う。
- `KeyTrace(Key.Escape, a, b)` は指定端末の対象キーを読めた状態通知を記録する。Events の Device、Time、Down、Changed は順に端末、イベント発生秒、押下状態、適用前の状態との差。Presses と Releases は同じ状態の再通知も含む。変化だけを数える場合は Changed を使う。OS から届く前に捨てられた入力や、製品が受理したかどうかは判定しない。
- `AfterInputUpdate(条件, 処理)` は onAfterUpdate で初めて条件が成立したときに購読を外してから1回実行する。条件の例外でも解除する。実行前の Dispose は取消となる。例外は Input System のログに出る。
- いずれも入力送信、事前照会、時計の進行や更新を自動で行わない。各試験で using または finally を使い、強制中断に備えてフィールドと TearDown でも解除する。Dispose は複数回呼べる。

```csharp
using var pointer = new PointerTrace(button);
using var escape = new KeyTrace(Key.Escape, keyboard);
using var release = new AfterInputUpdate(
    () => escape.Presses > 0, () => PointerEvents.Up(button, point));
```
