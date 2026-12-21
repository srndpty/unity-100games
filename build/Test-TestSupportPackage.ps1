# 全作品とテンプレートが com.games100.test-support を参照し、旧複製が残っていないことを照合する。
param([switch]$RequireAll)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'DevChecks.ps1')
$name = 'com.games100.test-support'
$location = "file:../../../packages/$name"
$assembly = 'Games100.TestSupport'
$inputSystem = 'com.unity.inputsystem'

function Read-Json([string]$Path) {
    Read-PackageJson $Path
}

function Test-LegacyKeyboard([string]$Project, [bool]$Migrated) {
    $path = Join-Path $Project 'Assets/Tests/Unity/TestKeyboard.cs'
    if ($Migrated) {
        Assert-NoLegacyCopies @($path)
    } elseif (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "移行前の TestKeyboard がありません: $path"
    }
}

function Get-TestSupportGuid([string]$PackageRoot) {
    $metaPath = Join-Path $PackageRoot "Runtime/$assembly.asmdef.meta"
    if (!(Test-Path -LiteralPath $metaPath -PathType Leaf)) {
        throw "テスト補助 Runtime の asmdef.meta がありません: $metaPath"
    }
    $meta = Get-Content -LiteralPath $metaPath -Raw
    if ($meta -notmatch '(?m)^guid:\s*([0-9a-fA-F]+)\s*$') {
        throw 'テスト補助 Runtime の asmdef GUID を読めません。'
    }
    return $Matches[1]
}

function Test-ProductionAsmdef([string]$Project, [string]$Label, [string]$Guid) {
    $gameRoot = Join-Path $Project 'Assets/Game'
    if (!(Test-Path -LiteralPath $gameRoot -PathType Container)) { return }
    $guidRef = "GUID:$Guid"
    foreach ($file in @(Get-ChildItem -LiteralPath $gameRoot -Recurse -Filter '*.asmdef' -File)) {
        $refs = @((Read-Json $file.FullName).references)
        $relative = [IO.Path]::GetRelativePath($Project, $file.FullName).Replace([char]92, '/')
        foreach ($ref in $refs) {
            if ($ref -ceq $assembly -or $ref -ieq $guidRef) {
                throw "本番 asmdef が TestKeyboard パッケージを参照しています: $Label ($relative)"
            }
        }
    }
}

function Test-HostInputSystem($Manifest, [string]$Label) {
    if ($inputSystem -cnotin $Manifest.dependencies.Keys) {
        throw "導入先が Input System を用意していません: $Label"
    }
}

$package = Get-ChildItem -LiteralPath (Join-Path $root 'packages') -Directory |
    Where-Object Name -CEQ $name
if (!$package) { throw "テスト補助パッケージがありません: $name" }
$packageRoot = $package.FullName
$required = @(
    'package.json',
    "Runtime/$assembly.asmdef",
    "Runtime/$assembly.asmdef.meta",
    'Runtime/TestKeyboard.cs',
    "Tests/$assembly.Tests.asmdef",
    'Tests/TestKeyboardTests.cs'
)
$files = @(Get-ChildItem -LiteralPath $packageRoot -Recurse -File | ForEach-Object {
    [IO.Path]::GetRelativePath($packageRoot, $_.FullName).Replace([char]92, '/')
})
foreach ($path in $required) {
    if ($path -cnotin $files) { throw "テスト補助パッケージの必須ファイルがありません: $path" }
}

$packageJson = Read-Json (Join-Path $packageRoot 'package.json')
if ($packageJson['name'] -cne $name) {
    throw 'テスト補助パッケージの名前が一致しません。'
}
if ($packageJson.Contains('dependencies') -and $packageJson['dependencies'] -and @($packageJson['dependencies'].Keys).Count -ne 0) {
    throw 'テスト補助パッケージに余分な依存があります。Input System は導入先が用意します。'
}
$runtimeGuid = Get-TestSupportGuid $packageRoot

