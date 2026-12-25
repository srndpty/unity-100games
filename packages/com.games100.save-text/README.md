# Save Text

行指向テキストのセーブと、既存のセーブを失わないための部品。Unity API に依存しない。

| 型 | 責務 |
|---|---|
| `SaveLines`・`SaveError` | 文字列の形式。`key=value` の行、チェックサム、種類・版・指紋の照合 |
| `ISaveStore`・`FileSaveStore`・`MemorySaveStore` | 文字列の置き場所。I/O の失敗を結果で返す |
| `ProbeStore`・`ScriptedReadStore` | テスト専用（別のアセンブリ）。回数の観測と、失敗・例外・読み込み結果の注入 |
| `SaveSlot` | 既存のセーブを上書き・削除してよいかを決める。中身の型も未保存の変更も知らない |
| `SnapshotSave<T>` | 進行のスナップショット（続きから遊ぶセーブ）。中で `SaveSlot` を使い、今の進行のものと分かっていないセーブを、確かめた相手と同じときだけ上書きする |
| `TallySave<T>` | 通算記録（勝敗・最短・回数）。中で `SaveSlot` を使い、未保存の分を 1 回だけ合算する |
| `TallyRecovery<T>` | `TallySave<T>` の復旧。今選べる操作を決め、結末を分類する |
| `RecoveryMenu` | ふだんの項目に復旧の操作を挟み、描く名前・行う操作・元の番号を 1 回の計算で決める |
| `FailureReason` | 失敗の理由を 1 行にし、長ければ中ほどを省く |

進行のスナップショットは `SnapshotSave<T>`、試合ごとに足していく記録は `TallySave<T>` を使う。`SaveSlot` はこの 2 つの土台で、作品から直接は使わない。画面・案内の文・保存の時期・置き場所は作品が決める。

設計の理由は [design.md](../../plan/refactoring/phase-b4/design.md)、テストの一覧は [test-matrix.md](../../plan/refactoring/phase-b4/test-matrix.md)。

## SaveSlot

| `Existing` | 意味 | `Write`・`Delete` | `WriteConfirmed` |
|---|---|---|---|
| `Unread` | まだ読んでいない | 断る | 断る |
| `Missing` | 初めから無い | できる | 断る（確認の対象がない） |
| `Valid` | 読めた、または自分が書いた | できる | 断る（同上） |
| `Unreadable` | I/O の失敗か例外 | 断る | できる |
| `Rejected` | 復号を拒否した（破損・版・指紋） | 断る | できる |
| `Vanished` | 読めなかった後に消えた | 断る | できる |

- 断ったときは保存領域を呼ばず、`Blocked` と理由（削除は false と理由）を返す。
- `Vanished` は、何度読み直して「無い」でも `Missing` にならない。読めるようになれば `Valid` に戻る。
- 書き込み・削除に失敗しても、ファイルと `Existing` は前のまま。
- `WriteConfirmed` の許可は、その 1 回の呼び出しだけに効く。失敗したら、もう一度プレイヤーに確かめる。上書きの確認で削除はできない。
- `default(SaveWriteResult)` は `NotAttempted` で、成功ではない。

## SnapshotSave

`SaveSlot` は、読めたセーブなら書き込みを許す。そのため「無い・読めない」と見せた後に現れたセーブを、今の進行と別のものとして守るのは作品の仕事だった。`SnapshotSave<T>` がそれを引き受ける。

| 状態 | なり方 | `Write` | `AskOverwrite` |
|---|---|---|---|
| 無い（`Missing`） | 初めから無い | 読み直して、無いままなら書く | null |
| 今の進行のもの（`Valid`、`Found` は false） | 起動から読めていた・`TryTake` で引き継いだ・自分で書いた | そのまま書く | null |
| 見つけた（`Valid`、`Found` は true） | 「無い・読めない」と見た後に読めた | 読み直して断る | 確かめられる |
| `Rejected`・`Vanished` | 復号を拒否した・読めなかった後に消えた | 読み直して断る | 確かめられる |
| `Unreadable` | I/O の失敗か例外 | 読み直して断る | null（後で読めるかもしれない） |

- 作ると同時に 1 回読むので、`Unread` にはならない。
- **`Write` は必要なら自分で読み直す。** 作品が判定を書き忘れても、守っているセーブには書かず `Blocked` を返す。読み直して守るものが無くなっていれば書く。
- **`Reload` は書き込み・削除をしない。** 今の進行も、開いている確認の相手も変えない。
- 確認をやめる・書けない・読み直してまた読めた、では `Found` は true のまま。

