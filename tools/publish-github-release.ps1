<#
.SYNOPSIS
Builds an obfuscated PMshield Windows x64 release, creates a ZIP and publishes a GitHub Release.

.DESCRIPTION
This script is intentionally explicit about destructive operations:
- It builds into a staging directory first.
- It replaces publish\PMshield-win-x64 only after validation succeeds.
- It creates/pushes the Git tag only after the release package is valid.
- It never stores a GitHub token in the repository.

Authentication is handled by GitHub CLI when available:
    gh auth login

Alternatively set GITHUB_TOKEN or GH_TOKEN in the environment before running this script.

.EXAMPLE
.\tools\publish-github-release.ps1 -Version 0.5.1 -Tag v0.5.1

.EXAMPLE
.\tools\publish-github-release.ps1 -SkipGitTag -SkipPush

.NOTES
Requires:
- .NET SDK available through DOTNET_ROOT or on PATH.
- Obfuscar 2.2.49 console executable.
- Git.
- GitHub CLI (recommended) or GITHUB_TOKEN/GH_TOKEN.
#>

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$Version,
    [string]$Tag,
    [string]$ReleaseNotes,
    [string]$DotnetPath = 'dotnet',
    [string]$ObfuscarPath = (Join-Path $env:LOCALAPPDATA 'Temp\opencode\obfuscar\tool49\obfuscar.console.exe'),
    [string]$PublishDirectory,
    [string]$DistDirectory,
    [switch]$SkipBuild,
    [switch]$SkipGitTag,
    [switch]$SkipPush,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ([string]::IsNullOrWhiteSpace($PublishDirectory)) {
    $PublishDirectory = Join-Path $PSScriptRoot '..\publish\PMshield-win-x64'
}
if ([string]::IsNullOrWhiteSpace($DistDirectory)) {
    $DistDirectory = Join-Path $PSScriptRoot '..\dist'
}

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repoRoot 'src\PMshield.App\PMshield.App.csproj'
$csproj = [xml](Get-Content -LiteralPath $projectPath -Raw)
$propertyGroups = @($csproj.Project.PropertyGroup)
if ($propertyGroups.Count -eq 0) { throw "Could not find PropertyGroup in $projectPath." }
$versionProperty = $propertyGroups[0].Version
if (-not $versionProperty) { throw "Could not read <Version> from $projectPath." }

if ([string]::IsNullOrWhiteSpace($Version)) { $Version = [string]$versionProperty }
if ([string]::IsNullOrWhiteSpace($Tag)) { $Tag = "v$Version" }

if ($Version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw "Invalid version '$Version'. Use a semantic version such as 0.5.1 or 0.5.1-preview.1."
}

$publishPath = [IO.Path]::GetFullPath($PublishDirectory)
$distPath = [IO.Path]::GetFullPath($DistDirectory)
$obfuscarPath = [IO.Path]::GetFullPath($ObfuscarPath)
$stagingPath = Join-Path ([IO.Path]::GetTempPath()) "pmshield-release-$Version-$([Guid]::NewGuid().ToString('N'))"
$zipPath = Join-Path $distPath "PMshield-$Version-win-x64.zip"
$checksumPath = "$zipPath.sha256"
$expectedBackendCount = 34

function Invoke-Native {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList,
        [switch] $IgnoreExitCode
    )

    Write-Host ">>> $FilePath $($ArgumentList -join ' ')"
    & $FilePath @ArgumentList
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0 -and -not $IgnoreExitCode) {
        throw "Command failed with exit code $exitCode : $FilePath"
    }
    return $exitCode
}

function Get-GitOutput {
    param(
        [Parameter(Mandatory)] [string[]] $ArgumentList
    )

    $output = & git @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "git $($ArgumentList -join ' ') failed with exit code $LASTEXITCODE"
    }
    return @($output | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Stop-PmshieldProcesses {
    Get-Process -Name PMshield -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Warning "Stopping running PMshield process $($_.Id)."
        $_.Kill()
    }
}

function Test-ReleaseDirectory {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath (Join-Path $Path 'PMshield.exe'))) { throw "Missing PMshield.exe in $Path." }
    if (-not (Test-Path -LiteralPath (Join-Path $Path 'PMshield.dll'))) { throw "Missing PMshield.dll in $Path." }
    $backendFiles = @(Get-ChildItem -LiteralPath (Join-Path $Path 'Backend') -File -Recurse -ErrorAction Stop)
    if ($backendFiles.Count -ne $expectedBackendCount) {
        throw "Expected $expectedBackendCount Backend files, found $($backendFiles.Count)."
    }
}

