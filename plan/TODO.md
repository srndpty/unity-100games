# 全体 TODO

作品をまたぐ課題や、完了済みの作品に後から見つかった未対応の問題を記録する。対応したら項目を消す。

## 未対応

### 094：`dev test 094 -Unity` が、失敗 0 件でも終了コード 1 になる

- **対象：** `games/094-physics-construction/Assets/Tests/App/AfterSaveInputTests.cs` の `UnsavedClearsAllocatesNothingWhenThereIsNothingToShow`
- **状況：** Mono は割り当てを数えられないので `Assert.Ignore` で飛ばす。そのため全体の結果が `Skipped` になり、`build/DevChecks.ps1` が成功と認めない（PR #126 から。B-4.3d-2 の検証で見つけた）。
- **対応：** B-4.3d とは別に直す。.NET だけで流すテストにするか、飛ばしたテストを成功と認めるかを決める。

### 048：発光する素材の `_EMISSION` が保存されていない

- **対象：** `games/048-escape-room/Assets/Game/Unity/Art/*.mat`（`EscapeArtGenerator` が作る Lit の素材）
- **状況：** 073 で同じ作り方（`material.EnableKeyword("_EMISSION")` の後に `AssetDatabase.CreateAsset`）をバッチ実行で使ったところ、全ての素材の `m_ValidKeywords` が空で、`_EmissionColor` が効かずに暗く写った。048 の素材も `_EMISSION` を持たない（宝石・光る物の発光が効いていない可能性）。URP が取り込みのときに Lit の素材のキーワードを作り直すためと見られる。073 は素材の YAML に `_EMISSION` を足し、生成は保存した後に有効にし直す（`YoiyamiSceneBuilder.SaveMaterial`、Editor のテストで確かめた）。
- **対応：** 048 の素材に `_EMISSION` を足して撮影し直し、発光を前提にした見た目（宝石・灯り）が意図どおりかを確かめる。生成の側も保存した後に有効にし直し、保存した素材のキーワードを確かめるテストを置く。

### 060：CPU どうしで赤の陣営が多く勝つ偏り

- **対象：** `games/060-moba` の `CpuHero`（乱数の系列は陣営ごとに派生）と `Match`（英雄の座席）
- **状況：** コードレビュー対応の比較実験（`ReviewProbes.SeatOrder`、既定の CPU どうし・英雄 4 組 × シード 1〜10）で、命令を出す順が青 → 赤でも赤 → 青でも、赤が多く勝った（青 10・赤 19／青 13・赤 17）。英雄の組は対称に回しているので、英雄の差ではない。英雄が泉で待つだけの通しは点対称のまま（`LaneTests`）。
- **対応：** CPU どうしの通しで 2 陣営が回した形のままかを Tick ごとに照合し（059 の方法）、最初に食い違った Tick と原因（乱数の系列・同点の決め方・CPU の判断の非対称）を突き止める。

### 021・022：共通パッケージ tile-motion に置き換える

- **対象：** `games/021-platformer-2d`・`games/022-precision-platformer` の `Box`・`Units`・`BodyMotion`・`GroundProbe`（022 は `Countdown`・`StateHash` も）
- **状況：** 023 の着手時に `packages/com.games100.tile-motion` へ抽出した。完了済みの 021・022 は元の複製のまま残している。
- **対応：** 各作品の `TileMap` に `ISolidGrid` を実装させ、重複するファイルを消してパッケージを参照する。完走ハッシュなどの固定値が変わらないことを .NET と Mono の両方で確かめる。

### 026・027：円の掃引（Geometry）を共通パッケージへ抽出する候補

- **対象：** `games/026-twin-stick` と `games/027-bullet-hell` の `Assets/Game/Core/Geometry.cs`（`Vec2i`・`IntMath`・`Rect`・`Touch`・`Sweep`）と、027 の `VeilRun.Touches`（大きな座標を `BigInteger` で厳密に判定する）
- **状況：** 027 は 026 から写して使っている（2 作品目）。026 の `Sweep.First` は座標が大きいと 2 次式が long を超えうる（026 の座標の範囲では超えない）。
- **対応：** 3 作品目で円どうしの掃引を使うときに、`VeilRun.Touches` の厳密な判定を含めて `packages/` へ抽出し、026・027 をパッケージの参照に置き換える。完走ハッシュなどの固定値が変わらないことを .NET と Mono の両方で確かめる。