### `Found` と `IsProtected`

`Found` は「最後に読んだとき読めた、今の進行のものではないセーブ」だけの印。`IsProtected` は「`Write` が断る状態」の全体で、`Found` のほかに `Unreadable`・`Rejected`・`Vanished` を含む。保存を保留しているかは `IsProtected` で、「続きから」で始められる別のセーブがあるかは `Found` で見る。

`Found` が true のセーブに、その後起きること。

| 起きたこと | `Found` | `IsProtected` | その後 |
|---|---|---|---|
| 引き継いだ・上書きできた | false | false | 今の進行のもの |
| 読み直したら `Unreadable`・`Rejected` | false | **true** | 守りは続く。また読めたら `Found` は true に戻る。先に消えていたら `Vanished` として守る |
| 読み直したら無かった（`Missing`） | false | **false** | 直前まで読めていたので `Vanished` にはしない。失うセーブが無いので `Write` は確かめずに書く |
| 無くなった後、書く前にまた現れた | true | true | `Write` が読み直して見つけ、断る |

### 上書きの確認

```csharp
_ticket = _save.AskOverwrite();                       // 確認の画面を開くとき。今の Existing・Content を相手として固定する
var result = _save.WriteConfirmed(_ticket, content);  // 「はい」。直前に読み直し、状態か文字列が違えば書かない
_save.CancelOverwrite();                              // 「やめる」
_save.TryTakeConfirmed(_ticket, out var found);       // 上書きの代わりに「見つかったセーブを使う」。1 回だけ読み、確かめた文字列と同じときだけ、その値を引き継ぐ
```

- 券は 1 回で使い切る。書けた・書けなかった・例外のどれでも、次はもう一度プレイヤーに確かめる。
- 使い終えた・やめた・開き直す前の・別の `SnapshotSave` の券では、保存領域を読みも書きもせず `Blocked` を返す。
- 中身だけが違う壊れたセーブどうしも、文字列で見分ける。
- **今の進行を捨てて「見つかったセーブを使う」ときは、`TryTake` ではなく `TryTakeConfirmed` を使う。** `TryTake` は今あるセーブを引き継ぐ口で、見つけたセーブなら必ず読み直す。先に `Reload` して比べても、比べた後の読み込みで別のセーブを受け取りうる。引き継いだ後に比べるのも遅い（もう自分のものとして扱われ、`Found` の守りが外れている）。
- `TryTakeConfirmed` も券を 1 回で使い切る。違う・読めない・壊れている・消えた・例外なら何も渡さず、守りは外れない（消えたときだけは、守るものが無くなる）。使えない券では読みもしない。書き込みはしない。消す権限は渡さず、前の権限は失効する。
- 失う進行がない「続きから」は、これまでどおり `TryTake` でよい。
- `AskOverwrite` は読み直さない。画面で説明する `Existing`・`ExistingReason`・`Stored` と同じ時点のものが相手になるよう、続けて呼ぶ。

### 終わった進行のセーブを消す

消すには権限（`SaveOwnership`）が要る。権限は、保存・引き継ぎに**成功したとき**の `out` でだけ受け取れる。

| 呼び出し | 権限 |
|---|---|
| `Write(content, out ownership)`・`WriteConfirmed(ticket, content, out ownership)` が Saved | 書いたセーブの権限 |
| `TryTake(out value, out ownership)` が true | 引き継いだセーブの権限 |
| `TryTakeConfirmed(ticket, out value)` が true | 渡さない。前の権限は失効する |
| 上の 4 つが失敗・`Reload`・起動時に読めた・`Found` | 渡さない（null）。前の権限はそのまま |

- 有効なのは最後に渡した 1 つだけ。次の保存・引き継ぎが成功するか、削除が完了すると失効する。`out` のない `Write` などで成功しても失効する。書いた文字列が同じでも、前の権限では消せない。
- `Delete(ownership)` は直前に必ず読み直し、保存先が `ownership.Content` と 1 文字も違わないときだけ消す。

