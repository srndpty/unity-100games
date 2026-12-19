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
    Write-Host '差分選定と撮影の回帰テストが成功しました。'
} finally {
    # 直前に作成した、TEMP 直下の専用ディレクトリだけを削除する。
    $resolved = (Resolve-Path -LiteralPath $root).Path
    $temp = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path)
    if ([IO.Path]::GetDirectoryName($resolved) -eq $temp -and
        [IO.Path]::GetFileName($resolved).StartsWith('games100-dev-checks-')) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