function New-ReleaseChecksum {
    param(
        [Parameter(Mandatory)] [string] $ArchivePath,
        [Parameter(Mandatory)] [string] $OutputPath
    )

    $hash = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $name = [IO.Path]::GetFileName($ArchivePath)
    [IO.File]::WriteAllText($OutputPath, "$hash  $name`n", [Text.UTF8Encoding]::new($false))
    return $hash
}

function Invoke-GitHubRelease {
    param(
        [Parameter(Mandatory)] [string] $TagName,
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $Body,
        [Parameter(Mandatory)] [string[]] $AssetPaths,
        [switch] $Prerelease
    )

    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if ($gh) {
        $ghArgs = @(
            'release', 'create', $TagName,
            '--title', $Name,
            '--notes-file', $Body,
            '--latest'
        )
        if ($Prerelease) { $ghArgs += '--prerelease' }
        $ghArgs += $AssetPaths
        Invoke-Native -FilePath $gh.Source -ArgumentList $ghArgs | Out-Null
        return
    }

    $token = $env:GITHUB_TOKEN
    if ([string]::IsNullOrWhiteSpace($token)) { $token = $env:GH_TOKEN }
    if ([string]::IsNullOrWhiteSpace($token)) {
        throw 'GitHub CLI was not found. Install gh and run "gh auth login", or set GITHUB_TOKEN/GH_TOKEN.'
    }

    $ownerRepo = 'phongnv150696/PMshield'
    $headers = @{
        Authorization = "Bearer $token"
        Accept = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
        'User-Agent' = 'PMshield-release-script'
    }
    $releaseBody = @{ tag_name = $TagName; name = $Name; body = $Body; draft = $false; prerelease = [bool]$Prerelease } | ConvertTo-Json
    $release = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$ownerRepo/releases" -Headers $headers -ContentType 'application/json' -Body $releaseBody
    foreach ($asset in $AssetPaths) {
        $uri = "https://uploads.github.com/repos/$ownerRepo/releases/$($release.id)/assets?name=$([uri]::EscapeDataString([IO.Path]::GetFileName($asset)))"
        Invoke-Native -FilePath 'curl.exe' -ArgumentList @(
            '-L', '-sS', '-f',
            '-H', "Authorization: Bearer $token",
            '-H', 'Accept: application/vnd.github+json',
            '-H', 'Content-Type: application/octet-stream',
            '--upload-file', $asset,
            $uri
        ) | Out-Null
    }
}

