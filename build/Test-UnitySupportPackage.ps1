# 全作品とテンプレートが com.games100.unity-support を参照し、旧複製が残っていないことを照合する。
param([switch]$RequireAll)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'DevChecks.ps1')
$name = 'com.games100.unity-support'
$location = "file:../../../packages/$name"
$assembly = 'Games100.UnitySupport'
$evidenceName = 'com.games100.evidence'
$evidenceAssembly = 'Games100.Evidence'
$evidenceLocation = "file:../../../packages/$evidenceName"
$sources = @('AudioPolicy', 'WindowsQuitWorkaround', 'CsprojNullableSync')
$testAsmdefGames = @('006-flappy-bird', '044-deckbuilder')

function Read-Json([string]$Path) {
    Read-PackageJson $Path
}

function Test-LegacySupport([string]$Project, [bool]$Migrated) {
    $runtime = Join-Path $Project 'Assets/Game/Unity'
    $editor = Join-Path $runtime 'Editor'
    $paths = @(
        (Join-Path $runtime 'AudioPolicy.cs'),
        (Join-Path $runtime 'WindowsQuitWorkaround.cs'),
        (Join-Path $editor 'CsprojNullableSync.cs')
    )
    if ($Migrated) {
        foreach ($path in $paths) {
            foreach ($candidate in $path, "${path}.meta") {
                if (Test-Path -LiteralPath $candidate) { throw "移行後も複製が残っています: $candidate" }
            }
        }
    } else {
        foreach ($path in $paths) {
            if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "移行前の共通補助コードがありません: $path" }
        }
    }
}

$package = Get-ChildItem -LiteralPath (Join-Path $root 'packages') -Directory |
    Where-Object Name -CEQ $name
if (!$package) { throw "Unity 補助パッケージがありません: $name" }
$packageRoot = $package.FullName
$required = @(
    'package.json',
    "Runtime/$assembly.asmdef",
    "Editor/$assembly.Editor.asmdef",
    "Tests/$assembly.Tests.asmdef",
    'Tests/UnitySupportTests.cs',
    'Tests/SaveIsolationTests.cs',
    'Runtime/AudioPolicy.cs',
    'Runtime/SaveIsolation.cs',
    'Runtime/WindowsQuitWorkaround.cs',
    'Runtime/AlwaysLinkAssembly.cs',
    'Editor/CsprojNullableSync.cs'
)
$files = @(Get-ChildItem -LiteralPath $packageRoot -Recurse -File | ForEach-Object {
    [IO.Path]::GetRelativePath($packageRoot, $_.FullName).Replace([char]92, '/')
})
foreach ($path in $required) {
    if ($path -cnotin $files) { throw "Unity 補助パッケージの必須ファイルがありません: $path" }
}

$packageJson = Read-Json (Join-Path $packageRoot 'package.json')
if ($packageJson['name'] -cne $name) {
    throw 'Unity 補助パッケージの名前が一致しません。'
}
$packageDeps = $packageJson['dependencies']
if (!$packageDeps -or $evidenceName -cnotin $packageDeps.Keys -or
    $packageDeps[$evidenceName] -cne 'file:../com.games100.evidence') {
    throw 'Unity 補助パッケージの証跡依存が不正です。'
}

$runtime = Read-Json (Join-Path $packageRoot "Runtime/$assembly.asmdef")
$editor = Read-Json (Join-Path $packageRoot "Editor/$assembly.Editor.asmdef")
$tests = Read-Json (Join-Path $packageRoot "Tests/$assembly.Tests.asmdef")
if ($runtime['name'] -cne $assembly -or ($runtime['references'] -join ',') -cne $evidenceAssembly -or
    @($runtime['includePlatforms']).Count -ne 0 -or $runtime['excludePlatforms'] -or
    $runtime['defineConstraints'] -or $runtime['noEngineReferences']) {
    throw 'Unity 補助 Runtime のアセンブリ設定が不正です。'
}
$alwaysLink = Get-Content -LiteralPath (Join-Path $packageRoot 'Runtime/AlwaysLinkAssembly.cs') -Raw
if ($alwaysLink -cnotmatch '\[assembly:\s*AlwaysLinkAssembly\]') {
    throw 'Unity 補助 Runtime に AlwaysLinkAssembly がありません。'
}
if ($editor['name'] -cne "$assembly.Editor" -or @($editor['references']).Count -ne 0 -or
    ($editor['includePlatforms'] -join ',') -cne 'Editor' -or $editor['excludePlatforms'] -or
    $editor['defineConstraints']) {
    throw 'Unity 補助 Editor のアセンブリ設定が不正です。'
}
$testRefs = @($assembly, "$assembly.Editor", $evidenceAssembly, 'UnityEngine.TestRunner', 'UnityEditor.TestRunner')
if ($tests['name'] -cne "$assembly.Tests" -or @($tests['references']).Count -ne $testRefs.Count -or
    ($testRefs | Where-Object { $_ -cnotin $tests['references'] }) -or
    ($tests['includePlatforms'] -join ',') -cne 'Editor' -or $tests['excludePlatforms'] -or
    ($tests['defineConstraints'] -join ',') -cne 'UNITY_INCLUDE_TESTS' -or
    $tests['autoReferenced'] -ne $false -or $tests['overrideReferences'] -ne $true -or
    'nunit.framework.dll' -cnotin $tests['precompiledReferences']) {
    throw 'Unity 補助 Tests のアセンブリ設定が不正です。'
}

