# Phase B-4.1 保存ライフサイクルの共通化設計

根拠は [inventory.md](inventory.md) と [findings.md](findings.md)。ここに書いた C# は提案で、`packages/` にはまだ入れていない（B-4.2 で入れる）。

**2026-12-22、案 A ＋ 案 C の方針でレビューの承認を受け、指摘 D1〜D5 を反映した（B-4.1a）。** 指摘と対応は末尾の [設計レビューへの対応](#設計レビューへの対応b-41a) にまとめた。

## 結論

**`com.games100.save-text` に 2 つの小さなクラスを足す（案 A と案 C の組み合わせ）。**

| 足すもの | 役割 | 使う作品 |
|---|---|---|
| `SaveSlot` | 1 つの保存先の既存データを守る。中身の型を知らない | スナップショット・時間依存・解放型 |
| `TallySave<T>` | `SaveSlot` の上で、読めなかった既存の記録と今回の記録を 1 回だけ合算する | 通算型の 096〜100 |
| `FileSaveStore` のサイズ上限 | 読む前に長さを確かめ、同じ上限を書き込みにも使う | ファイルに保存する全作品 |

- 全作品を 1 つのジェネリックな Coordinator にはまとめない。スナップショットに合算はなく、通算型に「つづきから」はない。
- 目的は行数の削減ではなく、P1 の 5 件に共通する原因「**読めなかったことを覚えておらず、書くときに確かめない**」を型で防ぐこと。
- 形式・コーデック・ファイル名は変えない。

## 責務の分け方

| 共通にする（save-text） | 理由 |
|---|---|
| 既存データの状態（未読・なし・有効・読めない・拒否・失敗後に消えた） | 作品ごとに別の enum・文字列・bool で持ち、091〜095・045 で抜けた |
| 確かめた 1 回だけの上書き | P1 の 5 件が同じ抜け方をしている |
| 保存の結果と理由 | `_saveFailure`・`SaveFailed`・`HasSaveFailure` などが同じ意味 |
| 通算型の未保存分 | 「ファイルにある分」と分けて持つことが、二重計上の防止そのもの |
| 読み直してから 1 回だけ合算する手順 | 097〜100 の 4 作品に、少しずつ違う同じ実装がある |
| サイズの上限 | 読む前に確かめるには保存領域の中でしかできない |

| 作品に残す | 理由 |
|---|---|
| 項目・形式・版・指紋・不変条件・コーデック | 作品の規則そのもの |
| 合算の規則（加算・最小・論理和） | 作品ごとに違う。共通側には関数で渡す |
| 保存・読み込みの時期 | 毎朝・10 秒ごと・達成ごとなど、遊び方の一部 |
| 文言・画面遷移・音・上書きの確認 | 同上 |
| `persistentDataPath` と撮影・テストの保存先 | UnityEngine に依存する |
| スナップショットの未保存の印と、捨てるかの判断 | 何を「変わった」とするか、捨ててよいかは作品だけが知っている（D4） |
| 078 の時刻の確定、061・064 の消せなかった印 | 1〜2 作品だけの規則 |

| 評価して見送ったもの | 理由 |
|---|---|
| 飽和加算の共通関数 | `(int)Math.Min(Max, (long)a + b)` の 1 行で足りる。int のまま足すと、上限が int.MaxValue の 045 のような作品であふれるので、必ず long で足す（D5） |
| 失敗を順番に起こす保存領域の公開 | `MemorySaveStore` の失敗注入で足りる。必要ならパッケージのテストの中に置く |
| 自動の再試行・待ち時間 | 時期は作品が決める。遊んでいるフレームを止めるおそれもある |
| 壊れたファイルの退避（`.bak`） | ファイルが増え、消す規則が要る。確かめた書き込みが成功するまで元のファイルは残る |
| 保存の実行中を表す状態・非同期 | 今は全て同期で、実行中に次の保存は起きない |

## 案の比較

削減行数は、対象メソッドの実測からの概算で、テストを除く。

| 観点 | 案 A 小さな部品 | 案 B `SaveCoordinator<T>` に統一 | 案 C 方式別の管理クラス | **推奨：`SaveSlot`＋`TallySave<T>`** |
|---|---|---|---|---|
| 内容 | 状態の enum・結果型・サイズ上限だけ | 読み書き・合算・時期・削除を 1 つで持つ | 通算・スナップショット・時間依存に 1 つずつ | 守る部分だけ共通、合算は通算型だけ |
| 実装の複雑さ | 低い | 高い。使わない設定が増える | 中。似たクラスが 3 つ | 中の下（試作で250 行、コメントを含む） |
| 適用できる作品 | 20 | 名目は 20。合算・時刻・削除の例外が多い | 16 前後 | 20（独自の 4 作品は保存領域を替えた後） |
| 既存コードへの影響 | 小さい | Flow の書き換えが大きい | 中 | 中。保存・読み込みのメソッドだけ |
| セーブを壊すおそれ | 手順は各作品に残るので、P1 が再発しうる | 1 つの誤りが全作品に及ぶ | 中 | 低い。守る判定が 1 か所で、コーデックに触らない |
| テストのしやすさ | 部品は容易、手順は作品ごと | 設定の組み合わせが多い | 方式ごとに要る | 状態が少なく、乱択で全体を確かめられる |
| 理解しやすさ | 高い | 低い | 中 | 高い。合算しない作品は `SaveSlot` だけを読む |
| 過剰な抽象化 | なし | 大きい | 時間依存は 078 だけで、共通化の基準（3 題以上）に届かない | 小さい |
| 削減行数 | ほぼ 0 | 見積もれない（例外の処理が残る） | 100 前後 | 097〜100 で約 110 行減。守る処理が増える作品で約 150 行増 |
| 今後の作品 | 手順を毎回書く | 合わない題材で迂回が増える | 新しい方式ごとに増える | 新しい作品は `SaveSlot` から始められる |

**共通化だけでは、差し引きの行数はほとんど減らない**（パッケージの約 250 行を足すと増える）。大きく減るのは、独自の 4 作品の `ISaveStore`・`FileSaveStore`（755 行）をパッケージ版に替える別の作業で、約 690 行。これは形式を変えずにできる。

採らなかった理由：案 A だけでは、書く前に確かめる手順が作品に残り、今回の P1 と同じ抜けが起きる。案 B は「加算とスナップショットの置き換えを同じマージとして扱わない」という前提に反する。案 C の時間依存型は、使う作品が 1 つしかない。

## 状態遷移

1 つの enum では表せないので、独立した軸に分ける。**許可は状態として持たない**（D2）。

| 軸 | 値 | 持ち主 |
|---|---|---|
| 既存データ `Existing` | Unread・Missing・Valid・Unreadable（I/O・例外）・Rejected（復号の拒否）・Vanished（読めなかった後に消えた） | `SaveSlot` |
| 未保存の変更（受理したが、書けたと確かめていない） | あり・なし。通算型は中身も持つ | `TallySave<T>`、スナップショットは作品 |
| 直近の書き込みの試行 `SaveWriteResult` | NotAttempted（default）・Saved・Blocked・Failed と理由 | 戻り値だけ。保持しない |

- 確認なしで書ける（`CanWrite`）＝ `Missing` か `Valid`。
- 確認すれば書ける（`NeedsConfirm`）＝ `Unreadable`・`Rejected`・`Vanished`。
- 「未保存の変更がある」と「直近の書き込みに失敗した」は別の事実。符号化の例外では、書き込みを試していないが未保存は残る（D3）。

```mermaid
stateDiagram-v2
    [*] --> Unread
    Unread --> Missing: 読む（ファイルなし）
    Unread --> Valid: 読む（復号できた）
    Unread --> Unreadable: 読む（I/O の失敗・例外）
    Unread --> Rejected: 読む（復号を拒否）
    Unreadable --> Valid: 読み直す
    Rejected --> Valid: 読み直す（中身が替わった）
    Unreadable --> Vanished: 読み直す（ファイルなし）
    Rejected --> Vanished: 読み直す（ファイルなし）
    Vanished --> Vanished: 読み直す（ファイルなし）
    Vanished --> Valid: 読み直す（戻ってきた）
    Unreadable --> Valid: WriteConfirmed が成功
    Rejected --> Valid: WriteConfirmed が成功
    Vanished --> Valid: WriteConfirmed が成功
    Missing --> Valid: Write が成功
    Valid --> Valid: Write（失敗しても元のファイルは有効）
    Valid --> Unreadable: 読み直す（I/O の失敗・例外）
    Valid --> Missing: Delete が成功
```

| 操作 | 条件 | ファイル | `Existing` | 結果 |
|---|---|---|---|---|
| `Load` | — | 変わらない | 読んだ結果。例外なら Unreadable | — |
| `Write` | `CanWrite`、書けた | 新しい内容 | Valid | Saved |
| `Write` | `CanWrite`、書けない | 変わらない | 変わらない | Failed |
| `Write` | `CanWrite` でない | 変わらない | 変わらない | Blocked |
| `WriteConfirmed` | `NeedsConfirm`、書けた | 新しい内容 | Valid | Saved |
| `WriteConfirmed` | `NeedsConfirm`、書けない | 変わらない | 変わらない（次も確認が要る） | Failed |
| `WriteConfirmed` | 未読・読めている | 変わらない | 変わらない | Blocked（確認したときと状態が違う） |
| `Delete` | `CanWrite`、消せた | なし | Missing | true |
| `Delete` | それ以外 | 変わらない | 変わらない | false と理由 |

### 失敗の種類ごとの状態（`TallySave<T>`）

「ファイルにあると分かっている分」`_stored` と「まだ書けていない分」`_unsaved` を別に持ち、画面の累計 `Total` は毎回この 2 つから作る。書けたときだけ `_stored = Total`・`_unsaved = 空` にする。

| 失敗 | メモリの累計 | 未保存の変更 | 既存データ | 再試行 | 二重に数えない理由 |
|---|---|---|---|---|---|
| 合算が例外（`Record` の中。読み直した後を含む） | 変わらない（その試合は受理していない） | 前のまま | ファイルは変わらない | 作品が `Record` をやり直せる | 受理する前の値に戻す |
| 合算が例外（`Save`・`RemakeConfirmed` の中） | 前のまま | 残る | ファイルは変わらない | `Save` をもう一度 | 書いていないので `_unsaved` のまま |
| 符号化が例外 | 受理した分を含む | **残る** | 変わらない | `Save` をもう一度 | 同上 |
| 復号が例外 | 前のまま | 残る | **Unreadable**（前の Valid を残さない） | 読み直しから | 読み直しは `_stored` を置き換えるだけ |
| 読み込みの失敗・拒否・消失 | 読めた分と今回の分 | 残る | Unreadable・Rejected・Vanished | 読み直しから。拒否・消失は確認も選べる | 同上 |
| 書き込みの失敗 | 受理した分を含む | 残る | ファイルは前のまま。状態も前のまま | `Save` をもう一度 | 書けるまで `_stored` を動かさない |

例外は握りつぶさず、内部の状態を上のとおりにしてから呼び出し側へ出す。

### スナップショットの未保存（D4）

未保存の印と中身は、作品の Flow が一緒に持つ。`SaveSlot` は未保存を知らないので、「印だけが残って中身が消えた」状態を作れない。タイトルへ戻るなど中身を手放す遷移は、未保存があれば次のどれかを作品が選ぶ。

| 選択 | 動き |
|---|---|
| 再試行 | `SaveNow`。成功したら移る |
| 明示的な破棄 | プレイヤーが選んだときだけ。印と中身を同時に消す |
| 取り消し | 移らずに続ける |

## 不変条件

検証に使うテスト（T1〜T18）は [test-matrix.md](test-matrix.md) に置く。

| # | 不変条件 | 守る仕組み | テスト |
|---|---|---|---|
| 1 | 未読・読み込み失敗・消失の既存データを暗黙に上書きしない | `Write`・`Delete` は `CanWrite` だけを見る | T1・T2・T13 |
| 2 | 保存の成功が確定するまで未保存の変更を失わない | `_unsaved` は書けたときだけ空にする。スナップショットは作品が中身と印を一緒に持つ | T3・T15・T16 |
| 3 | 再試行で同じ変更を二重に適用しない | 足すのは `Record`、書き直すのは `Save` と口を分ける | T4 |
| 4 | 復旧の後に既存データを何度も合算しない | 読み直しは `_stored` を置き換えるだけで、足し込まない | T4・T5 |
| 5 | Encode した結果は必ず Decode できる | コーデックは作品が持つ。サイズの上限は読み書きで同じ値を使う | T6・T10 |
| 6 | 壊れたデータの復旧・削除の方針を明示する | 置き換えるのは `WriteConfirmed`・`RemakeConfirmed` だけ | T7 |
| 7 | 未作成と I/O の失敗を区別する | `Missing` と `Unreadable` を分け、存在の確認は使わない | T8 |
| 8 | 表示だけで、内部の状態を正常として扱わない | 案内は `Existing` と結果から作り、別の bool を持たない | T9 |
| 9 | 保存の結果の通知は 1 回だけ | 結果は戻り値だけ。パッケージはイベントを出さず、作品は 1 か所で知らせる | T9 |
| 10 | 単一ライターの前提と原子的な置換を維持する | `FileSaveStore` の書き方を変えない | T11 |
| 11 | 明示の確認は、その 1 回の書き込みにだけ効く | 許可を状態に持たない。失敗・キャンセル・読み直し・別の操作に残りようがない | T14 |
| 12 | 結果の既定値は成功ではない | `SaveWriteStatus` の 0 は `NotAttempted` | T17 |
| 13 | 例外の後も、前に読めたことを根拠に書かない | `Load` は先に Unreadable にしてから読む | T12・T15 |

## API 案

B-4.2 で実装した。コードは [SaveSlot.cs](../../../packages/com.games100.save-text/Runtime/SaveSlot.cs)・[TallySave.cs](../../../packages/com.games100.save-text/Runtime/TallySave.cs)、契約と利用例は[パッケージの README](../../../packages/com.games100.save-text/README.md) を正とする。

| 口 | 内容 |
|---|---|
| `ExistingSave`・`SaveWriteStatus`・`SaveWriteResult` | 既存データの状態と、1 回の保存の結果 |
| `SaveDecoder<T>` | 作品のコーデック（拒否は false と理由） |
| `SaveSlot` | `Existing`・`ExistingReason`・`CanWrite`・`NeedsConfirm`・`Load`・`Write`・`WriteConfirmed`・`Delete` |
| `TallySave<T>` | `Total`・`HasUnsaved`・`Existing`・`ExistingReason`・`CanRemake`・`Record`（`out bool accepted` 付きもある）・`Save`・`ReloadIfProtected`・`RemakeConfirmed`・`RemakeUnlessRestored` |

### 実装で変えたこと（B-4.2）

| 案 | 実装 | 理由 |
|---|---|---|
| `Record` は受理してから `Save` を呼ぶ | 読み直した後の合算が例外なら、受理する前に戻す | 読み直して初めて分かった既存の分との合算が失敗すると、「合算の例外では受理していない」に反して受理が残り、渡し直すと二重に数えた |
| 失敗の理由は保存領域・コーデックの文字列のまま | 空なら「理由は分かりません」にする | 結果が失敗なのに案内が空になるのを防ぐ |
| 利用例 3 は「読めない → 読めた」だけを復旧とみなす | 「無い → 現れた」も同じに扱う | タイトルで「無い」と見せた後に現れたセーブを、「はじめから」が確認なしに上書きした（050 で直した場面と同じ） |

### 書かない読み直し（B-4.3a で追加）

097 で「記録を読みなおす」に `Save()` を使うと、未保存がなくてもファイルを今の形で書き直した（BOM・追加項目・更新日時が変わる）。書き込みに失敗しても「保存した」という出来事も出た。読み込みの復旧と保存を分けるため、`ExistingSave ReloadIfProtected()` を足した。中身は `Save`・`RemakeConfirmed` が使っていた読み直しと同じで、書く手順だけがない。契約はパッケージの README。

`TallySave` を作り直して読む方法は、「読めなかった」履歴が消え、その後に消えた記録を `Missing`（確認なしで書ける）と判断するので使わない。

### 例外の後に受理したかを伝える方法

合算の例外では未受理、それ以外の例外では受理済みになる。同じ型の例外がどちらからも出て、`HasUnsaved`・`Total` は受理しても変わらないことがあるので、公開の値だけでは「渡し直す」か「`Save` だけやり直す」かを決められなかった。

| 案 | 判断 |
|---|---|
| **A. `Record(T delta, out bool accepted)` を足す** | **採用。** 例外で抜けても `out` の値は呼び出し側に残る。元の例外をそのまま伝えられ、増える口は 1 つ。例外を受け止めない作品は `Record(delta)` のまま |
| B. 受理したかを持つ専用の例外で包む | 不採用。公開の型が増え、元の例外の型で受けられなくなる |
| C. 例外なら常に未受理（または常に受理済み）に揃える | 不採用。書き込みの例外では書けたかどうか分からず、未受理に戻すと渡し直しで二重に数えうる。常に受理済みにするには、合算できなかった差分を別に溜める仕組みが要る |
| D. 受理した数・版をプロパティで出す | 不採用。呼ぶ前の値を覚えて比べる手順が要り、忘れると A より誤りやすい |

### 上書きの確認の渡し方（D2）

| 案 | 内容 | 判断 |
|---|---|---|
| 許可を状態に持つ（`GrantOverwrite`） | 最初の案。確認の後、次の書き込みまで許可が残る | 不採用。書き込みに失敗した後や、キャンセルの後の別の保存・削除で使えてしまうことを試作で再現した |
| 許可の札（トークン）を返す | 状態の版と操作の種類を持つ札を渡して書く | 不採用。安全だが、札の型・版・期限の検査が増える。画面が札を持ち回るので取り違えの余地も残る |
| **操作ごとの口（`WriteConfirmed`）** | 確認の画面で「はい」を選んだ処理が、その場で 1 回だけ呼ぶ | **採用。** 許可が残る場所がなく、型も増えない |

- `DeleteConfirmed` は設けない。読めないセーブを消したい作品がない。
- 確認の画面を開いた後に読めるようになることがあるので、作品は「はい」を受けたら先に読み直す。読めたら、スナップショットは上書きをやめて「つづきから」を出し、通算型は合算して書く（`RemakeConfirmed` の中で行う）。
- **復旧の印は、画面の遷移ではなく「守っている状態 → 読めた」の変化で立てる。** 「はじめから」を押したときにだけ復旧を見る作りだと、確認を取り消して戻ったタイトルで復旧した場合に印が付かず、次の「はじめから」が確かめずに上書きする（050 で再現）。印は、そのセーブで始めるか上書きするまで残す。
- 確認の既定の項目は「やめる」にする。開いた決定の連打・長押しで通らないよう、画面の版も進める。

### 読めない記録のつくりなおし（F09）

`TallySave<T>.RemakeConfirmed` は、**読めない記録の代わりに、今回の未保存の分から新しい記録を書く**操作。0 に戻す「初期化」ではない。正常な記録を任意に消す機能は、今回の対象外とする。

| 場面 | 動き |
|---|---|
| 選べるとき（`CanRemake`） | 復号を拒否した、または読めなかった後に消えたとき。I/O の失敗は後で読めるかもしれないので、選ばせない |
| 確認 | 既定は「やめる」 |
| 「つくりなおす」を選んだ | 書く前に必ず読み直す |
| 読み直したら読めた | 捨てずに、元の記録と未保存の分を合算して書く |
| 読み直しても拒否・消失のまま | 未保存の分だけの記録を書く。未保存がなければ空の記録になる |
| 読み直したら I/O の失敗に変わっていた | 書かない（Blocked） |
| 書き込みに失敗した | 元のファイルも未保存の分も残る。もう一度書くには、もう一度確かめる |

**`RemakeUnlessRestored`（B-4.3c の 099 で追加）。** 上の「読めた」で未保存がないとき、`RemakeConfirmed` は正常な記録を今の形で書き直す（BOM・追加項目が消える）。099 は先に `ReloadIfProtected()` を呼んで避けたが、読み直しが 2 回になり、2 回目に戻った記録を書き直した（レビュー P2-1 で再現）。

| 案 | 判断 |
|---|---|
| A. `RemakeConfirmed` の契約を変える | 不採用。097 は結果の `Saved` で「保存しました」と「読めました」を分けている。戻り値の意味が変わると、097 の表示とテストも変わる |
| B. 小さな口を足す | **採用**。判定と書き込みを、共通側の 1 回の読み直しで済ませる。結果は既にある `NotAttempted` で表せる。097 は変わらない |
| C. 099 側で解決する | 不可。何回目の読み直しで戻っても避けるには、`RemakeConfirmed` が中で読んだ結果を、書く前に知る必要がある。保存領域や符号化の関数に割り込めばできるが、回避処理になる |
| D. 制限として書くだけ | 不採用。今回の範囲は防げる。残る「読み直してから書くまで」の間だけを、単一ライターの前提の制限とする |

079・080 の初期化は下書きも消す別の機能で、変えない。（**B-4.5a-1 で変更：** F20 のため、確認付きの上書きに替えた。[findings-closure.md](findings-closure.md)）

| 観点 | 方針 |
|---|---|
| 状態の持ち主 | 既存データの状態は `SaveSlot`、累計と未保存分は `TallySave<T>`、スナップショットの中身と未保存の印は作品の Flow |
| 読み書きの責務 | ファイルは `ISaveStore`、文字列と値の変換は作品のコーデック、書いてよいかは `SaveSlot` |
| 例外 | I/O と壊れたデータは戻り値。例外は使い方の誤り（引数の null・空の内容）と、作品の関数が投げたものだけ。内部の状態は「失敗の種類ごとの状態」の表のとおりにしてから出す。091 の Encode の例外は、今までどおり作品が受ける |
| 合算の関数 | 空を足しても変わらず、足す順と括り方に依らないこと（飽和加算・最小・最大・論理和）。作品のテストで確かめる |
| 可変の参照の共有 | `TallySave<T>` は `where T : struct`。作品は `readonly struct` にし、配列などの参照を入れない。`SaveSlot` は値を持たず、文字列だけを受け取る |
| スレッド・同時実行 | メインスレッドだけ。プロセスは 1 つを前提にする |

`where T : struct` は、参照の入った struct までは防げない。通算型の 5 作品の値は int だけなので、これで足りる。

### 既存の型との関係

| 型 | 変更 |
|---|---|
| `ISaveStore` | 変えない。`SaveReadStatus` にも値を足さない（作品の `switch` の `default` が「読めた」を受けているため） |
| `SaveLines`・`SaveError` | 変えない。`SaveDecoder<T>` の理由は文字列で受ける。`SaveError` を返すコーデックは `error.Message` を渡す |
| `MemorySaveStore` | 変えない。失敗注入をそのまま使う |
| `FileSaveStore` | 上限付きのコンストラクタを足す（下）。今のコンストラクタは残す |

```csharp
/// <param name="maxBytes">UTF-8 のバイト数の上限。読むときは中身を読む前に、書くときは一時ファイルを作る前に確かめる。</param>
public FileSaveStore(string filePath, int maxBytes)
```

- **単位はファイルの実際のバイト数。** コーデックの上限は文字数なので、別の値として持つ。バイトの上限は `3L × ファイル全体の文字数の上限 + 3`（BOM）を基準にする（UTF-8 は UTF-16 の 1 単位あたり最大 3 バイト）。本文だけの上限なら、見出し・署名・改行も含める。
- **BOM：** 書くときは付けない（今と同じ）。読むときは今の `File.ReadAllText` と同じく BOM を見つけたら取り除く。BOM の 3 バイトも上限に数える。UTF-16・UTF-32 の BOM の判別も今と同じになる。
- **既存のファイルとの互換：** 上限以下のファイルは、今と同じ文字列として読める。上限を超える既存のファイルは `Failed` と理由で返すので `Unreadable` になり、守られる（消えも書き換わりもしない）。作品ごとの上限は、その作品が書ける最大の大きさより大きくすることをテストで確かめる。064 の台帳（最大 14420 行）は約 0.5 MB になる見込みなので 2 MB 以上にする。
- **読み込み：** 開いたストリームの長さを 1 回だけ見て判定し、その値で場所を取る。読む量も上限 ＋ 1 バイトで止める（確かめた後に伸びても全部読まない）。
- **書き込み：** `UTF8Encoding.GetByteCount` で確かめ、超えたら一時ファイルを作る前に失敗を返す。既存のファイルは変わらない。

### 進行スナップショットの共通型（B-4.3a の仕上げで追加）

070 と 095 を `SaveSlot` で移した結果、同じ守りが両方に残った。`TallySave<T>`（合算する保存）と同じ位置に、`SnapshotSave<T>`（置き換える保存）を足した。契約は[パッケージの README](../../../packages/com.games100.save-text/README.md#snapshotsave)。`SaveSlot`・`TallySave<T>` は変えていない。

**070 と 095 で同じだったもの・違ったもの**

| 処理 | 070 | 095 | 置き場所 |
|---|---|---|---|
| 読み直し、読めた写し、読んだ文字列の控え | `ReadSave`・`_saved`・`_readText` | 同じ | 共通 |
| 見つけたセーブの印 | `FoundSave` | 同じ | 共通 |
| 今の進行のものか | `KnowsSave` | 同じ | 共通 |
| 書く前の読み直し | 手動の保存 | 自動・手動の両方 | 共通（`Write` の中） |
| 確認の相手 | 決定の直前の値 | 開いた時点の値（`_overwriteTarget`） | 共通。095 の形に揃えた |
| 確認の決定での照合と書き分け | `ConfirmOverwrite` | 同じ | 共通 |
| 「続きから」での読み直し | 今の進行のものでなければ | いつも | 共通は 070 の形。095 は先に `Reload` を呼び、読めたときだけ `TryTake` へ進む |
| 自動保存の保留と、確認中の `SaveNow` | ない | ある | 作品 |
| やめた後の案内の復元、読み直した行 | ない | ある | 作品 |
| 未保存の判定、確認の画面、破棄の確認、文言、音 | ある | ある | 作品（違うところが多い） |

**主な判断**

| 論点 | 判断 |
|---|---|
| 守りを `SaveSlot` に入れるか | 入れない。`TallySave<T>` は復旧したら合算して書くので、守りを外す口が要る |
| 判定を作品に任せるか | 任せない。`Write` が自分で読み直して断る。作品が `Found` を見なくても上書きできない |
| 確認の渡し方 | 券（`OverwriteTicket`）。D2 では、画面が持ち回る型が増えるとして見送った。095 のレビューで「確認中に別の読み込みがあると相手がすり替わる」ことが分かり、相手を持つ物が要るようになった。許可の状態は持たず、券は 1 回で使い切るので、D2 で避けた問題は起きない |
| 符号化の関数を渡すか | 渡さない。文字列で受け取れば、読み直しが符号化しないことは型で決まり、`T` を書くまでの間に変えられる心配もない。未保存の判定に使った文字列を、そのまま書ける |
| 読めたかを作品に聞くか | 聞かない。作品固有の引数はコンストラクタの 2 つ（保存領域・復号）だけで、例外的な分岐も要らなかった |
| 可変の `T` | 渡したら手放す。`T` の複製の関数は要らない |
| 削除 | 保存・引き継ぎに成功したときの権限で消す `Delete(ownership)` を足した（B-4.3b の 061。下の「終わった進行のセーブの削除」） |

**終わった進行のセーブの削除。** 061・064 は、試合が終わるとセーブを消す。「書いてよい」と「今の進行のものなので消してよい」は別の条件になる。正常な古いセーブ A があり、新しい試合 B の保存が一度も成功しないまま B が終わったとき、`Existing` は `Valid` でも A を消してはいけない。

初めは文字列を渡して比べる形にしたが、レビューの指摘で見直した。次の 5 つの誤用がどれも成立する（テストで再現した）：起動時に読んだだけのセーブ・採用していない `Found`・保存に失敗した後の古いセーブを `Delete(save.Content!)` で消す、同じ文字列で保存し直した後に古い削除のやり直しで新しいセーブを消す、別の `SnapshotSave` から消す。

| 比べる点 | A. 文字列を渡す | **B. 成功時に渡す権限の型（採用）** | C. 共通型が所有を覚える |
|---|---|---|---|
| 読んだだけ・`Found` | 消せてしまう。守るのは使う側の注意 | 権限を得る口がない | `Delete()` の中で断れる |
| 保存に失敗した | 今の `Content` を渡すと古いセーブが消える | 渡さない。前の権限は有効のまま | 前の所有が残り、新しい進行の終わりに前のセーブを消す。手放す口を呼び忘れると起きる |
| 同じ文字列で保存し直した | 古い要求で新しいセーブが消える | 参照で比べるので失効する | 消し直しと新しい進行の削除を呼び分けられない |
| 別の `SnapshotSave` への流用 | 消せる | `NotAttempted` で断る | 渡す物がない |
| 失敗後の再試行 | 同じ文字列 | 同じ権限 | できるが、次の進行と混ざる |
| 共通型の状態 | 0 | 1（最後に渡した権限） | 2（所有しているか・消し残しか） |
| 公開 API | `Delete` | 型 1、`Write`・`WriteConfirmed`・`TryTake` の `out` 付き、`Delete`、`Completed` | `Delete`・手放す・消し残しの問い合わせ |
| 使う側の状態 | 文字列 2 つ | 権限 2 つ（形は同じ） | 0。ただし新しい進行のたびに手放す |

- B の権限は `out` で渡す。`save.Ownership` のような「今の権限」を返す口は、一度も保存できていない新しい進行が、前の進行の権限を読めてしまうので作らない。
- 既存の `Write`・`TryTake`・`Reload`・`WriteConfirmed` は署名も結果も変えない（`out` 付きを呼ぶだけ）。`SaveWriteResult` は `TallySave`・`SaveSlot` と共用なので、権限を載せない。
- 失効した権限は `Replaced`（そのセーブはもう残っていない）で返し、保存先に触れない。別の保存先の権限は呼び出しの誤りなので `NotAttempted`。
- ほかに、作品だけで `TryDelete` を直接呼ぶ案（照合が重複し、状態がずれる）と、「終了済み」のセーブで置き換える案（保存形式が変わる）も不採用。
- どの権限が今の進行のものか・消せなかったときの再試行と画面は作品が持つ。共通型に試合の終わりの概念は入らない。
- 別のセーブがあれば消さずに `Found` にする。以後の `Write` も確かめるまで断る。

**`Found` の寿命。** `Found` は最後に読めたときだけ true で、守りの全体は `IsProtected`（`Found`・`Unreadable`・`Rejected`・`Vanished`）で見る。

- 引き継ぐか上書きできたら、どちらも false。
- 見つけた後に `Unreadable`・`Rejected` になったら、`Found` は false でも `IsProtected` は true。また読めたら `Found` に戻る。
- 見つけた後に `Missing` になったら、どちらも false。直前まで読めていたので `Vanished` にはせず、失うものが無いので確かめずに書く。書く前にまた現れたら `Found` になる。

070・095 の `FoundSave` と同じ規則で、共通化では変えていない（S02・S07・S20 で確かめている）。

**「続きから」で読む回数。** `TryTake` は、手元に渡せる値がなければ読み直す。先に `Reload` を呼ぶ作品は、読めなかったら `TryTake` を呼ばない。呼ぶともう一度読み、失敗を知らせずに始めうる（095 のレビューで指摘）。

**確かめた相手の引き継ぎ（B-4.5a-1 のレビューで追加）。** 079・080 の「見つかったセーブを使う」は、`Reload` して確認時の文字列と比べた後に `TryTake` を呼んでいた。見つけたセーブでは `TryTake` がもう一度読むので、その間に別のセーブに替わると、確かめていない方を引き継いで今の進行を失う。

| 案 | 判断 |
|---|---|
| A. 共通に `TryTakeConfirmed(ticket, out value)` を足す | **採用**。1 回の読み込みで比べ、比べた値をそのまま渡す。相手は既にある券が持つので、新しい型は要らない。`TryTake` などの契約は変えない |
| B-1. 作品側で、`TryTake` の後に比べる | 不可。違うと分かった時には、もう自分のセーブとして扱われ、`Found` が外れている。次の保存で確かめずに上書きする |
| B-2. 作品側で、確かめた中身を `WriteConfirmed` で書き直して引き継ぐ（078 の「続きから」の形） | 不採用。比べてから書くまでに別のセーブへ替わると、使うだけの操作がそれを上書きする。書けない間（容量不足など）は使えず、読むだけで済む操作が書き込みになる |
| B-3. 作品側で `SnapshotSave` を作り直す | 不可。作り直すと、最初に読めたものを何でも自分のセーブとみなす |

足したのは公開メソッド 1 つ。消す権限を渡す口は、使う作品がないので足していない。

**変異** は 19 通り（17〜35 番）で、全て検出した。初めは「相手の状態を比べない」を見逃した。文字列が無いまま「消えた」が「無い」に変わる場合にしか差が出ないので、専用のテストを足した。

### 利用例 1：通算の勝敗（098）

```csharp
internal readonly struct TeamWins
{
    public TeamWins(int crew, int impostor) { Crew = crew; Impostor = impostor; }
    public int Crew { get; }
    public int Impostor { get; }

    public static TeamWins Add(TeamWins a, TeamWins b) => new(
        Saturate(a.Crew, b.Crew),
        Saturate(a.Impostor, b.Impostor));

    // int のまま足すと、上限が int.MaxValue に近い作品であふれる
    private static int Saturate(int a, int b) => (int)Math.Min(TeamCodec.Max, (long)a + b);
}

internal sealed class TeamFlow
{
    private readonly TallySave<TeamWins> _save;
    private readonly List<FlowEvent> _events = new();

    public TeamFlow(Config config, ISaveStore store)
    {
        _save = new TallySave<TeamWins>(
            store,
            default,
            w => TeamCodec.Encode(config, w.Crew, w.Impostor),
            (string raw, out TeamWins w, out string reason) =>
            {
                var ok = TeamCodec.TryDecode(raw, config, out var crew, out var impostor, out reason);
                w = new TeamWins(crew, impostor);
                return ok;
            },
            TeamWins.Add);
    }

    public string? Notice { get; private set; }

    /// <summary>結果画面に「保存を再試行」を出すか。</summary>
    public bool CanRetry => _save.HasUnsaved;

    /// <summary>「読めない記録をつくりなおす」（確認の画面を開く。既定は「やめる」）を出すか。</summary>
    public bool CanRemake => _save.CanRemake;

    public void OnFinished(bool crewWon) => Show(_save.Record(crewWon ? new TeamWins(1, 0) : new TeamWins(0, 1)));

    public void OnRetry() => Show(_save.Save());

    /// <summary>
    /// 確認の画面で「つくりなおす」を選んだときだけ呼ぶ。今回の未保存の分から作り直す（正常な記録を 0 に戻す機能ではない）。
    /// 確認の間に元の記録が読めるようになっていたら、捨てずに合算する。
    /// </summary>
    public void OnRemakeConfirmed() => Show(_save.RemakeConfirmed());

    // 知らせる場所はここだけ。1 回の保存で 1 回だけ出る
    private void Show(SaveWriteResult result)
    {
        Notice = result.Status switch
        {
            SaveWriteStatus.Saved => null,
            SaveWriteStatus.Blocked => $"成績を読み込めませんでした：{result.Reason} 元の記録を保護しています。",
            _ => $"保存できませんでした：{result.Reason}",
        };
        _events.Add(result.Saved ? FlowEvent.Saved : FlowEvent.SaveFailed);
    }
}
```

### 利用例 2：最短タイムとクリア回数（099）

合算する型だけが変わり、Flow の側は利用例 1 と同じ。飽和の加算は long で行う。

```csharp
internal readonly struct TimeRecord
{
    public TimeRecord(int bestTicks, int clears) { BestTicks = bestTicks; Clears = clears; }
    public int BestTicks { get; }
    public int Clears { get; }

    /// <summary>最短は小さい方（0 は記録なし）、回数は足す。同じ記録を 2 回渡さないことは TallySave が保証する。</summary>
    public static TimeRecord Merge(TimeRecord a, TimeRecord b) => new(
        a.BestTicks == 0 ? b.BestTicks : b.BestTicks == 0 ? a.BestTicks : Math.Min(a.BestTicks, b.BestTicks),
        (int)Math.Min(TimeCodec.Max, (long)a.Clears + b.Clears));
}
```

### 利用例 3：進行スナップショット（070・091〜095 など）

**今は `SnapshotSave<T>` を使う（上の「進行スナップショットの共通型」）。** ここは `SaveSlot` を直接使っていたときの案として残す。

```csharp
internal sealed class SnapshotFlow
{
    private readonly Config _config;
    private readonly SaveSlot _slot;
    private Snapshot? _stored;
    private bool _unsaved;

    // 無い・読めないと見ていたセーブが読めた。ReadTitle だけが立て、そのセーブで始めるか上書きするまで残る
    private bool _recovered;

    public SnapshotFlow(Config config, ISaveStore store)
    {
        _config = config;
        _slot = new SaveSlot(store);
        ReadTitle();
    }

    public Snapshot? Current { get; private set; }
    public string Notice { get; private set; } = "";
    public bool CanContinue => _stored != null;

    /// <summary>「つづきから」。</summary>
    public bool TryContinue()
    {
        ReadTitle();
        if (_stored == null) { return false; }
        Current = _stored;
        _recovered = false;
        return true;
    }

    /// <summary>
    /// 「はじめから」。先に読み直し、まだ読めない・無い（読めない）と見ていたセーブが現れたときは false（上書きの確認を出す）。
    /// </summary>
    public bool TryStartNew()
    {
        ReadTitle();
        if (_slot.NeedsConfirm || _recovered) { return false; }
        Current = new Snapshot();
        _unsaved = true;
        return true;
    }

    /// <summary>確認の画面で「上書きして始める」を選んだ。最初の保存が、確かめた 1 回の書き込みになる。</summary>
    public bool StartNewConfirmed()
    {
        // 確認の間に読めるようになったら、上書きせずに「つづきから」を勧める
        if (ReadTitle()) { return false; }
        var fresh = new Snapshot();
        var content = SnapshotCodec.Encode(_config, fresh);
        if (!Accept(_slot.CanWrite ? _slot.Write(content) : _slot.WriteConfirmed(content))) { return false; }
        Current = fresh;
        _recovered = false;
        return true;
    }

    /// <summary>確認の画面で「やめる」。タイトルへ戻る経路は全て ReadTitle を通る。</summary>
    public void CancelStartNew() => ReadTitle();

    /// <summary>進行を変えたら呼ぶ。未保存かどうかは作品が持つ。</summary>
    public void OnChanged() => _unsaved = true;

    /// <summary>自動・手動・再試行の共通の口。失敗しても Current と未保存の印は残る。</summary>
    public bool SaveNow() => Current != null && Accept(_slot.Write(SnapshotCodec.Encode(_config, Current)));

    /// <summary>タイトルへ。未保存なら移らずに false を返し、作品が「再試行・破棄・取り消し」を選ばせる。</summary>
    public bool TryLeave()
    {
        if (_unsaved) { return false; }
        Leave();
        return true;
    }

    /// <summary>「保存せずに破棄」を選んだときだけ呼ぶ。</summary>
    public void DiscardAndLeave()
    {
        _unsaved = false;
        Leave();
    }

    private void Leave()
    {
        Current = null;
        ReadTitle();
    }

    /// <summary>読み直す。無い・読めないと見ていたセーブがこの読み直しで読めたら true。</summary>
    private bool ReadTitle()
    {
        var nothingToContinue = _slot.Existing == ExistingSave.Missing || _slot.NeedsConfirm;
        var existing = _slot.Load<Snapshot?>(Decode, out _stored);
        var recovered = nothingToContinue && existing == ExistingSave.Valid;
        if (recovered) { _recovered = true; }
        else if (existing != ExistingSave.Valid) { _recovered = false; }
        Notice = recovered ? "セーブを読めるようになりました"
            : _slot.NeedsConfirm ? $"セーブを読めません：{_slot.ExistingReason}" : "";
        return recovered;
    }

    private bool Accept(SaveWriteResult result)
    {
        Notice = result.Saved ? "" : $"保存できませんでした：{result.Reason}";
        if (result.Saved) { _unsaved = false; }
        return result.Saved;
    }

    private bool Decode(string raw, out Snapshot? value, out string reason) =>
        SnapshotCodec.TryDecode(raw, _config, out value, out reason);
}
```

最初の案はタイトルへ戻るときに `Current` を無条件に捨てていた（D4）。`TryLeave` が未保存なら移らず、作品が選ばせる形に直した。

`TryStartNew` が false で `CanContinue` なら、作品は「つづきから」にカーソルを合わせて知らせ、それでも「はじめから」を選んだら確認を出す（050 と同じ）。最初から読めたセーブがあるときの「はじめから」は、作品の今の仕様（確かめずに始める）を変えない。

078 は利用例 3 の `SaveNow` で、候補の複製に時刻を刻んで書き、`Saved` のときだけ本体に反映する。順序は今と同じ。（B-4.3b で `SnapshotSave<T>` を使って実装した。タイトルからの「はじめから」は、読めたセーブがあるときも確かめる。）

## 試作で確かめたこと

リポジトリの外で、D1〜D5 を反映した `SaveSlot`・`TallySave<T>` とサイズ上限を動かした（.NET 9）。

- 直す前の試作で、指摘の D1・D2・D3・D5 がどれも起きることを先に確かめた。D4 は利用例のコードを読んで確かめた。
- 20000 シード × 30 操作（読み書きの失敗の切り替え、壊れたファイル、消失、記録、再試行、つくりなおし、再起動）を、テスト側の素朴な累計と毎回比べ、全て一致した。内訳は保存の成功 146336 回、保護 117961 回、書き込みの失敗 110840 回、読み直しての合算 7717 回、つくりなおし 1671 回、消失 1490 回。
- 個別の場面：default の結果、合算・符号化・復号の例外の後の内部の状態、失敗の後に許可が残らないこと、飽和、つくりなおしの各場面、利用例 3 の確認の間の復旧（取り消し・「はい」の両方）。
- 変異 8 件（I/O の失敗でもつくりなおす・常に書ける・消失を「なし」とみなす・読み直しで足し込む・読む前に状態を落とさない・書けた後に未保存分を残す・既定値を成功にする・確認が要らないときも確認付きの口が書く）は、全て失敗として見つかった。
- サイズの上限は、一時フォルダの実ファイルで、ちょうど・1 バイト超・BOM 付き・ロック中を確かめた。乱択の照合には含めていない。
- 試作は B-4.2 で本番の実装とテストに置き換えた。今の結果は [test-matrix.md](test-matrix.md#b-42-の結果) にある。

## 決定した論点

2026-12-22 のレビューで決まった。

| # | 論点 | 決定 | 時期 |
|---|---|---|---|
| 1 | 読めないセーブがあるときの「はじめから」 | 先に読み直し、まだ読めなければ上書きの確認を求める | 050・078 は済み（078 は共通の型に合わせ、まだ読めない間は確かめても書けないので、保存を保留して始める）。061・064 は 078 と同じ形で済み |
| 2 | 096 | 097〜100 と同じく復旧できるようにする。README とテスト 1 件の変更も承認済み | B-4.4 |
| 3 | 読めなかったファイルが後で消えたとき | 保護を続け、確認の後に新しく作る | 045・046・050 は済み。ほかは採用と同時 |
| 4 | 096〜100 の「読めない記録をつくりなおす」 | 足す（2 回目のレビューで「記録を初期化」から変更。正常な記録の任意の消去は対象外） | B-4.3a・B-4.3c・B-4.4 |
| 5 | P1 を直す順序 | 045・046・050 は作品の中で先に直す | 済み（B-4.1b） |
| 6 | 041・045・046・050 の範囲 | 保存領域だけを共通版に替え、形式は変えない | B-4.4。[TODO.md](../../TODO.md) も直した |

論点 6 で形式が変わらないのは、`FileSaveStore` が渡された文字列を同じ文字コード（BOM なし UTF-8）で書くだけだから。`SaveText` を替えなければファイルの中身は変わらない。

## 設計レビューへの対応（B-4.1a）

| 指摘 | 確かめた結果 | 対応 |
|---|---|---|
| D1 読み込み失敗の後の「なし」 | 起きる。`SaveSlot` を直接使う作品では、消えた後に確かめずに書けた（守っていたのは `TallySave` だけ） | `Vanished` を足し、`SaveSlot` 自身が守る。両方の型で同じになる |
| D2 許可の寿命と対象 | 起きる。上書きに失敗した後も許可が残り、削除にも使えた | 許可の状態をなくし、`WriteConfirmed` の 1 回だけにした |
| D3 未保存と例外 | 起きる。符号化の例外の後、記録はメモリにあるのに未保存の印が付かなかった | 未保存（受理したか）と試行の結果を分け、失敗の種類ごとの状態を表にした |
| D4 スナップショットの破棄 | 起きる（利用例 3 を読んで確認） | 未保存の印と中身を作品が一緒に持ち、`TryLeave`・`DiscardAndLeave` に分けた |
| D5 default が成功になる | 起きる | 0 を `NotAttempted` にした |
| D5 飽和の加算があふれる | 起きる（上限が int.MaxValue に近いとき）。利用例の上限 1000000 では起きないが、写して使うと危ない | long で足す |
| D5 上限の単位・BOM・互換 | 書いていなかった | 「既存の型との関係」に明記し、試作で確かめた |
| D5 復号の例外の後の Valid | 起きる。前の Valid のまま上書きできた | 読む前に Unreadable にする |

### 2 回目のレビュー

| 指摘 | 確かめた結果 | 対応 |
|---|---|---|
| P1-1 050 の取り消し経由の復旧 | 起きる。利用例 3 にも同じ抜け道があった | 復旧の印を「守っている状態 → 読めた」の変化で立てる |
| P2-1 作り直しと初期化の混同 | `SaveConfirmed` は累計を書くので、初期化ではなかった。I/O の失敗のときも作り直せた | `RemakeConfirmed`・`CanRemake`・`OnRemakeConfirmed` に改め、I/O の失敗では書かない |
