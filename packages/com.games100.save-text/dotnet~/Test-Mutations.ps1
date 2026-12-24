# 保存の守りをわざと壊し、テストが落ちることを確かめる。本番のソースには触らず、一時フォルダの写しだけを書き換える。
#   pwsh -NoProfile -File packages/com.games100.save-text/dotnet~/Test-Mutations.ps1
# 「検出」に数えるのは、ビルドでき、全件が最後まで流れ、テストが落ちたときだけ。
# ビルドの失敗・テストの中断・結果ファイルの欠落や矛盾は、検証の失敗にする。番号の一覧は plan/refactoring/phase-b4/test-matrix.md。
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$name = 'com.games100.save-text'
$mutations = @(
    @{ Name = '0 変異なし'; File = 'SaveSlot.cs'; From = ''; To = '' }
    @{ Name = '1 CanWrite を常に true'; File = 'SaveSlot.cs'
        From = 'CanWrite => Existing == ExistingSave.Missing || Existing == ExistingSave.Valid;'; To = 'CanWrite => Existing != (ExistingSave)99;' }
    @{ Name = '2 Vanished を Missing とみなす'; File = 'SaveSlot.cs'
        From = '? Set(ExistingSave.Vanished, "読めなかったセーブが見つからなくなりました")'; To = '? Set(ExistingSave.Missing, "")' }
    @{ Name = '3 読み直すたびに足し込む'; File = 'TallySave.cs'
        From = '{ _stored = stored; }'; To = '{ _stored = _merge(_merge(_stored, stored), _unsaved); }' }
    @{ Name = '4 読む前に守らない'; File = 'SaveSlot.cs'
        From = 'Set(ExistingSave.Unreadable, "読み込みを終えられませんでした");'; To = '' }
    @{ Name = '5 書けた後に未保存分を残す'; File = 'TallySave.cs'; From = '                _unsaved = _empty;'; To = '' }
    @{ Name = '6 default を成功にする'; File = 'SaveSlot.cs'; From = 'Saved => Status == SaveWriteStatus.Saved;'
        To = 'Saved => Status == SaveWriteStatus.Saved || Status == SaveWriteStatus.NotAttempted;' }
    @{ Name = '7 WriteConfirmed が状態を見ない'; File = 'SaveSlot.cs'; From = 'NeedsConfirm ? Store(content) : Blocked(content)'; To = 'Store(content)' }
    @{ Name = '8 I/O の失敗でも作り直す'; File = 'TallySave.cs'
        From = 'CanRemake ? _slot.WriteConfirmed(content)'; To = '_slot.NeedsConfirm ? _slot.WriteConfirmed(content)' }
    @{ Name = '9 読み直した後の合算の例外で受理を戻さない'; File = 'TallySave.cs'; From = '                _unsaved = oldUnsaved;'; To = '' }
    @{ Name = '10 読んだ量で止めない'; File = 'SaveStore.cs'; From = 'if (read > remaining) { return false; }'; To = '' }
    @{ Name = '11 確かめた後に長さを取り直す'; File = 'SaveStore.cs'; From = 'new MemoryStream((int)length)'; To = 'new MemoryStream((int)file.Length)' }
    @{ Name = '12 読む量を残りで抑えない'; File = 'SaveStore.cs'; From = '(int)Math.Min(buffer.Length, remaining + 1)'; To = 'buffer.Length' }
    @{ Name = '13 受理したのに未受理と返す'; File = 'TallySave.cs'; From = '            accepted = true;'; To = '' }
    @{ Name = '14 受理を戻したのに受理済みと返す'; File = 'TallySave.cs'; From = '                accepted = false;'; To = '' }
    @{ Name = '15 読み直しで書き込む'; File = 'TallySave.cs'
        From = '            return _slot.Existing;'; To = '            Commit(_slot.Write(_encode(Total))); return _slot.Existing;' }
    @{ Name = '16 読み直しで未保存分を消す'; File = 'TallySave.cs'
        From = '            return _slot.Existing;'; To = '            _unsaved = _empty; return _slot.Existing;' }
    @{ Name = '17 書く前に読み直さない'; File = 'SnapshotSave.cs'
        From = '            if (!IsOwn) { Reload(); }'; To = '' }
    @{ Name = '18 見つけたセーブを守らない'; File = 'SnapshotSave.cs'
        From = 'IsProtected => _slot.NeedsConfirm || Found;'; To = 'IsProtected => _slot.NeedsConfirm;' }
    @{ Name = '19 無かった後に現れたセーブを見分けない'; File = 'SnapshotSave.cs'
        From = 'Found || Existing == ExistingSave.Missing || _slot'; To = 'Found || _slot' }
    @{ Name = '20 読み直すと見つけた印を忘れる'; File = 'SnapshotSave.cs'
        From = 'var foreign = Found || '; To = 'var foreign = ' }
    @{ Name = '21 読めなかった後に読めたセーブを見分けない'; File = 'SnapshotSave.cs'
        From = 'Existing == ExistingSave.Missing || _slot.NeedsConfirm;'; To = 'Existing == ExistingSave.Missing;' }
    @{ Name = '22 I/O の失敗でも上書きを確かめさせる'; File = 'SnapshotSave.cs'
        From = 'IsProtected && Existing != ExistingSave.Unreadable;'; To = 'IsProtected;' }
    @{ Name = '23 決定の直前に読み直さない'; File = 'SnapshotSave.cs'
        From = "            Require(content);`n            Reload();"; To = '            Require(content);' }
    @{ Name = '24 相手の文字列を比べない'; File = 'SnapshotSave.cs'
        From = ' || !string.Equals(Content, ticket.Content, StringComparison.Ordinal)'; To = '' }
    @{ Name = '25 相手の状態を比べない'; File = 'SnapshotSave.cs'
        From = 'Existing != ticket.Existing || '; To = '' }
    @{ Name = '26 券を使い切らない'; File = 'SnapshotSave.cs'
        From = "            _open = null;`n            Require"; To = '            Require' }
    @{ Name = '27 券が今の確認のものかを見ない'; File = 'SnapshotSave.cs'
        From = 'if (!ReferenceEquals(ticket, _open)) { return Blocked("この確認はもう使えません"); }'; To = '' }
    @{ Name = '28 やめても券が残る'; File = 'SnapshotSave.cs'
        From = 'CancelOverwrite() => _open = null;'; To = 'CancelOverwrite() => _ = _open;' }
    @{ Name = '29 引き継いだ値を持ち続ける'; File = 'SnapshotSave.cs'
        From = "            Stored = null;`n            Found = false;`n            _open"; To = "            Found = false;`n            _open" }
    @{ Name = '30 引き継いでも券が残る'; File = 'SnapshotSave.cs'
        From = "            Found = false;`n            _open = null;`n            ownership = _owned"; To = "            Found = false;`n            ownership = _owned" }
    @{ Name = '31 引き継ぐ前に読み直さない'; File = 'SnapshotSave.cs'
        From = 'if (!IsOwn || Stored == null) { Reload(); }'; To = 'if (Stored == null) { Reload(); }' }
    @{ Name = '32 渡したセーブを自分のものにしない'; File = 'SnapshotSave.cs'
        From = "            Found = false;`n            _open = null;`n            ownership = _owned"; To = "            _open = null;`n            ownership = _owned" }
    @{ Name = '33 書けなくても守りを外す'; File = 'SnapshotSave.cs'
        From = '            if (result.Saved)'; To = '            if (result.Status != SaveWriteStatus.Blocked)' }
    @{ Name = '34 復号の null を通す'; File = 'SnapshotSave.cs'
        From = 'if (value == null) { throw'; To = 'if (value == null && content.Length == 0) { throw' }
    @{ Name = '35 確認を開いた時ではなく、次の読み直しで相手を決める'; File = 'SnapshotSave.cs'
        From = "_open = null;`n            Require(content);`n            Reload();"; To = "_open = null;`n            Require(content);`n            Reload();`n            ticket = AskOverwrite() ?? ticket;" }
    @{ Name = '36 消す前に読み直さない'; File = 'SnapshotSave.cs'
        From = "Reload();`n            if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }"; To = 'if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }' }
    @{ Name = '37 中身を比べずに消す'; File = 'SnapshotSave.cs'
        From = 'if (Content != null && !string.Equals(Content, ownership.Content, StringComparison.Ordinal))'; To = 'if (Content != null && Existing != ExistingSave.Valid)' }
    @{ Name = '38 消せなくても消えたことにする'; File = 'SnapshotSave.cs'
        From = 'if (!_slot.Delete(out var failure)) { return new SaveDeleteResult(SaveDeleteStatus.Failed, failure); }'; To = '_slot.Delete(out _);' }
    @{ Name = '39 消さなかった別のセーブを守らない'; File = 'SnapshotSave.cs'
        From = "                Found = Existing == ExistingSave.Valid;`n"; To = '' }
    @{ Name = '40 読めないのに消えたことにする'; File = 'SnapshotSave.cs'
        From = 'if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }'; To = 'if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Deleted, ""); }' }
    @{ Name = '41 消した後も見つけた印を残す'; File = 'SnapshotSave.cs'
        From = "                Stored = null;`n                Found = false;`n            }`n`n            _open"; To = "                Stored = null;`n            }`n`n            _open" }
    @{ Name = '42 消した後も中身を持ち続ける'; File = 'SnapshotSave.cs'
        From = "failure); }`n                Content = null;`n                Stored = null;"; To = 'failure); }' }
    @{ Name = '43 別のセーブがあるのに消えたことにする'; File = 'SnapshotSave.cs'
        From = 'return new SaveDeleteResult(SaveDeleteStatus.Replaced, Found ? FoundReason : ExistingReason);'; To = 'return new SaveDeleteResult(SaveDeleteStatus.Deleted, "");' }
    @{ Name = '44 別の保存先の権限を受け付ける'; File = 'SnapshotSave.cs'
        From = 'if (!ReferenceEquals(ownership.Owner, this))'; To = 'if (ownership.Content.Length == 0)' }
    @{ Name = '45 失効した権限を受け付ける'; File = 'SnapshotSave.cs'
        From = 'if (!ReferenceEquals(ownership, _owned))'; To = 'if (ownership.Content.Length == 0)' }
    @{ Name = '46 失効を文字列で判定する'; File = 'SnapshotSave.cs'
        From = 'if (!ReferenceEquals(ownership, _owned))'; To = 'if (ownership.Content != _owned?.Content)' }
    @{ Name = '47 保存に失敗すると前の権限を失う'; File = 'SnapshotSave.cs'
        From = "ownership = null;`n            if (result.Saved)"; To = "ownership = _owned = result.Saved ? _owned : null;`n            if (result.Saved)" }
    @{ Name = '48 保存に失敗しても権限を渡す'; File = 'SnapshotSave.cs'
        From = "ownership = null;`n            if (result.Saved)"; To = "ownership = new SaveOwnership(this, content);`n            if (result.Saved)" }
    @{ Name = '49 保存しても前の権限を失効させない'; File = 'SnapshotSave.cs'
        From = '                ownership = _owned = new SaveOwnership(this, content);'; To = "                ownership = new SaveOwnership(this, content);`n                _owned ??= ownership;" }
    @{ Name = '50 引き継いでも前の権限を失効させない'; File = 'SnapshotSave.cs'
        From = 'ownership = _owned = new SaveOwnership(this, Content!);'; To = "ownership = new SaveOwnership(this, Content!);`n            _owned ??= ownership;" }
    @{ Name = '51 別のセーブに替わった後も権限を残す'; File = 'SnapshotSave.cs'
        From = "                _owned = null;`n                return"; To = '                return' }
    @{ Name = '52 消した後も権限を残す'; File = 'SnapshotSave.cs'
        From = "            _open = null;`n            _owned = null;"; To = '            _open = null;' }
    @{ Name = '53 消せなかった権限を失効させる'; File = 'SnapshotSave.cs'
        From = "Reload();`n            if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }"; To = "var given = _owned;`n            _owned = null;`n            Reload();`n            if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }" }
    @{ Name = '54 失敗以外を全て完了とみなす'; File = 'SnapshotSave.cs'
        From = 'Completed => Status == SaveDeleteStatus.Deleted || Status == SaveDeleteStatus.Replaced;'; To = 'Completed => Status != SaveDeleteStatus.Failed;' }
    @{ Name = '55 引き継げなくても権限を渡す'; File = 'SnapshotSave.cs'
        From = 'if (Stored == null) { return false; }'; To = 'if (Stored == null) { ownership = _owned; return false; }' }
    @{ Name = '56 消した後も開いた確認を残す'; File = 'SnapshotSave.cs'
        From = "            _open = null;`n            _owned = null;"; To = '            _owned = null;' }
    @{ Name = '57 戻った記録を書き直す'; File = 'TallySave.cs'
        From = 'return _slot.CanWrite && !HasUnsaved ? default : WriteRemade();'; To = 'return WriteRemade();' }
    @{ Name = '58 戻ったら未保存の分があっても書かない'; File = 'TallySave.cs'
        From = '_slot.CanWrite && !HasUnsaved ? default'; To = '_slot.CanWrite ? default' }
    @{ Name = '59 足す分がなければ作り直さない'; File = 'TallySave.cs'
        From = '_slot.CanWrite && !HasUnsaved ? default'; To = '!HasUnsaved ? default' }
    @{ Name = '60 判定と書き込みで読み直しを分ける'; File = 'TallySave.cs'
        From = '? default : WriteRemade();'; To = '? default : RemakeConfirmed();' }
)