### 041・045・050：保存領域を共通パッケージ save-text に置き換える

- **対象：** `games/041-jrpg`・`games/045-monster-collector`・`games/050-dating-sim` の `ISaveStore`・`MemorySaveStore`・`FileSaveStore`
- **状況：** 061 の着手時に `packages/com.games100.save-text` へ抽出した。完了済みの作品は元の複製のまま残している。046 は置き換えた（B-4.4c-1、手順は [migration-plan.md](refactoring/phase-b4/migration-plan.md)）。045・050 は、読めないファイルを「無い」と誤る問題と、読めない既存データの上書きだけを作品の中で先に直した（2026-12-22）。041 の `FileSaveStore` は未対応。3 作品とも、一時ファイル名の固定などは残っている（[findings.md](refactoring/phase-b4/findings.md) の F11）。
- **対応：** 保存領域だけをパッケージ版に替え、置き場所の決定（`CreateDefault`）だけを Unity 層に残す（フェーズ B-4.4）。**セーブの形式（`SaveText`・チェックサム・版・指紋・ファイル名）は変えない**ので、既存のセーブは読める。`SaveLines` への置き換えはしない。置き換えの前後で、書いたファイルがバイト単位で一致し、互いに読めることを確かめる。パッケージ版は存在の確認をせずに読み・消すので、消せないときの案内が増えることも確かめる。

### 046・047・050：行指向 DSL の構文解析の土台を共通化する候補

- **対象：** `games/046-visual-novel` の `ScriptParser`・`ScriptCompiler`、`games/047-point-click` の `RuleCompiler`、`games/050-dating-sim` の `SummerCompiler`（行の読み・コメント・`@end` の塊・行番号付きの誤り・ID の検査・字句）
- **状況：** 3 作品とも行指向で、誤りを行番号と理由で返す形は同じだが、文法・塊の種類・条件式は作品ごとに違う。
- **対応：** 行の分割・コメント・塊の切り出し・`SummerError` 相当の誤りの型・ID の正規表現だけを `packages/` に抜き出せるかを、文法の違いを含めて検討する。抜き出しても各作品のコンパイラのテスト（誤りの文と行番号）が変わらないことを確かめる。

### 024・053：高さ付きの球と軌道予測を共通化する候補

- **対象：** `games/024-tennis/Assets/Game/Core/Ball.cs`・`BallPredictor.cs` と `games/053-soccer/Assets/Game/Core/Ball.cs`・`BallPredictor.cs`（位置・高さ・速度の整数の球、重力と弾み、予測は本番の Step の複製）
- **状況：** 053 は 024 の方式で作り直した（2 作品目。053 は転がりの摩擦・ポストの掃引・到着時刻の閉じた式・パスの速さの表を足した）。
- **対応：** 3 作品目で高さのある球を使うときに、球の Step（弾み・転がり）と予測・到着時刻を `packages/` へ抽出し、コート固有の当たり（ネット・ポスト）は作品に残す形を検討する。各作品の軌跡の一致のテストと固定ハッシュが変わらないことを .NET と Mono で確かめる。

### 030・073：視線・視界・聴覚の判定を共通化する候補

- **対象：** `games/030-stealth/Assets/Game/Core/Perception.cs` の `LineOfSight`（Liang–Barsky の整数の視線）・`Vision`（扇と `Fan`）・`Hearing`（壁を回り込む経路の距離）・`Percept`、`Navigation.cs` の `PathField`
- **状況：** 073 は 030 から複製して使う（2 作品目。073 は閉じた扉を遮蔽に加え、扉で音を弱める）。
- **対応：** 3 作品目で視線や聴覚を使うときに、遮蔽の問い合わせを口（030 の地図・073 の扉つきの地図）にして `packages/` へ抽出し、030・073 を参照に置き換える。視線の参照実装との乱数の照合と、各作品の固定ハッシュが変わらないことを .NET と Mono で確かめる。

