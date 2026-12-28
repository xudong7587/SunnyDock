param([switch]$Offline,[switch]$Tests)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
# Ship only artwork selected by the portable default theme. Personal
# alternatives and unused historical assets are never distribution inputs.
$index=Get-Content -LiteralPath 'icons\index.json' -Encoding UTF8 -Raw | ConvertFrom-Json
$artwork=foreach($name in ($index.PSObject.Properties.Value | Sort-Object -Unique)){
    if($name -notmatch '^sunny-([a-f0-9]{64})\.png$'){throw 'Invalid bundled icon name'}
    $digest=$Matches[1]
    $file=Get-Item -LiteralPath (Join-Path 'icons' $name)
    if((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $digest){throw "Icon hash mismatch: $name"}
    $file
}
if(!$artwork){throw 'No bundled artwork'}
& .\native\build.ps1 -Offline:$Offline -Tests:$Tests | Out-Host
# Only include the release binaries. The build directory can also contain
# diagnostics, local test renders and other files from a previous build.
$files=@(Get-Item -LiteralPath @(
 'native\dist\SunnyDock.exe',
 'native\dist\SunnyDock.Tools.exe',
 'native\dist\webview2\Microsoft.Web.WebView2.Core.dll',
 'native\dist\webview2\Microsoft.Web.WebView2.Wpf.dll',
 'native\dist\webview2\WebView2Loader.dll',
 'src\webview2\LICENSE.txt','src\webview2\NOTICE.txt',
 'icons\index.json','icons\LICENSE.txt','LICENSE','README.md',
 'src\studio-web\appearance\liquid-glass-LICENSE.txt',
 'src\studio-web\appearance\liquid-glass-NOTICE.txt'
))
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$payload=Join-Path $PSScriptRoot 'payload.zip'
$zip=[IO.Compression.ZipArchive]::new([IO.File]::Create($payload),[IO.Compression.ZipArchiveMode]::Create)
try {
 foreach($file in ($files + $artwork)){
    if($file.PSIsContainer -or !$file.Length){throw "Empty or invalid file: $file"}
    $name=$file.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/') -replace '^(native/dist|src)/',''
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$name,[IO.Compression.CompressionLevel]::Fastest)
 }
}finally{$zip.Dispose()}
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -Type Directory -Force release|Out-Null
& "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /win32manifest:src\app.manifest /resource:payload.zip,payload /out:release\SunnyDock-Setup-x64.exe setup\Setup.cs
if($LASTEXITCODE -ne 0){throw 'Installer compilation failed'}
$hash=(Get-FileHash release\SunnyDock-Setup-x64.exe).Hash.ToLower()
"$hash  SunnyDock-Setup-x64.exe"|Set-Content release\SHA256SUMS.txt -Encoding ASCII
Write-Output $hash
}finally{Pop-Location}