# 1 回の実行の判定。trx は dotnet test の結果ファイルの中身（無ければ $null）、expectedTotal は変異なしの件数（変異なし自身は 0）。
function Get-Verdict([int]$ExitCode, $Trx, [int]$ExpectedTotal) {
    function Broken($Why) { [pscustomobject]@{ State = "検証できない（$Why）"; Tests = @(); Total = 0 } }
    if ([string]::IsNullOrWhiteSpace($Trx)) { return Broken '結果ファイルがない' }
    try { $run = ([xml]$Trx).TestRun } catch { return Broken '結果ファイルが壊れている' }
    $counters = $run.ResultSummary.Counters
    if (-not $counters) { return Broken '結果に集計がない' }
    $total = [int]$counters.executed
    if ($total -eq 0) { return Broken '1 件も実行していない' }
    # テストホストの異常終了・中断は、件数ではなく実行全体の知らせ（RunInfo）と集計に出る
    $runErrors = @($run.ResultSummary.RunInfos.RunInfo | Where-Object { $_.outcome -eq 'Error' })
    $abnormal = 'error', 'timeout', 'aborted', 'inconclusive', 'disconnected', 'notRunnable', 'inProgress', 'pending' |
        Where-Object { [int]$counters.$_ -ne 0 }
    if ($abnormal -or $runErrors) { return Broken "中断・異常終了 $abnormal $($runErrors.Text)" }
    $results = @($run.Results.UnitTestResult)
    $passed = @($results | Where-Object outcome -eq 'Passed').Count
    $failed = @($results | Where-Object outcome -eq 'Failed' | ForEach-Object testName | Sort-Object)
    if ($passed + $failed.Count -ne $total -or $passed -ne [int]$counters.passed -or $failed.Count -ne [int]$counters.failed) {
        return Broken '結果と集計が合わない'
    }
    if ($ExpectedTotal -and $total -ne $ExpectedTotal) { return Broken "$ExpectedTotal 件のうち $total 件しか終わっていない" }
    if ($ExitCode -eq 0 -and $failed.Count -eq 0 -and $run.ResultSummary.outcome -eq 'Completed') {
        return [pscustomobject]@{ State = '全て成功'; Tests = @(); Total = $total }
    }
    if ($ExitCode -eq 1 -and $failed.Count -gt 0 -and $run.ResultSummary.outcome -eq 'Failed') {
        return [pscustomobject]@{ State = '検出'; Tests = $failed; Total = $total }
    }
    Broken "終了コード $ExitCode と結果（失敗 $($failed.Count) 件、$($run.ResultSummary.outcome)）が合わない"
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('save-text-mutations-' + [guid]::NewGuid().ToString('N'))
try {
    $results = $mutations | ForEach-Object -ThrottleLimit 4 -Parallel {
        $m = $_
        $root = Join-Path $using:work ($m.Name -split ' ')[0]
        $package = Join-Path $root "packages/$using:name"
        $null = New-Item -ItemType Directory -Force $package, (Join-Path $root 'build')
        Copy-Item (Join-Path $using:repo '.editorconfig'), (Join-Path $using:repo 'global.json') $root
        Copy-Item (Join-Path $using:repo 'build/*.props') (Join-Path $root 'build')
        foreach ($dir in 'Runtime', 'Tests') { Copy-Item (Join-Path $using:repo "packages/$using:name/$dir") $package -Recurse }
        foreach ($project in 'SaveText', 'SaveText.Tests') {
            $target = New-Item -ItemType Directory -Force (Join-Path $package "dotnet~/$project")
            Copy-Item (Join-Path $using:repo "packages/$using:name/dotnet~/$project/$project.csproj") $target
        }

        if ($m.From) {
            $file = Join-Path $package "Runtime/$($m.File)"
            $source = [IO.File]::ReadAllText($file).Replace("`r`n", "`n")
            if (($source.Split($m.From).Count - 1) -ne 1) { return [pscustomobject]@{ Name = $m.Name; Broken = '置換できない' } }
            [IO.File]::WriteAllText($file, $source.Replace($m.From, $m.To))
        }

        # 変異で出るスタイル警告（使わない変数など）で止まらないよう、写しの中だけ警告を許す
        $test = Join-Path $package 'dotnet~/SaveText.Tests/SaveText.Tests.csproj'
        $build = dotnet build $test --nologo -v q -p:TreatWarningsAsErrors=false -p:EnforceCodeStyleInBuild=false 2>&1
        if ($LASTEXITCODE -ne 0) { return [pscustomobject]@{ Name = $m.Name; Broken = "ビルドできない：$($build | Where-Object { "$_" -match 'error' } | Select-Object -First 1)" } }
        $trx = Join-Path $root 'result.trx'
        $null = dotnet test $test --no-build --nologo --logger "trx;LogFileName=$trx" 2>&1
        $exitCode = $LASTEXITCODE
        [pscustomobject]@{ Name = $m.Name; Broken = ''; ExitCode = $exitCode; Trx = (Test-Path $trx) ? [IO.File]::ReadAllText($trx) : $null }
    }
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}

$base = $results | Where-Object { $_.Name.StartsWith('0 ') }
if ($base.Broken) { throw "変異なしを実行できない：$($base.Broken)" }
$baseline = Get-Verdict $base.ExitCode $base.Trx 0
if ($baseline.State -ne '全て成功') { throw "変異なしが通らない：$($baseline.State) $($baseline.Tests)" }

# 判定そのものの確認。変異なしの結果を壊したものは、どれも「全て成功」「検出」にならない
$count = $baseline.Total
$fakes = [ordered]@{
    '終了コードだけ失敗' = @(1, $base.Trx)
    '異常終了のコード' = @(-1073741819, $base.Trx)
    '結果ファイルがない' = @(1, $null)
    '途中で切れた結果' = @(1, $base.Trx.Substring(0, [int]($base.Trx.Length / 2)))
    '0 件' = @(0, ($base.Trx -replace 'executed="\d+"', 'executed="0"'))
    '件数が足りない' = @(0, ($base.Trx -replace 'executed="\d+" passed="\d+"', "executed=`"$($count - 1)`" passed=`"$($count - 1)`""))
    '中断' = @(1, ($base.Trx -replace 'aborted="0"', 'aborted="1"'))
}
foreach ($fake in $fakes.GetEnumerator()) {
    $verdict = Get-Verdict $fake.Value[0] $fake.Value[1] $count
    if (-not $verdict.State.StartsWith('検証できない')) { throw "判定の誤り：「$($fake.Key)」を $($verdict.State) とした" }
}

$bad = 0
foreach ($r in $results | Sort-Object { [int]($_.Name -split ' ')[0] }) {
    $verdict = $r.Broken ? [pscustomobject]@{ State = "検証できない（$($r.Broken)）"; Tests = @() } : (Get-Verdict $r.ExitCode $r.Trx $count)
    $ok = $verdict.State -eq ($r.Name.StartsWith('0 ') ? '全て成功' : '検出')
    if (-not $ok) { $bad++ }
    Write-Host "$($ok ? 'OK' : 'NG') $($r.Name): $($verdict.State) $($verdict.Tests.Count) / $count 件"
    $verdict.Tests | ForEach-Object { Write-Host "    $_" }
}
if ($results.Count -ne $mutations.Count) { throw "結果が足りない：$($results.Count) / $($mutations.Count)" }
if ($bad) { throw "変異の検証に失敗: $bad 件" }