| `SaveDeleteResult.Status` | 起きたこと | `Completed` |
|---|---|---|
| `Deleted` | 消した、または既に無かった。券と `Content` は残さない | true |
| `Replaced` | 権限のセーブは残っていない。別のセーブ・壊れたセーブがある（読めれば `Found` として守る）、または権限が失効している（読みもしない） | true |
| `Failed` | 読めない・消せない。残っているかもしれない。同じ権限で呼び直せる（例外のときも） | false |
| `NotAttempted` | 別の `SnapshotSave` の権限。何も読まず消していない | false |

- **権限を捨ててよいのは `Completed` のときだけ。** `Failed` 以外、のように判定しない。
- 前からあったセーブを消したいなら、先に `TryTake` で引き継ぐ。採用せずに消す口はない。
- 失敗と返ったのに実際は消えていた場合は、次の `Delete` か `Reload` で無いと分かる。
- 比べてから消すまでの間の差し替えは防げない（単一ライターの前提）。外から全く同じ文字列に書き直されたセーブは、見分けずに消す。
- 消せなかった権限を持っておくこと、消えるまで「続きから」に出さないことは、作品が行う。

```csharp
// 保存・引き継ぎで受け取った権限を _own に、新しい進行を始めたら _own = null
void OnFinished()
{
    _stale = _own ?? _stale;                  // 1 度も保存できていなければ、消すものは無い
    _own = null;
    RetryDelete();                            // タイトルへ戻るとき・続きから・はじめからでも、先に呼ぶ
}

void RetryDelete()
{
    if (_stale == null) { return; }
    var result = _save.Delete(_stale);
    if (result.Completed) { _stale = null; }
    else { ShowCannotDelete(result.Reason); }
}
```

### 値の持ち主

- `T` は可変の型でよい。復号の関数は、毎回新しい値を返す（前に返した値を使い回さない）。
- `TryTake` は値を渡して手放す。以後は渡した側だけが持つので、複製しなくてよい。もう一度呼ぶと、読み直した別の値を返す。
- `Stored` は案内の文を作るために見るだけ。書き換えると、次の `TryTake` が書き換えた値を渡す。型では防げない。
- `Write` は文字列で受け取るので、書いた後に進行を変えても影響しない。符号化の例外は、この型を呼ぶ前に起きる。

### 例外

復号の関数・保存領域の例外はそのまま伝える。読み込みの例外の後は `Unreadable` になり、次に読めたセーブは見つけたセーブとして守る。書き込みの例外では状態は変わらない。

### 防げないこと

- 保存領域を作品が直接書く。`SnapshotSave` に渡した `ISaveStore` へは、ほかから書かない。同じ保存先に 2 つ作らない。
- 画面を出さずに `AskOverwrite` と `WriteConfirmed` を続けて呼ぶ。
- `Blocked` を無視して、保存できていないことを知らせない。
- 起動から読めているセーブを、別の進行（「最初から」）で上書きする。確かめるかは作品が決める。

## TallySave

保存済みの分と未保存の分を分けて持ち、`Total` はこの 2 つの合算になる。

- `Record(delta)` は 1 試合ぶんを受理して保存する。**同じ試合を 2 回渡さない。** やり直すのは `Save()` で、記録は増えない。
- 読めていない間は、`Record`・`Save`・`RemakeConfirmed` （`RemakeUnlessRestored` も）のたびに先に読み直す。読めたら、元の記録と未保存の分を 1 回だけ合算して書く。
- `HasUnsaved` は「書けたと確かめていない記録がある」。直近の結果（戻り値）とは別の事実。未保存の分はメモリにあるだけなので、書けないまま終了すると失う。
- `Unsaved` は、受理したが書けたと確かめていない分だけの合算（なければ `empty`）。「未保存が何回」の案内に使う（045）。`Total` と元の記録の差では、回数が飽和したとき・最短や最多では求められない。読み取り専用で、`T` は値型なので、受け取った側が変えても記録は変わらない。
- 再試行の項目は `HasUnsaved`、作り直しの項目は `CanRemake` から出す。
- 未保存の分がなく `Existing` が `Unreadable` なら、読み直しの項目を出して `ReloadIfProtected()` を呼ぶ。

### 書かない読み直し

`ReloadIfProtected()` は、守っている記録（`Unreadable`・`Rejected`・`Vanished`）を読み直し、呼んだ後の `Existing` を返す。書き込み・削除・符号化をしないので、BOM や追加項目があるファイルも 1 バイトも変わらない。`Save()` は読めた後に今の形で書き直すので、読むだけの復旧には使わない。

