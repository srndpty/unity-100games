# Phase B-4.5 指摘 F01〜F19 の最終確認と新しい指摘

2026-12-25、`d31873a6`（main）を対象にした。元の記述と再現の経緯は [findings.md](findings.md)、全体の判定は [completion-audit.md](completion-audit.md)。

**判定の記号**

- **A**：解消済み。今回、回帰テストを実行して確かめた。
- **B**：解消済み。今のコードと既存の証跡で確かめた（今回は実行していない部分がある）。
- **C**：意図的な仕様か、合意済みの制限。
- **D**：未解消。
- **E**：証拠が足りない。

A の「今回実行」は、作品の App テスト（.NET、変異なしで全件成功）と、Unity の EditMode・PlayMode を指す。件数は [completion-audit.md](completion-audit.md) の「検証」。

## まとめ

| 判定 | 件数 | 番号 |
|---|---:|---|
| A | 16 | F01〜F09・F11〜F14・F16・F18・F19 |
| C | 2 | F15・F17 |
| 一部 D | 1 | F10（18 作品は A、079・080 が D） |

F01〜F19 のうち、データを失うもの（F01〜F06・F09・F11・F14）は全て解消している。

## F01〜F19

「入口」は今のコードのメソッド。行番号は [final-inventory.csv](final-inventory.csv) にある。

### F01（P1）078：新しく始めた瞬間に既存のセーブを上書きする

| 項目 | 内容 |
|---|---|
| 再現条件 | 起動時の読み込みだけが失敗し、その後は書ける状態で新しく始める |
| 今の対策 | `IncrementalFlow.StartFromTitle` が読み直し、読める・壊れた・消えたセーブは `OpenConfirm`、読めなければ保留して始める。書くのは `SnapshotSave.Write` か、相手を固定した `WriteConfirmed` だけ |
| 回帰テスト | `OverwriteRegressionTests`（F01 の 4 件）、`SaveProtectionTests`、`SaveModelTests`、PlayMode |
| 未解消の条件 | なし |
| 判定 | **A** |

### F02（P1）091〜095：読み込み失敗を知らせず新規扱いにする

| 作品 | 今の対策 | 回帰テスト | 判定 |
|---|---|---|---|
| 091 | `VoxelFlow.ReadAgain`・`SaveNow`・`RequestSave`・`ReplaceForeign` | `OverwriteRegressionTests`・`ReplacedSaveTests` | **A** |
| 092 | `SandFlow.ReadAgain`・`WriteUnasked`・`RequestSave`・`ReplaceForeign` | `OverwriteRegressionTests`・`ReplacedSaveTests` | **A** |
| 093 | `EchoFlow.ReadAgain`・`TryWrite`・`RequestSave` | `OverwriteRegressionTests`・`StageAutoSaveTests` | **A** |
| 094 | `ContraptionFlow.ReadAgain`・`TryWrite`・`RequestSave` | `OverwriteRegressionTests`・`ProgressSaveTests` | **A** |
| 095 | `OrbitFlow.ToTitle`・`LoadWorld`・`SaveNow`・`RequestSave` | `SaveProtectionTests`（ScenarioA〜）・`SaveModelTests` | **A** |

どれも、起動時とタイトルで復号まで行って理由を出し、守っている間は自動でも手動でも書かない。095 には「読めている既存のセーブ」を確かめずに置き換える仕様が残る（F22）。

### F03（P1）045：クリア記録を知らせずに失う

- 今の対策：`KeeperFlow` の記録は `TallySave<Records>`。守っている間は書かず、読めた 1 回だけ合算する。未保存の分は結果とタイトルから再試行できる。
- 回帰テスト：`RecordProtectionTests`・`ClearRecordTests`・`ClearTallyTests`・`SaveModelTests`。
- 監査用の独立した照合でも、遊んだ回数と保存した値が一致した。
- 残る条件：書けないまま終了すると、その起動の未保存の分は失う（画面に出す。合意済み）。
- 判定：**A**

