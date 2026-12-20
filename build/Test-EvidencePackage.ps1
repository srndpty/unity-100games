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

$template = Join-Path $root 'templates/game'
Test-LegacyEvidence $template $true
if ($assembly -notin (Read-Json (Join-Path $template 'Assets/Game/Unity/Game.Unity.asmdef')).references) {
    throw 'テンプレートに証跡アセンブリの参照がありません。'
}

$games = @(Get-ChildItem -LiteralPath (Join-Path $root 'games') -Directory | Where-Object Name -Match '^\d{3}-')
$migratedCount = 0
foreach ($game in $games) {
    $packages = Join-Path $game.FullName 'Packages'
    $manifest = Read-Json (Join-Path $packages 'manifest.json')
    $lock = (Read-Json (Join-Path $packages 'packages-lock.json')).dependencies[$name]
    $refs = (Read-Json (Join-Path $game.FullName 'Assets/Game/Unity/Game.Unity.asmdef')).references
    $migrated = $manifest.dependencies.Contains($name)
    Test-LegacyEvidence $game.FullName $migrated
    if ($migrated) {
        if ($manifest.dependencies[$name] -ne $location -or $name -notin $manifest['testables'] -or
            $assembly -notin $refs -or !$lock -or $lock.version -ne $location -or
            $lock.source -ne 'local' -or $lock.depth -ne 0) {
            throw "証跡パッケージの依存、テスト登録、参照またはロックが不完全です: $($game.Name)"
        }
        $migratedCount++
    } elseif ($lock -or $assembly -in $refs -or $name -in $manifest['testables'] -or $RequireAll) {
        throw "証跡パッケージの移行が不完全です: $($game.Name)"
    }
}
Write-Host "証跡パッケージの登録を検査しました ($migratedCount/$($games.Count) 作品)。"