| 読み直した結果 | `Total` | 未保存の分 |
|---|---|---|
| `Valid` | 元の記録と未保存の分の合算 | 残る。書くには `Save()` を呼ぶ |
| `Unreadable`・`Rejected`・`Vanished` | 変わらない | 残る。保護も続く（消えても `Missing` にしない） |

- 既に `Valid`・`Missing` なら、読まずに今の状態を返す。読めた後に外で変わったことは調べない。
- 何度呼んでも二重に数えない。例外の後も、直ってから呼び直せる。
- 保存ではないので、「保存しました」とは知らせない。

### 合算の関数と値

- `empty` を足しても変わらない。`default(T)` が空とは限らないので、必ず渡す。
- 足す順と括り方に依らない（飽和加算・最小・最大・論理和）。飽和加算は `long` で足してから切り詰める。
- `T` は不変の値（`readonly struct`）にし、配列などの参照を入れない。入れると、渡した側の変更が保存前の記録に混ざる。型では防げない。

### 読めない記録の作り直し

`RemakeConfirmed()` は、プレイヤーが確かめたときに 1 回だけ呼ぶ。正常な記録を 0 に戻す機能ではない。

- 選べるのは `Rejected`・`Vanished` だけ。`Unreadable` は後で読めるかもしれないので選べない。
- 書く前に読み直す。読めたら合算して書く。まだ `Rejected`・`Vanished` なら未保存の分から作る。`Unreadable` に変わっていたら書かない。
- 失敗したら元のファイルと未保存の分が残る。次の `Save` は、前の確認を使わない。

`RemakeUnlessRestored()` は同じ操作で、元の記録が戻っていて未保存の分もなければ、書かずに `NotAttempted` を返す。BOM や追加項目があるファイルも 1 バイトも変わらない。

| 読み直した結果 | 未保存なし | 未保存あり |
|---|---|---|
| `Valid` | **書かない（`NotAttempted`）**。`RemakeConfirmed` は今の形で書き直す | 1 回だけ合算して書く |
| `Rejected`・`Vanished` | 空の記録を書く | 未保存の分から書く |
| `Unreadable` | 書かない（`Blocked`） | 書かない（`Blocked`） |

- 新しく使う作品は、こちらを選ぶ。`RemakeConfirmed` の動きは変えていない。
- `ReloadIfProtected()` を先に呼んで分けない。2 回読むことになり、2 回目に戻った記録を書き直しうる。
- 読み直してから書くまでの間に外で戻った記録は、分からずに上書きする（単一ライターが前提）。

### 例外

I/O の失敗と復号の拒否は戻り値。例外は、引数の誤り（null・空の内容）と、作品の関数や保存領域が投げたもの、つまりプログラムの誤りだけで、そのまま伝える。

| 例外が起きた所 | `Record` に渡した試合 | `accepted` | 既存のセーブ | やり直し方 |
|---|---|---|---|---|
| `Record` の中の合算（読み直した後を含む） | 受理していない | false | 変わらない | `Record` に渡し直す |
| 読み込み・復号 | 受理済み | true | 変わらない。`Unreadable` になり、書かない | `Save` |
| 符号化・書き込み | 受理済み | true | 変わらない（書き込みは保存領域が原子的なら） | `Save` |
| `Save`・`RemakeConfirmed`・`RemakeUnlessRestored` の中 | 前に受理した分は残る | — | 変わらない | `Save` |
| `ReloadIfProtected` の中（読み込み・復号・合算） | 前に受理した分は残る | — | 変わらない | `ReloadIfProtected` |

例外を受け止めて続ける作品は、受理したかを `Record(delta, out accepted)` で受け取る。例外の型・`HasUnsaved`・`Total` では見分けられない（同じ型の例外が別の処理から出る。前の未保存分や飽和で、受理しても値が変わらないことがある）。例外なしで戻れば、保存の成否に依らず `accepted` は true なので、受け止めない作品は `Record(delta)` でよい。

```csharp
var accepted = false;
try { Show(_save.Record(delta, out accepted)); }
catch (Exception ex)
{
    // 受理済みなら次は Save()。未受理なら delta を持っておき、次も Record に渡す
    _pendingDelta = accepted ? (Wins?)null : delta;
    Report(ex);
}
```

