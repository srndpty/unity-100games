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
