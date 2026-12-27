# B-5.5e-1 実装前の契約比較

起点 81ffea35。各作品の Assets/Game の App と Unity、README、Assets/Tests を照合した。下表は現行実装。全作の ScreenVersion は int の 0 から始まる。表の「維持」は表示や内部状態が変わっても新しい入力画面にならない例。タイトルに戻って入り直す場合は別の版になる。

|作品と Flow|初期下限|版を進める境界 / 維持|境界時刻・個別の扱い|受付経路|
|---|---|---|---|---|
|024 Tennis|−∞|開始・停止・再開・結果・タイトル / 試合内の得点|決着 Tick。手動 StepTick は playedBase だけを増やす|現行版、保持あり|
|025 Vault|−∞|開始・停止・再開・敗北・勝利・タイトル / プレイ中の進行|024 同様。GameOver と Victory の両方|現行版、保持あり|
|026 Siege|0|開始・停止・再開・結果・タイトル / 照準変更|決着 Tick または StepTick(now) の引数。SetAim は別|現行版、保持あり|
|029 Runner|−∞|開始・停止・再開・結果・タイトル / レーン変更|衝突時の LastTickTime。結果の兼用 Space だけ開始＋15/60 秒まで待つ。専用 Enter は即時|現行版、単発|
|032 Vigil|−∞|開始・停止・再開・結果・タイトル / 文字入力|独立した制限時間なし。敵の到達による HP 枯渇・操縦役による決着は Tick、手入力の最終文字は入力時刻。続く旧版 Enter を除く|描画版、単発|
|037 Race|−∞|開始・停止・再開・結果・タイトル / 走行中の局面|決着 Tick。ThistleInput.DrawnVersion は単独利用でも要設定|描画版、解放別|
|038 Sortie|−∞|開始・停止・再開・結果・タイトル / 飛行中の操作|決着 Tick。HalcyonInput.DrawnVersion も同様|描画版、解放別|
|039 Duel|−∞|選択・対戦開始・停止・再開・結果・タイトル / Intro・Fighting・RoundEnd|決着 Tick。対戦内の保持を切らない|描画版、解放別|
|040 Brawl|−∞|説明・開始・停止・再開・結果・タイトル / 攻撃の先行入力・コンボ|決着 Tick は設定の TickRate|描画版、解放別|
|042 Delve|−∞|040 の画面群と Inventory 開閉 / 一覧の選択・品の入替|決着 Tick。版だけでは同じ欄の品を識別できない|描画版、解放別|
|043 Crawl|−∞|説明・開始・所持品・停止・再開・結果・タイトル / 同画面のターン|決着 Tick なし。直接コマンドは発生時刻、反復した時だけ Advance(now) の now|描画版、解放別|
|056 Bomb|−∞|SetScreen で説明・開始・停止・再開・結果・タイトル / 観戦・早送り|結果は最後の Tick 末。決着待ち 150 Tick は結果前の進行。表示 Version は別|描画版、キュー、解放別|

## 表の各経路に共通の順序と例外

- Unity は入力イベントの時刻を現在までに抑え、UI 操作には受信時の時計を使う。現行版組は Unity 受信時の Flow.ScreenVersion を保存。描画版組は HUD 反映時の版（未描画 −1）を入力と組にする。App の直接 Apply は適用開始時の現在版（029 は呼び出し元指定）、056 の Enqueue は登録時の版。適用の途中で取り直さない。ポインター押下の確認は Unity に残す。
- 現行版組は非フォーカス・復帰より古い入力を解放ごと先に除き、AdvanceTo の後に版と画面開始を照合。024〜026 は旧画面の押下を有効保持にせず物理状態と解放を処理する。停止時の無効化と失焦時のリセットを分ける。SwitchTo は版を進め、時刻を直接代入。失焦時はプレイを停止し復帰時は別の下限に now を代入。重複通知を App で無視。029 は Unity 側の列消去・クリック抑制が重複でも走り得る。復帰で兼用キーの待ち直しをしない。
- 描画版組のうち 056 以外は ApplyReceived で AdvanceTo の後に押下を照合（043 にはこの時計進行がない）。解放別の作品は旧版や下限前でも解放を通す。SwitchTo で版を進めて下限を従来値と遷移時刻の大きい方にする。重複フォーカスは無視。失焦で保持解除・プレイ停止、失焦と復帰で有限時刻だけ下限を引き上げる。省略されたフォーカス時刻は下限を更新しない。
- 実時間の決着は原則として起点＋実行した Tick 番号÷周波数。長いフレームで飛ばした番号も含め、フレーム末には丸めない。入力による切替は入力の時刻。032・037〜040・042 の手動進行は新しい絶対時刻を供給せず既存の遷移時刻を使う。操縦役・撮影の直接操作は実際に直前の操作を反映してから次の版を取れる。既存の開始手順や同一画面の入力順を変えない。
- 056 は Advance で有限の時刻を now までに制限。省略なら初期化済みの時計と下限の大きい方。AdvanceTo 後に照合。FlushIntents（StepTicks でも使用）は版のみ。失焦で列・保持を消して停止、重複を無視し有限の復帰だけ下限を上げる。SetScreen は有限の tickEnd、次に有限の時計を直接代入し、両方なければ維持。手動進行を交ぜると復帰後に下限が戻り得る。

