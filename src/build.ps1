param([switch]$WebView2Files,[switch]$Checks)
$ErrorActionPreference='Stop'
# Microsoft.Web.WebView2 1.0.2792.45 (.NET Framework, x64).
# The installer uses the same pin before stopping the running Dock.
$sdk=[ordered]@{
 'Microsoft.Web.WebView2.Core.dll'='A5878DEC68BA65280D0BB450B1029DAD9BB380B9F24CDAC4503EE6A919581E56'
 'Microsoft.Web.WebView2.Wpf.dll'='BDF97EF62B93A0599973CE28AA300B74D0407C51C9F9067A97723366EA0C81D4'
 'WebView2Loader.dll'='9468470D6A4D11179EC179183D130465A380E0DEDFDBE1FC2AB404C86C45A85E'
}
$libraries=foreach($name in $sdk.Keys){
 $path=Join-Path $PSScriptRoot "webview2\$name"
 if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $sdk[$name]){
  throw "WebView2 SDK 1.0.2792.45 checksum mismatch: $name"
 }
 $path
}
if($WebView2Files){$libraries;return}
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$interop=New-Item -ItemType Directory -Path "$PSScriptRoot\obj" -Force
Push-Location -LiteralPath $interop.FullName
try {
    & "$fx\csc.exe" /nologo /platform:x64 /out:BuildAutomation.exe "$PSScriptRoot\..\tools\BuildAutomation.cs"
    if($LASTEXITCODE){throw 'UI Automation type importer compilation failed'}
    & .\BuildAutomation.exe
    if($LASTEXITCODE){throw 'UI Automation type import failed'}
} finally { Pop-Location }
$refs=@('System.Drawing','System.Windows.Forms','System.Web.Extensions','System.Xaml','System.Core','System','System.Xml','System.Management','System.Security') | ForEach-Object {"/r:$fx\$_.dll"}
$refs+=@('WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes') | ForEach-Object {"/r:$fx\WPF\$_.dll"}
$refs+=@('System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object {"/r:$fx\$_.dll"}
$refs+=@('Windows.Devices','Windows.Foundation') | ForEach-Object {"/r:$env:windir\System32\WinMetadata\$_.winmd"}
$refs+=$libraries | Where-Object { [IO.Path]::GetFileName($_) -ne 'WebView2Loader.dll' } | ForEach-Object {"/r:$_"}
$refs+="/link:$PSScriptRoot\obj\TrayAutomation.dll"
$files=Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Select-Object -ExpandProperty FullName
$web=Join-Path $PSScriptRoot 'studio-web'
foreach($entry in (Get-ChildItem -LiteralPath $web -File -Recurse)){
 $name=$entry.FullName.Substring($web.Length+1).Replace('\','/')
 if($entry.Extension -in '.js','.css','.svg','.html','.json','.txt','.png'){$refs+="/resource:$($entry.FullName),page/$name"}
}
$target=@('/target:winexe','/out:SunnyDock.exe')
if($Checks){
 $tests=Join-Path (Split-Path $PSScriptRoot) 'tests'
 $out=New-Item -Path "$tests\bin" -ItemType Directory -Force
 $files+=Get-ChildItem -LiteralPath $tests -Filter '*.cs' | Select-Object -ExpandProperty FullName
 $target=@('/target:exe','/main:DockChecks',"/out:$($out.FullName)\DockChecks.exe")
}
& "$fx\csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /win32manifest:app.manifest @target @refs @files
if($LASTEXITCODE -ne 0){ throw "Compilation failed" }