コンストラクタの中の読み込み・復号の例外では、`TallySave` が作られない。ファイルは変わらない。

## TallyRecovery

`TallySave<T>` を渡して作り、以後はここを通して使う。記録の状態は持たず、毎回 `TallySave<T>` から求める。自分で持つのは、直近の書けない理由と結末だけ。画面・文言・確認・カーソル・出来事は作品が決める。

| 操作 | `Available()` に出るとき | 動き |
|---|---|---|
| `Record(delta)` | いつでも呼べる | 1 試合ぶんを受理して保存する |
| `Retry()` | 未保存の分がある | 書き直す。守っていれば先に読み直す |
| `Reload()` | `Unreadable` で、未保存の分がない | 読むだけで書かない |
| `RemakeConfirmed()` | `CanRemake`（`Rejected`・`Vanished`） | プレイヤーが確かめた 1 回だけ呼ぶ。`RemakeUnlessRestored()` と同じ |

選べない操作を呼んでも、保存領域に触れず、記録も理由も変えない。`Result` は `NotAttempted` になる。

| `Result` | 起きたこと | 作品の知らせ方 |
|---|---|---|
| `NotAttempted` | 何も試していない（default） | 知らせない |
| `Saved` | 書けた | 保存できた |
| `Failed` | 書けなかった、例外、または守ったため未保存の分が残った | 保存できなかった |
| `Restored` | 元の記録を読めた。書いていない | 「読めました」。保存の出来事は出さない |
| `StillProtected` | 読めないまま。未保存の分はない | `ReadFailure` を出す。保存の出来事は出さない |

例外はそのまま伝わる。`Result` は例外でも先に決まるので、finally で 1 回だけ写す。

```csharp
void Save(Action operate)
{
    try { operate(); }                 // 例：Save(_records.Retry)
    finally { Show(_records.Result); } // 1 回だけ
}
```

- `Reload()` の例外は保存の失敗ではないので `StillProtected` になる。`Record`・`Retry`・`RemakeConfirmed` の例外は `Failed` で、`WriteFailure` に理由が残る。
- `WriteFailure` は、断られずに行った次の操作で消える。守って書かなかったときは `ReadFailure` だけになる。
- 合算が例外を出さない記録で使う。出しうるなら受理されたかが分からないので、`TallySave.Record(delta, out accepted)` を直接使う。
- 連打を捨てる処理は持たない（作品の入力の仕事）。

## RecoveryMenu

選べる操作をメニューに挟み、番号の意味を決める。挟む位置と項目名は作品が渡す。作った後は変わらない。

```csharp
RecoveryMenu Menu => Screen switch
{
    FlowScreen.Title => new(Texts.TitleItems, Texts.TitleItems.Length, _records.Available(), Texts.SaveItem), // 末尾
    FlowScreen.Result => new(Texts.ResultItems, 1, _records.Available(), Texts.SaveItem),                     // 途中
    _ => new("戻る"),                                                                                        // 復旧を出さない
};

var menu = Menu;
if (menu.ActionAt(Cursor) is var action && action != RecoveryAction.None) { Choose(action); return; }
switch (menu.BaseIndexAt(Cursor)) { ... } // 挟む前の番号
```

| メンバー | 内容 |
|---|---|
| `Items`・`Count` | 描く項目名と数。`Items` は毎回写しを返すので、描く側はメニューが変わったときだけ取る |
| `ActionAt(index)` | 復旧の操作。ふだんの項目と範囲外は `None` |
| `BaseIndexAt(index)` | 挟む前の番号。復旧の操作と範囲外は -1 |
| `FirstRecovery` | 最初の復旧の操作の番号。なければ -1 |

- 渡せる操作は `Retry`・`Reload`・`Remake` だけ。`None` や未定義の値が 1 つでもあれば、項目名を求める前に `ArgumentException` で断る。挟む位置が範囲外なら `ArgumentOutOfRangeException`。
- 画面・確認・カーソル・版・連打の扱いは持たない。
- 記録の状態は追わない。状態が変わったら作り直し、描いた時の版と違うクリックは作品が捨てる。

## FileSaveStore の大きさの上限

`new FileSaveStore(path, maxBytes)`。上限のないコンストラクタの動きは前と同じ。