### F04（P1）046：既読の記録を失う

- 今の対策：`NovelFlow.SaveReadLog` が書く前に読み直して和集合にし、読めなければ書かない。壊れた・消えた記録は確認の後だけ作り直す。
- 回帰テスト：`ReadLogProtectionTests`・`SaveModelTests`。監査用の照合では、書いた後に前の記録が欠けることはなかった。
- 残る条件：終了の時点でも書けなければ、その起動で読んだ分は失う（合意済み）。
- 判定：**A**

### F05（P1）050・061・064：「はじめから」で即座に上書きする

| 作品 | 今の対策 | 回帰テスト | 判定 |
|---|---|---|---|
| 050 | 始める前に読み直し、後から見つかった・壊れた・消えたセーブは確かめる。読めなければ始めない | `OverwriteProtectionTests`・`LeftoverSwapTests`・`SaveModelTests` | **A** |
| 061 | 読めているセーブも確かめる。読めなければ保存を保留して始める | `OverwriteRegressionTests`・`SaveProtectionTests` | **A** |
| 064 | 061 と同じ | `OverwriteRegressionTests`・`SaveProtectionTests` | **A** |

元の指摘は「一時的に読めないだけのデータを捨てること」で、それは解消した。050 が**読めている**セーブを確かめずに置き換えるのは従来の仕様で、F22 に分けた。

### F06（P2）041・045・046・070：手動の保存での上書き

| 作品 | 入口 | 回帰テスト | 判定 |
|---|---|---|---|
| 041 | `QuestFlow.SaveAtChurch`・`ConfirmOverwrite` | `AdventureSaveTests`・`SaveModelTests` | **A** |
| 045 | `KeeperFlow.SaveHere`・`ConfirmOverwrite` | `AdventureSaveTests`・`SaveModelTests` | **A** |
| 046 | `NovelFlow.SaveQuick`・`ConfirmOverwrite` | `QuickSaveProtectionTests`・`SaveModelTests` | **A** |
| 070 | `BuildFlow.RequestSave`・`ConfirmOverwrite` | `SaveProtectionTests`・`SaveModelTests` | **A** |

### F07〜F09

| ID | 元の問題 | 今の対策 | 回帰テスト | 判定 |
|---|---|---|---|---|
| F07（P2） | 093：最終問の保存をやり直せない | 保存できていない間だけ、クリアと結果に「保存をやり直す」を出し、離れる前に確かめる | `OverwriteRegressionTests`（F07 の節）・`StageAutoSaveTests` | **A** |
| F08（P2） | 096：復旧しても保存できない | `TallyRecovery<T>` で読み直し・再試行・つくりなおし | `SaveRegressionTests`・`SaveProtectionTests`・`SaveModelTests` | **A** |
| F09（P2） | 097〜100：壊れたセーブをつくりなおせない | 097 は `CoopFlow.Remake`（`RemakeUnlessRestored`）、098・099・100 は `TallyRecovery.RemakeConfirmed` | 097 `RemakeTests`・`RestoredRemakeTests`、098〜100 `SaveProtectionTests`・`SaveRegressionTests` | **A**（4 作品とも） |

### F10（P2）上限の前に全部読む

| 作品 | 上限 | 判定 |
|---|---|---|
| 041・045（2 つ）・046（2 つ）・050・061・064・070・078・091〜100 | `FileSaveStore(path, maxBytes)`。1 バイト超えたら読み切らずに拒否し、ファイルは守る（各 `SaveFileTests`・`SaveSizeTests`、パッケージの `FileSaveStoreLimitTests`） | **A** |
| 079 | `CircuitGame.CreateStore` に上限がない | **D** |
| 080 | `AutomationGame.CreateStore` に上限がない | **D** |

