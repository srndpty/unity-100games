# Games100.Keyboard

045・061・064・091〜098 の Game.Unity が使う Input System 専用部品。導入時は manifest にローカル依存と testables、Game.Unity の asmdef に Games100.Keyboard を追加する。テスト用に com.games100.test-support も導入する。

## 呼び出し側の契約

- 入力先ごとに `KeyboardHolds<TKey>(slots, accept, send)` を作る。slots は正の割当数。TKey は作品側の値型。コールバックは初期化時に渡し、accept と send は同期的に正常完了することを前提とする。例外発生時のロールバックや再送は保証しない。コールバック中の再入は想定しない。
- `InputSystem.onEvent` で State / DeltaState を選び、状態が適用される前に各割当の `Read(control, key, slot, inputEvent)` を呼ぶ。接続中は同じ物理キーに同じ slot を使う。範囲は 0 以上 slots 未満。同じ操作の別キーには別の slot を割り当てる。
- `accept(key, time, timing)` は押下の可否を返す。時刻は Input System の秒。直前の実値との差を見て、端末の最終更新より古ければ PressTiming.Late。同時刻は Current。遅配では保持の再通知と短押しを区別できないため、作品側で確認中の取消だけを許可し、必要に応じて方向の不確実性を記録する。
- `send(time, key, down, slot, connection)` に順に送る。接続番号はインスタンス内で 1 から増加する。許可された遅配押下は同時刻の押下と解放で渡す。古い解放は無視し、通常の解放は accept に通さない。
- `onDeviceChange` を `DeviceChanged(device, change, now)` へ転送する。now は同じ時計の有限秒。除去・切断・無効化・両リセットで該当接続を先に外し、割当番号順に保持を各 1 回、通知時刻と押下時刻の遅い方で解放する。
- `Clear()` は合成解放を送らず番号も戻さない。失焦や無効化などで Flow の入力も消す場合に使う。購読と解除、画面版、受付境界、リピート、マウス処理は作品が管理する。