- 単位はファイルの実際のバイト数（UTF-8）。BOM があれば 3 バイトも数える。ちょうどまで読み書きできる。
- 超えるファイルは全部を読まずに `Failed` にする（`SaveSlot` では `Unreadable` になり、守られる）。超える内容は一時ファイルを作る前に断る。
- 長さは 1 回だけ見て、確かめた値で場所を取る。読んでいる間に伸びても、読むのは上限 ＋ 1 バイトまで。
- **選び方：** コーデックの上限が文字数（`string.Length`）なら、`3L * 文字数の上限 + 3` を基準にする（UTF-16 の 1 単位は UTF-8 で最大 3 バイト、BOM が 3 バイト）。文字数はファイル全体で数える。本文だけの上限なら、見出し・署名・改行も足す。小さすぎると、前に書けたセーブが読めなくなる。
- 値は作品ごとに、移すときに決める（共通の既定値は置かない）。その作品が書ける最大のセーブを、符号化・保存・読み直しできることを作品のテストで確かめる。

## 前提と互換性

- 書くプロセスは 1 つ。複数のプロセスの排他はしない。`Valid`・`Missing` と確かめた後に外から変わったファイルは、読み直すまで分からない。メインスレッドから使う。
- 操作と操作の間で止まっても、古い内容か新しい内容のどちらかが残る。電源断を含む永続性は保証しない。
- `SaveSlot`・`SnapshotSave<T>`・`TallySave<T>` は文字列の中身を変えない。コーデックを変えずに載せ替えれば、形式・版・指紋・パスはそのままで、既存のセーブを読める。

## 利用例

### 通算記録

```csharp
_save = new TallySave<Wins>(store, new Wins(0, 0), w => Codec.Encode(config, w), Decode, Wins.Merge);

void OnFinished(Wins delta) => Show(_save.Record(delta)); // 1 試合に 1 回
void OnRetry() => Show(_save.Save());                     // _save.HasUnsaved のとき
void OnRemakeConfirmed() => Show(_save.RemakeConfirmed()); // _save.CanRemake のとき、確認の「はい」から

// 知らせる場所は 1 か所にする
void Show(SaveWriteResult result) => Notice = result.Saved ? "" : "保存できませんでした：" + result.Reason;
```

### スナップショット

```csharp
_save = new SnapshotSave<World>(store, Decode);

bool Continue() => _save.TryTake(out _world);  // false なら Existing・ExistingReason で理由を出す

void RequestSave()
{
    var result = _save.Write(Encode(_world));
    if (result.Status != SaveWriteStatus.Blocked) { Show(result); return; }

    _ticket = _save.AskOverwrite();
    if (_ticket == null) { ShowUnreadable(_save.ExistingReason); }
    else { OpenConfirm(_save.Existing, _save.ExistingReason, _save.Stored); } // 初めに選ぶのは「やめる」
}

void OnYes() => Show(_save.WriteConfirmed(_ticket!, Encode(_world))); // Blocked なら相手が変わった
void OnNo() => _save.CancelOverwrite();
```

- 自動保存は `Write` だけを呼び、`Blocked` なら画面を遮らずに保留を知らせる。
- 確認の画面が出ている間の保存の要求は、作品が断る（相手は替わらないが、守るものが無くなっていれば書けてしまう）。
- 未保存の印と中身は作品が一緒に持つ。未保存のままタイトルへ戻るときは、再試行・破棄・取り消しを選ばせる。
- 実際の作品は 070 の `BuildFlow`（手動だけ）、095 の `OrbitFlow`（自動と手動）、061 の `FarmFlow`（毎朝の自動保存と、終わったときの削除）。`SaveSlot` を直接使う場合の手順は [SnapshotUsageTests.cs](Tests/SnapshotUsageTests.cs) に残してある。

## テスト用の保存先（TestSupport）

`SaveText.TestSupport` は、作品とこのパッケージのテストだけが使う。`UNITY_INCLUDE_TESTS` と `autoReferenced: false` で、通常の Player と製品のアセンブリには入らない。NUnit・UnityEngine・Editor に依存しない。

| 型 | 役割 |
|---|---|
| `ProbeStore` | 保存先を包み、呼ばれた回数を数え、決めた失敗・例外だけを起こす。`new ProbeStore(中身)` はメモリ、`new ProbeStore(保存先)` は実ファイルなども包む |
| `ScriptedReadStore` | 読み込みの結果を予定した順に 1 回ずつ返す。予定を使い切った後の読み込みは例外。数えるときは `ProbeStore` で包む |