## 実装前に決めた共通契約

|操作・値|不変条件・移行時の注意|
|---|---|
|初期値|版 0。全有限時刻を許す。0 と負数も含む。026 は Restore(0) 相当の初期条件が必要|
|Change(t)|同種への往復、同時刻、古い時刻でも毎回 1 増加。下限は後退させない。直接代入の作品では逆行時の互換性を別途判断|
|Restore(t)|版を変えず下限を引き上げる。重複・逆順でも後退しない。フォーカス状態や重複の判断は作品側|
|Accept(v,t)|現在版かつ有限で下限以上のときだけ真。境界の隣接値は直前だけ拒否。未来の版、旧版、未描画 −1 は時刻に関係なく偽。解放には呼ばない選択が可能|
|Untimed(clock)|有限の時計と下限の大きい方。復帰前へ戻さず時計も進めない。両照会は読み取り専用|
|有限の両端|double.MinValue から MaxValue まで加減算・許容誤差なしで比較|
|NaN・±∞|明示入力は拒否。更新・時計引数は ArgumentOutOfRangeException。状態不変。現行の 024〜026・029・032・037・038・042・043 は Intent 作成時、039・040 は押下適用時に排除。056 は 3 値とも省略扱いなので呼び出し前に区別する。現行版組のフォーカス時刻も有限を保証して渡す|
|版上限|int.MaxValue で Change すると更新前に OverflowException。折り返して −1 や過去の版に衝突させない|
|所有とコスト|Flow ごとに独立した 1 インスタンス。定常の正常操作で追加割り当てなし|

README の操作仕様と、App の決着・長いフレーム・遅配・保持・復帰試験を互換性の基準にする。逆行時刻、非有限フォーカス通知、版上限、実時計と手動進行の混在は通常操作の試験だけでは保証できない。時刻なしの 013・014・020・021 は対象外。

## 移行時に残す App の検査例

|作品|既存試験と観測対象|
|---|---|
|024・025|SubmitAdvancingThroughLastTickCannotReplay で決着を進めた入力を再戦に使わない。024 の OldScreenReleaseAndOldFocusReleaseAreDifferent で解放を区別|
|026|FocusRejectsDelayedPressAndRelease で復帰前の押下・解放を除外|
|029|Mashing_DoesNotExtendTheWait_AndIsNotSavedForLater で連打と待機の関係を確認|
|032・037・038・039|LateSubmitAndExactResultTime と LongFrameEndsOnFirstOfFiveRemainingTicks で遅配・等号と長いフレームの実決着を照合。039 の RoundPhasesShareHeldKeysAndPendingCommands で保持と予約を確認|
|040・042|InputCompletingLastTickStaysOnResult と ResultRejectsLateDecisionButAcceptsBoundary で旧版と遅配を分ける|
|043|HoldingADirectionRepeatsAfterTheDelayAndStopsOnRelease と WaitRepeatEndsWhenOpeningInventory で反復の停止を確認|
|056|ClockTests の復帰直後の時刻なし決定と明示時刻の対照、手動進行の試験を分ける|
