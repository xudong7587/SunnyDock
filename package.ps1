$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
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
& .\src\build.ps1
Set-Location -LiteralPath $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$payload=Join-Path $PSScriptRoot 'payload.zip'
$zip=[IO.Compression.ZipArchive]::new([IO.File]::Create($payload),[IO.Compression.ZipArchiveMode]::Create)
try {
 $files=Get-ChildItem src\SunnyDock.exe,src\webview2\*,icons\index.json,icons\LICENSE.txt,LICENSE*,README.md,src\studio-web\appearance\*.txt -File
 foreach($file in ($files + $artwork)){
    $name=$file.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/') -replace '^src/',''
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

