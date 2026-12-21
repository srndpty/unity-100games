# 開発ツールの回帰テスト。作業中のリポジトリや証跡は使わない。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DevChecks.ps1')

function Invoke-FixtureGit {
    git -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "検証用 Git 操作が失敗しました ($LASTEXITCODE)。" }
}

function Set-FixtureFile([string]$Name, [string]$Value) {
    $path = Join-Path $root $Name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::WriteAllText($path, $Value)
}

function Assert-Targets([string[]]$Range, [string]$Expected) {
    $actual = @(Get-DiffGameDirs $root $Range $games $solution | ForEach-Object Name) -join ','
    if ($actual -cne $Expected) { throw "対象作品が一致しません。期待 [$Expected]、実際 [$actual]" }
}

function Assert-CaptureFails($Previous, [string]$Expected) {
    try {
        $null = Get-PublishedCapture $root $Previous
    } catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        return
    }
    throw "失敗すべき撮影を成功扱いしました ($Expected)。"
}

$fixture = [IO.Directory]::CreateTempSubdirectory('games100-dev-checks-')
$root = $fixture.FullName
try {
    Invoke-FixtureGit init --quiet
    Invoke-FixtureGit config user.name 'Games100 Tests'
    Invoke-FixtureGit config user.email 'games100-tests@example.invalid'
    Invoke-FixtureGit config core.quotepath true
    Invoke-FixtureGit config diff.renames true
    Invoke-FixtureGit config commit.gpgsign false
    $solution = 'unity-100games.slnx'
    Set-FixtureFile 'games/001-pong/音 声.cs' 'first'
    Set-FixtureFile 'games/002-breakout/Base.cs' 'second'
    Set-FixtureFile $solution '<Solution />'
    Invoke-FixtureGit add --all
    Invoke-FixtureGit commit --quiet -m base
    $base = Invoke-FixtureGit rev-parse HEAD
    $games = @(Get-ChildItem -LiteralPath (Join-Path $root 'games') -Directory)

    Set-FixtureFile 'games/001-pong/音 声.cs' 'changed'
    Invoke-FixtureGit add --all
    Assert-Targets @('--cached') '001-pong'
    Invoke-FixtureGit commit --quiet -m unicode
    Assert-Targets @("$base...HEAD") '001-pong'

    Invoke-FixtureGit mv -- 'games/001-pong/音 声.cs' 'games/002-breakout/別 の音.cs'
    Assert-Targets @('--cached') '001-pong,002-breakout'
    Invoke-FixtureGit commit --quiet -m move

    Set-FixtureFile 'NuGet.Config' '<configuration />'
    Invoke-FixtureGit add --all
    Assert-Targets @('--cached') '001-pong,002-breakout'
    Invoke-FixtureGit commit --quiet -m settings

    Set-FixtureFile 'plan/README.md' 'docs'
    Invoke-FixtureGit add --all
    Assert-Targets @('--cached') ''
    Set-FixtureFile $solution "<Solution>`n  <Project Path=`"games/002-breakout/dotnet/Test.csproj`" />`n</Solution>"
    Invoke-FixtureGit add --all
    Assert-Targets @('--cached') '002-breakout'

    $previous = @{ Run = '20261220T000000Z-00000001'; Generation = '1234567890abcdef' }
    $current = @{ Run = '20261220T000001Z-00000002'; Generation = $previous.Generation }
    Set-FixtureFile 'current.json' ($previous | ConvertTo-Json)
    Set-FixtureFile "runs/$($previous.Run)/manifest.json" '{}'
    Assert-CaptureFails $previous '新しい撮影記録'
    Set-FixtureFile 'current.json' ($current | ConvertTo-Json)
    Assert-CaptureFails $previous 'manifest'
    Set-FixtureFile "runs/$($current.Run)/manifest.json" '{}'
    $published = Get-PublishedCapture $root $previous
    if ($published.Run -ne $current.Run -or $published.Generation -ne $previous.Generation) {
        throw '同一世代の新しい撮影記録を確認できません。'
    }
    $reportPath = Join-Path $root 'unity.xml'
    $testName = 'Games100.Evidence.Tests.EvidencePublisherTests.Publish'
    foreach ($test in @(
        @{ Name = 'OtherFixture.Test'; Result = 'Passed'; Error = '検出されません' },
        @{ Name = $testName; Result = 'Skipped'; Error = '成功していません' },
        @{ Name = $testName; Result = 'Passed'; Error = '' }
    )) {
        $xml = "<test-run result=`"Passed`"><test-case fullname=`"$($test.Name)`" result=`"$($test.Result)`" /></test-run>"
        Set-FixtureFile 'unity.xml' $xml
        $failure = ''
        try { Assert-EvidenceEditModeReport $reportPath } catch { $failure = $_.Exception.Message }
        if (($test.Error -and $failure -notlike "*$($test.Error)*") -or (!$test.Error -and $failure)) {
            throw "Unity結果検査の想定と異なります: $failure"
        }
    }
    $supportFixture = 'Games100.UnitySupport.Tests.UnitySupportTests.'
    $supportRequired = @(
        "${supportFixture}AudioPolicy_ShouldMute_FollowsBatchModeAndCapture"
        "${supportFixture}WindowsQuitWorkaround_IsExcludedFromEditor"
        "${supportFixture}RuntimeAssembly_AlwaysLinkAssembly_IsPresent"
        "${supportFixture}CsprojNullableSync_InsertsNullableOnceWhenRspEnablesIt"
        "${supportFixture}CsprojNullableSync_LeavesProjectsWithoutNullableRspUnchanged"
    )
    $supportPassed = ($supportRequired | ForEach-Object {
        "<test-case fullname=`"$_`" result=`"Passed`" />"
    }) -join ''
    foreach ($test in @(
        @{ Xml = '<test-run result="Passed"><test-case fullname="OtherFixture.Test" result="Passed" /></test-run>'; Error = '検出されません' },
        @{ Xml = "<test-run result=`"Passed`"><test-case fullname=`"$($supportRequired[0])`" result=`"Passed`" /></test-run>"; Error = '検出されません' },
        @{ Xml = "<test-run result=`"Passed`">$supportPassed</test-run>".Replace(
            "fullname=`"$($supportRequired[0])`" result=`"Passed`"",
            "fullname=`"$($supportRequired[0])`" result=`"Skipped`""); Error = '成功していません' },
        @{ Xml = "<test-run result=`"Passed`">$supportPassed</test-run>"; Error = '' }
    )) {
        Set-FixtureFile 'unity.xml' $test.Xml
        $failure = ''
        try { Assert-UnitySupportEditModeReport $reportPath } catch { $failure = $_.Exception.Message }
        if (($test.Error -and $failure -notlike "*$($test.Error)*") -or (!$test.Error -and $failure)) {
            throw "Unity補助結果検査の想定と異なります: $failure"
        }
    }

    function Assert-CommonPackages([hashtable]$Manifest, [string[]]$ExpectedTestables) {
        Add-GameCommonPackages $Manifest
        if ($Manifest.dependencies['com.games100.evidence'] -cne 'file:../../../packages/com.games100.evidence' -or
            $Manifest.dependencies['com.games100.unity-support'] -cne 'file:../../../packages/com.games100.unity-support' -or
            $Manifest.dependencies['com.games100.test-support'] -cne 'file:../../../packages/com.games100.test-support') {
            throw '共通パッケージの依存登録が想定と異なります。'
        }
        $actual = @($Manifest['testables'])
        if (($actual -join ',') -cne ($ExpectedTestables -join ',')) {
            throw "共通パッケージの testables が想定と異なります。期待 [$($ExpectedTestables -join ',')]、実際 [$($actual -join ',')]"
        }
    }

    $empty = @{ dependencies = @{} }
    Assert-CommonPackages $empty @('com.games100.evidence', 'com.games100.unity-support', 'com.games100.test-support')
    $evidenceOnly = @{
        dependencies = @{ 'com.games100.evidence' = 'file:../../../packages/com.games100.evidence' }
        testables = @('com.games100.evidence')
    }
    Assert-CommonPackages $evidenceOnly @('com.games100.evidence', 'com.games100.unity-support', 'com.games100.test-support')
    $both = @{
        dependencies = @{
            'com.games100.evidence' = 'file:../../../packages/com.games100.evidence'
            'com.games100.unity-support' = 'file:../../../packages/com.games100.unity-support'
            'com.games100.test-support' = 'file:../../../packages/com.games100.test-support'
        }
        testables = @('com.games100.evidence', 'com.games100.unity-support', 'com.games100.test-support')
    }
    Assert-CommonPackages $both @('com.games100.evidence', 'com.games100.unity-support', 'com.games100.test-support')
    $withOther = @{
        dependencies = @{ 'com.unity.inputsystem' = '1.20.1' }
        testables = @('com.unity.inputsystem')
    }
    Assert-CommonPackages $withOther @('com.unity.inputsystem', 'com.games100.evidence', 'com.games100.unity-support', 'com.games100.test-support')
    $twice = @{ dependencies = @{}; testables = @('com.unity.inputsystem') }
    Add-GameCommonPackages $twice
    $firstDeps = @($twice.dependencies.Keys | Sort-Object) -join ','
    $firstTestables = @($twice['testables']) -join ','
    Add-GameCommonPackages $twice
    if ((@($twice.dependencies.Keys | Sort-Object) -join ',') -cne $firstDeps -or
        (@($twice['testables']) -join ',') -cne $firstTestables -or
        $twice.dependencies['com.games100.evidence'] -cne 'file:../../../packages/com.games100.evidence' -or
        $twice.dependencies['com.games100.unity-support'] -cne 'file:../../../packages/com.games100.unity-support' -or
        $twice.dependencies['com.games100.test-support'] -cne 'file:../../../packages/com.games100.test-support') {
        throw '共通パッケージ登録を2回実行した結果が一致しません。'
    }
    $roundTrip = @{ dependencies = @{}; testables = @('com.unity.inputsystem') }
    Add-GameCommonPackages $roundTrip
    $reloaded = (ConvertTo-Json -InputObject $roundTrip -Depth 8) | ConvertFrom-Json -AsHashtable
    if ($reloaded.dependencies['com.games100.evidence'] -cne 'file:../../../packages/com.games100.evidence' -or
        $reloaded.dependencies['com.games100.unity-support'] -cne 'file:../../../packages/com.games100.unity-support' -or
        $reloaded.dependencies['com.games100.test-support'] -cne 'file:../../../packages/com.games100.test-support' -or
        (@($reloaded['testables']) -join ',') -cne 'com.unity.inputsystem,com.games100.evidence,com.games100.unity-support,com.games100.test-support') {
        throw '共通パッケージ登録を JSON へ書き出して再読込した結果が維持されません。'
    }

    $playFixture = 'Games100.TestSupport.Tests.TestKeyboardTests.'
    $playName = "${playFixture}Hold_PressesSpecifiedKeys"
    foreach ($test in @(
        @{ Xml = '<test-run result="Passed"><test-case fullname="OtherFixture.Test" result="Passed" /></test-run>'; Error = '検出されません' },
        @{ Xml = "<test-run result=`"Passed`"><test-case fullname=`"$playName`" result=`"Skipped`" /></test-run>"; Error = '成功していません' },
        @{ Xml = "<test-run result=`"Passed`"><test-case fullname=`"$playName`" result=`"Failed`" /></test-run>"; Error = '成功していません' },
        @{ Xml = "<test-run result=`"Passed`"><test-case fullname=`"$playName`" result=`"Passed`" /></test-run>"; Error = '' }
    )) {
        Set-FixtureFile 'unity.xml' $test.Xml
        $failure = ''
        try { Assert-TestSupportPlayModeReport $reportPath } catch { $failure = $_.Exception.Message }
        if (($test.Error -and $failure -notlike "*$($test.Error)*") -or (!$test.Error -and $failure)) {
            throw "TestKeyboard結果検査の想定と異なります: $failure"
        }
    }

    $source = Split-Path $PSScriptRoot -Parent
    [void][IO.Directory]::CreateDirectory((Join-Path $root 'build'))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-EvidencePackage.ps1') -Destination (Join-Path $root 'build/Test-EvidencePackage.ps1') -Force
    $registration = Join-Path $root 'build/Test-EvidencePackage.ps1'
    function Assert-RegistrationFailure([string]$Expected) {
        $failure = ''
        try { & $registration -RequireAll } catch { $failure = $_.Exception.Message }
        if ($failure -notlike "*$Expected*") { throw "証跡登録検査の想定と異なります: $failure" }
    }

    [void][IO.Directory]::CreateDirectory((Join-Path $root 'packages'))
    [void][IO.Directory]::CreateDirectory((Join-Path $root 'build'))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DevChecks.ps1') -Destination (Join-Path $root 'build/DevChecks.ps1') -Force
    Assert-RegistrationFailure '証跡パッケージがありません'
    $packageDir = 'packages/com.games100.evidence'
    Copy-Item -LiteralPath (Join-Path $source $packageDir) -Destination (Join-Path $root 'packages') -Recurse
    $templateAsmdef = 'templates/game/Assets/Game/Unity/Game.Unity.asmdef'
    Set-FixtureFile $templateAsmdef (Get-Content -LiteralPath (Join-Path $source $templateAsmdef) -Raw)
    foreach ($name in '001-pong', '002-breakout') {
        foreach ($path in 'Packages/manifest.json', 'Packages/packages-lock.json', 'Assets/Game/Unity/Game.Unity.asmdef') {
            Set-FixtureFile "games/$name/$path" (Get-Content -LiteralPath (Join-Path $source "games/001-pong/$path") -Raw)
        }
    }
    & $registration -RequireAll

    foreach ($test in @(
        @{ Path = "$packageDir/Runtime/Games100.Evidence.asmdef"; From = '"name": "Games100.Evidence"'; To = '"name": "games100.Evidence"'; Error = '証跡 Runtime' },
        @{ Path = "$packageDir/Editor/Games100.Evidence.Editor.asmdef"; From = '"Games100.Evidence"'; To = '"OtherAssembly"'; Error = '証跡 Editor' },
        @{ Path = 'games/001-pong/Packages/manifest.json'; From = 'file:../../../packages/com.games100.evidence'; To = 'file:../../../packages/Com.games100.evidence'; Error = '依存、テスト登録' }
    )) {
        $path = Join-Path $root $test.Path
        $content = [IO.File]::ReadAllText($path)
        if (!$content.Contains($test.From)) { throw "検証用の置換対象がありません: $path" }
        Set-FixtureFile $test.Path ($content.Replace($test.From, $test.To))
        Assert-RegistrationFailure $test.Error
        Set-FixtureFile $test.Path $content
    }
    Remove-Item -LiteralPath (Join-Path $root "$packageDir/Tests/EvidencePublisherTests.cs")
    Assert-RegistrationFailure 'Tests/EvidencePublisherTests.cs'

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-UnitySupportPackage.ps1') -Destination (Join-Path $root 'build/Test-UnitySupportPackage.ps1') -Force
    Copy-Item -LiteralPath (Join-Path $source 'dev.ps1') -Destination (Join-Path $root 'dev.ps1') -Force
    $supportRegistration = Join-Path $root 'build/Test-UnitySupportPackage.ps1'
    function Assert-SupportRegistrationFailure([string]$Expected) {
        $failure = ''
        try { & $supportRegistration -RequireAll } catch { $failure = $_.Exception.Message }
        if ($failure -notlike "*$Expected*") { throw "Unity補助登録検査の想定と異なります: $failure" }
    }

    Assert-SupportRegistrationFailure 'Unity 補助パッケージがありません'
    $supportDir = 'packages/com.games100.unity-support'
    Copy-Item -LiteralPath (Join-Path $source $supportDir) -Destination (Join-Path $root 'packages') -Recurse
    foreach ($name in '001-pong', '002-breakout') {
        Set-FixtureFile "games/$name/Assets/Tests/Unity/Game.Unity.Tests.asmdef" (
            Get-Content -LiteralPath (Join-Path $source 'games/001-pong/Assets/Tests/Unity/Game.Unity.Tests.asmdef') -Raw)
    }
    & $supportRegistration -RequireAll

    foreach ($test in @(
        @{ Path = "$supportDir/Runtime/Games100.UnitySupport.asmdef"; From = '"Games100.Evidence"'; To = '"OtherAssembly"'; Error = 'Runtime' },
        @{ Path = "$supportDir/Runtime/AlwaysLinkAssembly.cs"; From = '[assembly: AlwaysLinkAssembly]'; To = '[assembly: System.Obsolete]'; Error = 'AlwaysLinkAssembly' },
        @{ Path = "$supportDir/Editor/Games100.UnitySupport.Editor.asmdef"; From = '"Editor"'; To = '"StandaloneWindows64"'; Error = 'Editor' },
        @{ Path = 'games/001-pong/Assets/Game/Unity/Game.Unity.asmdef'; From = '"Games100.UnitySupport"'; To = '"OtherAssembly"'; Error = '依存、テスト登録' },
        @{ Path = 'games/001-pong/Packages/manifest.json'; From = 'file:../../../packages/com.games100.unity-support'; To = 'file:../../../packages/Com.games100.unity-support'; Error = '依存、テスト登録' },
        @{ Path = 'games/001-pong/Packages/packages-lock.json'; From = 'file:../../../packages/com.games100.unity-support'; To = 'file:../../../packages/Com.games100.unity-support'; Error = '依存、テスト登録' },
        @{ Path = 'templates/game/Assets/Game/Unity/Game.Unity.asmdef'; From = '"Games100.UnitySupport"'; To = '"OtherAssembly"'; Error = 'テンプレート' }
    )) {
        $path = Join-Path $root $test.Path
        $content = [IO.File]::ReadAllText($path)
        if (!$content.Contains($test.From)) { throw "検証用の置換対象がありません: $path" }
        Set-FixtureFile $test.Path ($content.Replace($test.From, $test.To))
        Assert-SupportRegistrationFailure $test.Error
        Set-FixtureFile $test.Path $content
    }
    $lockPath = 'games/001-pong/Packages/packages-lock.json'
    $lockOriginal = [IO.File]::ReadAllText((Join-Path $root $lockPath))
    function Set-SupportLockDependencies([scriptblock]$Mutate) {
        $lockJson = $lockOriginal | ConvertFrom-Json -AsHashtable
        & $Mutate $lockJson.dependencies['com.games100.unity-support']
        Set-FixtureFile $lockPath ((ConvertTo-Json -InputObject $lockJson -Depth 64) + "`n")
    }
    Set-SupportLockDependencies { param($entry) $entry.dependencies.Remove('com.games100.evidence') }
    Assert-SupportRegistrationFailure 'ロック内依存'
    Set-SupportLockDependencies { param($entry) $entry.dependencies['com.games100.evidence'] = 'file:../wrong-package' }
    Assert-SupportRegistrationFailure 'ロック内依存'
    Set-SupportLockDependencies {
        param($entry)
        $entry.dependencies.Remove('com.games100.evidence')
        $entry.dependencies['Com.games100.evidence'] = 'file:../com.games100.evidence'
    }
    Assert-SupportRegistrationFailure 'ロック内依存'
    Set-SupportLockDependencies { param($entry) $entry.dependencies['com.example.extra'] = '1.0.0' }
    Assert-SupportRegistrationFailure 'ロック内依存'
    Set-FixtureFile $lockPath $lockOriginal

    Set-FixtureFile 'games/001-pong/Assets/Game/Unity/AudioPolicy.cs' 'leftover'
    Assert-SupportRegistrationFailure '複製が残っています'
    Remove-Item -LiteralPath (Join-Path $root 'games/001-pong/Assets/Game/Unity/AudioPolicy.cs')
    Set-FixtureFile 'templates/game/Assets/Game/Unity/WindowsQuitWorkaround.cs' 'leftover'
    Assert-SupportRegistrationFailure '複製が残っています'
    Remove-Item -LiteralPath (Join-Path $root 'templates/game/Assets/Game/Unity/WindowsQuitWorkaround.cs')
    Remove-Item -LiteralPath (Join-Path $root $supportDir) -Recurse -Force
    Assert-SupportRegistrationFailure 'Unity 補助パッケージがありません'

    Copy-Item -LiteralPath (Join-Path $source $supportDir) -Destination (Join-Path $root 'packages') -Recurse
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-TestSupportPackage.ps1') -Destination (Join-Path $root 'build/Test-TestSupportPackage.ps1') -Force
    $testRegistration = Join-Path $root 'build/Test-TestSupportPackage.ps1'
    function Assert-TestSupportRegistrationFailure([string]$Expected) {
        $failure = ''
        try { & $testRegistration -RequireAll } catch { $failure = $_.Exception.Message }
        if ($failure -notlike "*$Expected*") { throw "テスト補助登録検査の想定と異なります: $failure" }
    }

    Assert-TestSupportRegistrationFailure 'テスト補助パッケージがありません'
    $testDir = 'packages/com.games100.test-support'
    Copy-Item -LiteralPath (Join-Path $source $testDir) -Destination (Join-Path $root 'packages') -Recurse
    $templateTestAsmdef = 'templates/game/Assets/Tests/Unity/Game.Unity.Tests.asmdef'
    Set-FixtureFile $templateTestAsmdef (Get-Content -LiteralPath (Join-Path $source $templateTestAsmdef) -Raw)
    foreach ($relative in 'Assets/Game/Core/Game.Core.asmdef', 'Assets/Game/App/Game.App.asmdef') {
        Set-FixtureFile "templates/game/$relative" (Get-Content -LiteralPath (Join-Path $source "templates/game/$relative") -Raw)
    }
    foreach ($name in '001-pong', '002-breakout') {
        foreach ($path in 'Packages/manifest.json', 'Packages/packages-lock.json', 'Assets/Tests/Unity/Game.Unity.Tests.asmdef',
            'Assets/Game/Core/Game.Core.asmdef', 'Assets/Game/App/Game.App.asmdef', 'Assets/Game/Unity/Game.Unity.asmdef',
            'Assets/Game/Unity/Editor/Game.Unity.Editor.asmdef') {
            Set-FixtureFile "games/$name/$path" (Get-Content -LiteralPath (Join-Path $source "games/001-pong/$path") -Raw)
        }
    }
    & $testRegistration -RequireAll

    foreach ($test in @(
        @{ Path = "$testDir/Runtime/Games100.TestSupport.asmdef"; From = '"Unity.InputSystem"'; To = '"OtherAssembly"'; Error = 'Runtime' },
        @{ Path = "$testDir/Runtime/Games100.TestSupport.asmdef"; From = '"UNITY_INCLUDE_TESTS"'; To = '"UNITY_EDITOR"'; Error = 'Runtime' },
        @{ Path = 'games/001-pong/Assets/Tests/Unity/Game.Unity.Tests.asmdef'; From = '"Games100.TestSupport"'; To = '"OtherAssembly"'; Error = '依存、テスト登録' },
        @{ Path = 'games/001-pong/Assets/Game/Unity/Game.Unity.asmdef'; From = '"Games100.UnitySupport"'; To = '"Games100.TestSupport"'; Error = '本番 asmdef' },
        @{ Path = 'games/001-pong/Assets/Game/Unity/Game.Unity.asmdef'; From = '"Games100.UnitySupport"'; To = '"GUID:6f3c0e49a1d24b8c93e5f7a9b4c0d268"'; Error = '本番 asmdef' },
        @{ Path = 'games/001-pong/Assets/Game/Unity/Editor/Game.Unity.Editor.asmdef'; From = '"Game.Unity"'; To = '"Games100.TestSupport"'; Error = '本番 asmdef' },
        @{ Path = 'games/001-pong/Packages/manifest.json'; From = 'file:../../../packages/com.games100.test-support'; To = 'file:../../../packages/Com.games100.test-support'; Error = '依存、テスト登録' },
        @{ Path = 'games/001-pong/Packages/packages-lock.json'; From = 'file:../../../packages/com.games100.test-support'; To = 'file:../../../packages/Com.games100.test-support'; Error = '依存、テスト登録' },
        @{ Path = 'templates/game/Assets/Tests/Unity/Game.Unity.Tests.asmdef'; From = '"Games100.TestSupport"'; To = '"OtherAssembly"'; Error = 'テンプレート' }
    )) {
        $path = Join-Path $root $test.Path
        $content = [IO.File]::ReadAllText($path)
        if (!$content.Contains($test.From)) { throw "検証用の置換対象がありません: $path" }
        Set-FixtureFile $test.Path ($content.Replace($test.From, $test.To))
        Assert-TestSupportRegistrationFailure $test.Error
        Set-FixtureFile $test.Path $content
    }
    $manifestPath = 'games/001-pong/Packages/manifest.json'
    $manifestOriginal = [IO.File]::ReadAllText((Join-Path $root $manifestPath))
    $manifestJson = $manifestOriginal | ConvertFrom-Json -AsHashtable
    $manifestJson['testables'] = @($manifestJson['testables'] | Where-Object { $_ -cne 'com.games100.test-support' })
    Set-FixtureFile $manifestPath ((ConvertTo-Json -InputObject $manifestJson -Depth 64) + "`n")
    Assert-TestSupportRegistrationFailure '依存、テスト登録'
    Set-FixtureFile $manifestPath $manifestOriginal
    $manifestJson = $manifestOriginal | ConvertFrom-Json -AsHashtable
    $manifestJson.dependencies.Remove('com.unity.inputsystem')
    Set-FixtureFile $manifestPath ((ConvertTo-Json -InputObject $manifestJson -Depth 64) + "`n")
    Assert-TestSupportRegistrationFailure 'Input System'
    Set-FixtureFile $manifestPath $manifestOriginal

    Remove-Item -LiteralPath (Join-Path $root "$testDir/Runtime/TestKeyboard.cs")
    Assert-TestSupportRegistrationFailure 'Runtime/TestKeyboard.cs'
    Copy-Item -LiteralPath (Join-Path $source "$testDir/Runtime/TestKeyboard.cs") -Destination (Join-Path $root "$testDir/Runtime/TestKeyboard.cs")
    Set-FixtureFile 'games/001-pong/Assets/Tests/Unity/TestKeyboard.cs' 'leftover'
    Assert-TestSupportRegistrationFailure '複製が残っています'
    Remove-Item -LiteralPath (Join-Path $root 'games/001-pong/Assets/Tests/Unity/TestKeyboard.cs')
    Set-FixtureFile 'templates/game/Assets/Tests/Unity/TestKeyboard.cs' 'leftover'
    Assert-TestSupportRegistrationFailure '複製が残っています'
    Remove-Item -LiteralPath (Join-Path $root 'templates/game/Assets/Tests/Unity/TestKeyboard.cs')
    Remove-Item -LiteralPath (Join-Path $root $testDir) -Recurse -Force
    Assert-TestSupportRegistrationFailure 'テスト補助パッケージがありません'
    Write-Host '差分選定、撮影、証跡登録とUnity結果の回帰テストが成功しました。'

} finally {
    # 直前に作成した、TEMP 直下の専用ディレクトリだけを削除する。
    $resolved = (Resolve-Path -LiteralPath $root).Path
    $temp = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path)
    if ([IO.Path]::GetDirectoryName($resolved) -eq $temp -and
        [IO.Path]::GetFileName($resolved).StartsWith('games100-dev-checks-')) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