if (-not $SkipBuild) {
    if (-not (Test-Path -LiteralPath $obfuscarPath)) {
        throw "Obfuscar was not found at '$obfuscarPath'. Install Obfuscar.GlobalTool 2.2.49 or pass -ObfuscarPath."
    }
    if (-not $env:DOTNET_ROOT) {
        throw 'DOTNET_ROOT is not set. Set it to the .NET SDK root, for example D:\PMshield-dotnet-sdk.'
    }

    New-Item -ItemType Directory -Force -Path $stagingPath | Out-Null
    try {
        Invoke-Native -FilePath $DotnetPath -ArgumentList @(
            'publish', $projectPath,
            '-c', 'Release',
            '-r', 'win-x64',
            '--self-contained', 'true',
            '-p:PublishSingleFile=false',
            '-p:IncludeNativeLibrariesForSelfExtract=true',
            '-o', $stagingPath,
            '--nologo',
            '-v:minimal'
        )

        $windowsDesktopRef = Join-Path $env:DOTNET_ROOT 'packs\Microsoft.WindowsDesktop.App.Ref\8.0.34\ref\net8.0'
        $coreRef = Join-Path $env:DOTNET_ROOT 'packs\Microsoft.NETCore.App.Ref\8.0.34\ref\net8.0'
        $obfOut = Join-Path $stagingPath 'obfuscated'
        $obfConfig = Join-Path $stagingPath 'obfuscar.xml'
        @"
<?xml version="1.0" encoding="utf-8"?>
<Obfuscator>
  <Var name="InPath" value="$stagingPath" />
  <Var name="OutPath" value="$obfOut" />
  <Var name="KeepPublicApi" value="true" />
  <Var name="HidePrivateApi" value="true" />
  <Var name="RenameProperties" value="false" />
  <Var name="RenameEvents" value="false" />
  <Var name="HideStrings" value="true" />
  <Var name="ReuseNames" value="false" />
  <Var name="UseUnicodeNames" value="false" />
  <Var name="SuppressIldasm" value="true" />
  <Var name="SkipGenerated" value="true" />
  <Var name="LogFile" value="$stagingPath\obfuscar.log" />
  <AssemblySearchPath path="$stagingPath" />
  <AssemblySearchPath path="$windowsDesktopRef" />
  <AssemblySearchPath path="$coreRef" />
  <Module file="$stagingPath\PMshield.dll" />
</Obfuscator>
"@ | Set-Content -LiteralPath $obfConfig -Encoding utf8

        Invoke-Native -FilePath $obfuscarPath -ArgumentList @('-v:m', $obfConfig)
        Copy-Item -LiteralPath (Join-Path $obfOut 'PMshield.dll') -Destination (Join-Path $stagingPath 'PMshield.dll') -Force
        Remove-Item -LiteralPath $obfOut -Recurse -Force
        Remove-Item -LiteralPath $obfConfig, (Join-Path $stagingPath 'obfuscar.log') -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $stagingPath 'PMshield.pdb') -Force -ErrorAction SilentlyContinue
        Test-ReleaseDirectory -Path $stagingPath

        if ($PSCmdlet.ShouldProcess($publishPath, 'Replace validated release output')) {
            Stop-PmshieldProcesses
            if (Test-Path -LiteralPath $publishPath) {
                Remove-Item -LiteralPath $publishPath -Recurse -Force
            }
            Move-Item -LiteralPath $stagingPath -Destination $publishPath
        }
    }
    finally {
        if (Test-Path -LiteralPath $stagingPath) {
            Remove-Item -LiteralPath $stagingPath -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

if (-not (Test-Path -LiteralPath $publishPath)) {
    throw "Release output does not exist: $publishPath. Run without -SkipBuild first."
}
Test-ReleaseDirectory -Path $publishPath

if ($PSCmdlet.ShouldProcess($distPath, 'Create release distribution directory')) {
    New-Item -ItemType Directory -Force -Path $distPath | Out-Null
}
if ((Test-Path -LiteralPath $zipPath) -and -not $Force) {
    throw "Archive already exists: $zipPath. Use -Force to replace it."
}
if ($PSCmdlet.ShouldProcess($zipPath, 'Remove existing release ZIP')) {
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    if (Test-Path -LiteralPath $checksumPath) { Remove-Item -LiteralPath $checksumPath -Force }
}

if ($PSCmdlet.ShouldProcess($zipPath, 'Create release ZIP')) {
    Write-Host "Creating $zipPath"
    Compress-Archive -LiteralPath (Join-Path $publishPath '*') -DestinationPath $zipPath -CompressionLevel Optimal -Force
    $hash = New-ReleaseChecksum -ArchivePath $zipPath -OutputPath $checksumPath
    Write-Host "SHA256: $hash"
}
else {
    $hash = 'DRY-RUN'
}

if ([string]::IsNullOrWhiteSpace($ReleaseNotes)) {
    $ReleaseNotes = @"
PMshield $Version for Windows x64

- Self-contained .NET Windows x64 release
- Obfuscated PMshield.dll
- Includes complete Backend directory
- SHA256 checksum included
"@
}
$notesFile = Join-Path $distPath "PMshield-$Version-release-notes.txt"
if ($PSCmdlet.ShouldProcess($notesFile, 'Write GitHub release notes')) {
    [IO.File]::WriteAllText($notesFile, $ReleaseNotes, [Text.UTF8Encoding]::new($false))
}

if (-not $SkipGitTag) {
    if ($PSCmdlet.ShouldProcess("Git tag $Tag", 'Create and push tag')) {
        $existingTags = @(Get-GitOutput -ArgumentList @('tag', '--list', $Tag))
        if ($existingTags -contains $Tag) {
            Write-Warning "Tag $Tag already exists locally."
        }
        else {
            Invoke-Native -FilePath 'git' -ArgumentList @('tag', '-a', $Tag, '-m', "PMshield $Version") | Out-Null
        }
        if (-not $SkipPush) {
            Invoke-Native -FilePath 'git' -ArgumentList @('push', 'origin', $Tag) | Out-Null
        }
    }
}

if ($PSCmdlet.ShouldProcess("GitHub Release $Tag", 'Create release and upload assets')) {
    Invoke-GitHubRelease -TagName $Tag -Name "PMshield $Version" -Body $notesFile -AssetPaths @($zipPath, $checksumPath) -Prerelease:($Version -match '-')
}

Write-Host ''
Write-Host 'Release package ready:'
Write-Host "  ZIP:      $zipPath"
Write-Host "  Checksum: $checksumPath"
Write-Host "  Tag:      $Tag"
Write-Host "  SHA256:   $hash"