### 081・082・086：3D の整数幾何（Vec3i・Box3i・視点角）を共通化する候補

- **対象：** `games/081-tactical-fps`・`games/082-snowboarding`・`games/086-perspective-puzzle` の `Assets/Game/Core/Geometry3i.cs`（`Vec3i`・`Box3i`・Yaw/Pitch からの視線）
- **状況：** 3 作品で複製している。座標の向きが違う（081 は Z が上、082・086 は Y が上）ほか、Box3i の作り方・重なりの判定（閉区間か、接するのを除くか）も作品ごとに違う。
- **対応：** 向きと重なりの規約を 1 つに決めて `packages/` に抽出し、3 作品をパッケージの参照に置き換える。各作品の固定ハッシュが変わらないことを .NET と Mono の両方で確かめる。

### 010 SAFE DIG：フォーカス復帰のクリックでゲームが終了する

- **対象：** `games/010-minesweeper/Assets/Game/Unity/SafeDigGame.cs` の終了ボタン
- **症状：** タイトル画面でフォーカスを失った後、終了ボタンの上をクリックしてウィンドウへ戻ると、そのクリックでゲームが終了する。
- **原因：** 終了ボタンだけが `QuitHandler()` を直接呼び、フォーカス復帰直後の入力を捨てる判定（`_focusRestoredFrame`）を通らない。
- **対応：** 終了要求も `Update()` の復帰直後の判定を通す。012 の `HarborShiftGame` では、他の操作と同じ入力の列で処理している。復帰直後のクリックは無視され、次のクリックで終了することを PlayMode テストで確かめる。

### 011 TWIN FORGE：同じ問題がないか確認する

- **対象：** `games/011-2048/Assets/Game/Unity/TwinForgeGame.cs` の HUD ボタン
- **確認すること：** 終了ボタンは `QuitHandler()` を直接呼び、フォーカス復帰直後の入力を捨てる処理もない。実際に再現するかを確かめ、再現すれば 010 と同様に直す。

### 014 SPORE BLOOM：CPU の操作中の落下で置き場所がずれることがある

- **対象：** `games/014-puyo-puyo/Assets/Game/App/CpuController.cs`
- **症状：** CPU は出現時の位置で操作の列を決め、一定の間隔で1つずつ実行する。実行の途中でペアが落ちると、高い列に阻まれて移動が失敗したり、回転の押し出しが変わったりして、計画と違う列に置くことがある。
- **対応：** 実行中の位置から操作の列を計算し直すか、操作を終えるまで落下の影響を受けない計画にする。一定の間隔で実行した着地点が、選んだ置き方と一致することをテストで確かめる。

### 055 石庭：CPU の終盤と死石の推定を数字で確かめる

- **対象：** `games/055-go/Assets/Game/Core/Mcts.cs`・`Ownership.cs`、`Assets/Tests/Core/StrengthTests.cs`
- **状況：** CPU は根から先にパスしない（相手のパスの後か、ほかに手がないときだけ）。完全に地が決まった終盤でもダメ詰めや侵入を続け、初心者には終わりどきが分かりにくい可能性がある。死石の推定はプレイアウトの統計で、狭い地に侵入された生きた壁を死と推定する場面がある（README の設計上の選択）。強さのテストは 150・300・30 回の 6 局で、製品の 500・2,000・8,000 回を比べていない。
- **対応：** 終盤の固定局面で、不要な侵入・自陣を壊す手・手数の上限に届く率を数えてから、終盤に限って先にパスできる条件を検討する。死石の推定は複数局面・複数シードで誤判定率（特に生きた連を死とする率）を数え、所有率が 50 % 付近の連を「未確定」と出すかを決める。強さは製品の回数どうしを、同じシードで先後を入れ替えて比べる（勝率・平均目差・終局手数・投了時の実際の形勢）。プレイアウトの方針・RAVE・眼埋めの除外を 1 つずつ外した比較もここで行う。