- **今回の測定：** 専用の一時フォルダに 64 MB のファイルを置くと、2 作品とも拒否までに 256 MB を割り当てた。
- [migration-plan.md](migration-plan.md) の B-4.4 の表で「サイズ上限だけを使う」と決めたまま、実施されていない（**実施漏れ**）。
- 上限は設定に合わせて決める必要がある。書けるセーブの上界の見積もりは、079 が既定で約 121 KB・設定の上限で約 481 KB、080 が既定で約 197 KB・設定の上限で約 1.57 MB（1 文字が 6 文字に書き出される場合まで数えた）。

### F11〜F14

| ID | 元の問題 | 今の対策 | 回帰テスト | 判定 |
|---|---|---|---|---|
| F11（P2） | 041・045・046・050 の独自の保存領域（無いと読めないの混同・固定の `.tmp`・消せなかった完了済みのセーブ） | 4 作品とも共通の `FileSaveStore`。独自の実装は 100 作品に 1 つも残っていない（今回の走査）。050 の消去は `SaveOwnership` で行う | 各 `SaveFileTests`、050 `LeftoverSwapTests` | **A** |
| F12（P3） | 096〜100：再試行の後の連打が次の項目に当たる | 096・098〜100 は項目が替わるたびに版を進め、30 Tick 受け付けない。097 は結果の行を同じ場所に残し、版で捨てる | 096・098〜100 `SaveRegressionTests`・`SaveMenuTests`、097 `SaveRetryTests` | **A** |
| F13（P3） | 097・100：読み直しの失敗で `SaveFailed` が出ない | 失敗の出来事を `TallyRecovery.Result` から 1 か所で決める | 100 `SaveRegressionTests`、097 `SaveReloadTests` | **A** |
| F14（P2） | 096〜100：未保存のままタイトルへ戻ると、知らせも再試行もない | タイトルに未保存の表示と再試行を出す | 096・098〜100 `SaveRegressionTests`、097 `SaveRetryTests` | **A** |

### F15（P3）091：編集 20,000 件を超える世界を保存できない — **C**

- 今の対策：理由を出し続け、確かめればタイトルへ戻れる。上限（`SaveCodec.MaxEdits`）はそのまま。
- 元の調査で「遊びの範囲で届くか未確認」だった点：編集は 10 Tick に 1 回までなので、別々のブロックを休みなく編集し続けて約 56 分かかる。長い世界では届きうるが、すぐには届かない。
- データは失わない。上限を上げるなら、読み書きの時間と 1 MB の本文の上限を合わせて決める。

### F16（P3）撮影・テストが実際の保存先で始まる — **A**

- 今の対策：ファイルを使う 20 作品の全てが、`Awake` の最初の読み込みより前に `SaveIsolation.Choose` を通る。撮影台本は全て始めに `VerifyCapture` を呼び、公開中の撮影記録の 20 件全てに `firstSaveStore=isolated` がある。
- 回帰テスト：パッケージの `SaveIsolationTests`、各作品の PlayMode。環境ごとの確認は [cross-game-audit.md](cross-game-audit.md)。

### F17（P3）031・089：PlayMode テストが実際の PlayerPrefs を書き換える — **C**

- 今も同じ。031 は `finally`、089 は `TearDown` で戻す。途中で Unity が落ちると戻らない。
- 影響はエディタの音ずれ補正の値だけ。ファイルの保存に移す理由にはならない（[cross-game-audit.md](cross-game-audit.md)）。

### F18（P3）091〜095：復号せずに「続きから」を出す — **A**

- `SnapshotSave` の `Existing` が復号まで済ませた結果なので、読めないセーブでは「続きから」を出さない。各 `SaveProtectionTests` で確かめている。

### F19（P3）061：消し残しの片付けの例外で、保存できていない印が立たない — **A**

