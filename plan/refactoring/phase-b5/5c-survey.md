# B-5.5c 実装前の入力契約

4 作とも Input System のコールバックで発生時刻（context.time と受信時の realtimeSinceStartupAsDouble の小さい方）を取り、Unity の List に積む。Update で受信順に Flow.Apply、最後に Advance。Apply は入力時刻までの Tick を先に実行し、その後の Screen で解釈する。上限は共通で 1 更新 5 Tick。描画は Update 末または HUD 再接続時で、列に受信時の表示情報はない。時刻は必須。032・037・038 は非有限値も生成時に拒否する。

|作品|入口・受信と描画|時計で変わる画面|操作で変わる画面・失効境界|維持・解放・失焦|直接入力・テスト・撮影|
|---|---|---|---|---|---|
|039|EmberGame.Track は物理キー別ビット、Bind は単発。カード・主副ボタンは clicked 時刻で共通列へ。RenderHud は表示だけ|Match.Step → Sync で Intro → Fighting → RoundEnd → 次の Intro または Result。毎 Tick Sync する|Title 決定→Select、左右・カードは同じ選択、戻る→Title、決定→Intro。対戦中 Esc→Paused、Back→Title。停止時決定・Esc→復帰、Back→Title。Result 決定→再戦、Esc・Back→Title|Intro・Fighting・RoundEnd は同じ ApplyLive。方向・攻撃を維持、Fight の Tick だけ Pad を読む。Tick 間で完結する短押しの印はない。履歴と先行入力は Core、停止・失焦では解除。対戦の開始・離脱・停止・復帰・決着では失効|直接 Apply で同時刻に選択・開始。操縦役は Fight だけ。撮影の手動 Tick と実時間の入力を混ぜない|
|032|InkVigilGame の物理文字・Backspace・単発の列。RenderHud で表示|敵の到達で HP が尽きるか、操縦役の最後の文字で CheckEnd → Result。独立の制限時間なし|Title 上下で難度、決定→Playing。最終文字から直接 Result もある。Esc→Paused、決定・Esc→復帰、停止中の t→Title。結果の決定→再挑戦、Esc→Title|同じ Playing の全打鍵と削除を順に通す。t も通常文字。保持や解放の列なし。失焦時は停止し列を消去。難度移動や敵の切替で失効させない|撮影は直接 Apply。Typist のキーは Step 内。StepTick は PlayedTicks に加算。最高点は決着時に更新|
|037|ThistleInput の Pending を ApplyTo、ThistleGame が HUD.Show。単独の入力検査は Pending の発生時刻・キー番号も読む|自車完走で直ちに Result、未完走でもレース上限で結果。CPU 全員の完走を待たない|Title 決定→Playing、Esc→Paused、決定・Esc→復帰、R→やり直し、Backspace→Title、結果の決定→再戦・Esc→Title|開始待ちも Playing。アクセル・ブレーキ・左右・ドリフトをキー別に保持。停止・失焦では溜めをブーストにせず解除。画面変更時は旧押下を失効、解放は通す|操縦役と手動 StepTick、撮影も同じ Race。乱数なし。実入力の 2.5 Tick の短押しをまとめて適用する検査あり|
|038|HalcyonInput の列を ApplyTo、HalcyonGame が HUD.Show|撃墜完了・墜落・撃墜・区域外・時間切れ等で Result|開始・停止・再開・再挑戦・タイトルの操作は037と同じ。再挑戦時は新しい seed|Pitch・Roll・Yaw・Throttle は物理キー別保持。Fire・Cycle は未保持からの押下で一度だけ次 Tick に渡す。短押しも残る。停止・失焦で保持と予約を解除、画面をまたぐ押下だけ失効|操縦役は Mission ごとに Reset。撮影・テストは直接 Apply と StepTick。結果を描かず次の試合まで進めるテストもある|

037・038 は非フォーカス中でもデバイス通知が列に入り得て、失焦時と更新末には消すが、復帰時の消去はない。どの作品も復帰前の遅配と復帰後の正規入力を対にする。012・020 の押下からの照合、024〜026・029 の時刻下限、040・042・043 の描画済み版、056 の時刻省略との差を検証する。
