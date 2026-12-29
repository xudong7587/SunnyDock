[CmdletBinding()]
param(
    [switch]$Offline,
    [switch]$SkipTools,
    [switch]$Tests,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
if (!$OutDir) { $OutDir = Join-Path $PSScriptRoot 'dist' }
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'src'
$buildTools = Join-Path $source 'build.ps1'
$dist = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$cargo = (Get-Command cargo.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$options = @('--release', '--locked')
if ($Offline) { $options += '--offline' }

# Interpret a relative target directory against the caller's working
# directory before changing location. Leave the toolchain choice to Cargo.
$originalTarget = $env:CARGO_TARGET_DIR
$originalFlags = $env:CARGO_ENCODED_RUSTFLAGS
$cargoSource = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $env:USERPROFILE '.cargo' }
$registry = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($cargoSource)
$target = Join-Path $PSScriptRoot 'target'
if ($originalTarget) {
    $target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($originalTarget)
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $env:CARGO_TARGET_DIR = $target
    # Cargo embeds dependency panic locations even in stripped executables.
    # Keep developer paths out of public binaries, including paths with spaces.
    $flags = @()
    if ($originalFlags) { $flags += $originalFlags }
    elseif ($env:RUSTFLAGS) { $flags += $env:RUSTFLAGS.Trim() -split '\s+' }
    $flags += @("--remap-path-prefix=$registry=/cargo","--remap-path-prefix=$target=/target","--remap-path-prefix=$root=/SunnyDock")
    $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]31
    if ($Tests) {
        & $cargo test @options
        if ($LASTEXITCODE -ne 0) { throw "SunnyDock native tests failed ($LASTEXITCODE)" }
    }
    & $cargo build @options
    if ($LASTEXITCODE -ne 0) { throw "SunnyDock native compilation failed ($LASTEXITCODE)" }
    if ($env:CARGO_BUILD_TARGET) {
        $target = Join-Path $target $env:CARGO_BUILD_TARGET
    }
    $native = Join-Path $target 'release\sunnydock-native.exe'
    if (-not (Test-Path -LiteralPath $native -PathType Leaf)) {
        throw "Missing native executable: $native"
    }
    if (-not $SkipTools) {
        & $buildTools
        $libraries = @(& $buildTools -WebView2Files)
        $tools = Join-Path $source 'SunnyDock.exe'
        if (-not (Test-Path -LiteralPath $tools -PathType Leaf)) {
            throw "Missing tools executable: $tools"
        }
    }

    New-Item -Path $dist -ItemType Directory -Force | Out-Null
    if (-not $SkipTools) {
        $webview = Join-Path $dist 'webview2'
        New-Item -Path $webview -ItemType Directory -Force | Out-Null
        foreach ($library in $libraries) {
            Copy-Item -LiteralPath $library -Destination $webview -Force
        }
        Copy-Item -LiteralPath $tools -Destination (Join-Path $dist 'SunnyDock.Tools.exe') -Force
    }
    $app = Join-Path $dist 'SunnyDock.exe'
    Copy-Item -LiteralPath $native -Destination $app -Force
    if (-not $SkipTools) {
        # Use the same .NET Framework compiler as src/build.ps1. A separate STA
        # process can render WPF artwork even when the caller is PowerShell 7.
        $fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
        $resourceTool = Join-Path $target 'SunnyDock.Resources.exe'
        $resourceSource = Join-Path $PSScriptRoot 'Resources.cs'
        $refs = @('WindowsBase','PresentationCore','PresentationFramework') |
            ForEach-Object { "/r:$fx\WPF\$_.dll" }
        & "$fx\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ @refs "/r:$fx\System.Xaml.dll" "/out:$resourceTool" $resourceSource
        if ($LASTEXITCODE -ne 0) { throw 'Resource tool compilation failed' }
        & $resourceTool $tools $app
        if ($LASTEXITCODE -ne 0) { throw 'Native version or icon verification failed' }
    }
    Write-Output $app
} finally {
    $env:CARGO_ENCODED_RUSTFLAGS = $originalFlags
    $env:CARGO_TARGET_DIR = $originalTarget
    Pop-Location
}