- `FarmFlow.WriteSave` は、片付けより先に `SaveProblem` を立てる。
- 回帰テスト：`StoreExceptionTests` の 3 場面。050 も同じ順（`SummerFlow.AutoSave`）、064 も同じ（`ShopFlow.WriteMorning`）。
- **弱い同種の形が 078・046 に残っている**（F23）。

## 新しい指摘

「再現」は、製品の写しか実際のコードに当てた監査用のテストで起きたこと。コードと記録は `tmp/phase-b4-completion-audit/`（Git には入れない）。

| ID | 重要度 | 作品 | 内容 | 前からの問題か | B-4 の完了前に直すか |
|---|---|---|---|---|---|
| F20 | **P2** | 079・080 | 読めなかったセーブの初期化が、読めるようになった正常なセーブを失う | 前から | **直す** |
| F21 | P3 | 070 | タイトルへ戻る途中の読み込みの例外で、家のない編集画面に入れる | 前から | できれば直す |
| F22 | 仕様の判断 | 050（・095） | 読めている既存のセーブを、1 回の決定で確かめずに失う | 前から（文書化済み） | **決める** |
| F23 | P3 | 078・046 | 保存の例外の後に、保存できていないことが分からない | 078 は前から | 持ち越せる |
| F24 | P3 | 041・045・046 | 同じフレームの連打が、替わった後の画面に当たる | 前から | 持ち越せる |

### F20（P2）079・080：初期化が正常なセーブを失う

- **該当箇所：** `CircuitFlow` の `IntentKind.AcknowledgeResetSave` と `TryPersist`、`AutomationFlow.HandleRecoverResetSave`
- **操作の列（079）：** ほかのプログラムがセーブを開いている間に起動 → 「読み込めませんでした」 → ほかのプログラムが閉じる → 「初期状態で開始（上書き許可）」 → 問を開いて編集し、一覧へ戻る
- **操作の列（080）：** 同じ起動 → ほかのプログラムが閉じる → 「初期化して続行」（この 1 回で消える）
- **期待：** 押した時点で読み直し、読めたら元のセーブを使う。I/O の失敗のままなら、初期化させない（共通の契約と同じ）。
- **実際：** 079 は次の保存で上書きし、080 は押した時点でファイルを消す。I/O の失敗と破損を区別しないので、まだ読めない間でも通る。080 には確認の画面もない。
- **再現：** した。メモリの保存先で各 2 件、専用の一時フォルダの実ファイル（`FileShare.None` で開いて再現）で各 1 件。
- **P1 にしない理由：** プレイヤーが「初期化」を自分で選んだときだけ起きる。ただし、画面は「読めない」としか伝えず、もう読めることを知る手段がない。
- **見落とした理由：** B-4.1 で「079・080 は既に正しく守っている」と分類し、復旧の操作の中を調べていなかった（**横展開漏れ**）。
- **修正案：** 2 つの操作の始めに 1 回読み直し、読めたらそのまま復旧する。I/O の失敗なら断って理由を出す。壊れているときだけ、確かめた後に作り直す。`SaveSlot` の `Load`・`WriteConfirmed` がこの契約をそのまま持つので、新しい共通の型は要らない。080 は消さずに、次の保存を確認付きの上書きにする。

### F21（P3）070：家のない編集画面

- **該当箇所：** `BuildFlow.ToTitle`
- **操作の列：** 編集 → 一時停止 →「タイトルへ」で、保存領域の読み込みが想定外の例外を投げる →「つづける」
- **期待：** 例外の後も、画面と状態の組が正しい（タイトルにいるか、家が残る）。
- **実際：** 家を捨てた後、画面を替える前に読み直すので、家のない一時停止に残る。「つづける」で `NullReferenceException`・`InvalidOperationException` になる。
- **再現：** した（例外の注入。`FileSaveStore` は I/O の失敗を結果で返すので、ふだんは起きない）。ファイルは失わないが、保存していない家は失う。
- **修正案：** 061 で直した順にそろえる：`SetScreen(Title)` を先に呼び、その後で読み直す。095 の `ToTitle` も同じ順だが、進行を捨てないので壊れない。

