# Phase B-4 テスト計画

不変条件の番号は [design.md](design.md)、不具合の番号は [findings.md](findings.md)。

## 調査した時点の状態

2026-12-22 の調査で、既存の保存関係のテストだけを dotnet で実行し、全て通った（名前に Save・Record を含むもの。全テストと Unity 上のテストは実行していない）。

| 対象 | 件数 |
|---|---|
| `com.games100.save-text`（全件） | 21 |
| Core：041・045・046・050 | 3・19・10・21 |
| App：045・046・050・061・064・070・078 | 4・4・5・9・4・3・5 |
| App：091・092・093・094・095 | 19・12・8・6・6 |
| App：096・097・098・099・100 | 9・6・2・7・7 |

（調査した時点。今は 5 作品とも足した）091〜095 には、読み込みの失敗（`ReadFailure`）を使うテストがない。F02 が見つからなかった直接の理由になる。

## パッケージのテスト（B-4.2）

| # | テスト | 守る不変条件 | 方法 |
|---|---|---|---|
| T1 | 未読・Unreadable・Rejected・Vanished の間は、書き込みも削除もファイルを変えない | 1 | 状態ごとに `Content` を比べる |
| T2 | 実ファイルをロックしている間に読み、解放した後も上書きしない | 1・7 | 一時フォルダで `FileShare.None` を使う |
| T3 | 続けて 3 回以上失敗した後の成功で、その間の記録が全て入る | 2 | `WriteFailure` を切り替える |
| T4 | 読めない → 書けない → 書ける の順で、合算は 1 回だけ | 3・4 | 098 の既存テストと同じ手順 |
| T5 | 乱択の操作列で、素朴な累計と毎回一致する | 1〜4・11 | 試作のモデルを移す（消失と確認付きの上書きを含む）。シードは固定し、回数は実行時間で決める |
| T6 | 上限ちょうどのバイト数は読み書きでき、1 バイト超は両方とも失敗する | 5 | 実ファイル。文字数では上限内だがバイト数で超える多バイト文字、BOM 付き（3 バイトも数える。取り除いて読める）。失敗した書き込みで元のファイルが残り、一時ファイルもできない |
| T7 | つくりなおし：Rejected・Vanished だけで選べ、Unreadable では書かない。読み直して読めたら合算し、読めなければ未保存の分から書く。失敗したら元のファイルと未保存の分が残る。正常な記録は減らない | 2・6 | `CanRemake`・`RemakeConfirmed` を状態ごとに。確認の後の書き込みを失敗させる |
| T8 | 無い・読めない・壊れている・消えた を区別する | 7 | 実ファイルとメモリの両方 |
| T9 | 1 回の保存で結果は 1 つ。案内と未保存の項目が `Existing`・`HasUnsaved` と一致する | 8・9 | **作品側のテスト**（B-4.3） |
| T10 | Golden と 1 文字も違わず、読み戻すと全項目が一致する | 5 | **作品側のテスト**（B-4.3） |
| T11 | 置き換えの途中で失敗しても、古いファイルか新しいファイルのどちらかが残る。一時ファイルを残さない | 10 | 既存の `SaveStoreTests` を維持し、上限付きでも流す |
| T12 | 合算・符号化・復号の関数が例外を投げた後も、既存データを上書きしない | 1・4・13 | 例外の後にもう一度保存する |
| T13 | 読めなかった後に消えたら Vanished になり、「初めから無い」と違って確認なしに書けない。`SaveSlot`・`TallySave<T>` の両方 | 1・7 | 失敗 → 消失、拒否 → 消失、消失 → 復活 |
| T14 | 確認の効き目が残らない：失敗の後の `Write`・`Delete`、2 回目の `Write` は Blocked。読めている・未読のときの `WriteConfirmed` も Blocked | 11 | 操作の組ごとに `Content` を比べる |
| T15 | 例外の後の**内部の状態**：合算は受理しない／符号化は未保存が残る／復号は Unreadable になる | 2・13 | `Total`・`HasUnsaved`・`Existing` を例外の前後で比べ、直した後の再試行で 1 回だけ入ることも見る |
| T16 | 未保存のスナップショットを、選ばずに失わない。「印はあるが中身がない」にならない | 2 | **作品側のテスト**（B-4.3）。再試行・破棄・取り消しのそれぞれ |
| T17 | `default(SaveWriteResult)` は成功でない | 12 | 値を直接見る |
| T18 | 合算の関数：空が単位元、順と括り方に依らない、int.MaxValue 付近であふれない | 4 | **作品側のテスト**（B-4.3）。境界値の組 |
| T19 | 書かない読み直し：読めない・壊れている・消えた・例外のどこからでも、書き込み・削除・符号化をせず、未保存の分と保護を保ち、後の保存で 1 回だけ数える | 1・3・7 | `ReloadIfProtected`。呼び出し回数を数える保存領域と、モデル照合の操作に加える |

テストの有効性は、試作で見つかった次の変異で確かめる：`CanWrite` を常に true、消失を Missing とみなす、読み直しで足し込む、読む前に状態を落とさない、書けた後に未保存分を残す、0 を Saved にする、`WriteConfirmed` が `NeedsConfirm` を見ない、I/O の失敗でもつくりなおす。

巨大なファイルのテストは、上限を小さく（64 KB など）して「上限 ＋ 1 バイト」で行う。数十 MB のファイルは作らない。

### B-4.2 の結果

