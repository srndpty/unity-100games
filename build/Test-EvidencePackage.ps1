# 移行の各段階で、作品が一式を持つか UPM を参照するかを照合する。
param([switch]$RequireAll)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$name = 'com.games100.evidence'
$location = "file:../../../packages/$name"
$assembly = 'Games100.Evidence'
$sources = @('CaptureContext', 'CaptureManifest', 'EvidenceCapture', 'EvidenceJpegMigration',
    'EvidencePublisher', 'ICaptureScenario', 'IEvidenceFileOps')

function Read-Json([string]$Path) {
    Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
}

function Test-LegacyEvidence([string]$Project, [bool]$Migrated) {
    $folder = Join-Path $Project 'Assets/Game/Unity/Evidence'
    $tests = Join-Path $Project 'Assets/Tests/Unity/EvidencePublisherTests.cs'
    if ($Migrated) {
        foreach ($path in $folder, "${folder}.meta", $tests, "${tests}.meta") {
            if (Test-Path -LiteralPath $path) { throw "移行後も複製が残っています: $path" }
        }
    } else {
        foreach ($path in @($sources | ForEach-Object { Join-Path $folder "$_.cs" }) + $tests) {
            if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "移行前の証跡コードがありません: $path" }
        }
    }
}

$package = Get-ChildItem -LiteralPath (Join-Path $root 'packages') -Directory |
    Where-Object Name -CEQ $name
if (!$package) { throw "証跡パッケージがありません: $name" }
$packageRoot = $package.FullName
$required = @(
    'package.json', 'Runtime/Games100.Evidence.asmdef', 'Editor/Games100.Evidence.Editor.asmdef',
    'Tests/Games100.Evidence.Tests.asmdef', 'Tests/EvidencePublisherTests.cs', 'Editor/EvidenceJpegMigration.cs'
) + @($sources | Where-Object { $_ -cne 'EvidenceJpegMigration' } | ForEach-Object { "Runtime/$_.cs" })
$files = @(Get-ChildItem -LiteralPath $packageRoot -Recurse -File | ForEach-Object {
    [IO.Path]::GetRelativePath($packageRoot, $_.FullName).Replace([char]92, '/')
})
foreach ($path in $required) {
    if ($path -cnotin $files) { throw "証跡パッケージの必須ファイルがありません: $path" }
}
if ((Read-Json (Join-Path $packageRoot 'package.json'))['name'] -cne $name) {
    throw '証跡パッケージの名前が一致しません。'
}

$runtime = Read-Json (Join-Path $packageRoot "Runtime/$assembly.asmdef")
$editor = Read-Json (Join-Path $packageRoot "Editor/$assembly.Editor.asmdef")
$tests = Read-Json (Join-Path $packageRoot "Tests/$assembly.Tests.asmdef")
if ($runtime['name'] -cne $assembly -or @($runtime['references']).Count -ne 0 -or
    @($runtime['includePlatforms']).Count -ne 0 -or $runtime['excludePlatforms'] -or
    $runtime['defineConstraints'] -or $runtime['noEngineReferences']) {
    throw '証跡 Runtime のアセンブリ設定が不正です。'
}
if ($editor['name'] -cne "$assembly.Editor" -or ($editor['references'] -join ',') -cne $assembly -or
    ($editor['includePlatforms'] -join ',') -cne 'Editor' -or $editor['excludePlatforms'] -or $editor['defineConstraints']) {
    throw '証跡 Editor のアセンブリ設定が不正です。'
}
$testRefs = @($assembly, "$assembly.Editor", 'UnityEngine.TestRunner', 'UnityEditor.TestRunner')
if ($tests['name'] -cne "$assembly.Tests" -or @($tests['references']).Count -ne $testRefs.Count -or
    ($testRefs | Where-Object { $_ -cnotin $tests['references'] }) -or
    ($tests['includePlatforms'] -join ',') -cne 'Editor' -or $tests['excludePlatforms'] -or
    ($tests['defineConstraints'] -join ',') -cne 'UNITY_INCLUDE_TESTS' -or
    $tests['autoReferenced'] -ne $false -or $tests['overrideReferences'] -ne $true -or
    'nunit.framework.dll' -cnotin $tests['precompiledReferences']) {
    throw '証跡 Tests のアセンブリ設定が不正です。'
}

$template = Join-Path $root 'templates/game'
Test-LegacyEvidence $template $true
if ($assembly -cnotin (Read-Json (Join-Path $template 'Assets/Game/Unity/Game.Unity.asmdef')).references) {
    throw 'テンプレートに証跡アセンブリの参照がありません。'
}

$games = @(Get-ChildItem -LiteralPath (Join-Path $root 'games') -Directory | Where-Object Name -Match '^\d{3}-')
$migratedCount = 0
foreach ($game in $games) {
    $packages = Join-Path $game.FullName 'Packages'
    $manifest = Read-Json (Join-Path $packages 'manifest.json')
    $lockedDependencies = (Read-Json (Join-Path $packages 'packages-lock.json')).dependencies
    $lock = $lockedDependencies[$name]
    $refs = (Read-Json (Join-Path $game.FullName 'Assets/Game/Unity/Game.Unity.asmdef')).references
    $migrated = $name -cin $manifest.dependencies.Keys
    if ((!$migrated -and $name -in $manifest.dependencies.Keys) -or
        ($lock -and $name -cnotin $lockedDependencies.Keys)) {
        throw "証跡パッケージ名の大文字小文字が一致しません: $($game.Name)"
    }
    Test-LegacyEvidence $game.FullName $migrated
    if ($migrated) {
        if ($manifest.dependencies[$name] -cne $location -or $name -cnotin $manifest['testables'] -or
            $assembly -cnotin $refs -or !$lock -or $lock.version -cne $location -or
            $lock.source -cne 'local' -or $lock.depth -ne 0) {
            throw "証跡パッケージの依存、テスト登録、参照またはロックが不完全です: $($game.Name)"
        }
        $migratedCount++
    } elseif ($lock -or $assembly -in $refs -or $name -in $manifest['testables'] -or $RequireAll) {
        throw "証跡パッケージの移行が不完全です: $($game.Name)"
    }
}
Write-Host "証跡パッケージの登録を検査しました ($migratedCount/$($games.Count) 作品)。"