### F22（仕様の判断）050：1 回の決定で既存のセーブを失う

- **該当箇所：** `SummerFlow` のタイトルと `AutoSave`
- **操作の列：** 29 日目のセーブがある → 起動 → 決定を 1 回
- **実際：** 最初のカーソルは「はじめから」で、確かめずに 1 日目が始まり、最初の朝の自動保存で 29 日目のセーブが置き換わる。
- **再現：** した。
- **これまでの扱い：** B-4 の前からの仕様で、作品の README（「セーブが無い・読めているときは確かめずに始める」）、[migration-plan.md](migration-plan.md)、テスト `NoSave_OrReadableSave_StartsWithoutAsking` に書いてある。ゲームの画面では知らせない。
- **同じ種類の作品：**

| 作品 | 読めている既存のセーブがあるまま新しく始めると |
|---|---|
| 061・064・078・091〜094 | 確かめる |
| **050** | 確かめない。始めた直後の自動保存で失う（README に明記） |
| 095 | 確かめない。最初の達成の自動保存か、手動の保存で失う（README に明記） |
| 041・045・046・070 | 始めただけでは失わない。自分で保存を選んだときに置き換わる |

- **提案：** 050 は 061・064 と同じ確認を足す。確認の画面は既にあるので、読めているセーブでも開くようにするだけで済む。足さないなら、少なくとも最初のカーソルを「つづきから」にする。095 は今のままでよい。

### F23（P3）078・046：保存の例外の後に、保存できていないと分からない

- **該当箇所：** `IncrementalFlow.TrySaveCurrent`、`NovelFlow.SaveQuick`・`ConfirmOverwrite`
- **操作の列：** 078 は、一度保存に失敗して案内が出ている → 次の保存で保存領域が想定外の例外を投げる
- **期待：** 保存できていない案内が残る。
- **実際：** 078 は始めに `_saveFailure` を消すので、例外で抜けると案内がなくなる。046 は F5 に何も反応がない（前の失敗の案内があれば残る）。
- **再現：** した（例外の注入）。I/O の失敗では起きない。
- **修正案：** F19 と同じく、書く前に「終えられませんでした」を立て、書けたら消す。

### F24（P3）041・045・046：同じフレームの連打

- 050 で直した P3-1 と同じ形が残っている（**横展開漏れ**）。1 回目の決定で替わった画面に、同じフレームの 2 回目が当たる。
- **再現した例：** 045 はタイトルの「はじめから」の 2 回押しで、最初の 1 匹を選ぶ画面を見る前に決まる。046 は操作説明を閉じる 2 回押しで物語が始まる。041 は教会へ入る操作に続く「戻る」が、開いた教会の画面を閉じる。
- **データは失わない。** 上書き・つくりなおしの確認に「はい」と答える形は、どの作品でも作れなかった（確認の前後の入力は版で捨てている）。
- 061・064・070・091〜095 と 050 では見つからなかった。
- **修正案：** 050 と同じく、画面を替える 1 か所（`SetScreen`）でメニューの版を進める。

## 新しい指摘にしなかったもの

- **079・080：起動時に無かったセーブが後から現れると、確かめずに書く。** 再現するが、同じファイルを書くのは 1 つのゲームだけという前提（単一ライター）の外。
- **080：作業台からタイトルへ戻ると下書きを書かない。** 画面にこの操作を送るボタンがないので、実際には起きない。
- **093・094：確認で「はい」と答えた後の書き込みが失敗すると、次の保存は同じ相手を確かめずに置き換える。** 答えた相手と同じときだけなので、仕様として残す。
- **061：例外の後に印がないという検出。** 試合の終わりに消す処理の例外で、保存の印とは関係がなかった（試験の数え方の誤り）。