$template = Join-Path $root 'templates/game'
Test-LegacySupport $template $true
$templateRefs = (Read-Json (Join-Path $template 'Assets/Game/Unity/Game.Unity.asmdef')).references
if ($assembly -cnotin $templateRefs -or $evidenceAssembly -cnotin $templateRefs) {
    throw 'テンプレートに Unity 補助または証跡アセンブリの参照がありません。'
}

if (-not (Get-Command Add-GameCommonPackages -ErrorAction SilentlyContinue)) {
    throw 'dev new の共通パッケージ登録関数がありません。'
}
$probe = @{ dependencies = @{}; testables = @() }
Add-GameCommonPackages $probe
if ($probe.dependencies[$name] -cne $location -or
    $probe.dependencies[$evidenceName] -cne $evidenceLocation -or
    $name -cnotin $probe.testables -or
    $evidenceName -cnotin $probe.testables) {
    throw 'dev new が Unity 補助パッケージを登録していません。'
}
$devNew = Get-Content -LiteralPath (Join-Path $root 'dev.ps1') -Raw
if ($devNew -cnotmatch 'Add-GameCommonPackages') {
    throw 'dev new が共通パッケージ登録関数を呼んでいません。'
}

$games = @(Get-ChildItem -LiteralPath (Join-Path $root 'games') -Directory | Where-Object Name -Match '^\d{3}-')
$migratedCount = 0
foreach ($game in $games) {
    $packages = Join-Path $game.FullName 'Packages'
    $manifest = Read-Json (Join-Path $packages 'manifest.json')
    $lockedDependencies = (Read-Json (Join-Path $packages 'packages-lock.json')).dependencies
    $lock = $lockedDependencies[$name]
    $evidenceLock = $lockedDependencies[$evidenceName]
    $refs = (Read-Json (Join-Path $game.FullName 'Assets/Game/Unity/Game.Unity.asmdef')).references
    $testRefsGame = (Read-Json (Join-Path $game.FullName 'Assets/Tests/Unity/Game.Unity.Tests.asmdef')).references
    $migrated = $name -cin $manifest.dependencies.Keys
    if ((!$migrated -and $name -in $manifest.dependencies.Keys) -or
        ($lock -and $name -cnotin $lockedDependencies.Keys)) {
        throw "Unity 補助パッケージ名の大文字小文字が一致しません: $($game.Name)"
    }
    Test-LegacySupport $game.FullName $migrated
    if ($migrated) {
        if ($manifest.dependencies[$name] -cne $location -or $name -cnotin $manifest['testables'] -or
            $assembly -cnotin $refs -or $evidenceAssembly -cnotin $refs -or
            $evidenceName -cnotin $manifest.dependencies.Keys -or
            $manifest.dependencies[$evidenceName] -cne $evidenceLocation -or
            !$lock -or $lock.version -cne $location -or
            $lock.source -cne 'local' -or $lock.depth -ne 0 -or
            !$evidenceLock -or $evidenceLock.version -cne $evidenceLocation -or
            $evidenceLock.depth -ne 0) {
            throw "Unity 補助パッケージの依存、テスト登録、参照またはロックが不完全です: $($game.Name)"
        }
        $lockDeps = $lock['dependencies']
        if (!$lockDeps -or
            $evidenceName -cnotin $lockDeps.Keys -or
            $lockDeps[$evidenceName] -cne $packageDeps[$evidenceName] -or
            $lockDeps.Count -ne $packageDeps.Count) {
            throw "Unity 補助のロック内依存が不正です: $($game.Name)"
        }
        $needsTestRef = $game.Name -cin $testAsmdefGames
        if ($needsTestRef -and $assembly -cnotin $testRefsGame) {
            throw "Unity 補助パッケージの依存、テスト登録、参照またはロックが不完全です: $($game.Name)"
        }
        if (!$needsTestRef -and $assembly -cin $testRefsGame) {
            throw "不要な Unity 補助テスト参照があります: $($game.Name)"
        }
        $migratedCount++
    } elseif ($lock -or $assembly -in $refs -or $name -in $manifest['testables'] -or $RequireAll) {
        throw "Unity 補助パッケージの移行が不完全です: $($game.Name)"
    }
}
Write-Host "Unity 補助パッケージの登録を検査しました ($migratedCount/$($games.Count) 作品)。"