2026-12-22 に実装し、次を確かめた。テスト名の `T01` などは上の表の番号。流し方は[パッケージの README](../../../packages/com.games100.save-text/README.md#テスト)。

| テスト | 場所 |
|---|---|
| T1・T2・T8・T12・T13・T14・T17 | `SaveSlotTests` |
| T3・T4・T7・T13・T15、合算の規則 4 種 | `TallySaveTests` |
| T5 | `TallyModelTests` |
| T6・T11 | `FileSaveStoreLimitTests`（T11 は既存の `SaveStoreTests` も） |
| スナップショットの利用例 | `SnapshotUsageTests` |

| 実行環境 | 件数 | 結果 | T5 の全件（20,000 シード × 30 操作） |
|---|---|---|---|
| .NET 9（Windows） | 118（既存の 21 件を含む） | 全て成功 | 成功、約 1 秒 |
| Unity の Mono（作品 100 の EditMode） | 118 | 全て成功 | 成功、約 7 秒 |

T5 の操作の内訳（保存・失敗・保護・作り直しなどの回数）は、.NET と Mono で一致した。モデルは試合の一覧を持って期待値を毎回数え直し、製品の合算を使わない。

| 変異 | 落ちたテスト |
|---|---|
| 1 `CanWrite` を常に true | T1・T2・T4・T5・T7・T8・T12〜T15、利用例など 39 件 |
| 2 `Vanished` を `Missing` とみなす | T1・T5・T7・T8・T13・T14 の 9 件 |
| 3 読み直すたびに足し込む | T4・T5・T7・T13・T15、合算の規則の 13 件 |
| 4 読む前に守らない | T12 の 2 件 |
| 5 書けた後に未保存分を残す | T3・T4・T5、合算の規則など 6 件 |
| 6 default を成功にする | T17 の 1 件 |
| 7 `WriteConfirmed` が状態を見ない | T14 の 4 件 |
| 8 I/O の失敗でも作り直す | T5・T7 の 4 件 |
| 9 読み直した後の合算の例外で受理を戻さない（追加） | T15 の 2 件 |
| 10 読んだ量で止めない（追加） | T6 の 7 件 |
| 11 確かめた後に長さを取り直す（追加） | T6 の 1 件 |
| 12 読む量を残りで抑えない（追加） | T6 の 4 件 |
| 13 受理したのに未受理と返す（追加） | T15 など 11 件 |
| 14 受理を戻したのに受理済みと返す（追加） | T15 の 1 件 |

どれもビルドは通り、118 件が最後まで流れて、テストの失敗で見つかった。ビルドの失敗・テストの中断・結果ファイルの欠落や矛盾は、検出に数えない。

### 読み直しの追加（B-4.3a）

`ReloadIfProtected` を足し、T19（`TallySaveTests`、18 件）と、T5 のモデル照合に読み直しの操作を加えた。全部で 136 件になり、.NET 9 と Unity の Mono（作品 097 の EditMode）で全て成功した。20,000 シードの照合も両方で成功し、操作の内訳も一致した。読み直しの内訳は、読めた 621・読めない 24,145・拒否 1,413・消失 4,714・読まない 54,454。

上の 14 件の変異は全て検出したまま。次の 2 件を足した。

| 変異 | 落ちたテスト |
|---|---|
| 15 読み直しで書き込む | T5・T19 の 14 件 |
| 16 読み直しで未保存分を消す | T5・T19 の 10 件 |

### `SnapshotSave<T>` の追加（B-4.3a の仕上げ）

`SnapshotSaveTests.cs` に置いた。全部で 159 件（ほかに全件照合の Explicit 2 件）になり、.NET 9 と Unity の Mono（070・095・097 の EditMode）で全て成功した。

| # | テスト | 方法 |
|---|---|---|
| S01 | 始めの状態 10 通りの見え方 | 無い・起動から読めた・引き継いだ・書いた・見つけた 3 通り・読めない・壊れた・消えた |
| S02 | 確かめない保存が保存領域に届くのは、守るものがないときだけ | 始めの状態 10 × 直前の変化 5（同じ・消えた・別のセーブ・別の壊れ方・ロック）。書き込みの回数も数える |
| S03 | 確かめた相手と同じときだけ書く | 同じ 50 通り × 確認中の読み直しの有無 × 確認中の保存の有無。文字列が無いまま状態だけ変わる場合は別に置く |
| S04 | 読み直しは書かず、渡した進行を変えない | 50 通り × 3 回 |
| S05・S06 | 引き継いだ値を持ち続けない。見つけたセーブは今あるものを引き継ぐ | 渡した値を書き換えて読み直す |
| S07 | 見つけたセーブの守りは、引き継ぐか上書きするまで続く（読めない間は `Found` は false、`IsProtected` は true） | 読み直し・断られた保存・取り消し・ロックを挟む |
| S08・S09 | 券は成功・失敗・例外・引数の誤り・取り消し・開き直しで使えなくなる。別の保存先・開き直した保存先でも使えない | 断るときは読みもしないことを回数で確かめる |
| S10・S11 | 復号・読み込み・書き込みの例外と失敗の後も守る | 例外の後に保存・確認・引き継ぎ |
| S12 | 実ファイルのロックと、確認中の差し替え | 一時フォルダ |
| S20 | 参照モデルとの照合 | 1,000 シード × 40 操作（全件は 20,000）。モデルは「自分のものか」「失うかもしれないものを見たか」だけを持ち、`ExistingSave` で判断しない |

「未読では書かない・消さない」は、作るときに必ず読むことで満たす。変異は 19 通り（17〜35 番、`Test-Mutations.ps1`）を足し、合わせて 35 通りを全て検出した。

作品側では、画面・時機・通知の壊し方を 070 で 8 通り、095 で 22 通り流した。初めはそれぞれ 1 つを見逃したので、テストを足した。足した後は全て検出する。どちらのテストも、移行前のコードで通る。

- 070 `FailedContinue_TellsTheCurrentReason`：「続きから」で読めない理由が、タイトルで見たときと変わった。
- 095 `StartingOverAProtectedSaveSaysAutosaveIsHeld`：守っているセーブがあるまま始めると、保留を知らせる。

レビューで、095 の「つづきから」が 1 回の操作で 2 回読み、1 回目の失敗を隠して始めることが見つかった（載せ替えで入った不具合）。読み込みの結果を順番に返す保存領域で確かめる。`FailedContinueReadsOnceAndStaysOnTheTitle` の 3 件（読めない・壊れた・消えた）が修正前に失敗した。`SuccessfulContinueReadsOnce` と `FailedContinueOfAFoundSaveReadsOnce` は、正常な場合と見つけたセーブも 1 回で済むことを見る。

### `SaveOwnership` と `Delete` の追加（B-4.3b の 061）

| # | テスト | 方法 |
|---|---|---|
| S14 | 消すのは、直前に読んだ中身が権限のものと同じときだけ。完了した権限は、同じ文字列が戻ってきても使えない | 権限を得た後の見え方 9 × 直前の変化 5。読み・消しの回数も数える |
| S15 | 権限は、保存・引き継ぎに成功したときだけ渡る。公開の作り手がない | 始めの状態 10 × 書ける・書けない × 3 つの口 |
| S16 | 失敗・例外（実際に消えた場合も）の後に同じ権限で消し直せる。間に新しい進行の保存が失敗・例外になっても失わない | 失敗注入 |
| S17 | 失効した権限（同じ文字列の保存・引き継ぎ・確かめた上書きの後）と別の保存先の権限は、保存先に触れない。断られた権限は元の保存先で使える | 順に成功させる |
| S18 | 実ファイル | ロック・差し替え・引き継いで消す |
| S19 | 完了は `Deleted`・`Replaced` だけ | 知らない値を含む −1〜99 |
| S20 | 参照モデルに権限を足した | 1,000 シード（全件は 20,000） |

共通側の変異は 21 通り（36〜56 番）を足し、合わせて 56 通りを全て検出した。

### `RemakeUnlessRestored` の追加（B-4.3c の 099）

| # | テスト | 方法 |
|---|---|---|
| T7 | 確かめた後の 1 回の読み直しだけで決める。戻っていて足す分がなければ、書かず・符号化せず・中身も変えない | `T07_RemakeUnlessRestored_…`。戻った・破損・消失・読めない × 未保存の有無で、読み書きの回数も数える |
| T5 | 参照モデルに操作を足した | 1,000 シード（全件は 20,000） |

共通側の変異は 4 通り（57〜60 番：戻った記録を書き直す、未保存があっても書かない、足す分がなければ作り直さない、読み直しを 2 回に分ける）を足し、60 通りを全て検出した。`RemakeConfirmed` のテストは変えていない。

## 作品別の項目（B-4.3・B-4.4）

○＝今ある、△＝一部だけ、×＝ない、—＝対象外。× と △ を移行の PR で足す。

| 場面 | 070 | 078 | 091 | 092 | 093 | 094 | 095 | 096 | 097 | 098 | 099 | 100 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 保存して再起動で戻る | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 壊れたデータの拒否 | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 起動時の読み込み失敗を知らせる | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 読み込み失敗の後に上書きしない | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 壊れたデータを確認なしに上書きしない | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 復旧の後に 1 回だけ合算する | — | — | — | — | — | — | — | ○ | ○ | ○ | ○ | ○ |
| 書き込み失敗で進行を捨てない | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 失敗の後に再試行して保存できる | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 続けて失敗し、数試合分をまとめて保存する | — | — | — | — | — | — | — | ○ | ○ | ○ | ○ | ○ |
| 再試行の決定を 2 回押しても、別の項目が動かない | — | — | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| 失敗したままタイトルへ戻ったときの表示と再試行 | — | — | — | — | — | — | — | ○ | ○ | ○ | ○ | ○ |
| 結果の通知が 1 回だけ | ○ | × | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| Golden Test | ○ | × | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ |

この表は、テストの名前と、失敗注入を使う箇所を読んで付けた。B-4.3 で各作品に着手するときに、もう一度確かめる。

064 には、050 と同じ次の場面を足す（061・064・078 とも済み）：読めないときに「はじめから」を選んでも、確認の前にファイルが変わらない／確認の間・操作説明の間・上書きの失敗の後に復旧しても、次の「はじめから」が確かめる／復旧したセーブで始めた後は確認が残らない。

096〜100 には、書けない理由と未保存の数が結果画面とタイトルの両方に 1 回ずつ出ることと、つくりなおし（T7 の各場面）を足す。

### 078（B-4.3b）

| 場面 | テスト |
|---|---|
| F01 の再現（修正前に 4 件とも失敗） | `OverwriteRegressionTests` |
| 起動時の 4 状態と既定の操作 | `Launch_ReportsTheSaveAndNeverDefaultsToOverwriting` |
| ロック中・解除後の新規開始、消失・復旧・後発 | `StartWhileLocked_…`、`StartNew_AsksBeforeReplacingAnything`（9 通り） |
| プレイ中の復旧、保存してタイトルへ、結果画面 | `SaveRecoveredDuringPlay_…`、`SaveAndReturnToTitle_AsksWhenHeld`、`ResultWhileHeld_…` |
| 確認中の差し替え | `SaveReplacedWhileConfirming_IsNotOverwritten`（11 通り） |
| 精算の読み込み失敗・書き込み失敗・5 回失敗の後の成功・直後の再起動 | `Continue_ReadFailureStaysAndLaterSettlesOnce`、`SettlementFailures_ThenSuccessPaysExactlyOnce` |
| 精算に失敗した後の新規開始 | `AfterFailedSettlement_StartNewStillAsks` |
| 精算・引き継ぎの直前の差し替え（画面・進行・`FoundSave`・読み書きの回数・次の新規開始と再試行） | `FoundSaveReplacedDuringSettlement_…`・`…DuringTakeover_…`（5 通り） |
| 精算不要の引き継ぎを書けない | `FoundSaveThatCannotBeTakenOver_StaysFound` |
| 結果画面の保存状態欄 | `ResultSaveNotice_FollowsTheLastSaveOnly`、PlayMode 3 件 |
| 書けたのに失敗と返る・例外になる | `WriteThatLandedButReportedFailure_IsNotPaidTwice` |
| 巻き戻り・同一時刻・上限ちょうど・上限超え・約 95 年 | `FoundSave_KeepsTheTimeRules`、`ContinueWithoutSettlementNeedsNoWrite` |
| 連打・連続クリック・長押し | `MashingNeverOverwrites`、`ClosingTheConfirmDoesNotLeakToThePauseMenu`、`AfterTheConfirmCloses_ChoicesAreDroppedForAWhile`（7 通り × 13 操作）、`ReachingTheGoalAfterTheConfirm_…`、PlayMode 5 件 |
| 実ファイル（ロック・復旧・精算・再起動・差し替え） | `RealFile_LockRecoverSettleAndRestart` |
| 最大のセーブ | `SaveSizeTests` |
| 参照モデル | `SaveModelTests`。1,000 シード × 60 操作（全件は 20,000） |

モデルは、生産・価格・経過・時刻・自動保存の周期・見たセーブの扱いを規則から書き直したもので、製品の状態を読まない。毎操作、画面・セーブの状態・進行の全ての値・ファイルの中身・精算した量を比べる。変異 41 通りを全て検出した（初めは「保存済みの結果画面で保存し直して失敗」と「受付停止の種類を消さない」を見逃し、確認を足した）。

### 061（B-4.3b）

| 場面 | テスト |
|---|---|
| F05 の再現（修正前に 7 件とも失敗） | `OverwriteRegressionTests` |
| 起動時の 4 状態 | `Launch_ReportsTheSaveWithoutTouchingIt` |
| 正常・破損・消失・復旧・後発があるときの新規開始、確認の取り消し | `StartNew_AsksBeforeReplacingAnything`（10 通り） |
| 確認中の差し替え・答えの使い回し | `SaveReplacedWhileConfirming_…`（8 通り）、`ConfirmedStartThatCannotWrite_…` |
| 引き継ぎ・読み直し | `Continue_ReadsTheSaveThatIsThereNow_InOneRead`、`Continue_IsTheWayToReread_…` |
| 保留・自動保存の失敗と再試行・未保存で離れる | `StartWhileLocked_…`、`FailedAutosave_…`、`SaveTitleConfirm_…`、`LeavingWithoutSaving_…` |
| 保存できないまま終わる（読めない・復旧・後発・破損） | `FinishingWithoutASave_DeletesNothing` |
| 削除の直前の差し替え | `SaveReplacedBeforeFinishing_IsNotDeleted`、`SaveReplacedBetweenTheRetryAndTheStart_…` |
| 削除の失敗 → 再試行・続きから・再起動、消えていたのに失敗と返る | `FailedDelete_IsHiddenFromContinue_AndRetried` |
| 削除の失敗 → 新規開始 → 保存成功・保存失敗・読めない | `FailedDelete_ThenANewGame_…`、`…ThenAnUnsavedGame_…`、`…WhileUnreadable_…` |
| 保存領域の例外 | `ExceptionsFromTheStore_KeepTheGameAndTheProtection`、`ExceptionWhileOverwriting_ClosesTheConfirm` |
| タイトルへ戻る途中の例外 | `StoreExceptionTests`。戻る経路 8 × 読む・書く・消す × 1〜3 回目。画面と農場の組・知らせ・原因がなくなった後に続けられることを見る |
| 連打・確認の開閉の直後・同じフレーム・フォーカス喪失 | `Mashing_…`、`InputRightAfterTheConfirm_…`、`InputsOfOneFrame_…`、PlayMode 2 件（長押しを含む） |
| 長い理由の配置と、成功した後の消去 | PlayMode 2 件 |
| 最初の読み込みからの保存先の隔離 | PlayMode 1 件 |
| 実ファイル | `RealFile_LockRecoverSaveDeleteAndRestart` |
| 最大のセーブ | `SaveSizeTests` |
| 参照モデル | `SaveModelTests`。1,000 シード × 60 操作（全件は 20,000） |

- UI のボタンの連続クリックは、061 がキーボード専用でボタンを持たないので対象外。
- モデルは、ファイル・見たもの・最後に書いたセーブ・消し残しだけを持ち、製品の状態を読まない。毎操作、画面・「続きから」・保存できていない印・農場・日・ファイル・書いた回数・消した回数を比べる。
- 変異は 48 通り（1〜48）。45 通りは単独で検出した。残る 3 通り（始める・終わる・タイトルへ戻るのそれぞれで、前の権限を手放さない）は守りが重なっているので単独では害がなく、3 つとも外すと検出する。

### 064（B-4.3b）

| 場面 | テスト |
|---|---|
| F05 の再現（修正前に 12 件のうち 11 件が失敗） | `OverwriteRegressionTests` |
| 起動・新規開始・確認中の差し替え・確認後の書き込み失敗 | `Launch_…`、`StartNew_AsksBeforeReplacingAnything`（9 通り）、`SaveReplacedWhileConfirming_…`（8 通り）、`ConfirmedStartThatCannotWrite_…` |
| 続きから | `Continue_TakesTheSaveThatIsThereNow_AndOwnsIt`、`Continue_IsTheWayToReread_…` |
| 戻れる朝の 5 つの状態、別の店のセーブを数えない | `Standing_TellsWhereThisShopCanReturnTo` |
| 営業中の保存し直し（書くのは今朝の状態、営業は変わらない） | `Retry_DuringBusiness_WritesThisMorning_…`、`Retry_AsksBeforeReplacingARecoveredSave` |
| 保存せずに離れる、取引の案内と混ざらない | `LeavingWithoutThisMorningsSave_AsksFirst`、`SaveProblemAndTradeNotice_AreSeparate` |
| 新規開始をタイトル・結果のほかから呼ぶ、二重に呼ぶ | `StartNew_OutsideTheTitleAndResult_ChangesNothing`（9 画面 × 確認の答え 2。呼ばない場合と最後まで比べる）、`StartNewTwice_ThenCancel_…` |
| 保存し直しても取引の案内が残る | `Retry_KeepsTheTradeNotice`（6 通り）、`Retry_WithAnUndeletableLeftover_…`、`ResultNotice_IsClearedOnceTheLeftoverIsSettled` |
| 終わりの削除・消し直し・差し替え | `FailedDelete_…`（2 種）、`SaveReplacedBeforeFinishing_…`、`SaveReplacedBetweenTheRetryAndTheStart_…` |
| 保存領域の例外 | `StoreExceptionTests`。16 場面 × 読む・書く・消す × 1〜4 回目。例外が起きた数も固定し、起きない組を成功に数えない |
| クリックの連打・古い版・閉じた直後、キーの連打、同じフレームの両順序、フォーカス | `ClickMashing_NeverConfirms`（3 種の確認）、`KeyMashing_…`、`KeyAndClickOfOneFrame_…` |
| 営業の操作に待ちがない | `OrdinaryTrade_HasNoDelay`、`AfterTheConfirm_TradeClicksWorkAgainWithinHalfASecond` |
| 仮想マウスと実 UI の経路 | PlayMode 5 件（ダブルクリック・長押し、長い理由の配置と案内の分離、壊れたセーブの長い理由、結果の削除失敗、保存先の隔離） |
| 実ファイル | `RealFile_LockRecoverSaveDeleteAndRestart` |
| 最大のセーブ・上限・旧コードのセーブ | `SaveSizeTests`。検証を通る最大の設定で 13 日ぶんの台帳を埋める。旧コードのセーブは改行 2 × 文字コード 5 × 上限の有無 2 |
| 参照モデル | `SaveModelTests`。1,000 シード × 80 操作（全件は 20,000） |

- モデルは、ファイル・見たもの・最後に書いたセーブ・消し残しだけを持ち、製品の状態を読まない。毎操作、画面・確認・「続きから」・戻れる日・5 つの状態・ファイル・書いた回数・消した回数を比べる。
- 店の状態（資金・在庫・台帳・乱数）は、保存が一度も失敗しない別の店とハッシュで比べる。保存の成功・失敗・保留で営業の結果が変わらないことも、これで確かめる。
- 変異は 58 通りと、そのうち 3 つの組が 1 つ（番号 1〜59、21 が組）。55 通りは単独で検出した。「やり直した後に受付を止めない」は初め見逃し、テストを足した。残る 3 通り（18〜20。始める・終わる・タイトルへ戻るのそれぞれで、前の権限を手放さない）は守りが重なっているので単独では害がなく、3 つとも外すと検出する。

### 091（B-4.3b）

| 場面 | テスト |
|---|---|
| F02 の再現（修正前は 7 件とも失敗） | `OverwriteRegressionTests` |
| 新規開始の確認：やめる、始めても書かない、確認中の差し替え、答えを流用しない | `NewWorldOverAReadableSave…`、`ConfirmedNewWorldWritesNothing…`、`NewWorldStopsWhenTheSaveChanges…`（4 通り）、`AnswerDoesNotCover…` |
| 結果からの新規開始、確認中に自分のセーブが入れ替わる | `NewWorldFromTheResult…`、`ReplacedSaveIsProtected…`（3 通り）、`ReplacedSaveIsCheckedAgain…`（4 通り） |
| 自分のセーブが替わっていた：守りの中の例外（その後の 5 状態 × 操作 3 つ × 例外 1・2 回）、書き込みの失敗と例外、確認の決定での例外、保存の直後の差し替え（6 通り）、離れた後 | `ReplacedSaveTests`（46 件。修正前は 42 件が失敗） |
| 自動保存の保留、手動での復旧 | `AutosaveIsHeldWithoutOpeningAQuestion`（4 通り）、`ManualSaveRecoversAfterTheLockIsReleased` |
| 上書きの確認の相手を固定、確認中の `SaveNow` | `OverwriteAppliesOnlyToTheSaveThatWasShown`（3 × 6 通り）、`ConfirmationIsGoodForOneWriteOnly` |
| 保存できない世界：留まる、破棄、再試行、編集が多すぎる | `FailedSaveNeverLeavesTheResult`、`RetryOnTheResultWritesTheCurrentWorld`、`TooManyEditsKeepTheWorldUntilTheyAreReduced` |
| 未保存の判定が、符号化した文字列の比較と一致する | `UnsavedMatchesTheEncodedContent`、`UndoneEditIsStillUnsaved`、参照モデルの毎操作 |
| 保存の成功・失敗・保留で世界が変わらない | `SaveResultsNeverChangeTheWorld`（毎 Tick 状態のハッシュを比べる） |
| 連打（クリック・Enter と Space の混在、間隔 4 通り）、古い画面のクリック、フォーカス喪失 | `MashingNeverAnswersAQuestion`、`MashingAfter…`（3 種）、`ClickAimedAtTheOldItemsIsDropped`、`StaleClicksAndLostFocusNeverAnswer` |
| ふだんの操作に待ちがない | `OrdinaryMenusHaveNoDelay`、`GuardEndsInPlayEvenWhileMashing` |
| 保存領域の例外 | `StoreExceptionTests`。8 場面 × 読む・書く × 1〜3 回目。例外の起きる組を固定し、起きない組を成功に数えない |
| 旧コードのセーブ、達成の自動保存が 1 バイトも違わない | `SavesFromBeforeTheMigration…`、`GoalAutosaveWritesTheSameBytesAsBefore` |
| BOM・CRLF・UTF-16・UTF-32・余分な項目、最大の世界、上限ちょうどと 1 バイト超過 | `SaveFileTests` |
| 実ファイル：ロック → 復旧 → 確認 → 再起動、使えないフォルダ | `LockedFile…`（2 種）、`ProgressSurvivesAnUnusableFolder` |
| 参照モデル | `SaveModelTests`。16 シード × 300 操作（手で流す分は 2,000 シード） |
| 実際の UI と入力 | PlayMode の `VoxelSaveTests`。保存先の隔離、実ファイルのロックと実キー、クリックとキーの連打、画面が替わった後の離し、長い理由の配置 |

- モデルは、ファイル・今の世界・失っても困らない世界を文字列で持ち、製品の状態を読まない。世界の中身だけは製品から写す（遊びの規則は `Game.Core.Tests` が見る）。
- モデルは、書けた直後にファイルが替わる場合も含む。
- 変異は 61 通り（うち 11 通りは、レビューで足した守りの条件）。見逃した分はテストを足し、59 通りを検出する。残る 2 通りは動作が変わらない：確認をやめても `SnapshotSave` の券を取り消さない（作品が券を捨てている）、見つけたセーブの中身も `_foreign` に入れる（`GuardsForeign` が使わない）。

### 092（B-4.3b）

091 から写したもの（`SaveProtectionTests`・`ReplacedSaveTests`・`StoreExceptionTests`・`SaveFileTests`・`SaveModelTests`、PlayMode の `SandSaveTests`）は上の表と同じ場面を見る。092 だけのもの：

| 場面 | テスト |
|---|---|
| F02 ほかの再現（修正前は 9 件とも失敗） | `OverwriteRegressionTests` |
| 途中で保存した世界の続きが元の世界と一致する（燃えている途中、偶数・奇数の Tick、塗った直後、編集を続けながら 120 手） | `RestoredWorldContinuesExactly`（12 シード × 6 回） |
| 続きからでは時間が動いていて、結果への待ちを持ち越さない | `ContinuedWorldStartsWithTheClockRunning` |
| 達成の自動保存が 1 回だけで、その Tick を終えた盤面と一致する | `AchievementSavesTheFinishedBoardOnce`（5 通り）、`ResetInTheSameTickKeepsTheAchievedSave` |
| 達成した Tick に C が続いても、保存の結果（成功・失敗・保留・読み書きの例外）で遊びが変わらない。書けなければ、失われたことを知らせる | `AchievementResetTests`（ブラシ・1 コマ送り × 5 通り、1 フレームに数 Tick、新しい世界を保存済みとしない） |
| 離れる確認が、新しく達成した目標だけを名前で示す（目標だけの変化、複数、保存済み、続きから、初期化後、印が無効） | `LostGoalTests`、PlayMode の `EveryMenuFitsWithLongReasons`（3 件とも出したときの収まり） |
| 保存の成功・失敗・保留・例外で世界が変わらない | `SaveResultsNeverChangeTheSimulation`（500 Tick、保存領域のない世界とも比べる）、`FailedAchievementSaveKeepsTheSameTimeline` |
| 未保存の判定が符号化の比較と一致する（止めたままの塗り、何も変えない塗り、初期化） | `UnsavedMatchesTheEncodedContent`、`GoalWithoutAnyCellChangeIsUnsaved`、`LeavingAfterAResetCountsOnlyTheNewBoard`、参照モデルの毎操作 |
| 最大の盤面が実ファイルを往復する | `LargestBoardsRoundTripThroughARealFile`（4 通り） |
| 遊んでいる間に符号化・読み書きをしない | `PlayingNeverEncodesOrTouchesTheStore`（呼び出しの回数と割り当て） |
| 確認をまたいで押したままのブラシ、決定だけを止める、フォーカスを取り戻すクリック | `HoldingTheBrushNeverPaintsThroughAQuestion`、`GuardHoldsBackOnlyDecisions`、`ClickThatBringsTheFocusBackNeverAnswers`、PlayMode の `HeldMouseDoesNotPaintAfterTheQuestion` |

- 変異は 89 通りで、83 通りを検出する。
  - 見逃して足したテスト：選ぶキーも止める、失敗の理由を達成の案内で消す、フォーカス復帰のクリックを残す、失う時間を始めから数える（`LostTimeIsCountedFromTheSave`）。
  - 残る 6 通りは動作が変わらない。091 と同じ 2 通り。世界を替える所では必ず印を取り直すので、印と世界の同一性を見なくても同じになる 2 通り（未保存の判定、失う目標）。達成した世界は Tick の終わりに必ず手放すので、始めるとき・タイトルへ戻るときに消さなくても同じになる 2 通り。
- レビューの指摘の再現：`AchievementResetTests` の 13 件のうち 10 件、`LostGoalTests` の最初の 8 件のうち 5 件が、修正前のコードで失敗した。残りは、保存できたときと、目標を出してはいけないときのテスト。
- 参照モデルは 16 シード × 300 操作（手で流す分は 2,000 シード）。同じ Tick に水を塗って初期化する操作を含み、2,000 シードのうち 642 回は、塗りで達成した盤面を保存しようとする。

### 093（B-4.3b）

保護・確認・例外・実ファイルは 091 の表と同じ場面を見る（`SaveProtectionTests`・`StoreExceptionTests`・`SaveFileTests`、PlayMode の `EchoSaveTests`）。093 だけのもの：

| 場面 | テスト |
|---|---|
| F02・F07 ほかの再現（修正前は 12 件とも失敗） | `OverwriteRegressionTests` |
| クリアを 1 回だけ保存する（待ち・次の問・一時停止・手動の保存を挟んでも） | `ClearIsSavedExactlyOnce`、`PausingDuringTheClearWaitDoesNotSaveAgain` |
| 自動保存の集計（成功・失敗・読めない・壊れた・別のセーブ・読み書きの例外。手動とやり直しは数えない） | `EachClearIsCountedOnce`（7 通り）、`TallyIsKeptPerRunAndIgnoresManualSaves` |
| クリアと同じ Tick・次の Tick の入力 11 通り × 1 フレーム 1・3・8 Tick × 保存の結果 4 通りで、時計・ハッシュ・画面・音の出来事が同じ | `SaveResultNeverChangesTheStageOrTheClock`、`PauseOnTheGoalTickPostponesTheClear` |
| 失敗中に次の問をクリアして復旧、3 問続けて失敗して結果から復旧 | `NextClearRecoversTheOneThatFailed`、`AllClearsAreRecoveredFromTheResult`（失敗・例外・保留） |
| 保存した問と、続きからで戻る問・確認の文が一致する | `ContinuingRestoresTheStageThatWasSaved`（途中の問・最終問） |
| 捨てる確認が、まだ残っていないクリアだけを示す | `DiscardQuestionNamesTheUnsavedClears`（4 通り）、`DiscardQuestionOmitsWhatIsAlreadySaved` |
| 音の状態は未保存の変化にならない、音の知らせと保存の知らせが互いを消さない | `SoundStateIsNotAnUnsavedChange`、`AudioNoticeAndSaveMessageDoNotReplaceEachOther` |
| 確認・一時停止の間に歩かず鳴らさない、続けても押し直すまで効かない | `NothingMovesOrSoundsBehindAQuestion`、PlayMode の `HeldKeysDoNothingBehindTheQuestion` |
| クリアと同じ Tick のピンと保存（例外も）で、鳴るのはピンとクリアの 1 回ずつ | `PingOnTheGoalTickIsHeardOnceEvenWhenTheSaveThrows`、PlayMode の `SavingAddsNoSoundToTheClear` |
| 鐘・水音・風音と返りが、一時停止・確認・クリアの画面で止まり、続ければ戻る | PlayMode の `NavigationSoundsStopBehindMenusAndComeBack`（出力を 0 に絞って消音を外す） |
| 未保存のクリアを、遊ぶ画面・クリアの画面で示し、補助・音響の表示と重ならない | PlayMode の `UnsavedClearIsNamedUntilItIsSaved`、`EveryMenuFitsWithLongReasons` |
| 全問クリア済みのセーブの「つづきから」の連打で「もう一度」を選ばない（入力 4 通り × 間隔 4 通り × 開き方 4 通り）。始めた直後の歩き・視点・ピン・補助は待たせない | `MashingContinueOnAFinishedSaveStaysOnTheResult`（App と、実キー・ボタンの PlayMode）、`PlayAcceptsEverythingRightAfterStarting` |
| 保存が例外で終わったら前の保存の案内を残さず、ほかの案内は残す | `OldSaveNoticeIsGoneAfterAnException`（15 通り）、`OldSaveNoticeIsGoneAfterAFailedOverwrite`、`OtherNoticesSurviveAnException`、PlayMode の `OldSaveNoticeLeavesTheScreenAfterAnException` |
| 1 フレームに数 Tick 進めるときの例外：自動保存は残りを進めてから起きた所の記録ごと、入力の途中はその場で、続けて起きたら両方を伝える | `AutosaveExceptionKeepsItsOriginAndTheRestOfTheFrame`、`ExceptionWhileApplyingInputStopsTheFrame`、`LaterExceptionDoesNotHideTheAutosave` |
| 移行前のコードで書いたセーブ、5 問の自動保存が 1 バイトも違わない | `SavesFromBeforeTheMigration…`（3 通り）、`EveryAutosaveWritesTheSameBytesAsBefore` |

- 変異は App の 77 通りで、76 通りを検出する。残る 1 通り（確かめた上書きの前に案内を消さない）は、確認の画面を開くときに必ず案内を消しているので動作が変わらない。見逃して足したテスト：メニューを開いている間の `SaveNow` で項目が減る、続きからに失敗した後の連打、上書きの確認を開いただけで失敗の出来事を出す。要らないコードだった 2 通りは、コードの方を削った。
- レビューの指摘の再現：修正前のコードで、App の 81 件（P2-1 が 64、P2-2 が 15、P3-1 が 2）と PlayMode の 4 件が失敗した。PlayMode の連打は、バッチ実行の短いフレームでは同じ Tick に収まって画面の版だけで捨てられ、修正前でも通ったので、Tick を空けて送る。
- Unity 層の変異は 4 通りで、3 通り（保存の成否を鳴らす、一時停止でもループを鳴らす、知らせの幅を広げる）を検出する。残る 1 通り（描いた時ではなく押した時の版をクリックに付ける）は、UI のイベントが描き直しの後に届くので動作が変わらない。
- 参照モデルは 16 シード × 200 操作（手で流す分は 2,000 シード）。集計と、失うクリアの名前、待ちの間に探索が進まないことも毎操作で照合する。

### 094（B-4.3b）

保護・確認・例外・実ファイルは 091 の表と同じ場面を見る（`SaveProtectionTests`・`StoreExceptionTests`・`SaveFileTests`、PlayMode の `ContraptionSaveTests`）。094 だけのもの：

| 場面 | テスト |
|---|---|
| F02・F18 ほかの再現（修正前は 12 件とも失敗） | `OverwriteRegressionTests` |
| 達成の保存と再開先、演出の間の手動保存・一時停止、次の課題の選び方、画面ごとの保存、写しの独立、未保存の判定と確認の文 | `ProgressSaveTests` |
| 失敗した後も次の課題へ進み、次の達成で前の分も残る | `LaterSaveCarriesTheEarlierChallenge`、実ファイルの `ProgressSurvivesAnUnusableFolder` |
| 保存の成功・失敗・保留・例外、途中で止めての保存で、毎 Tick の物理・画面・課題・達成・実行時間が同じ | `SaveResultNeverChangesThePhysics`、`SavingInTheMiddleNeverChangesThePhysics` |
| 保存できていない達成と編集を、確かめるまで捨てない。やめても物理と編集が変わらない | `UnsavedResultIsDiscardedOnlyAfterAsking`、`CancelledLeaveKeepsTheSimulation` |
| 「始める」の連打が、始めた直後の盤・部品の札・一時停止に届かない。間が空けば効く | `SecondClickOfTheAnswerDoesNotTouchTheNewMachine`、`GuardHoldsBackOnlyDecisionsAndClicks`、実マウスの `RepeatedMouseClicksNeverAnswerOrEdit` |
| 確認の後ろの機械・選択・課題に、クリック・ホイール・キーが届かない | `EditingInputDoesNothingDuringTheQuestion`、実マウスの `EditingInputDoesNothingBehindTheQuestion` |
| メニューのダブルクリックが、始まった盤に部品を置かない。キーで始めたときとキーの操作は待たせない（レビュー P2-2） | `AfterSaveInputTests`、実座標の `DoubleClickOnAMenuItemDoesNotEditTheCellBelow` |
| 「保存しました。」は、保存する中身が変わると消え、選択・空振りでは残る（レビュー P2-1） | `AfterSaveInputTests`、PlayMode の `SavedNoticeDisappearsWhenTheMachineChanges`、参照モデル（未保存なら出ていない） |
| 示すものがないとき、未保存の達成の問い合わせが割り当てをしない（レビュー P3-1） | `UnsavedClearsAllocatesNothingWhenThereIsNothingToShow`（.NET だけ） |
| 移行前のコードで書いたセーブを読み書きして 1 バイトも違わない。3 回の自動保存・達成した Tick・物理のハッシュが移行前と同じ | `SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged`、`EveryAutosaveWritesTheSameBytesAsBefore` |
| 未保存の達成を演出・次の編集・一時停止で示し、「課題達成！」を隠さず、編集するマスにかからない | PlayMode の `UnsavedClearIsNamedUntilItIsSaved`、`EveryMenuFitsWithLongReasons` |

- 参照モデル（`SaveModelTests`）は 16 シード × 200 操作。機械のマス・達成・課題・実行時間・物理・演出の待ちをモデル側で別に持ち、操作ごとに保存の中身と物理のハッシュまで照合する。手で流す 2,000 シードも一致した（1 組 500 シードで約 5 分）。
- 変異は App の 91 通りを全て検出する（11 通りはレビュー対応の分）。最初は 6 通りを見逃したので、テストを足した：編集中の自動保存で入力の境目を作る、成否が変わっても画面の版を進めない、読み直しの後と「つづきから」の失敗の後の連打、保存の知らせを 2 回出す、達成だけの差を見ない。レビュー対応では、確認からの始めの待ちが新しい待ちと重複していることが見逃しから分かったので、1 つにまとめた。
- Unity 層の変異は 3 通り（知らせの幅を広げる、保存の成否だけの変化で描き直さない、未保存の達成の名前を出さない）を検出する。描き直しは最初は見逃したので、テストを足した。4 通り目（確認の画面を詰めて表示する処理を外す）は外しても収まったので、処理の方を削った。保存先を実ファイルに変える変異は、本物のセーブを読むので流していない。
### 045・046・050（B-4.1b で追加した）

修正前のコードで失敗することを確かめてから直した（「修正前」の列。成功した 1 件ずつは、変えてはいけない動きを守るテスト）。

| 作品 | テスト | 件数 | 修正前 |
|---|---|---|---|
| 045 | `RecordProtectionTests`（App） | 16 | 先に書いた 10 件のうち 9 件が失敗。2 回目のレビューで足した 4 件は、最初の修正のコードで全て失敗 |
| 045 | `FlowTests.RecordWriteFailureIsShownAndKeepsTheClearUnsaved`（App）、`SaveTests.MergedRecords…`（Core） | 2 | 前者は新しい仕様に合わせて書き直したもの |
| 046 | `ReadLogProtectionTests`（App） | 9 | 8 件が失敗 |
| 046 | `FlowTests.BrokenReadLogStartsEmptyWithNotice` に、その後の保存で元のファイルが残ることを追加 | — | — |
| 050 | `OverwriteProtectionTests`（App） | 19 | 最初の 9 件のうち 8 件が失敗（確認の画面の名前だけを足した写しで実行）。2 回目のレビューで足した 10 件は、最初の修正のコードで 9 件が失敗 |
| 3 作品 | 実シーンの PlayMode（ロックした実ファイル・キー・マウス） | 045 は 5、046 は 3、050 は 6 | 修正前では実行していない |

### 097（B-4.3a）

作品側の T9・T10・T16・T18 を、実際のコーデック・合算・Flow で確かめた。

| # | テスト（`games/097-asymmetric-coop/Assets/Tests/App/`） |
|---|---|
| T9 | `EachAttemptReportsExactlyOneEvent`、`RandomOperationsNeverLoseOrDoubleCountClears`（案内と項目が未保存の有無と一致する） |
| T10 | `FormatIsUnchangedByTheMigration`、`ClearWritesTheSameBytesAsBefore` |
| T16 | 通算型なので、未保存を捨てる選択はない。`TitleRetriesAfterAReplay` と乱択で、どの画面の行き来でも残ることを見る |
| T18 | `MergeIsASaturatingSum` |

再試行と知らせ方のテストを移行前のコードに当てると、11 件が失敗した（F12 が 7 件、F13 が 1 件、F14 が 3 件）。F09 は、その画面がなかったので移行前では実行していない。

守りを 1 つずつ壊した 11 通りを全て検出した（再試行・つくりなおしの後に版を進めない、「保存しました」を残さない、失敗した確認を残す、失敗を知らせない、古い理由を残す、再試行で記録を足す、いつでもつくりなおせる、確認で通信を切る、合算が止まらない、上限を文字数にする）。「つくりなおしの後に版を進めない」は最初は見逃したので、テストを足した。画面の位置の守りを外すと、PlayMode の 4 件が失敗する。

最終調整で、未保存がないときの復旧を足した（`SaveReloadTests`、`LockedFileIsReadFromTheTitleWithoutAnyClear`、乱択の「読めない間は、必ず復旧の操作がある」）。追加した時点の 90 件を修正前のコードに当てると 18 件が失敗した。守りを壊した 5 通りも全て検出する（版を進めない変異は最初は見逃したので、テストの手順を強めた）。

その後のレビューで、読みなおしが `Save()` でファイルを書き直すことと、書けなくても `Saved` を出すことが見つかった。書き込み・削除の回数を数える保存領域、BOM・追加項目付きの実ファイルのバイト一致、出来事の確認を足し、93 件を修正前のコードに当てると 13 件が失敗した。

B-4.3d-1 で 2 件を直した。`RestoredRemakeTests` は、確認中に戻った記録（通常・BOM・追加項目の実ファイル）が 1 バイトも変わらないことと、読むたびに違う結果（4 × 4 通り × 未保存 0・2）でも確認の後の 1 回の読み直しだけで決まることを見る（修正前に 7 件が失敗）。`ButtonsDrawnBeforeAnOperationNeverWork`（6 つの操作 × すぐ・200 Tick 後）と PlayMode の `LateClickOnAnOldButtonDoesNothing`（5 場面。修正前に全て失敗）は、描き直す前のボタンが全て効かないことを見る。変異は App の 14 通りと、HUD が押した時の版を渡す 1 通りを全て検出する。

### 099（B-4.3c）

| 場面 | テスト（`games/099-physics-character/Assets/Tests/App/`） |
|---|---|
| 移行前の問題の再現（10 件が失敗）と、移行前から正しい動き（`Kept…`） | `SaveRegressionTests` |
| 単位元・結合・交換・飽和・未記録の 0・同タイム・まとめ方 | `GripRecordTests` |
| 読み直しは書き込み・削除・出来事が 0 回、つくりなおしの取り消し・確認中の復旧とロック・失敗、上限の回数と同タイムでも未保存と分かる、案内の重複と残り | `SaveProtectionTests` |
| 保存の操作 6 種 × キー・クリック・混在 × タイトル・結果の連打、長押し、フォーカス喪失 | `SaveProtectionTests`、実際のポインタの `RepeatedPointerClicksActOnce`、実キーの `HeldEnterRetriesALockedFileOnce` |
| 成功・失敗・保留・例外で、毎フレームの画面・区間・時計・状態のハッシュ・ゴールの回数が同じ。保存に時間がかかってもタイムが動かない | `SaveNeverChangesTheRun`、`SlowSaveDoesNotMoveTheClearTime` |
| 例外の後の受理と再試行（読む・書く・合算）、ゴールの例外で手を離す | `StoreExceptionTests`、PlayMode の `StoreExceptionAtTheGoalStillFinishesTheRun` |
| 移行前のコードが書いた 6 件の読み書き、BOM・追加項目・最大文字数・上限 ±1・ロック | `SaveFileTests` |
| 操縦役の通しが移行前と同じ | `PilotRunMatchesTheRunBeforeTheMigration` |
| 保存先の隔離、長い理由での配置 | PlayMode の `FirstReadUsesTheIsolatedStore`、`LongReasonsKeepEveryItemUsable` |

- 参照モデル（`SaveModelTests`）は、クリアしたタイムを全て並べて持ち、毎回 1 つずつ数える。製品の合算と `TallySave` は使わない。400 シード × 40 操作（手で流す分は 10,000 シード × 60 操作）で、表示・未保存・ファイルの中身・書き込みの回数・出ている項目を操作ごとに比べる。
- レビュー対応：つくりなおしの後の読み込みごとに違う結果（実ファイル、破損・消失・正常・読めない × 通常・BOM・追加項目 × 未保存 0・2）を `ReadsThatDifferDuringTheRemakeNeverRewriteAGoodRecord` で、未受理のクリアを `RemakeIsOfferedOnlyAfterEveryClearIsAccepted` で見る。描いた時の版は `ClickOnAnOldMenuIsIgnoredEvenAfterTheGuard`（待ち時間が過ぎた後）と PlayMode の `LateClickOnAnOldButtonDoesNothing`、待ち時間は `MashingAfterASaveActionDoesNothing`（今の版のクリック）で、別々に見る。
- 変異は、App の 53 通りと Unity 層の 4 通りを全て検出する（App はレビュー対応の分を含む）。最初は App の 5 通り（成功の知らせの残り 3 通り、古い失敗の理由の残り、失敗の出来事を出さない）と Unity 層の 2 通り（例外で手を離さない、長い理由を折り返さない）を見逃し、テストを足した。見逃しから重複と分かった処理は、製品の側を削った。
- 既存のテストの期待値は変えていない。

### 100（B-4.3c）

| 場面 | テスト（`games/100-systemic-action/Assets/Tests/App/`） |
|---|---|
| 移行前の問題の再現（11 件が失敗）と、移行前から正しい動き（`Kept…`） | `SaveRegressionTests` |
| 単位元・結合・交換・飽和・ビットの組・まとめ方、合算した記録が必ず読み戻せる、合算が例外を出さない、未確定・未知の経路を解法にしない | `ShrineRecordTests` |
| 橋・板の記録、今回の経路と通算の解法、早すぎる到達、足場の候補の変化、失敗・例外の後の再観測 | `ClearRecordTests` |
| 読み直しは書き込み・削除・出来事が 0 回、つくりなおし、案内、連打・長押し・フォーカス喪失・古いボタン、保存と関係ない入力を待たせない | `SaveProtectionTests` |
| 成功・失敗・保留・例外で、毎フレームの Tick・画面・世界・経路・反応・ゴールが同じ | `SaveNeverChangesTheRun`、移行前の値との一致は `KeptRunMatchesTheRunBeforeTheMigration` |
| 例外の後の受理と再試行、保存を呼ぶ時には画面・経路・ゴールが決まっている | `StoreExceptionTests` |
| 移行前のコードが書いた 7 件の読み書き、矛盾する 4 件の拒否、BOM・追加項目・最大文字数・上限 ±1・ロック、読むたびに違う結果 | `SaveFileTests` |
| 実際のポインタ・キー・実ファイルのロック、長い理由での配置、歩いて着いた祭壇での例外、隔離、効果の反応と保存の案内が重ならない | PlayMode の `ShrineSceneTests` |

- 参照モデル（`SaveModelTests`）は、クリアの履歴を足場の名前で並べて持ち、1 つずつ数えて、使った足場の集まりを作る。製品の合算と `TallySave`、ビット演算は使わない。400 シード × 40 操作（手で流す分は 10,000 シード × 60 操作、27 秒）。
- 変異は、App の 55 通りと Unity 層の 6 通りを全て検出する。変異なしの写しは全件成功。隔離を外す変異は、先に保存先を一時フォルダへ替えてから流した（本物のセーブには触れない）。
- レビュー対応：クリアの後に体が落ちると、結果の経路が「木の橋」に変わっていた。`FallingAfterTheClearKeepsTheRoute` と、体を実際に落とす PlayMode の `FallingAfterTheClearKeepsTheResult` で見る（守りを外した写しで後者が失敗する）。保存できていない間は「を記録」と書かないことを `ResultSaysRecordedOnlyAfterSaving` で見る。撮影中の隔離は撮影の台本が確かめる。隔離を外した写し（保存先は一時フォルダ）で、撮影が終了コード 1 になることを確かめた。
- B-4.3d-1：`FallingAfterTheClearKeepsTheResult` に、保存した解法・再試行の後の表示・遊び直しの初期化・画面に収まることを足した。経路と結果の文の変異は、App の 6 通りと Unity 層の 2 通り（落下の守りを外す、未保存を HUD に渡さない）を全て検出する。
- 既存のテストの期待値は変えていない。`MenuClick` の引数に、描いた時の版を 2 か所で足した。

### 096（B-4.4b）

| 場面 | テスト（`games/096-rollback-netcode/Assets/Tests/App/`） |
|---|---|
| 移行前の問題の再現（12 件が失敗）と、移行前から正しい動き（`Kept…`） | `SaveRegressionTests` |
| 勝敗ごとの飽和・単位元・結合・設定の順序依存・参照を共有しない | `RallyRecordTests` |
| 予測上の決着と巻き戻し、片側だけの確定、同期失敗、再送・再戦、確認の間の再送、設定の反映の時機 | `MatchRecordTests` |
| 成功・失敗・保留・破損・例外で進行と送ったパケットが同じ、保存を呼ぶ時に確定済み、例外の型とスタック、複数の例外、受理は 1 回 | `StoreExceptionTests`。移行前の値との一致は `KeptNetworkMatchIsTheSameAsBeforeTheMigration` |
| 読み直しは書き込み 0 回、つくりなおし、連打・長押し・フォーカス喪失・古いボタン | `SaveProtectionTests` |
| 移行前のコードが書いた 10 件の読み書き、範囲外・欠落・別の種類の拒否、BOM・追加項目・上限・ロック | `SaveFileTests` |
| 実際のポインタ・キー・実ファイルのロック、長い理由の配置、実 UDP で両方の保存が例外を出す通し、例外のフレームの送信と描画 | PlayMode の `RallySceneTests` |

- 参照モデル（`SaveModelTests`）は、書けていない勝敗を並べて 1 つずつ数え、設定は「読めた値か既定値」だけを持つ。400 シード × 50 操作（手で流す分は 3,000 シード × 60 操作）。
- 変異は App の 64 通り（うち 3 通りは、レビューで足した「保存の例外の後に別の例外」`SaveErrorSurvivesALaterUnrelatedError` の分）と Unity 層の 10 通りを全て検出する。変異なしの写しは全件成功。最初に見逃した 2 通りは、確認中に食い違うハッシュを届ける確認（`ConfirmationDoesNotStopTheFinalPackets`）と、`LongTransportReasonIsShortenedToOneLine` を足して検出した。
- 仕様変更に合わせて期待値を変えた既存のテストは `FlowTests` の `UnreadableSaveIsReportedAndProtected`（解除後は起動し直さずに保存する）だけ。同期失敗の理由は `Notice` から `MatchNotice` へ 3 か所で読み替え、`MenuClick` に描いた時の版を 3 か所で足し、`ResultSurvivesFailedSaveAndReplayClearsHeldInput` の再試行の後に 30 Tick の待ちを置いた。

### 098（B-4.4a）

| 場面 | テスト（`games/098-social-deduction/Assets/Tests/App/`） |
|---|---|
| 移行前の問題の再現（14 件が失敗）と、移行前から正しい動き（`Kept…`） | `SaveRegressionTests` |
| 単位元・交換・結合・陣営ごとの飽和・まとめ方・例外を出さない・読み戻せる | `DeductionRecordTests` |
| 送るのは接続中の累計だけ、逃した試合のまとめ、画面ごとの受信、つなぎ直し、遅延パケット | `NetRecordTests`（前半） |
| 確認の間の再送・次の試合・増えた累計・切断・押したままのキー、ホスト側の返事、タイトルからの確認 | `NetRecordTests`（後半） |
| 保存と通信の案内が互いを消さない | `TransportNoticeEndsOnlyWithTheTransport`、`SaveAndTransportMessagesDoNotEraseEachOther` |
| 成功・失敗・保留・破損・例外で、進行と送ったパケットが同じ | `SaveNeverChangesTheMatchOrThePackets`、移行前の値との一致は `KeptNetworkMatchIsTheSameAsBeforeTheMigration` |
| 保存を呼ぶ時に状態とパケットが決まっている、例外の型とスタック、残りの Tick と入力、受理は 1 回 | `StoreExceptionTests` |
| 読み直しは書き込み・出来事が 0 回、つくりなおし、連打・長押し・フォーカス喪失・古いボタン | `SaveProtectionTests` |
| 移行前のコードが書いた 7 件の読み書き、範囲外・欠落の拒否、BOM・追加項目・最大文字数・上限 ±1・ロック | `SaveFileTests` |
| 1 フレームで 2 つ出た保存の例外は先の物が元のまま伝わる、保存以外の例外はその場で止まる | PlayMode の `FirstOfTwoSaveErrorsInAFrameIsKept`・`OtherErrorsStopTheExchangeAtOnce` |
| 実際のポインタ・キー・実ファイルのロック、長い理由が 2 つ同時に出たときの配置、実 UDP で両方の保存が例外を出す通し | PlayMode の `DeductionSceneTests` |

- 参照モデル（`SaveModelTests`）は、ホストで決着した試合の勝者を名前で並べ、どこまで届いたかと、書けていない勝者を別に持って 1 つずつ数える。製品の合算・`TallySave`・受信の差の計算は使わない。400 シード × 60 操作（手で流す分は 10,000 シード × 80 操作、29 秒）。
- 変異は App の 58 通りと Unity 層の 13 通りを全て検出する（Unity 層は実 UDP の同じ口を使うので、直列で流す）。変異なしの写しは全件成功。受信で項目が変わってもカーソルを残す変異と、例外のフレームで送受信・描画をしない変異は最初に見逃したので、`ItemsChangedByAnArrivalDoNotReceiveTheOldInput` に確認を、PlayMode に `ThrowingFrameStillSendsAndDraws` を足した。
- 既存のテストの期待値は変えていない。`MenuClick` の引数に描いた時の版を 4 か所で足し、`ResultCanRetryAReadFailureWithoutMergingTwice` の再試行の前に、連打とみなされない間（40 Tick）を 2 か所で置いた。

### 070（B-4.3a）

| # | テスト（`games/070-house-building/Assets/Tests/App/`） |
|---|---|
| T9 | `Unreadable_IsNeverWritten_AndPlayGoesOn`、`FailedOverwrite_AsksAgain`（失敗 1 回に知らせ 1 回） |
| T10 | `FormatIsUnchangedByTheMigration`、`LargestLegalHouseIsSavedAndReadBack` |
| T16 | `HouseBuiltAfterFailuresIsInTheNextSave`、`CancelledDiscardLosesNothing`、`RandomOperationsMatchTheModel` |

移行前のコードに当てた再現テストは 7 件とも失敗した：読めないまま・復旧した・壊れた・後から現れた・消えたセーブへの無条件の上書き、「保存せずにタイトルへ」の無確認の破棄、「続きから」で読み直さない。

参照モデルとの照合（24 シード × 600 操作）で、移行の途中のコードの穴が 1 つ見つかった。タイトルで見つけたセーブが選ぶ前にまた変わると、古い写しで始まり、保存のときの確認も消えた。自分のセーブと分かっていなければ「続きから」でも読み直すようにした。

壊した 13 通りを全て検出した：保護の迂回、復旧したセーブを確認なしで上書き、読み直しで今の家を置き換え、失敗してもタイトルへ、失敗で未保存を解除、やめた後も許可が残る、消失を「初めから無い」扱い、破棄の確認を上書きの許可扱い、決定の直前に読み直さない、確認の既定が「はい」、見つけた印を忘れる、「続きから」で読み直さない、破棄を確かめない。

レビューで、確認中に壊れたセーブが別の壊れたセーブへ替わっても、前の確認で上書きすることが見つかった。読めた内容だけを比べていたので、拒否したデータはどれも同じに見えた。読んだ文字列そのものを比べるように直した。

- `ReplacedDuringTheQuestion`（9 通りの入れ替わり × 保存の 2 項目）のうち、壊れたセーブどうしの 8 件が修正前に失敗した。参照モデルにも別の壊れたセーブを足し、修正前に 2 シードが失敗した。
- `EachOperationCountsOneCue` は、破棄の確認を開くと決定を二重に数えていたので、修正前に失敗した。音は 1 フレームに種類ごとに 1 回だけ鳴るので、聞こえる音は変わらない。
- 変異を 3 件足した（読めた内容だけを比べる、状態だけを比べる、決定を二重に数える）。合わせて 16 件を全て検出した。

### 095（B-4.3a）

| # | テスト（`games/095-orbital-mechanics/Assets/Tests/App/`） |
|---|---|
| T9 | `HeldAutosaveDoesNotRepeatOrInterrupt`、`EachOperationNotifiesOnce` |
| T10 | `SavesFromBeforeTheMigrationAreReadAndWrittenUnchanged`、`LargeLegalSaveRoundTrips`、`LongestTextTheCodecAcceptsStillFits` |
| T16 | `ScenarioA_…`・`ScenarioB_…`・`ScenarioC_…`、`RandomOperationsMatchTheModel` |

移行前のコードに当てた再現テストは、13 件のうち 10 件が失敗した：読み込み失敗の無通知、読めないまま・復旧した・後から現れた・壊れたセーブへの自動の上書き、壊れたセーブの「つづきから」、結果画面の無確認の破棄、書けない間はタイトルへ出られない、再試行の直後の Enter で最初からになる、古い失敗の案内が残る。書き込みに失敗している間の追加の達成（シナリオ B）は、移行前から正しかった。

参照モデルとの照合は 24 シード × 400 操作。`SavingNeverChangesTheFlight` は、保存の成否が違う 4 条件で同じ操縦を通し、毎 Tick の状態を比べる。

壊した 21 通りを全て検出した。起動時の失敗を「無い」扱い、自動保存での保護の迂回、復旧したセーブの自動の上書き、読み直しで今の進行を置き換え、失敗で未保存を解除、失敗時の古い内容を書き続ける、失敗してもタイトルへ、再試行での二重計上、壊れたデータどうしを区別しない、やめた後も許可が残る、読んだだけで保存成功を知らせる、決定の二重計上、毎 Tick の書き直し、決定の直前に読み直さない、確認の既定が「はい」、破棄を確かめない、破棄の確認で上書き、消失を「無い」扱い、再試行の行を残さない、古い案内を残す、見つけた印を忘れる。このうち知らせ・行・案内の 4 通り（11・12・19・20 番）はモデルでは見えず、個別のテストだけが検出する。

レビューで 3 件を直した。どれも修正前のコードで失敗することを確かめた。

- `OnlyTheExplainedSaveIsOverwritten`：確認を開く → 相手が変わる → `SaveNow` →「はい」。違う相手への 12 通りの全てが上書きされていた。初めは B の中身が今の進行と同じで、A → B を見逃したので、B を別の進行にした。`SaveNowDuringTheQuestionDoesNotReplaceTheTarget` は、取り消し・確かめ直し・書き込みの失敗まで続ける。
- `RepeatingTheRereadDoesNotStartTheGame`（長押し・連打・同じフレーム・クリック）、PlayMode の `ClickingTheSamePlaceAfterARereadDoesNotStart`・`EnterAfterARereadDoesNotStart`。結果画面の再試行も、長い理由では行が動いていたので直した。
- `CancellingBringsBackTheFailureReason`、`CancellingTheOverwriteKeepsOnlyReasonsThatStillHold`、`CancellingKeepsTheCrashNotice`。

参照モデルには確認中の `SaveNow` を足した。壊し方は 10 通り足し、9 通りを検出した。相手の固定だけを外したものは、確認中の `SaveNow` を止める守りと重なるので、公開の口からは差が出ない（両方を外すと検出する）。

## P1 全 11 作品の解決状況（B-4.3b 終了時点、2026-12-24）

当初の P1（F01〜F05）の 11 作品は、全てコードを直し、既存のセーブを失う再現を回帰テストにした。

| 作品 | 指摘 | 失っていたもの | 状況 | 直し方 | 回帰テスト（App） | 修正前のコードでの確認 | 実ファイル・実シーン |
|---|---|---|---|---|---|---|---|
| 045 | F03 | クリア記録 | 解決（PR #113） | 作品の中で、読めた分と未保存の分を分けた | `RecordProtectionTests` 16 件 | 先に書いた 10 件のうち 9 件が失敗。レビューで足した 4 件も失敗 | PlayMode 5 件 |
| 046 | F04 | 既読の記録 | 解決（PR #113） | 作品の中で、読み直して和集合を書く | `ReadLogProtectionTests` 9 件 | 8 件が失敗 | PlayMode 3 件 |
| 050 | F05 | 進行（「はじめから」の自動保存） | 解決（PR #113） | 作品の中で、始める前に確かめる | `OverwriteProtectionTests` 19 件 | 最初の 9 件のうち 8 件、レビューで足した 10 件のうち 9 件が失敗 | PlayMode 6 件 |
| 061 | F05 | 農場 | 解決（PR #121） | `SnapshotSave<T>` | `OverwriteRegressionTests` 7 件、`SaveProtectionTests` | 7 件とも失敗 | `F05_RealFileLockedAtLaunch_StartKeepsTheBytes`、PlayMode |
| 064 | F05 | 店 | 解決（PR #122） | `SnapshotSave<T>` | `OverwriteRegressionTests` 12 件、`SaveProtectionTests` | 11 件が失敗（残る 1 件は変えてはいけない動き） | `F05_RealFileLockedAtLaunch_StartKeepsTheBytes`、PlayMode |
| 078 | F01 | 工房（新規開始の瞬間） | 解決（PR #120） | `SnapshotSave<T>` | `OverwriteRegressionTests` 4 件、`SaveProtectionTests` | 4 件とも失敗 | `F01_RealFileLockedAtLaunch_StartNewKeepsTheBytes`、PlayMode |
| 091 | F02 | 世界 | 解決（PR #123） | `SnapshotSave<T>` | `OverwriteRegressionTests` 7 件、`ReplacedSaveTests` | 7 件とも失敗 | `RealFileLockedAtLaunch_IsNotOverwritten`、PlayMode |
| 092 | F02 | 盤面 | 解決（PR #124） | `SnapshotSave<T>` | `OverwriteRegressionTests` 9 件、`ReplacedSaveTests` | 9 件とも失敗 | 同上 |
| 093 | F02（F07） | 探索 | 解決（PR #125） | `SnapshotSave<T>` | `OverwriteRegressionTests` 12 件 | 12 件とも失敗 | 同上 |
| 094 | F02 | 全課題の機械と達成 | 解決（PR #126） | `SnapshotSave<T>` | `OverwriteRegressionTests` 12 件 | 12 件とも失敗 | 同上 |
| 095 | F02 | 軌道の進行 | 解決（PR #118、共通型への載せ替えは #119） | `SnapshotSave<T>` | `SaveProtectionTests`（`ScenarioA_…`〜`C_…` ほか） | 13 件のうち 10 件が失敗（残りは移行前から正しかった動き） | `SaveFileTests`、PlayMode |

2026-12-24 に、今の作業ツリーで 11 作品の App テストを流し、全て成功した（045：39、046：49、050：57、061：114、064：149、078：87、091：248、092：300、093：399、094：304、095：182）。「修正前のコードでの確認」は各作品を直したときの記録で、今回流し直したのは 094 だけ。

P1 ではなく、この 11 作品に残っていたものも B-4.4 で直した（046 の F06・F11 は B-4.4c-1、045 の F06・F11 は B-4.4c-2、041 の F06・F11 は B-4.4c-3、050 の F11 は B-4.4c-4。下の表）。061 の消し残しの片付けの例外（F19、P3）は直した（`StoreExceptionTests` の `LeftoverCleanupThrows…` 3 件。印を立てない・片付けの後に立てる・例外を握りつぶす・片付けない、の変異 4 通りを検出）。

### 046（B-4.4c-1）

移行前の列は、保存領域の型だけを共通版に替え、画面の名前と定数を足した写しで流した結果。確認の画面そのものがないために落ちたテストも含む。

| 操作列 | テスト（App） | 移行前 |
|---|---|---|
| A ロック → F5 → 解除 → F5 | `LockedSaveIsKept_EvenAfterTheLockIsReleased`、実ファイルの `LockedFilesAreKeptAndUsableAfterTheLock` | 失敗（無断で上書き） |
| B・C 確認の間に復旧・変化・消失・ロック | `OldConfirmationDoesNotOverwriteAChangedSave` 4 件 | 失敗 |
| D 確認 → 書き込みの失敗・例外 | `ConfirmationIsGoodForOneWriteOnly` 2 件 | 失敗 |
| E 既読のロック → 読む → 結末 → 解除 | `RecoveryMakesTheUnion_WithOverlap`（前から） | 成功 |
| F 既読が読めない → 消える | `LogThatVanishesAfterAReadFailure_IsNotRecreatedSilently`（前から） | 成功 |
| G 両方の失敗 → 片方だけ復旧 | `BothFail_ThenEachRecoversAlone` 2 件 | 失敗 |
| H 古いクイックセーブのロード | `LoadingAnOldQuickSaveKeepsLaterReadsAndEndings` | 成功 |
| I 読み・書きの例外 | `SaveIndependenceTests` の `Exception…`・`QuitWorksEvenIfSavingThrows`、`FailedLoadChangesNothingInTheStory` | 前者は失敗、後者は成功 |
| J 失敗と復旧の繰り返し | `RepeatedFailureAndRecoveryNeitherLosesNorMultiplies` | 成功 |
| K 文字送り・スキップ・選択肢の途中の確認 | `StoryWaitsWhileConfirming_AndGoesOnAfterCancelling` 4 件 | 失敗（確認がない） |
| L 起動直後と終了時の既読 | `SaveAtQuitMergesOrProtects` 2 件 | 成功 |

- 対象外：削除の例外（046 はセーブを消す操作がない）、オート進行とバックログ（作らない機能）。
- 移行前のコードでは App 138 件のうち 66 件が失敗し、72 件（既存の 49 件を含む）が成功した。
- レビュー対応で 19 件を足し、15 件が最初の実装で失敗することを確かめた：閉じた直後のスキップの停止（`SkipCanBeStoppedRightAfterClosing`・`StoppingTheSkipLeavesTheGuardAsItWas`・`HidingTheWindowWorksRightAfterClosing`）、古い案内（`RecoveredReadLogClearsItsOldNoticeOnly`・`ReadNoticeFollowsTheLastFailure`）、ロード中に変わる保存先（`TitleShowsTheLastReadWhenTheSaveChangesWhileLoading`）。
- 参照モデル（`SaveModelTests`）は 24 シード × 700 操作。2 つのファイルを別々に持ち、既読は ID の集合で合わせる。
- App の変異 56 通りを全て検出する。最初は「クイックを読む例外でタイトルの項目をそろえない」を見逃したので、案内の文の確認を足した。
- 隔離を片方だけ外す変異 2 通りは、通常の保存先を一時フォルダへ向けた写しの PlayMode で検出する（どちらも `BothFirstReadsUseIsolatedStores` が失敗。変異なしは 39 件成功）。

### 045（B-4.4c-2）

移行前の列は、保存領域の型だけを共通版に替え、画面の名前と定数を足した写しで流した結果。確認の画面そのものがないために落ちたテストも含む。

| 操作列 | テスト（App） | 移行前 |
|---|---|---|
| ロック → 記録する → 解除 → 記録する | `SaveThatWasLockedAtStart_IsNotReplacedWithoutAsking`・`WhileUnreadable_…`・`SaveThatBecomesUnreadableAfterStart_IsProtected` | 失敗（無断で上書き） |
| 壊れた・消えた・現れたセーブに記録する | `KnownStates_DecideWhetherToAsk` | この 3 状態は失敗、無い・読めているは成功 |
| 確認の間に変化・破損・消失・ロック | `SaveThatChangesWhileAsking_IsKept` 4 件 | 失敗 |
| 確認 → 書き込みの失敗・例外 | `FailedOverwrite_AsksAgainNextTime` 2 件 | 失敗 |
| 確認の間の時計・移動・フォーカス喪失・連打・押したまま | `ConfirmingStopsTheGame_…`・`FocusLossWhileAsking_…`・`MashingConfirmNeverOverwrites`・`DoubleTap_…`・`HoldingConfirm_…` | 失敗（確認がない） |
| つづきからの読み直しと失敗 | `ContinueReadsTheFileAgain_…`・`ContinueThatFails_…` | 後者の例外だけ失敗 |
| 書けない間に何度もクリア → 復旧 | `ClearsWhileWritingFails_…`・`DifferentBestsFromSeveralUnsavedClearsAreAllKept` | 前者の例外の方だけ失敗、ほかは成功 |
| 回数の飽和と未保存の件数 | `CountSaturates_ButBestsAndTheUnsavedCountStayRight` | 成功 |
| 記録の読み・書きの例外 → 結果 | `ExceptionWhileRecording_StillShowsTheResultAndCountsOnce` 4 件 | 失敗 |
| つくりなおしの確認の間に復旧 | `RecordsThatComeBackWhileAsking_AreMergedOrLeftAlone` | 足すクリアがない方だけ失敗（書き直していた） |
| 両方の失敗 → 片方だけ復旧、許可の取り違え | `BothFail_AndEachRecoversAlone`・`PermissionForOneFileIsNotUsedForTheOther` | 前者の冒険を先に直す方だけ成功、ほかは失敗 |
| 保存の成功・失敗・例外でゲームの進行を比べる | `TheGameAdvancesTheSame_WhateverTheStoresDo` 6 件 | 失敗（例外で進行がずれる） |

- 移行前のコードでは App 108 件（この時点の全件）のうち 46 件が失敗し、62 件（既存の 39 件を含む）が成功した。
- 共通の部品の口を使うテスト（実ファイルの `SaveFileTests`、合算の `ClearTallyTests`、`SaveModelTests`）と、後から足した `AutoplayClearWithProtectedRecords_…` は、移行前では流していない。
- 参照モデル（`SaveModelTests`）は 24 シード × 400 操作。2 つのファイルを別々に持ち、画面・項目・案内・書き込みの回数まで照合する。
- レビュー対応で `ConfirmInputTests`（117 件）を足した。修正前のコードで 64 件が失敗した：確認を開く前に受け取った入力での上書き・つくりなおし（書き込みが 1 回起きた）、つくりなおしの確認の連打、結果で記録を操作した直後の決定。タイトルの項目の全ての組（8 通り）は修正前も成功した。
- `RecordProtectionTests` の 2 件は、間を置かずに決定を続けていたので、押す間隔だけを空けた（期待値は同じ）。
- App の変異は 69 通りで、68 通りを検出する。残る 1 通り（古い決定を捨てない）は動作が変わらない：同じ入力の列の古い決定は、捨てる時間でも必ず止まる（二重の守り）。最初は「記録しないクリアの結果にも復旧の項目を出す」を見逃したので、上の 1 件を足した。
- 隔離を片方だけ外す変異 2 通りは、通常の保存先を一時フォルダへ向けた写しの PlayMode で検出する（どちらも `BothFirstReadsUseIsolatedStores` が失敗。変異なしは 42 件成功）。
- 実キーを同じフレームに積む「決定 → 下 → 別のキーで決定」は、PlayMode の `LockedAdventureIsKept_AndOverwrittenOnlyAfterTheQuestion` でも確かめる。
- 共通パッケージの変異は 3 通り（126〜128、`Unsaved` の値の誤り）を足した。128 通りを全て検出し、変異なしは 344 件成功。手で流す全件の照合（`T05`・`S20` の `…_Full`）も成功した。
- 互換性：移行前と後のコードで同じ状態を書いた 85 ファイルがバイト単位で一致した。壊した・切った・別の表し方にした 4,278 件の判定は、拒否の理由の文まで一致した。

### 041（B-4.4c-3）

移行前の列は、移行前のコードを実ファイル（専用の一時フォルダ）で動かした再現の結果。

| 操作列 | テスト（App） | 移行前 |
|---|---|---|
| ロック → いのる → 解除 → いのる | `LockedSave_IsKept_AndOverwrittenOnlyAfterTheQuestion`・`LockedFileIsKept_…`（実ファイル） | 解除の後に無断で上書き。置き換えのできるロックでは、ロックの間に上書き |
| 壊れた・版違い・指紋違い・現れたセーブにいのる | `RandomOperationsMatchTheModel` ほか | 無断で上書き |
| 読めない → 消えた → いのる | `UnreadableThenMissing_AsksBeforeCreating` | 案内なしに新しく作る |
| 確認の間に変化・破損・消失・ロック | `TargetChangedWhileAsking_IsNotOverwritten` | 確認がない |
| 確認 → 書き込みの失敗・例外 | `FailedConfirmedWrite_KeepsTheWorld_AndAsksAgain` | 確認がない |
| 同じ Tick の「決定 → 下 → 決定」・連打・押したまま | `ConfirmInputTests` | 確認がない |
| つづきからの読み直し・失敗 | `ContinueUsesTheLatestSave_NotTheOneTheTitleSaw`・`ContinueShowsTheVeryLastRead` | 失敗の直後の連打で新しい冒険が始まる |
| 神父の前にいない | `AwayFromThePriest_NothingIsReadOrWritten` | 拒否する（同じ） |
| 保存の成功・失敗・例外で進行を比べる | `TheAdventureIsTheSame_WhateverTheStoreDoes` | 成功のときの値（`0x2DCEBD19`）は移行前のコードで作り、一致 |

- 保存領域の型だけを共通版に替えた移行前の写しでは、App 159 件（この時点の全件）のうち 129 件が失敗し、29 件が成功、1 件を飛ばした。確認の画面そのものがないための失敗を多く含むので、上の表は別に再現した。
- 参照モデル（`SaveModelTests`）は 40 シード × 400 操作。`SnapshotSave` を呼ばず、画面・項目・案内・読み書きの回数まで照合する。
- レビュー対応で App のテストを 35 件足した（195 件。CI で「置き換えられないロック」が Windows でしか成り立たないと分かり、その場面だけを Windows 専用のテストに分けて 196 件）。修正前のコードで、「あそびかた」から戻った直後の連打 8 件（全て）と、同じ時刻の長い入力の順（17 件以上の列）が失敗した。
- 修正前は 17 件以上の同じ時刻の入力で、離したはずの方向キーが残る・確認が開かないなどの違いが実際に出た。
- App の変異は 57 通りで、56 通りを検出する。「時刻の順に並べない」は最初のテストが見逃したので、順で結果が分かれる列に直した。残る 1 通り（古い決定を捨てない）は 045 と同じく動作が変わらない：古い決定は捨てる時間でも必ず止まる。
- 隔離の変異 2 通りは、通常の保存先を一時フォルダへ向けた写しの PlayMode で検出する（どちらも `FirstReadUsesAnIsolatedStore` が失敗。変異なしは 31 件成功）。
- 互換性：移行前と後のコードで同じ状態を書いた 336 ファイルがバイト単位で一致し、互いに読めた。壊した・切った・別の表し方にしたものを含む 5,863 件の判定（受理 1,030・拒否 4,833）は、拒否の理由の文まで一致した。
- 既存のテストの期待値は変えていない。

### 050（B-4.4c-4）

移行前の列は、移行前のコードの写しに書いた再現テスト 17 件の結果（16 件が失敗）。移行後は 17 件とも成功した。

| 操作列 | テスト（App） | 移行前 |
|---|---|---|
| 一度も保存できない → ED | `SummerThatNeverSaved_LeavesTheOlderSaveAlone` | 前の周回のセーブを消す |
| 遊んでいる間に替わる・壊れる → ED | `SaveReplacedBeforeTheEnd_IsNotDeleted` | 別のセーブを消す |
| 読めない → ED、削除の失敗・例外、消えたのに失敗・例外 → 再試行 | `FinishedSummer_IsNeverOffered_UntilItIsDeleted` 5 件、実ファイルの `ReadableButUnreplaceableFile_…` | 読めないファイルを消す。例外で ED に留まる。終わった夏休みが「つづきから」に出る |
| 消し残し → 別のセーブが現れる・次の夏休み | `SaveThatReplacesTheLeftover_IsKept`・`NextSummer_…`・`SavedNextSummer_…`・`LeftoverThatWasUnreadable…` | 消し残しという状態がない |
| 後の朝の保存だけ失敗 → ED | `LaterFailures_KeepTheRightToDeleteTheLastSave` | 無条件に消すので同じ |
| 初日・毎朝・確認の後・再開の書き込みの回数 | `EachMorningIsWrittenOnce_…`・`ConfirmedStart_…` | 再開の直後に書き直す |
| 保存の失敗 → 現れたセーブ → 次の朝 | `SaveThatAppearsDuringPlay_…` | 無断で上書き |
| 確認の間に変化・破損・消失・ロック | `SaveChangedWhileAsking_IsNotOverwritten` 8 件 | 上書きする |
| 読めないまま答える | `UnreadableSave_IsNeverWritten_…` | 書き込みを試す |
| 読む・書く・消すの何回目が例外を投げても最後まで遊べる | `AnyStoreCallMayThrow_AndTheGameCanStillBeFinished` 3 件 | 画面が残る・項目が 1 つになる |
| 同じフレームの「決定 → 下 → 決定」、戻った直後の連打 | `ConfirmInputTests`、実キーの `KeysInOneFrame_…`・`MashingEnterOutOfHowTo_…` | 上書きする・新しく始める |
| 消し直しの読み込みだけ失敗し、続く読み込みで別のセーブが見える（レビューで指摘） | `LeftoverSwapTests` 15 件 | 移行した最初のコードで、最初の 14 件のうち 9 件が失敗：再開を勧めながら「つづきから」が選べない。A を消せなかった直後に替わると、案内も出ない |
| 操作説明・一時停止・再開・結果画面を開いた決定と同じフレームの残り（レビューで指摘） | `InputsReceivedBeforeHowTo_…`・`…ThePause_…`・`…Resuming_…`・`…TheResult_…`、実キーの `KeysInOneFrame_DoNotReachTheScreenTheyOpened` | 移行した最初のコードで App の 5 件とも失敗：すぐ閉じる・タイトルへ戻る・朝の行動を選ぶ・結果を飛ばす |
| 古い失敗の案内 | `FailedMorning_IsShownWhilePaused_…` | 再現しなかった（移行前も成功） |

- 参照モデル（`SaveModelTests`）は 1,500 回の通し × 25 操作。`SnapshotSave` を呼ばず、最後に見たファイル・信じてよいか・今の夏休みのセーブ・消し残し・確認の相手を別々に持ち、画面・ファイル・カーソル・「つづきから」・再開の案内・未保存の印・読んだ回数を毎回照合する。外の変化は、1 回の操作の中の読み込みの間にも起こす（確認 8,476 回、ED 1,457 回、未保存 1,517 回、操作の途中の変化 3,912 回を通った）。
- 進行の独立：3 方針 × 6 シードで、成功・失敗・例外・途中の再開の 30 日の進みが全ての Tick で一致する。
- App の変異は 70 通りで、68 通りを検出する。残る 2 通り（次の夏休みを保存できても、古い削除要求を忘れない）は動作が変わらない：書けた時点で古い権限は失効し、`SnapshotSave.Delete` は失効した権限では何も消さない。失効の照合も外した組は検出する。最初は「例外の後に残りの入力を当てる」「セーブを勧めた・再開に失敗した後に古い入力を当てる」を見逃したので、テストを足した。
- 隔離の変異 2 通りは、通常の保存先を一時フォルダへ向けた写しの PlayMode で検出する（どちらも `FirstReadUsesAnIsolatedStore` が失敗。変異なしは 46 件成功。レビュー対応の前のコードで流した）。
- 互換性：移行前と後のコードが 3 方針 × 10 シードの全ての朝に書いた 900 ファイルがバイト単位で一致し、互いに読めた。壊した・切った・別の文字コードにしたものを含む 7,844 件の判定（受理 1,820・拒否 6,024）は理由の文まで一致し、進み（画面・日・ハッシュ・遊んだ時間・文）も全て一致した。
- メニューの項目を毎フレーム作り直す割り当て（Unity 6000.6 のエディタ、バッチ実行、何もしないフレームとの差の中央値）：タイトル 316〜424 バイト、確認 380 バイト。朝の画面は 1,730 バイト（移行前からある）。`MenuItems` の取得は 0.3〜1.6 マイクロ秒。軽微なので直さず記録だけにする（控えると、古い保存状態を出す危険が増える）。
- 既存のテストで変えたのは `RecoveryWhenAFailedOverwriteReturnsToTheTitle_StillAsks` の場面だけ。「読めないまま上書きに失敗し、同時に読めるようになる」は、読めない間は書かないので起こせない。「壊れたセーブの上書きに失敗し、同時に正しいセーブへ戻る」に替えた。期待値は同じ。

## 保存先の隔離（B-4.3d-2）

| 確かめること | 場所 |
|---|---|
| 撮影・バッチの 4 通りと、差し替えが全てで優先されること | `SaveIsolationTests`（各作品の EditMode で流れる） |
| Awake が最初に使った保存先（差し替えたとき・忘れたとき・通常） | 078・079・080・096・098 の `FirstReadUsesTheIsolatedStore`。061・064・070・091〜095・097・099・100 は既存の隔離のテストで `FirstStore` を見る |
| 撮影中で、バッチ実行ではないとき | 撮影台本の始めの `VerifyCapture`。破れていれば `dev capture` が失敗する。manifest に `firstSaveStore` が残る |

壊し方と、それを見つけたテスト。隔離を外すものは、通常の保存先を一時フォルダへ向けた写しで流した（本物のパスを読むと例外になる仕掛けも入れた）。

| 壊し方 | 結果 |
|---|---|
| 撮影の条件を削る | `SaveIsolationTests` が失敗。撮影も、061・078・096 の写しで失敗 |
| バッチの条件を削る／OR を AND に／常に通常 | `SaveIsolationTests` と、061・064・078・079・080・096・098 の PlayMode が全て失敗 |
| 常に隔離 | `SaveIsolationTests` が失敗 |
| テストの差し替えを無視 | `SaveIsolationTests` と、078・079・080・096・098 の PlayMode が失敗（061・064 の 1 件は差し替えないときのテストなので通る） |
| 通常の保存先で始めて、後で差し替える（096） | PlayMode が失敗 |
| バッチでも時計を止める（078） | PlayMode が失敗 |
| 撮影の確認が失敗しない／記録しない | `SaveIsolationTests` が失敗 |
| 061：確認の前に消す（修正前の順序） | 下の表のとおり、保護ファイルが消える |
| 061：一時フォルダの GUID をやめる／読み直すたびに替える／片付けの例外を捕まえない・全て捕まえる・警告しない／撮影前の確認をしない | PlayMode の `IsolatedFolder…` の 2 件と `CaptureStopsBeforeTouchingAStoreThatIsNotIsolated` が失敗 |

撮影中の隔離が壊れたとき、通常のセーブがどうなるか。写しの通常の保存先に保護ファイルを置き、判定を「常に通常」にして撮影し、呼び出しを数えた。どれも撮影は失敗する。

| 作品 | 読み | 書き | 削除 | 保護ファイル |
|---|---|---|---|---|
| 061（修正前） | 1 | 0 | **1** | **消える** |
| 061（修正後。読む前に止める） | 0 | 0 | 0 | 1 バイトも変わらない |
| 残りの 15 作品（台本の始めの確認で止まる） | 1 | 0 | 0 | 1 バイトも変わらない |

## 復旧の共通化（B-4.3d-3）

| 確かめること | 場所 |
|---|---|
| 記録の状態 5 通り × 未保存の有無で選べる操作と、選べない操作を呼んでも何も変わらないこと | `TallyRecoveryTests.OnlyTheseActionsCanBeChosen` |
| 操作 × 読み直した結果ごとの結末。読む 1 回・書く回数・追加項目のある記録が 1 文字も変わらないこと | `EachOutcomeIsToldApart` |
| 書けない理由が残る・消える | `WriteFailureStays…`・`OldWriteFailure…`・`ReloadClears…` |
| 例外の結末・理由・元の型とスタックトレース、読み直しの例外を保存の失敗にしないこと | `ExceptionsAreClassifiedAndRethrown`・`ExceptionWhileReloading…`・`EncodingException…` |
| 選べない操作も混ぜた乱択（独立したモデル。1,500 通り × 40 手） | `RandomOperationsMatchTheModel` |
| 099 の合算が例外を出さず、保存できる記録どうしなら必ず読み戻せる | `GripRecordTests` に 2 件追加 |
| 099 の結果の文（保存できた・未保存を含む・今回の起動ぶん） | `ResultTellsUnsavedTotalsApart` |

099 から外したテストと、代わりの保証：

| 外したテスト | 代わり |
|---|---|
| `RejectedClearIsKeptAndRecordedLater`（合算の例外の後に渡し直す） | 製品の合算は例外を出さない：`MergeNeverThrowsAndDependsOnlyOnItsArguments`。共通側の受理の契約は `TallySaveTests` に残る。読む・書く例外の後に二重に数えないことは `ClearIsCountedOnceAfterAnException` に残る |
| `RemakeIsOfferedOnlyAfterEveryClearIsAccepted`（未受理の間はつくりなおしを出さない） | 未受理の状態がなくなった。未保存があるときのつくりなおしは `RecordRecoveredDuringTheQuestionIsKept` と参照モデルに残る |

壊し方：共通側は `Test-Mutations.ps1` の 61〜76（未保存があっても読み直させる、断らない、例外を握りつぶす・包む、戻った記録を書き直す、など 16 種）を足し、1〜76 を全て検出した。作品側は 099・100 の App の写しで 18 種ずつ（出来事を出さない・余分に出す、確かめずに書く、項目を 1 つずらす、連打を捨てない、古い版のクリックを効かせる、同じクリアを渡し直す、など）と、099 の合算 3 種を全て検出した。

## 復旧メニューの共通化（B-4.4 の追加作業）

| 確かめること | 場所 |
|---|---|
| 復旧なし・再試行・読み直し・つくりなおし・再試行とつくりなおしを、先頭・途中・末尾に挟んだときの、名前・操作・元の番号・範囲外 | `RecoveryMenuTests.NamesActionsAndNumbersAgree`・`FarNumbersMeanNothing` |
| 渡した配列・受け取った配列を書き換えても変わらない、メニューどうしが独立 | `ChangingTheCallersArraysHasNoEffect`・`MenusAreIndependent` |
| 記録の状態が変わった直後の項目と、古い項目から届いた操作 | `MenuFollowsTheRecordWhenRebuilt` |
| `None`・未定義の値を、単独でも正常な操作と混ざっていても、項目名を求める前に断る | `NotARecoveryActionIsRefused` |
| 4 作品：全ての項目の並びと動きを、キーとクリックで。タイトルは記録の状態 6 通り（正常・未保存・読めない・破損・読めないと未保存・破損と未保存）、結果は 4 通り。「読めない」だけ・「破損」だけは、記録した後に必ず未保存が残るので結果の画面には出ない。作品ごとに 20 件で、全てが並びと動きを確かめる | `SaveMenuTests.EachItemDoesWhatItSays` |
| 4 作品：保存の操作の 0・1・29・30・31 Tick 後の決定と、捨てた決定からの数え直し | `MashingIsDroppedForExactlyThirtyTicks` |
| 4 作品：連打の抑制が別の進行に効かない | `MashingInOneFlowDoesNotStopAnother` |
| 長押し・再押下・クリックの混在・同じ Tick の複数入力 | 前からの `SaveProtectionTests`（変えていない） |
| 4 作品：カーソルだけなら同じボタン、項目が変わったら作り直す | PlayMode の `MovingTheCursorKeepsTheButtons` |

壊し方：

- 共通側：`Test-Mutations.ps1` に 18 種を足し（挟む位置・名前・操作・元の番号をずらす、範囲外や不正な操作を通す、先頭の操作だけを確かめる、配列や状態を共有する、など）、0〜125 を全て期待どおりに判定した（変異なしは成功、125 種は検出）。
- 作品側：同じ意味の誤り 14 種（位置と操作のずれ、再試行とつくりなおしの入れ替え、古い復旧状態、カーソル、版、連打の長さ・延長・開始・共有・クリック）を、移行前と移行後の写しに入れた。4 作品 × 14 種は、どちらも全て検出した。`SaveMenuTests` を除くと、移行前は 9 件（29・31 Tick の 4 作品分と、096 の共有）を見逃す。
- 移行後だけの 4 種のうち、元の番号と操作のずれ 2 種は作品側でも検出した。「元の番号に戻さない」と「操作を全てのメニューで共有する」は、今の 4 作品では動きが変わらないので作品側では落ちず、共通側のテストが守る。
- 移行後に挟む位置だけをずらしても、名前と操作は一緒に動く。並びの違いを見つけるのは主に `EachItemDoesWhatItSays`（タイトルでは、前からのテストは落ちない）。

## テスト用の保存先の共通化（B-4.3d-4）

| 確かめること | 場所（`TestSupportTests`。87 件） |
|---|---|
| 引数・結果・例外（同じ物・スタックトレース）をそのまま通し、余分に呼ばない | `ReadPassesTheResultThrough`・`WriteAndDeletePassThrough`・`ExceptionsOfTheInnerStorePassThrough` |
| 失敗・例外で呼び出し回数が増え、成功の回数は増えない。解除で元に戻る | `InjectedFailureLastsUntilCleared`・`InjectedExceptionLastsUntilCleared` |
| 決めた回だけ 1 回だけ投げる。取り消し・負の値・優先順位 | `ThrowsOnlyAtTheChosenCall`・`ThrowAtCanBeCancelled…`・`ExceptionWinsOverFailure`・`ChosenCallAdvancesWhile…` |
| 直前の処理が投げても決めた回が進む。処理の中で決めた回は次から数える | `ChosenCallAdvancesEvenIfTheBeforeHookThrows`・`ChosenCallSetInTheBeforeHook…` |
| 直前・直後の処理の順序と回数、処理の例外 | `BeforeHooks…`・`CallsAreCountedEvenIf…`・`AfterWriteRunsOnce…` |
| 包んだ保存先への副作用（メモリ・実ファイル）、消してから失敗 | `MemoryContentsChangeOnlyOnSuccess`・`WrapsRealFiles`・`DeleteLandsDeletesExactlyOnce` |
| 消してからの失敗と、消せなかったこと・包んだ保存先の例外を見分ける | `DeleteLandsReports…`・`DeleteLandsKeeps…`・`DeleteLandsOnlyChecks…` |
| `MemorySaveStore` の失敗と `Writes` の意味が元のまま | `MemoryFailuresKeepTheirOwnMeaning` |
| インスタンスの独立 | `ProbesDoNotShareState` |
| 読み込みの順序、使い切った後の読み込み | `ScriptedReads…`・`ScriptedStorePasses…`・`ExtraReadsAreCountedByTheProbe` |

期待値は、独立した記録用の `Recorder` の記録から決める。

**部品への変異**：`Test-Mutations.ps1` の 77〜107（失敗・例外を数えない、失敗も成功に数える、決めた回をずらす、失敗でも包んだ保存先を呼ぶ、余分に読む、処理を呼ばない、例外を握りつぶす、状態を共有する、予定を繰り返す、決めた回を直前の処理の後で進める、消せなかったことを知らせない、など 31 種）を足し、1〜107 を全て検出した。

**製品への変異を移行の前後で比べた結果**：共通の保存部品に同じ変異を入れ、落ちた App テストの名前の集合と件数が、7 作品 × 11 種の全ての組で前後一致した。数字は落ちた件数（前後とも同じ）。

| 変異 | 061 | 070 | 094 | 095 | 097 | 099 | 100 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 保護中に書き込む（`SaveSlot`） | 0 | 0 | 0 | 0 | 53 | 87 | 97 |
| 合算型：確認なしで作り直す | 0 | 0 | 0 | 0 | 37 | 73 | 80 |
| 写し型：確認なしで上書き | 8 | 76 | 63 | 116 | 0 | 0 | 0 |
| 追加で読み込む | 13 | 0 | 9 | 12 | 41 | 72 | 72 |
| 失敗した書き込みをもう一度試す | 5 | 0 | 19 | 54 | 0 | 6 | 9 |
| 書く前に削除を呼ぶ | 29 | 0 | 20 | 24 | 20 | 58 | 58 |
| 未保存分を消す | 0 | 0 | 0 | 0 | 45 | 63 | 75 |
| 同じ分を二重に足す | 0 | 0 | 0 | 0 | 44 | 65 | 82 |
| 書き込みの例外を握りつぶす | 4 | 0 | 15 | 0 | 0 | 7 | 7 |
| 拒否したファイルを書き直す | 14 | 24 | 45 | 66 | 46 | 49 | 49 |
| 別のセーブでも消す | 5 | 0 | 0 | 0 | 0 | 0 | 0 |

0 の多くは、その作品が使わない経路（写し型は `TallySave` を使わない。061・070・094・095 は `SnapshotSave` が先に止める）。`ProbeStore` を「成功した書き込みだけ数える」に壊すと、利用側でも 061・094・095・099・100 が落ちる（070・097 は落ちないので、部品のテストが守る）。

**Player への混入**：093・099 の Windows ビルドの全ファイルに、部品のアセンブリ名・型名・文言と NUnit・Editor のテスト実行の名前が 1 つもない。同じ探し方で、Editor 側の `SaveText.TestSupport.dll` からは型名が見つかり、ビルドの `SaveText.dll` からは製品の型が見つかることも確かめた。

**Unity**：移した 12 作品の EditMode と、PlayMode のテストを変えた 093・099・100 の PlayMode が全て通った。094 の EditMode の終了コード 1 は既知の問題（失敗 0 件。`plan/TODO.md`）。

## Unity で確かめること

- 撮影・バッチ実行の間、保存先が実際の `persistentDataPath` にならない（F16。作品ごとの PlayMode）。
- 上書きの確認を、キーとクリックの両方で操作できる。
- `dev capture` の画像の SHA-256 が、移行の前後で変わらない（確認の画面を足しても、撮影する場面に出ないこと）。

## B-4.5a-1：079・080 の保存の保護（2026-12-25）

テストの置き場所は 2 作品とも同じ。`SaveProtectionTests`（場面ごと）・`SaveModelTests`（参照モデル）・`SaveFileTests`（一時フォルダの実ファイル）・`SaveCompatibilityTests`（旧コードのセーブ）・PlayMode の `SaveConfirmSceneTests`。

| 確かめること | テスト |
|---|---|
| ロックして起動／解除後に初期化／ロックのまま初期化／読めなかった後に消える | `ALockedSaveAtTheStart_…`・`ResetAfterTheLockIsGone_…`・`ResetWhileStillLocked_…`・`AnUnreadableSaveThatVanished_…` |
| 確認中に復旧・別の破損・消失・また読めない | `AChangeDuringTheConfirmation_IsNotOverwritten` の 4 件 |
| 初期化の書き込みの失敗・例外、その後の再試行 | `AFailedReset_…`・`AfterAFailedReset_AskingAgainWrites` |
| 後から現れたセーブ、編集した後に見つかったセーブ | `ASaveThatAppearedLater_…`・`ReloadingWithUnsavedWork_…`・`TheFoundSaveChangedWhileAsking_…` |
| 読み込みごとに違う結果 | `ReadsThatDifferEveryTime_NeverLeadToAWrite`（`ScriptedReadStore`） |
| 読む・書くの 1〜4 回目の例外 | `AnExceptionAtAnyCall_…`・`AnExceptionWhileUsingTheFoundSave_…` |
| 「使う」と決めた後、比べた次の読み込みだけが違う／決定の時に相手が違う（別のセーブ・破損・消失・読めない・例外の各 5 件。`ScriptedReadStore`） | `UsingTheFoundSave_TakesTheOneThatWasCompared`・`UsingAnotherSaveThanTheConfirmedOne_NeedsANewConfirmation` |
| 判定と画面が保存の成否で変わらない | `TheOutcomeOfARun_DoesNotDependOnTheSave` |
| 開いた入力・連打・処理落ち・古い版・フォーカス喪失 | `TheConfirmation_IgnoresTheInputThatOpenedIt`・`LosingFocus_…`、PlayMode |

- **参照モデル：** `SnapshotSave` を呼ばない。固定シード 30 本 × 500 手に加え、40 本で「上書き・使う・やめる・フォーカス喪失・読み直し・作り直し・再試行・一覧へ・解く」にそれぞれ 10 回以上届いていることを確かめる。画面・ディスク・今の進行・印・書いた回数・消した回数（0）を 1 手ごとに照合する。
- **変異（写しだけ。落ちた App テストの件数、079 は全 101 件・080 は全 103 件）：**

| 変異 | 079 | 080 |
|---|---:|---:|
| 初期化の前に読み直さない | 37 | 37 |
| I/O の失敗でも初期化（作品側の受付だけ） | 0 | 0 |
| I/O の失敗でも初期化（共通部品の券も渡す） | 36 | 36 |
| 確認した相手と照合しない | 21 | 21 |
| 復旧した正常なセーブを書き直す | 30 | 30 |
| 初期化の許可を持ち越す | 31 | 31 |
| 後から現れたセーブを上書き | 46 | 46 |
| 確認の前にファイルを消す | 72 | 72 |
| 保存の失敗を成功扱い | 31 | 32 |
| 上限が小さすぎる／大きすぎる | 1／1 | 1／1 |
| 見つけたセーブで今の進行を黙って替える | 3 | 4 |
| 使う前の照合を外す（`TryTake` で引き継ぐ） | 4 | 4 |
| 比べた後に読み直して引き継ぐ（P2-1 の修正前の形） | 10 | 10 |
| 共通部品の `TryTakeConfirmed` が比べない | 4 | 4 |
| 引き継いでも今の進行を替えない | 18 | 18 |
| 確認の待ちをなくす／古い版を受け付ける | 33／1 | 33／1 |
| フォーカス喪失で閉じない | 27 | 27 |
| 書く前に印を立てない／書かずに一覧へ抜ける | 57／42 | 58／43 |
| 結果の画面へ移る前に保存する／2 回書く | 1／29 | 1／29 |

作品側の受付だけを壊した変異が 0 件なのは、読めないときは共通部品が券を渡さず、確認画面が開かないため（二重の守りの片方で、振る舞いは変わらない）。

- **共通パッケージ（`TryTakeConfirmed`）：** `S21`（始めの状態 × 確認の間の変化の全組）・`S22`（比べた後に読み直さない。`TryTake` の契約が変わらないことも同じテストで固定）・`S23`（例外・別の保存先・開き直す前・やめた券）・`S24`（前の権限の失効）を足した。乱択のモデル（`S20`）にも加え、1,000 シードと 20,000 シードで一致する。変異は 129〜136 の 8 通りを足し、136 通りを全て検出する（変異なしは 350 件成功）。
- **PlayMode の変異（通常の保存先を一時フォルダへ向けた写し。079 は 36 件・080 は 34 件）：** 隔離を外す 6・6、上限を渡さない 1・1、Esc で閉じない 1・1、既定を「やめる」にしない 2・2、待つ間もボタンを押せる 1・1、「見つかったセーブを使う」を出さない 1・1。

## B-4.5a-2：093・094 の「最初から」の同意の寿命（F25、2026-12-26）

| 確かめること | テスト（`NewRunConsentTests`。2 作品とも同じ） |
|---|---|
| 確かめた相手への最初の保存は、もう一度確かめずに書く | `TheFirstSave_…`・`TheFirstManualSave_…` |
| 自動・手動の保存の失敗・例外の後、次の自動保存は待つ | `AfterAFailedFirstSave_…`・`EveryRetryNeedsItsOwnConfirmation`・`AFailedConfirmedWrite_…` |
| 書けたのに例外 | `AWriteThatLandedButThrew_…` |
| 別のセーブ・破損・消失・読めない・読み込みの例外・復旧 | `ASaveThatIsNotTheConfirmedOne_…`・`WhenTheConfirmedSaveIsGone_…`・`ASaveThatComesBack_…`・`TheSaveChangedWhileAsking_…` |
| やめる・Esc・フォーカス喪失、連打 | `ACancelledConfirmation_…`・`MashingTheRetry_…` |
| 「もう一度」とタイトルに持ち越さない | `ARestart_DoesNotInherit…`・`ARestartOfASavedRun_…`・`TheTitle_Forgets…` |
| 保存の成否で進行が変わらない | `TheOutcomeOfTheSave_…` |
| 一時フォルダの実ファイル | `RealFile_KeepsTheOtherSave`、PlayMode の `ConsentToStartOverCoversOnlyTheConfirmedFile`（実際のキー） |

- **修正前のコードでは、`NewRunConsentTests` が両作品とも 56 件失敗した。**
- **参照モデルの誤り：** `SaveModelTests` は「自分のセーブが外から変わるのは、進行のないタイトルとその確認だけ」と決めていて、製品と同じ仮定だった。確かめて始めた後、まだ置き換えていない間も外から変わるようにし、守りを `SnapshotSave` と製品から独立に書いた。2,000 シード × 200 手で両作品とも一致。
- **変異（写しだけ。落ちた App テストの件数、093 は全 464 件・094 は全 369 件）：**

| 変異 | 093 | 094 |
|---|---:|---:|
| 始めた相手との照合を外す | 5 | 5 |
| 保存に失敗しても同意を残す | 30 | 30 |
| 作品側の守りを外す（修正前の形） | 59 | 58 |
| 同意を最初の保存でも使わせない（始めてすぐ保留になる） | 47 | 47 |
| やめても書いてよいことにする | 6 | 6 |
| もう一度に同意を引き継ぐ（相手を忘れる） | 1 | 1 |
| もう一度で、使っていない許可を残す | 1 | 1 |
| タイトルで守りを忘れない | 1 | 1 |
| 書く前に読み直さない | 26 | 25 |
| 確かめ直しの照合を外す | 1 | 1 |
| 確かめ直した答えを次の自動保存にも使う | 4 | 4 |
| 書けた後も相手を覚えたまま | 8 | 8 |
| 保留したとき未保存の印を付けない | 34 | 17 |
| 書き込みの失敗を成功扱い | 122 | 30 |
| 保留を成功扱い | 20 | 18 |
| 保存できなくてもタイトルへ | 20 | 22 |
| 読めない間も書く（共通部品の守りを外す） | 0 | 0 |
| 読めない間も書く（共通部品 2 段） | 40 | 40 |
| 後から現れたセーブを守らない（共通部品） | 52 | 47 |
| 始めただけで書く（案 C の形） | 74 | 73 |
| 同意した相手なら何度でも書く（案 A の形） | 21 | 22 |
| 読み込みの例外を握りつぶす | 8 | 8 |

「共通部品の守りを外す」が 0 件なのは、`SaveSlot` がもう 1 段守っていて振る舞いが変わらないため。2 段とも外すと検出する。「何度でも書く」（案 A）と「始めただけで書く」（案 C）は危険とは限らないが、採用した仕様（案 B）と違うので失敗してよい。

## B-4.5a-2b：091・092 の「新しい世界」の同意の寿命（F25、2026-12-26）

`NewWorldConsentTests` は、093・094 の `NewRunConsentTests` と同じ条件に、次の 091・092 だけの場面を足した。

| 確かめること | テスト |
|---|---|
| 結果の画面から次の世界へ（一度も保存できなかった世界・保存できた世界）。次の同意も 1 回だけ | `TheNextWorldAfterAnUnsavedOne_…`・`TheNextWorldAfterASavedOne_…` |
| 結果の画面で気づいた別のセーブは、今までどおり同意なしで守る | `ASaveFoundOnTheResultScreen_StaysGuarded`（ほかに既存の `ReplacedSaveTests`） |
| 確認が開く前に押したクリック | `AClickMadeBeforeTheQuestion_…` |
| 091：編集が多すぎて書けない世界 | `AWorldTooLargeToSave_…` |
| 092：C（初期化）と、達成と同じ Tick の初期化 | `ResettingTheWorld_…`・`SavingAnAchievementResetInTheSameTick_…` |
| 一時フォルダの実ファイル | `RealFile_KeepsTheOtherSave`、PlayMode の `ConsentToStartOverCoversOnlyTheConfirmedFile`（実際のキー） |

- **修正前のコードでは、091 で 70 件中 59 件、092 で 74 件中 61 件失敗した。**
- **参照モデルの誤り：** 「自分のセーブが外から変わるのは、タイトルと確認の間だけ」と決めていて、製品と同じ仮定だった。確かめるまで書いてはいけないセーブがある間は、遊んでいる途中も外から変わるようにし、1 回だけの同意をモデルにも持たせた。新しいモデルは、修正前の製品との食い違いを 16 シード中 091 で 5、092 で 4 シード見つけた。修正後は 2,000 シード × 300 手で一致。
- **既存のテストの期待値は変えていない。**
- **変異（写しだけ。落ちた App テストの件数、091 は全 318 件・092 は全 374 件）：**

| 変異 | 091 | 092 |
|---|---:|---:|
| 始めた相手との照合を外す | 8 | 9 |
| 試した後も同意を残す | 32 | 33 |
| 始めた後の守りを外す（修正前の形） | 64 | 65 |
| 同意を最初の保存でも使わせない | 53 | 53 |
| やめても書いてよいことにする | 14 | 13 |
| 次の世界・書けた後まで同意を残す | 0 | 0 |
| 次の世界・書けた後も相手を覚えたまま | 13 | 11 |
| 書く前に読み直さない | 65 | 65 |
| 確かめ直しの照合を外す | 2 | 2 |
| 確かめ直した答えを次の自動保存にも使う | 5 | 5 |
| 結果の画面で気づいた相手を守らない（既存の守り） | 88 | 88 |
| 相手の入れ替わりを覚え直さない | 10 | 11 |
| 結果の画面の守りを同意と同じに扱う | 41 | 41 |
| 書き込みの失敗を成功扱い | 70 | 83 |
| 保存できなくてもタイトルへ | 31 | 31 |
| 保存できなくても次の世界へ | 2 | 1 |
| 保留の印を付けない | 10 | 10 |
| 読めない間も書く（共通部品 2 段） | 77 | 79 |
| 後から現れたセーブを守らない（共通部品） | 76 | 77 |
| 始めただけで書く（案 C の形） | 83 | 83 |
| 同意した相手なら何度でも書く（案 A の形） | 32 | 33 |
| 読み込みの例外を握りつぶす | 32 | 32 |
| 書けない世界の保存で同意を使わない（091 だけ） | 1 | — |
| 初期化で同意を戻す（092 だけ） | — | 3 |

「次の世界・書けた後まで同意を残す」が 0 件なのは、二重の守りの片方だから。同意の印だけが残っても、`_foreign` がなければ効かない。`_foreign` が立つ結果の画面へ進むまでに必ず達成の自動保存を試し、そこで印を使い切る。「何度でも書く」（案 A）と「始めただけで書く」（案 C）は、採用した案と違うことを検出している。

## B-4.5a-3：050・095 の、読めているセーブを失う前の確認（F22、2026-12-26）

| 確かめること | 050（`KnownSaveTests`） | 095（`NewGameConsentTests`） |
|---|---|---|
| F22 の再現 | `OneConfirmAfterLaunch_…`・`ChoosingNew_…`（29・30 日目） | `StartingOver_…`（始めた直後）・`WithoutAYes_…`（最初の達成・手動の保存） |
| やめる・Esc・クリック | `Cancelling_KeepsTheSave_…` | `Cancelling_ReturnsToTheSameRow_…` |
| 確かめている間の変化（別のセーブ・破損・消失・読めない・例外） | `SaveChangedWhileAsking_…` | 同じ名前。始めた後の変化は `SaveChangedAfterTheStart_…` |
| 読むたびに違う結果（`ScriptedReadStore`） | `EachReadIsComparedOnce` | 同じ名前 |
| 書き込みの失敗・例外・書けた後の例外 | `FailedWrite_DoesNotStart` | `ConsentIsGoodForOneAttempt`（自動・手動） |
| 初日の 1 回だけの保存・消す権限・シード | `Confirming_WritesTheFirstMorningOnce_…`・`FailedWrite_DoesNotReuseTheOldOwnership` | — |
| 使わなかった・捨てた同意 | 持ち越す状態がない | `UnusedConsent_…`・`DiscardedWorld_…`・`ContinuingAfterADiscardedWorld_…` |
| 確かめ直しも 1 回だけ | 毎回その場で書く | `AskingAgain_…` 2 種 |
| 結果画面の「もう一度」 | — | `ReplayingAfterMyOwnSave_…`・`ReplayingALoadedRecord_…`・`ReplayingWhenTheFileChanged_…`。始めた後は `SaveChangedAfterReplaying_…`・`ReplayIsGoodForOneAttempt`・`UnusedReplay_…` |
| 復旧の直後の連打・後から見つかったセーブ | `MashingConfirmIntoARecoveredSave_StartsNothing`（`ConfirmInputTests`） | `FoundSave_StartsAtOnce_ButStaysProtected` |
| 未保存の件数・同じ文字列 | — | `HeldRecordsAreCounted_…`・`IdenticalContent_…` |
| 同じフレームの入力・連打・古いクリック・フォーカス喪失 | `InputsInOneFrame_…`・`MashingCancel_…`・`ClicksOnAnOlderPicture_…` | `InputsInOneFrame_…`・`HoldingOrMashingConfirm_…`・`FocusLossDropsTheWaitingAnswer` |
| ゲームが変わらない | `ConfirmedSummer_IsTheSameAsAFreshOne`（30 日と ED） | `ConsentNeverChangesTheFlight` |
| 実キー・実クリック・一時フォルダの実ファイル（PlayMode） | `KnownSave_…` 3 種 | `KnownFileIsKeptUntilTheFirstSaveAfterAYes`・`RepeatedClicksNeverStartOverAKnownSave` |

- **修正前のコード：** 050 は 25 件が全て、095 は 72 件中 69 件が失敗した。レビュー対応の前のコードでは、`MashingConfirmIntoARecoveredSave_…` 27 件の全て、`SaveChangedAfterReplaying_…` 10 件中 8 件（「消失」は同じ動作）、`ReplayIsGoodForOneAttempt` 8 件の全てが失敗した。
- **参照モデル：** 050 は確認と初期選択を足した。読めているセーブの確認を 628 回通った。095 は確認・1 回だけの同意・今の進行で書けた文字列を足し、今の進行がファイルを持っていない間は、外からの入れ替わりも起こすようにした。固定の 24 シード × 400 操作と、2,000 シード × 400 操作で一致。自分の記録からの「もう一度」にも 1 回だけの同意を持たせ、2,000 シードで 761 回通った。モデルも、初めは製品と同じく「元の記録は自分のもの」と決めていて、P2-1 を見つけられなかった。

### 091〜095 に共通する保存契約と、対応するテスト

読めているセーブ A を失うと承知で新しく始める 5 作品で、同じに保つこと。直すときは 5 作品を同時に見る。091・092 は `NewWorldConsentTests`、093・094 は `NewRunConsentTests`、095 は `NewGameConsentTests`。

| 契約 | 091・092 | 093・094 | 095 |
|---|---|---|---|
| A を失う前に確かめ、始めただけでは書かない | 全テストが通る開始の手順（`Begin`）で確かめる | 同左 | `StartingOver_AsksFirst`・`WithoutAYes_…` |
| 確かめている間に A が変わったら始めない | `TheSaveChangedWhileAsking_…` | 同左 | `SaveChangedWhileAsking_…` |
| やめたら同意を残さない | `ACancelledConfirmation_…` | 同左 | `Cancelling_…` |
| 最初の保存（自動・手動）は、確かめ直さずに A だけを置き換える | `TheFirstSave_…`・`TheFirstManualSave_…` | 同左 | `AfterAYes_…` |
| 最初の保存の直前に読み直し、A でなければ置き換えない | `ASaveThatIsNotTheConfirmedOne_…` | 同左 | `SaveChangedAfterTheStart_…`・`EachReadIsComparedOnce` |
| A が消えただけなら、新しく作る | `WhenTheConfirmedSaveIsGone_…` | 同左 | `SaveChangedAfterTheStart_…`（消失） |
| 同意は試したら使い切る。失敗・例外の後の自動保存は保留 | `AfterAFailedFirstSave_…`・`ASaveThatComesBack_…` | 同左 | `ConsentIsGoodForOneAttempt` |
| 保留の後は手動で確かめ直し、その答えも 1 回だけ | `EveryRetryNeedsItsOwnConfirmation`・`AFailedConfirmedWrite_…` | 同左 | `AskingAgain_…` 2 種 |
| 書けたのに例外でも、保存できたことにしない | `AWriteThatLandedButThrew_…` | 同左 | `ConsentIsGoodForOneAttempt`（書けた後の例外） |
| 一度書けた後は、ふつうの自動保存に戻る | `SaveModelTests` | 同左 | `AfterAYes_…`・`ConsentIsGoodForOneAttempt` |
| 使わなかった同意を、タイトルや次の進行に持ち越さない | `TheTitle_ForgetsThePermission`・`TheNextWorldAfter…` 2 種 | `TheTitle_ForgetsThePermission`・`ARestart_DoesNotInherit…` | `UnusedConsent_…`・`DiscardedWorld_…`・`ContinuingAfterADiscardedWorld_…`・`UnusedReplay_…` |
| 結果の画面から始め直すときも、置き換えてよいのは A への 1 回だけ | 毎回確かめる：`TheNextWorldAfterASavedOne_…` | 自分で書いた記録なら、選んだことを 1 回だけの同意とみなす。ほかの記録は確かめる：`ASaveThatChangedAfterAReplay_…`・`AfterAReplay_AFailedFirstSave…`・`AReadExceptionOnReplay_…`（B-4.5a-5、F26） | 選んだことを同意とみなす：`SaveChangedAfterReplaying_…`・`ReplayIsGoodForOneAttempt`・`ReplayingAfterMyOwnSave_…` |
| 連打・古いクリックで答えない | `MashingTheRetry_…`・`AClickMadeBeforeTheQuestion_…` | `MashingTheRetry_…` | `InputsInOneFrame_…`・`HoldingOrMashingConfirm_…` |
| 保存の成否でゲームが変わらない | `TheOutcomeOfTheSave_…` | 同左 | `ConsentNeverChangesTheFlight` |
| 実ファイルでも同じ（一時フォルダ） | `RealFile_KeepsTheOtherSave`、PlayMode の `ConsentToStartOverCoversOnlyTheConfirmedFile` | 同左 | PlayMode の `KnownFileIsKeptUntilTheFirstSaveAfterAYes` |

**最終再監査（2026-12-26）：** 5 作品とも、画面の操作ではこの契約を満たす。テストの参照モデルとは別に、一時フォルダの実ファイルのバイト列と `TryWrite`・`TryDelete` の回数だけで確かめた（[final-audit.md](final-audit.md) の「F26 の独立検証」）。例外は 095 の公開 API で、「もう一度」の確認で別のセーブを見つけてやめた後に `SaveNow()` を直接呼ぶと置き換える（F28。画面からは届かない）。

**B-4.5c（2026-12-26）：** 095 の例外（F28）も直した。違反は公開 API も含めて 5 作品とも 0 件。足した契約は次の 2 行。

| 契約 | 091・092 | 093・094 | 095 |
|---|---|---|---|
| 確認で見つけた別のセーブを、やめた・断られた後も守る | 結果の画面からは毎回確かめる | `ASaveFoundByTheQuestion_…`・`WhenMyRecordComesBack_…` | 同左と `OperationsAroundTheResultMatchTheModel`（参照モデル） |
| 進行がなければ、`SaveNow()` は読み書きしない | `Run == null` で返す | 同左（094 は `_kept`） | `WithoutAWorld_SaveNowDoesNothing` |

078 の `SaveException_IsShownAsUnsaved` は、書けた瞬間の状態と比べる形に変えた（F29）。期待の強さは同じで、丸ごとの一致を求める。

作品だけの条件：091 は `AWorldTooLargeToSave_…`（符号化できない保存でも同意を使う）、092 は `ResettingTheWorld_…`・`SavingAnAchievementResetInTheSameTick_…`、095 は `FoundSave_StartsAtOnce_ButStaysProtected`（後から見つかったセーブは、確かめずに始めて守る）。

### 期待値を変えた既存のテスト

どれも「読めているセーブは確かめる」「初めに選ばれるのは『つづきから』」に合わせたもの。消したテストはない。

| テスト | 前 → 後 | 理由 |
|---|---|---|
| 050 `NoSave_OrReadableSave_StartsWithoutAsking` | 名前を `NoSave_StartsWithoutAsking` にし、読めているセーブの半分を除いた | その半分が F22 そのもの。逆の期待を `KnownSaveTests` に置いた |
| 050 `RecoveryWhileAsking_ThenCancel_ConfirmContinuesTheOldSave` | 戻った後のカーソルが「はじめから」→「つづきから」、「はじめから」がすぐ始まる → 確かめる | 仕様の変更 |
| 050 `MashingConfirmIntoTheTitle_StartsNothing` | 方向キーの後の決定で 1 日目 → 4 日目（セーブがあるとき） | 初めの項目が変わった。連打で始まらないことは同じ |
| 050 `MashingContinue_…`・`InputsReceivedBeforeTheNews_…` | 「つづきから」へ動かす ↓ を除いた | 初めから選ばれている |
| 050 `Rematch_UsesANewSeed` | 確認に答えてから始める | 2 周目は 1 周目のセーブがある |
| 050 `SummerThatNeverSaved_LeavesTheOlderSaveAlone` | 既存のセーブは、始めた後に現れる形にした | 書けないと始められなくなった。「保存できていない夏休みが消さない」は同じ |
| 095 `KnownSaveIsReplacedByTheNewGameAsBefore` | 名前を `…OnceConfirmed` にし、確認に答える。読む回数 1 → 4 | 仕様の変更（起動・開く・決める・書く直前） |
| 095 `StartingOverAProtectedSaveSaysAutosaveIsHeld` | 読めている場合だけ確認に答える | 同上。案内の期待は同じ |
| 095 `ResultsKeepAllThreeSnapshotsUntilReplay` | 読んだだけの記録からの「もう一度」で確認に答える | 同上 |
| 050 復旧の直後に決定する 9 テスト（`LeftoverSwapTests` 4・`OverwriteProtectionTests` 2・`SummerSaveTests` 1・`SaveFileTests` 1・PlayMode の `LockedSave_…` 1） | 決定の前に、連打の守りの 0.5 秒を待つ | 復旧の直後にも守りを付けた（P3-1）。その決定で「つづきから」が始まることは同じ |
| 095 `FixedSeedsCoverTheNewGameQuestion`（今回足したテスト） | 24 → 30 シード。自分の記録からの「もう一度」が 5 回を超えることも求める | 動作が変わって操作の列がずれ、「確かめる」が下限の 30 回ちょうどになった。下限は下げずに、列を増やした |
| 050 PlayMode `LockReleasedWhileAsking_…`・`MashingEnterOutOfHowTo_…` | 初めの項目に合わせてキーの列を変えた | 期待は同じ |

### 変異（写しだけ。落ちた App テストの件数）

| 050（全 217 件） | 件数 |
|---|---:|
| 正常なセーブへの確認を外す | 28 |
| 確認の既定を「上書き」にする | 28 |
| タイトルの既定を「はじめから」に戻す | 21 |
| 決めた時の照合を外す | 4 |
| 決めた時に読み直さない | 8 |
| やめても上書きしてよいことにする | 7 |
| 初日を 2 回保存する | 10 |
| 書けなくても始める | 21 |
| 書けたセーブの権限を受け取らない | 2 |
| 書けなくてもシードを進める | 6 |
| 確認だけで書く | 27 |
| 古いクリックを確認に当てる | 5 |
| 描く前のキーを確認に当てる | 11 |
| 戻った直後の連打を守らない | 43 |
| 「つづきから」の連打を守らない | 40 |
| 失敗したら元のセーブを消す | 4 |
| 例外で確認の画面に残る | 5 |
| 「上書きの確認」の相手を残す | 0 |
| 復旧の直後だけ連打を守らない | 27 |
| 方向キーでも守りを解かない | 18 |

| 095（全 279 件） | 件数 |
|---|---:|
| 正常なセーブへの確認を外す | 104 |
| 確認の既定を「はい」にする | 190 |
| 決めた時の照合を外す | 8 |
| やめても同意を残す | 27 |
| 始めた時点で書く | 82 |
| 最初の保存の前の照合を外す | 10 |
| 最初の保存で読み直さない | 42 |
| 失敗した後も同意を残す | 22 |
| 読み込みの例外の後だけ同意を残す | 0 |
| 始めた後の守りを外す（F25 の形） | 56 |
| 次の進行へ同意と相手を持ち越す | 4 |
| 次の進行へ「書けた記録」を持ち越す | 2 |
| もう一度を無条件に許す | 6 |
| もう一度で読み直さない | 31 |
| 自分の記録のもう一度でも確かめる | 39 |
| 確かめ直しの照合を外す | 2 |
| 確かめ直した答えを次の自動保存にも使う | 2 |
| 書けた後も前のセーブが残っているとみなす | 28 |
| 保留を成功扱い | 8 |
| 書き込みの失敗を成功扱い | 75 |
| 例外で保存できなかった印を付けない | 12 |
| 古いクリックを確認に当てる | 3 |
| 描く前のキーを確認に当てる | 4 |
| 前のセーブと同じ文字列なら保存済みとみなす | 179 |
| もう一度の後に守る相手を残さない（P2-1 の形） | 23 |
| もう一度に同意を付けない | 13 |
| もう一度の後だけ、失敗しても同意を残す | 7 |

「前のセーブと同じ文字列なら保存済みとみなす」は、テスト用のセーブを作る段階で失敗するので、`NewGameConsentTests` は全件が準備で落ちる。

0 件の 2 つは、二重の守りの片方だけを外したもので、結果が変わらない。

- 050「上書きの確認」の相手を残す：確認を開くたびに入れ直すので、残った値は使われない。
- 095 読み込みの例外の後だけ同意を残す：例外の後は `SnapshotSave<T>` が「読めない」とみなし、次に読めても `Found` として守るので、残った同意は効かない。

最初の回では、095 の「次の進行へ同意と相手を持ち越す」「確かめ直した答えを次の自動保存にも使う」も 0 件だった。これはテストの穴だったので、`ContinuingAfterADiscardedWorld_…` と `AskingAgain_IsGoodForOneAttempt` を足した。

## B-4.5a-4：070・046・078・041・045 の P3（F21・F23・F24、2026-12-26、レビュー対応済み）

| 指摘 | 確かめること | テスト |
|---|---|---|
| F21 070 | 8 通りの経路で、読み直しの例外の後にタイトルに居て、始め直せる | `TitleExceptionTests.ReadExceptionOnTheWayToTheTitle_…`・PlayMode の同名 |
| | 読み込みの失敗は例外にせず知らせる | `ReadFailureOnTheWayToTheTitle_IsExplained` |
| | 例外で抜けたフレームの残りの入力が、タイトルに当たらない | `InputLeftBehindByTheException_…` |
| | 保存の失敗・例外では家も画面も残る | `SaveThatDoesNotFinish_…` |
| | どの操作の列でも、編集・一時停止には家がある（40 シード） | `RandomExceptionsNeverSeparateTheScreenFromTheHouse` |
| F23 078 | 手動・購入・10 秒ごと・フォーカス喪失・結果・タイトルへ・上書きの「はい」の例外 | `SaveExceptionTests`・PlayMode の `SaveException_…` |
| | 次に書けたら案内が消え、関係のない案内は消えない | `AutoSaveException_…`・`SilentSuccess_KeepsOtherMessages` |
| | 精算は 1 回だけ。成功・失敗・例外で進行が同じ（固定の時計） | `SettlementException_…`・`ProgressIsTheSame_…` |
| F23 046 | F5・上書きの例外の案内、前の案内（なし・成功・失敗・例外）に依らない、同意を使い回さない | `QuickSaveException_…`・`ExceptionAfterYes_…`・PlayMode の `QuickSaveException_…` |
| | 既読の案内は別。守りと和集合は同じ | `ReadLogException_…` 2 種 |
| F24 | 「決定 2 回」「決定 → 方向 → 決定」「決定 → 戻る」を各画面で | 3 作品の `StaleInputTests.InputReceivedBefore…`・PlayMode の実キー |
| | フレームの分け方・画面が替わった後に受け取った 2 回目の決定 | `SplittingTheFrame…`・`SecondConfirmCounts_OnlyWhenReceivedAfterTheScreenChanged` |
| | 保存の例外で抜けたフレームの残りの押下が、次のフレームに当たらない（046） | `SaveExceptionTests.PressesLeftBehindByAnException_…`・PlayMode の `KeysHeldWithAFailedQuickSave_…` |
| | その時の Ctrl の押し続けと解放（046） | `HeldSkipSurvivesAnException` |
| | 041・045 は例外のフレームの入力を全て処理し、次へ残さない | `ExceptionWhilePraying_…`・`ExceptionWhileSaving_…` |
| | 離したことは必ず当てる | `ReleasesAreAlwaysApplied`・`DirectionReleasedInTheSameFrameAsLeavingAMenu_…`・`HeldSkipIsNeverStuck` |
| | 変えていない操作（会話・文送り・戦闘・一時停止・確認の守り） | `BattleCommandsAreUnchanged`・`DialogueStillAdvancesOnePerPress`・`TextAdvancesAsFastAsBefore`・`PauseAndQuickSaveKeepTheirMeaning_…` |

### 期待値を変えた既存のテスト（046 の 2 件）

| テスト | 前 → 後 | 理由と、守ること |
|---|---|---|
| `SaveIndependenceTests.ReadNoticeFollowsTheLastFailure` | 読めた後の書き込みの例外で、案内なし → 「既読の記録を保存できませんでした」。2 回目の例外で、前の理由「容量が足りません」が残る → 残らない | F23 そのもの。最後に起きたことだけを知らせる |
| `ReadLogProtectionTests.RejectedLogIsRemadeOnlyAfterConfirming` | 確認を開いたクリックと同じフレームの決定で「やめる」→ 当たらず、確認に残る | F24。見てから押した決定は「やめる」になる。記録が変わらないことは同じ |

### 変異（写しだけ。落ちた App テストの件数）

| 070（全 236 件） | 件数 |
|---|---:|
| F21 画面の遷移を読み込みより後へ戻す | 72 |
| F21 保存する前に家を捨てる | 102 |
| F21 保存に失敗してもタイトルへ移る | 33 |
| F21 例外のときだけ残りの入力を捨てない | 8 |

| 078（全 117 件） | 件数 |
|---|---:|
| F23 書き込み前の未保存表示を外す | 23 |
| F23 失敗理由を冒頭で消すだけに戻す | 25 |
| F23 成功後も失敗表示を残す | 3 |
| F23 成功後に関係のない案内まで消す | 1 |
| F23 例外を握りつぶす | 17 |
| F23 確認の後だけ未保存表示を外す | 6 |
| F23 結果画面の保存済みの印を残す | 3 |
| F23 「続きから」の未保存表示を外す | 2 |
| F23 例外の前に進行の保存時刻を進める | 12 |

| 046（全 321 件） | 件数 |
|---|---:|
| F23 F5 の書き込み前の未保存表示を外す | 8 |
| F23 F5 の冒頭で案内を消すだけにする | 8 |
| F23 上書きの書き込み前の未保存表示を外す | 2 |
| F23 確認を開いても失敗表示を残す | 3 |
| F23 例外を握りつぶす | 26 |
| F23 既読の未保存表示を外す | 4 |
| F24 画面の版の更新を外す | 75 |
| F24 古い入力を適用する | 79 |
| F24 選択肢が出ても版を進めない | 4 |
| F24 確認の開閉でも取り消しを捨てる | 1 |
| F24 版を当てる時に読む | 79 |
| F24 クリックの版を見ない | 6 |
| 例外の後の残りを次のフレームに持ち越す | 25 |
| 例外の後に Ctrl まで捨てる | 2 |
| 例外の後も残りを全て当てる | 25 |
| F24 解放まで捨てる | 2 |

| 041（全 260 件の時点） | 件数 |
|---|---:|
| F24 画面の版の更新を外す | 9 |
| F24 メニューの版の更新を外す | 45 |
| F24 古い決定を適用する | 45 |
| F24 古い取り消しを適用する | 9 |
| F24 版を当てる時に読む | 75 |
| F24 解放まで捨てる | 1 |
| F24 フィールドへ戻った後の方向も捨てる | 2 |
| F24 教会のメニューの段では版を進めない | 8 |
| F24 メニューの段でも取り消しを捨てる | 1 |
| F24 一時停止では版を進めない | 13 |

| 045（全 358 件の時点） | 件数 |
|---|---:|
| F24 画面の版の更新を外す | 27 |
| F24 古い入力を適用する | 63 |
| F24 版を当てる時に読む | 101 |
| F24 解放まで捨てる | 1 |
| F24 フィールドへ戻った後の方向も捨てる | 2 |
| F24 会話の有無では版を進めない | 1 |
| F24 項目の作り直しでは版を進めない | 12 |
| F24 確認の開閉でも取り消しを捨てる | 4 |
| F24 文送りのたびに版を進める | 4 |
| F24 一時停止では版を進めない | 3 |

- 全ての変異を検出した。ビルドの失敗は数えていない。
- 045 の「解放まで捨てる」は、最初の回では 0 件だった。メニューを開くと押している方向は元々消えるため、テストが差を見ていなかった。「メニューを閉じる → 押す → 離す」が同じフレームの `DirectionReleasedInTheSameFrameAsLeavingAMenu_…` を足した。

### 撮影で見つかったこと

045 の撮影の台本は、「メニューを開く → 項目を選ぶ」を同じフレームに送っていた。F24 の後は 2 つ目が当たらず、違う画面のまま撮影が 2 回とも成功し、互いに一致した。前の公開画像と比べて分かった。台本を直すと 26 枚とも元に戻った。操縦役は 1 Tick に 1 回しか押さないので、通しの結果は変わらない。

## B-4.5a-5：093・094 の「もう一度」の同意（F26）と、070 の保存の例外の案内（F27、2026-12-26、レビュー対応済み）

| 指摘 | 確かめること | テスト |
|---|---|---|
| F26 | 自分で書いた記録が残っていれば確かめずに始まり、最初の保存の直前に読み直して 1 回だけ置き換える | `ARestartOfASavedRun_ReplacesItsOwnSave`・`EveryReplayReplacesOnlyThePreviousRecord` |
| | 上書きの「はい」で書いた記録も自分の記録 | `ARecordWrittenAfterAYes_CountsAsMine` |
| | 最初の保存の失敗・例外の後は保留し、手動で確かめれば保存できる | `AfterAReplay_AFailedFirstSaveHoldsTheNextAutoSave`・PlayMode の `ReplayAgreesOnlyToTheRecordItWrote` |
| | 始めた後・結果の画面で替わったセーブを置き換えない | `ASaveThatChangedAfterAReplay_…`・`ASaveThatChangedOnTheResult_…`・PlayMode の同じテスト（実ファイル） |
| | 確認で見つけた別のセーブを、やめた後・断られた後の `SaveNow()` で置き換えない（呼び出し回数と中身）。通常の UI に保存の項目がないことも確かめる | `ASaveFoundByTheQuestion_StaysProtected`（各 6 通り）・PlayMode の `ReplayAgreesOnlyToTheRecordItWrote` |
| | やめてから確かめ直せば 1 回だけ置き換える。自分の記録に戻れば守らない。読み込んだ記録がそのままなら今の進行のもの | `AskingAgainAfterACancel_AgreesOnce`・`WhenMyRecordComesBack_ItIsMineAgain`・`ALoadedRecordThatDidNotChange_IsStillMineAfterACancel` |
| | 続きから読んだだけの記録は確かめる | `AResultThatWasOnlyLoaded_IsAskedAbout` |
| | 書けた後に例外が出た記録を、自分の記録とみなさない | `AWriteThatLandedButThrew_IsNotOursToReplace` |
| | 保存できなかった周回の「はい」で、新しい許可を与えない | `ReplayAfterALateFailure_…`・`RestartAfterAFailedFinishKeepsTheLoadedSaveUntilConfirmed`（093）・`ResultProtectsTheOtherSave`（094） |
| | 壊れた・読めなかった後に消えたセーブは、今までどおり守る | `ASaveThatBrokeOnTheResult_…`・`VanishingAfterBeingUnreadable_…` |
| | 使わなかった許可を次の周回へ持ち越さない | `AnUnusedPermission_DoesNotOutliveItsRun` |
| | 「もう一度」の読み直しの例外で、結果の画面が残る | `AReadExceptionOnReplay_KeepsTheResult`・`StoreExceptionTests`（結果から新規） |
| | どの操作の列でも参照モデルと同じ。結果と「もう一度」の確認の間にも外から変える | `SaveModelTests`（通常 16 シード、手で流す 2,000 シードも両作品で成功） |
| F27 070 | 保存・「はい」・保存してタイトルへの例外で、案内・印・家・画面が正しい | `SaveException_SaysItIsNotSaved`・`ExceptionAfterYes_…`・PlayMode の `SaveException_ShowsThatTheHouseIsNotSaved` |
| | 確かめる前の読み込みの例外、書けた後の例外 | `ReadExceptionBeforeAsking_…`・`ExceptionAfterLanding_IsNotCalledSaved` |
| | 確認を開いてやめただけでは、失敗にしない | `AskingAndCancelling_IsNotAFailure` |
| | 例外で抜けたフレームの残りの入力が、次のフレームに当たらない | `InputLeftBehindByASaveException_…` |
| | 案内と印が、実際の保存内容より良く見えない（30 シード） | `RandomSaves_NeverClaimMoreThanTheStoreHolds` |

### 期待値を変えた既存のテスト

| 作品 | テスト | 前 → 後 | 理由 |
|---|---|---|---|
| 093・094 | `ARestartOfASavedRun_ReplacesItsOwnSave` | 読み込みの回数が増えない → 2 回増える | 「もう一度」の時と最初の保存の直前に読み直すため。置き換わる結果は同じ |
| 093・094 | `ExceptionAtAnyCallLeavesAUsableScreen`（結果から新規） | 読み込みの例外が起きない → 1 回目で起きうる | 捨てると答えた後に読み直すため |
| 093・094 | `MashingContinueOnAFinishedSaveStaysOnTheResult`（App・PlayMode） | 間を空けた「もう一度」がすぐ始まる → 失うと確かめてから始まる | 続きから読んだだけの記録だから。連打で選ばれないことは同じ |
| 093 | `RestartAfterAFailedFinishKeepsTheOldSaveUntilTheNextSave` → `…KeepsTheLoadedSaveUntilConfirmed` | 次のクリアの自動保存が置き換える → 保留し、確かめれば保存できる | 保存できなかった周回を捨てても、残っているセーブへの同意にはならない |
| 094 | `ResultProtectsTheOtherSave` | 始めた直後に保留の印なし → あり | 同上 |
| 093・094 | `SaveModelTests` の参照モデル | 「もう一度」は常に確かめず、守らない → 上の規則 | 契約の変更に合わせた。製品の `SnapshotSave` は呼ばない |

始め方だけを変え、期待値を変えていないもの：093 `PlayAcceptsEverythingRightAfterStarting`、094 `SavedResultLeavesWithoutAsking`・`AfterSaveInputTests`（「もう一度」）・PlayMode `DoubleClickOnAMenuItemDoesNotEditTheCellBelow`。読み込んだだけの結果ではなく、この周回で保存した結果から「もう一度」を選ぶ。

### 変異（写しだけ。落ちた App テストの件数）

| 070（全 293 件） | 件数 |
|---|---:|
| F27 保存の前の印を外す | 46 |
| F27 「はい」の前の印を外す | 29 |
| F27 案内だけで失敗の印を付けない | 43 |
| F27 印だけで案内を出さない | 55 |
| F27 確かめるだけで失敗にする | 1 |
| F27 例外を握りつぶす | 91 |
| F27 例外の後の残りを持ち越す | 5 |
| F27 具体的な理由を出さない | 6 |
| F27 書く前にタイトルへ移る | 131 |
| F21 画面の遷移を読み込みより後へ戻す | 98 |

| 093（全 506 件） | 件数 |
|---|---:|
| F26 許可を最初の1回で消さない | 37 |
| F26 「もう一度」の後は守らない（修正前の抜け道） | 81 |
| F26 残っているセーブを常に許可する | 4 |
| F26 「もう一度」の前に読み直さない | 87 |
| F26 読み込んだだけの記録も自分が書いたとみなす | 68 |
| F26 書けた記録を覚えない | 29 |
| F26 書く前に書けたとみなす | 2 |
| F26 結果で変わったセーブを確かめずに始める | 78 |
| F26 保存できなかった周回の「はい」で許可を与える | 4 |
| F26 保存できなかった周回の「はい」で読み直さない | 8 |
| F26 書く直前に中身を比べない | 8 |
| F26 保留の案内を出さない | 4 |
| F26 自分の記録でも毎回確かめる | 26 |
| F26 上書きの「はい」で書いた記録を覚えない | 2 |
| F26 見つけた別のセーブを守らない | 6 |
| F26 見つけた別のセーブに許可を付ける | 4 |
| F26 自分の記録に戻っても守り続ける | 1 |
| F26 変わっていない読み込んだ記録まで守る | 1 |
| F26 別の物へもう一度替わったら守りを外す | 2 |

| 094（全 411 件） | 件数 |
|---|---:|
| F26 許可を最初の1回で消さない | 39 |
| F26 「もう一度」の後は守らない（修正前の抜け道） | 83 |
| F26 残っているセーブを常に許可する | 5 |
| F26 「もう一度」の前に読み直さない | 22 |
| F26 読み込んだだけの記録も自分が書いたとみなす | 6 |
| F26 書けた記録を覚えない | 32 |
| F26 書く前に書けたとみなす | 3 |
| F26 結果で変わったセーブを確かめずに始める | 15 |
| F26 保存できなかった周回の「はい」で許可を与える | 5 |
| F26 保存できなかった周回の「はい」で読み直さない | 3 |
| F26 書く直前に中身を比べない | 9 |
| F26 保留の案内を出さない | 5 |
| F26 自分の記録でも毎回確かめる | 30 |
| F26 上書きの「はい」で書いた記録を覚えない | 2 |
| F26 見つけた別のセーブを守らない | 6 |
| F26 見つけた別のセーブに許可を付ける | 4 |
| F26 自分の記録に戻っても守り続ける | 1 |
| F26 変わっていない読み込んだ記録まで守る | 1 |
| F26 別の物へもう一度替わったら守りを外す | 2 |

070 で「印を、画面が戻る前に付ける」も試したが、確認から戻る処理は案内を触らないので動作が変わらない（等価な変異）。検出の数には入れていない。

### 検証の結果

| 作品 | Core / App | EditMode | PlayMode | 撮影 2 回と前の画像 |
|---|---|---|---|---|
| 070 | 45 / 293 | 810 成功（2 件を飛ばす） | 41 | 17 枚が一致 |
| 093 | 26 / 506 | 997 成功（6 件を飛ばす） | 59 | 9 枚が、同じ画面で撮った修正前のコードと一致 |
| 094 | 24 / 411 | 825 成功（7 件を飛ばす） | 52 | 9 枚が、同じ画面で撮った修正前のコードと一致 |

修正前のコードで失敗した件数は、070 が 293 件中 55 件、093 が 493 件中 25 件、094 が 398 件中 25 件（後から足した `ARecordWrittenAfterAYes_…` は含まない）。
レビュー対応で足した各 11 件は、修正前のコードで 093・094 とも 6 件ずつ失敗した。

093・094 のレビュー対応後の撮影は、画面が縦置きで 1200×720 に切り詰められた。修正前のコードも同じ画面で撮って比べ、公開中の 1280×720 の証跡は替えていない。レビュー対応の前のビルドは 1280×720 で、公開中の画像と 9 枚ずつ一致した。