$runtime = Read-Json (Join-Path $packageRoot "Runtime/$assembly.asmdef")
$tests = Read-Json (Join-Path $packageRoot "Tests/$assembly.Tests.asmdef")
if ($runtime['name'] -cne $assembly -or ($runtime['references'] -join ',') -cne 'Unity.InputSystem' -or
    @($runtime['includePlatforms']).Count -ne 0 -or $runtime['excludePlatforms'] -or
    ($runtime['defineConstraints'] -join ',') -cne 'UNITY_INCLUDE_TESTS' -or
    $runtime['autoReferenced'] -ne $false -or $runtime['noEngineReferences']) {
    throw 'テスト補助 Runtime のアセンブリ設定が不正です。'
}
$testRefs = @($assembly, 'Unity.InputSystem', 'UnityEngine.TestRunner', 'UnityEditor.TestRunner')
if ($tests['name'] -cne "$assembly.Tests" -or @($tests['references']).Count -ne $testRefs.Count -or
    ($testRefs | Where-Object { $_ -cnotin $tests['references'] }) -or
    @($tests['includePlatforms']).Count -ne 0 -or $tests['excludePlatforms'] -or
    ($tests['defineConstraints'] -join ',') -cne 'UNITY_INCLUDE_TESTS' -or
    $tests['autoReferenced'] -ne $false -or $tests['overrideReferences'] -ne $true -or
    'nunit.framework.dll' -cnotin $tests['precompiledReferences']) {
    throw 'テスト補助 Tests のアセンブリ設定が不正です。'
}

$template = Join-Path $root 'templates/game'
Test-LegacyKeyboard $template $true
$templateTestRefs = (Read-Json (Join-Path $template 'Assets/Tests/Unity/Game.Unity.Tests.asmdef')).references
if ($assembly -cnotin $templateTestRefs) {
    throw 'テンプレートにテスト補助アセンブリの参照がありません。'
}
Test-ProductionAsmdef $template 'templates/game' $runtimeGuid

if (-not (Get-Command Add-GameCommonPackages -ErrorAction SilentlyContinue)) {
    throw 'dev new の共通パッケージ登録関数がありません。'
}
$probe = @{ dependencies = @{}; testables = @() }
Add-GameCommonPackages $probe
if ($probe.dependencies[$name] -cne $location -or $name -cnotin $probe.testables) {
    throw 'dev new がテスト補助パッケージを登録していません。'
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
    $testRefsGame = (Read-Json (Join-Path $game.FullName 'Assets/Tests/Unity/Game.Unity.Tests.asmdef')).references
    $migrated = $name -cin $manifest.dependencies.Keys
    if ((!$migrated -and $name -in $manifest.dependencies.Keys) -or
        ($lock -and $name -cnotin $lockedDependencies.Keys)) {
        throw "テスト補助パッケージ名の大文字小文字が一致しません: $($game.Name)"
    }
    Test-LegacyKeyboard $game.FullName $migrated
    Test-ProductionAsmdef $game.FullName $game.Name $runtimeGuid
    if ($migrated) {
        Test-HostInputSystem $manifest $game.Name
        if ($manifest.dependencies[$name] -cne $location -or $name -cnotin $manifest['testables'] -or
            $assembly -cnotin $testRefsGame -or
            !$lock -or $lock.version -cne $location -or
            $lock.source -cne 'local' -or $lock.depth -ne 0) {
            throw "テスト補助パッケージの依存、テスト登録、参照またはロックが不完全です: $($game.Name)"
        }
        $lockDeps = $lock['dependencies']
        if ($lockDeps -and @($lockDeps.Keys).Count -ne 0) {
            throw "テスト補助のロック内依存が不正です: $($game.Name)"
        }
        $migratedCount++
    } elseif ($lock -or $assembly -in $testRefsGame -or $name -in $manifest['testables'] -or $RequireAll) {
        throw "テスト補助パッケージの移行が不完全です: $($game.Name)"
    }
}
Write-Host "テスト補助パッケージの登録を検査しました ($migratedCount/$($games.Count) 作品)。"
