# 差分のパスを Git の引用規則や端末の文字コードに依存せず読む。
function Get-DiffPaths([string]$Root, [string[]]$Range) {
    $info = [Diagnostics.ProcessStartInfo]::new('git')
    $info.WorkingDirectory = $Root
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.StandardOutputEncoding = [Text.UTF8Encoding]::new($false, $true)
    foreach ($argument in (@('diff', '--name-only', '-z', '--no-renames') + $Range + '--')) {
        $info.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($info)
    try {
        $paths = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "git diff に失敗しました (終了コード $($process.ExitCode))。"
        }
        $paths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
    } finally {
        $process.Dispose()
    }
}

function Get-DiffGameDirs([string]$Root, [string[]]$Range, $GameDirs, [string]$SolutionFile) {
    $files = @(Get-DiffPaths $Root $Range)
    # ローカル UPM パッケージとルートのビルド設定は全作品に影響する。
    $shared = '^(build/|packages/|\.github/|(?:\.editorconfig|\.globalconfig|global\.json|dev\.ps1|Directory\.Build\.(?:props|targets)|Directory\.Packages\.props|NuGet\.config)$)'
    if ($files -match $shared) { return $GameDirs }

    $names = @($files | ForEach-Object { if ($_ -match '^games/(\d{3}-[^/]+)/') { $Matches[1] } })
    if ($files -contains $SolutionFile) {
        # slnx は変更したプロジェクトの行に対応する作品だけを検証する。
        $lines = @(git -C $Root diff -U0 @Range -- $SolutionFile)
        if ($LASTEXITCODE -ne 0) { throw "git diff で $SolutionFile を読めませんでした。" }
        $names += @($lines | Where-Object { $_ -match '^[+-][^+-]' } | ForEach-Object {
            if ($_ -match 'games.(\d{3}-[a-z0-9-]+)') { $Matches[1] }
        })
    }
    $GameDirs | Where-Object Name -In $names
}

function Get-PublishedCapture([string]$Evidence, $Previous) {
    $current = Get-Content -LiteralPath (Join-Path $Evidence 'current.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($current.Run -notmatch '^[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$' -or
        $current.Generation -notmatch '^[0-9a-f]{16}$' -or
        ($Previous -and $current.Run -eq $Previous.Run)) {
        throw '今回の新しい撮影記録が公開されませんでした。'
    }
    $manifest = Join-Path $Evidence "runs/$($current.Run)/manifest.json"
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        throw "撮影記録の manifest がありません ($manifest)。"
    }
    $current
}

function Read-PackageJson([string]$Path) {
    Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
}

function Assert-NoLegacyCopies([string[]]$Paths) {
    foreach ($path in $Paths) {
        foreach ($candidate in $path, "${path}.meta") {
            if (Test-Path -LiteralPath $candidate) { throw "移行後も複製が残っています: $candidate" }
        }
    }
}

# Unity全体が成功していても、証跡fixtureの未検出やスキップを失敗にする。
function Assert-EvidenceEditModeReport([string]$Path) {
    [xml]$report = Get-Content -LiteralPath $Path -Raw
    $run = $report.SelectSingleNode('/test-run')
    if (!$run -or $run.GetAttribute('result') -cne 'Passed') {
        throw "Unity EditMode の成功結果がありません: $Path"
    }
    $fixture = 'Games100.Evidence.Tests.EvidencePublisherTests.'
    $cases = @($run.SelectNodes(".//test-case[starts-with(@fullname, '$fixture')]"))
    if (!$cases.Count) { throw "共通証跡テストが検出されませんでした: $Path" }
    foreach ($case in $cases) {
        if ($case.GetAttribute('result') -cne 'Passed') {
            throw "共通証跡テストが成功していません: $($case.GetAttribute('fullname'))"
        }
    }
}

# dev new が作品の manifest に共通パッケージと testables を登録する。
function Add-GameCommonPackages {
    param(
        [System.Collections.IDictionary]$Manifest
    )

    if (-not $Manifest.Contains('dependencies') -or $null -eq $Manifest['dependencies']) {
        $Manifest['dependencies'] = @{}
    }

    $packages = @(
        'com.games100.evidence'
        'com.games100.unity-support'
        'com.games100.test-support'
    )
    $testables = @()
    if ($Manifest.Contains('testables') -and $Manifest['testables']) {
        $testables = @($Manifest['testables'] | Where-Object { $_ })
    }

    foreach ($package in $packages) {
        $Manifest.dependencies[$package] = "file:../../../packages/$package"
        if ($package -cnotin $testables) {
            $testables += $package
        }
    }

    $Manifest['testables'] = $testables
}

# Unity全体が成功していても、Unity 補助 fixture の未検出やスキップを失敗にする。
function Assert-UnitySupportEditModeReport([string]$Path) {
    [xml]$report = Get-Content -LiteralPath $Path -Raw
    $run = $report.SelectSingleNode('/test-run')
    if (!$run -or $run.GetAttribute('result') -cne 'Passed') {
        throw "Unity EditMode の成功結果がありません: $Path"
    }
    $fixture = 'Games100.UnitySupport.Tests.UnitySupportTests.'
    $required = @(
        "${fixture}AudioPolicy_ShouldMute_FollowsBatchModeAndCapture"
        "${fixture}WindowsQuitWorkaround_IsExcludedFromEditor"
        "${fixture}RuntimeAssembly_AlwaysLinkAssembly_IsPresent"
        "${fixture}CsprojNullableSync_InsertsNullableOnceWhenRspEnablesIt"
        "${fixture}CsprojNullableSync_LeavesProjectsWithoutNullableRspUnchanged"
    )
    $cases = @($run.SelectNodes(".//test-case[starts-with(@fullname, '$fixture')]"))
    if (!$cases.Count) { throw "共通 Unity 補助テストが検出されませんでした: $Path" }
    $detected = @($cases | ForEach-Object { $_.GetAttribute('fullname') })
    foreach ($name in $required) {
        if ($name -cnotin $detected) {
            throw "共通 Unity 補助テストが検出されませんでした: $name"
        }
    }
    foreach ($case in $cases) {
        if ($case.GetAttribute('result') -cne 'Passed') {
            throw "共通 Unity 補助テストが成功していません: $($case.GetAttribute('fullname'))"
        }
    }
}

# Unity全体が成功していても、共通 TestKeyboard fixture の未検出・失敗・想定外スキップを失敗にする。
function Assert-TestSupportPlayModeReport([string]$Path) {
    [xml]$report = Get-Content -LiteralPath $Path -Raw
    $run = $report.SelectSingleNode('/test-run')
    if (!$run -or $run.GetAttribute('result') -cne 'Passed') {
        throw "Unity PlayMode の成功結果がありません: $Path"
    }
    $fixture = 'Games100.TestSupport.Tests.TestKeyboardTests.'
    $cases = @($run.SelectNodes(".//test-case[starts-with(@fullname, '$fixture')]"))
    if (!$cases.Count) { throw "共通 TestKeyboard テストが検出されませんでした: $Path" }
    foreach ($case in $cases) {
        if ($case.GetAttribute('result') -cne 'Passed') {
            throw "共通 TestKeyboard テストが成功していません: $($case.GetAttribute('fullname'))"
        }
    }
}
