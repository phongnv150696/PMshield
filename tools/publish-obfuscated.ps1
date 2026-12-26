param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\publish\PMshield-win-x64'),
    [string]$DotnetPath = 'dotnet',
    [string]$ObfuscarPath = (Join-Path $env:LOCALAPPDATA 'Temp\opencode\obfuscar\tool49\obfuscar.console.exe')
)

$ErrorActionPreference = 'Stop'

$projectPath = Join-Path $PSScriptRoot '..\src\PMshield.App\PMshield.App.csproj'
$outputPath = [IO.Path]::GetFullPath($OutputPath)
$obfuscarPath = [IO.Path]::GetFullPath($ObfuscarPath)
$configPath = Join-Path $outputPath 'obfuscar.xml'
$obfuscatedPath = Join-Path $outputPath 'obfuscated'
$windowsDesktopRef = Join-Path $env:DOTNET_ROOT 'packs\Microsoft.WindowsDesktop.App.Ref\8.0.34\ref\net8.0'
$coreRef = Join-Path $env:DOTNET_ROOT 'packs\Microsoft.NETCore.App.Ref\8.0.34\ref\net8.0'

if (-not (Test-Path $obfuscarPath)) {
    throw "Obfuscar was not found at '$obfuscarPath'. Pass -ObfuscarPath with the installed obfuscar.console.exe path."
}

Remove-Item $outputPath -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $outputPath | Out-Null

& $DotnetPath publish $projectPath -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $outputPath --nologo -v:minimal
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path (Join-Path $outputPath 'PMshield.dll'))) {
    throw "The publish output does not contain PMshield.dll."
}

@"
<?xml version="1.0" encoding="utf-8"?>
<Obfuscator>
  <Var name="InPath" value="$outputPath" />
  <Var name="OutPath" value="$obfuscatedPath" />
  <Var name="KeepPublicApi" value="true" />
  <Var name="HidePrivateApi" value="true" />
  <Var name="RenameProperties" value="false" />
  <Var name="RenameEvents" value="false" />
  <Var name="HideStrings" value="true" />
  <Var name="ReuseNames" value="false" />
  <Var name="UseUnicodeNames" value="false" />
  <Var name="SuppressIldasm" value="true" />
  <Var name="SkipGenerated" value="true" />
  <Var name="LogFile" value="$outputPath\obfuscar.log" />
  <AssemblySearchPath path="$outputPath" />
  <AssemblySearchPath path="$windowsDesktopRef" />
  <AssemblySearchPath path="$coreRef" />
  <Module file="$outputPath\PMshield.dll" />
</Obfuscator>
"@ | Set-Content -Path $configPath -Encoding utf8

& $obfuscarPath -v:m $configPath
if ($LASTEXITCODE -ne 0) {
    throw "Obfuscar failed with exit code $LASTEXITCODE."
}

Copy-Item (Join-Path $obfuscatedPath 'PMshield.dll') (Join-Path $outputPath 'PMshield.dll') -Force
Remove-Item $obfuscatedPath -Recurse -Force
Remove-Item $configPath -Force
Remove-Item (Join-Path $outputPath 'obfuscar.log') -Force -ErrorAction SilentlyContinue

$backendCount = (Get-ChildItem (Join-Path $outputPath 'Backend') -Recurse -File | Measure-Object).Count
if ($backendCount -ne 34) {
    throw "Expected 34 Backend files, found $backendCount."
}

Write-Host "Published obfuscated PMshield to $outputPath"
Write-Host "Backend files: $backendCount"