**回数の意味**

| 名前 | 増えるとき |
|---|---|
| `ReadCalls`・`WriteCalls`・`DeleteCalls` | 呼ばれるたび。成功、失敗、例外、直前の処理の例外の全て。`Missing` の読み込みと、記録がなくて何も消さなかった正常終了も含む |
| `SuccessfulWrites` | 包んだ保存先が書けたと返したときだけ |
| `MemorySaveStore.Writes` | 成功した書き込みだけ（元からの意味。変えていない） |

「書いていない」ことは `WriteCalls` で確かめる。成功の回数では、書こうとして失敗したときも 0 になる。読み込みと消去の成功の回数は、使うテストがないので持たない。

**1 回の呼び出しの順序**：数える（`ThrowAt…` の残りも、ここで進める）→ 直前の処理（`BeforeRead`・`BeforeWrite`）→ 例外 → 失敗 → 包んだ保存先 → 直後の処理（`AfterWrite`）。

- 例外は `ReadThrows` など（true の間ずっと）と `ThrowAtRead` など（今から数えて n 回目に 1 回だけ）。失敗は `ReadFailure` など（null に戻すまで）。両方を決めたら例外になる。`ThrowAt…` は、`…Throws` で投げている間も進む。
- 直前の処理が例外を投げたら、その例外をそのまま伝える。その呼び出しも `ThrowAt…` の 1 回に数えるので、`ThrowAtWrite = 1` と重なった例外は出ずに終わり、次の呼び出しへずれない。
- 直前の処理の中で決めた `…Throws`・`…Failure` は、その呼び出しに効く。`ThrowAt…` は次の呼び出しから数える（その呼び出しで投げるかは、処理の前に決まっていて、中で 0 にしても取り消せない）。
- 直前・直後の処理は 1 回だけ。続けるなら処理の中で設定し直す。`AfterWrite` は書けるまで残る。
- 起こした失敗・例外では、包んだ保存先を呼ばない。`DeleteLands` だけは、実際に消してから失敗・例外を伝える。
- `DeleteLands` で包んだ保存先が消せなかったら、「消えたのに失敗」を再現できていないので、`InvalidOperationException`（「DeleteLands の前提が成り立たない」）で知らせる。`LastInjected` には入らない。包んだ保存先が例外を投げたら、その例外をそのまま通す。どちらも消去は 1 回だけで、確かめるための読み込みはしない。
- 起こす例外は `NotSupportedException`（保存領域が結果に変えない種類）で、文言は「書く 2」のように操作と呼び出しの番号。`LastInjected` と同じ物かどうかで、包んだ保存先が投げた例外と見分けられる。
- `Memory.WriteFailure` は `MemorySaveStore` の失敗で、書き込みと消去の両方に効く。`ProbeStore.WriteFailure` は書き込みだけに効く。

使う側は、テストの asmdef の `references` に `SaveText.TestSupport`、`dotnet/App.Tests` の csproj に `SaveText.TestSupport.csproj` の `ProjectReference` を足す（`testables` の `com.games100.save-text` も要る）。

セーブの中身、状態の名前、参照モデル、期待値の計算は作品のテストに置く。このパッケージのテストは、検証の土台を独立に保つため、`SaveTestSupport.cs` の自前の保存先を使い続ける。

## テスト

```powershell
dotnet test "packages/com.games100.save-text/dotnet~/SaveText.Tests/SaveText.Tests.csproj"
```

モデルとの照合は、ふだんは 1,000 シード（`TallySave` は 30 操作、`SnapshotSave` は 40 操作）。20,000 シードは次で流す。落ちたら、シードと操作列が出る。

```powershell
dotnet test "packages/com.games100.save-text/dotnet~/SaveText.Tests/SaveText.Tests.csproj" --filter "Name~MatchesTheModel_Full" --logger "console;verbosity=normal"
```

保存の守りをわざと壊してテストが落ちることの確認（一時フォルダの写しだけを変える。約 1 分）。ビルドの失敗・テストの中断・結果ファイルの欠落は、検出に数えず失敗にする。

```powershell
pwsh -NoProfile -File "packages/com.games100.save-text/dotnet~/Test-Mutations.ps1"
```

Unity（Mono）では `dev test 100 -Unity` の EditMode で流れる。
