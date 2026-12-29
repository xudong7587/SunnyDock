#requires -Version 5.1
param(
    [Parameter(Mandatory=$true)][string]$ThemeName,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Profile = (Join-Path $env:LOCALAPPDATA 'SunnyDock'),
    [switch]$SkipReleaseTools,
    [switch]$OmitPrompts,
    [string]$WebPEncoder,
    [ValidateRange(1,100)][int]$WebPQuality=96
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem,System.Drawing
$utf=[Text.UTF8Encoding]::new($false,$true)
$sha=[Security.Cryptography.SHA256]::Create()
function Get-NameHash([string]$Name) {
    [BitConverter]::ToString($sha.ComputeHash($utf.GetBytes($Name))).Replace('-','').ToLowerInvariant()
}
function Confirm-PublicText([string]$Text){
    if ($Text -match '(?i)([a-z]:[\\/]|\\\\|[\\/]users[\\/]|[\\/]appdata[\\/]|[^\s@]+@[^\s@]+\.[a-z]+|https?://|sk-[\w-]{16,}|gh[pousr]_[\w-]{16,}|github_pat_|BEGIN .+PRIVATE KEY|Bearer\s+\S{8,}|(?:password|api[_ -]?key|access[_ -]?token)\s*[:=])'){
        throw 'A public field contains a possible path or private value. Review the selected theme.'
    }
}
function Get-MenuAliases {
    # Distinct programs often have the same uninstaller filename. Use the
    # exact shell aliases already in StartPrograms, never the machine path.
    $map=@{}
    $shell=New-Object -ComObject Shell.Application
    try{
        $folder=$shell.NameSpace('shell:AppsFolder')
        foreach($entry in $folder.Items()){
            $target=[string]$entry.ExtendedProperty('System.Link.TargetParsingPath')
            $id=[string]$entry.Path
            if($target -and $id -and $id -notmatch '[:/]' -and $id -notmatch '^\\'){
                $map[$target]='shell:appsfolder\'+$id.ToLowerInvariant()
            }
        }
    }finally{[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)}
    $map
}
function Write-PackageIcon([string]$Image,[string]$Destination){
    # Embed the series' own SunnyDock icon in Explorer when available.
    $source=[Drawing.Image]::FromFile($Image)
    $writer=[IO.BinaryWriter]::new([IO.File]::Create($Destination))
    try{
        $sizes=@(16,32,48,256)
        $bitmaps=@()
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Count)
        $offset=6+16*$sizes.Count
        foreach($size in $sizes){
            $bitmap=[Drawing.Bitmap]::new($source,$size,$size)
            $memory=[IO.MemoryStream]::new()
            try{
                $bitmap.Save($memory,[Drawing.Imaging.ImageFormat]::Png)
                $data=$memory.ToArray()
            }finally{$bitmap.Dispose();$memory.Dispose()}
            $bitmaps+=,$data
            $writer.Write([byte]($size%256));$writer.Write([byte]($size%256))
            $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
            $writer.Write([int]$data.Length);$writer.Write([int]$offset);$offset+=$data.Length
        }
        foreach($data in $bitmaps){$writer.Write([byte[]]$data)}
    }finally{$writer.Dispose();$source.Dispose()}
}

$ThemeName=$ThemeName.Trim()
$Profile=[IO.Path]::GetFullPath($Profile)
$Output=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if([IO.Path]::GetExtension($Output) -ne '.exe'){throw 'Choose an .exe output path.'}
$id=Get-NameHash $ThemeName
$source=Join-Path $Profile "workshop\themes\$id.json"
$theme=[IO.File]::ReadAllText($source,$utf)|ConvertFrom-Json
if($theme.Name -cne $ThemeName -or !$theme.Icons){throw 'Empty or mismatched theme'}
Confirm-PublicText $ThemeName
if(!$OmitPrompts){
    Confirm-PublicText $theme.Style
    Confirm-PublicText $theme.LayoutPrompt
}
$counts=@{}
$tools=Join-Path $Profile 'release-work\'
$items=@($theme.Icons|Where-Object {
    !$SkipReleaseTools -or !$_.Key.StartsWith($tools,[StringComparison]::OrdinalIgnoreCase)
})
foreach($item in $items){
    if($item.Key -match '^[a-z]:\\.+\.exe$'){
        $counts[[IO.Path]::GetFileName($item.Key)]++
    }
}
$seen=@{}
$files=@{}
$aliases=$null
$rows=foreach($item in $items){
    $key=[string]$item.Key
    if($key -match '^[a-z]:\\.+\.exe$'){
        $exe=[IO.Path]::GetFileName($key).ToLowerInvariant()
        if($counts[$exe] -gt 1 -or $exe -eq 'msiexec.exe'){
            if($null -eq $aliases){$aliases=Get-MenuAliases}
            if(!$aliases.ContainsKey($key)){throw "No unambiguous shell alias for $exe"}
            $key=$aliases[$key]
        }else{$key='file:'+$exe}
    }
    if($key -notmatch '^(win|control|up|file:[^\\/:]+\.exe|game:steam:\d+|shell:appsfolder\\.+|start:entry:[a-f0-9]{64}|tray:[\w. -]+(:[a-f0-9]{1,32})?)$'){
        throw 'Unsupported theme key. Review portability.'
    }
    Confirm-PublicText $key
    Confirm-PublicText $item.Title
    if($seen.ContainsKey($key)){throw 'Two designs resolve to one key.'}
    $seen[$key]=$true
    $name=[string]$item.Asset
    if($name -cnotmatch '^(?:sunny|local)-([a-f0-9]{64})\.png$'){throw 'Invalid selected icon name'}
    $hash=$Matches[1]
    $newName="local-$hash.png"
    if(!$files.ContainsKey($newName)){
        $file=Join-Path $Profile "icons\$name"
        if((Get-FileHash -LiteralPath $file).Hash -ne $hash){throw "Invalid selected icon $name"}
        $files[$newName]=$file
    }
    # Use only the four public theme fields and the selected icon, never
    # the raw Studio file, alternatives, drafts or descriptions.
    [ordered]@{Key=$key;Title=[string]$item.Title;Asset=$newName}
}
$manifest=[ordered]@{Name=$ThemeName}
if(!$OmitPrompts){
    $manifest.Style=[string]$theme.Style
    $manifest.LayoutPrompt=[string]$theme.LayoutPrompt
}
$manifest.Icons=@($rows)
$sha.Dispose()
$tmp=Join-Path ([IO.Path]::GetTempPath()) ('SunnyDock-Pack-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($tmp)
try{
    $glyph=$rows|Where-Object {$_.Key -eq 'file:sunnydock.exe'}|Select-Object -First 1
    $glyphSource=if($glyph){$files[$glyph.Asset]}
    if($WebPEncoder){
        $encoder=(Get-Item -LiteralPath $WebPEncoder -ErrorAction Stop).FullName
        if([IO.Path]::GetFileName($encoder) -ine 'cwebp.exe'){throw 'Choose the official cwebp.exe encoder.'}
        $compressed=@{};$names=@{}
        foreach($name in $files.Keys){
            $path=Join-Path $tmp ($name+'.webp')
            & $encoder -quiet -q $WebPQuality -m 5 -sharp_yuv -alpha_q 100 -metadata none $files[$name] -o $path
            if($LASTEXITCODE -or !(Test-Path -LiteralPath $path)){throw 'WebP encoding failed.'}
            $target='local-'+(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()+'.webp'
            $names[$name]=$target
            $compressed[$target]=$path
        }
        foreach($row in $rows){$row.Asset=$names[$row.Asset]}
        $files=$compressed
    }
    $payload=Join-Path $tmp 'payload.zip'
    $zip=[IO.Compression.ZipFile]::Open($payload,[IO.Compression.ZipArchiveMode]::Create)
    try{
        # In a prompt-free export do not reveal the dates of individual
        # generations. Entry timestamps have to be set before opening them.
        $stamp=[DateTimeOffset]::new(1980,1,1,0,0,0,[TimeSpan]::Zero)
        $metadata=$zip.CreateEntry('theme.json')
        if($OmitPrompts){$metadata.LastWriteTime=$stamp}
        $json=$metadata.Open()
        try{
            $bytes=$utf.GetBytes(($manifest|ConvertTo-Json -Depth 6 -Compress))
            $json.Write($bytes,0,$bytes.Length)
        }finally{$json.Dispose()}
        foreach($name in ($files.Keys|Sort-Object)){
            if(!$OmitPrompts){
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$files[$name],"icons/$name",[IO.Compression.CompressionLevel]::NoCompression)
                continue
            }
            $entry=$zip.CreateEntry("icons/$name",[IO.Compression.CompressionLevel]::NoCompression)
            $entry.LastWriteTime=$stamp
            $stream=$entry.Open()
            try{
                $inputFile=[IO.File]::OpenRead($files[$name])
                try{$inputFile.CopyTo($stream)}finally{$inputFile.Dispose()}
            }finally{$stream.Dispose()}
        }
    }finally{$zip.Dispose()}
    $candidate=Join-Path $tmp 'ThemePack.exe'
    $fx="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
    $flags=@("/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\WindowsBase.dll","/r:$fx\System.Xaml.dll")
    if($glyph){
        Write-PackageIcon $glyphSource "$tmp\package.ico"
        $flags+="/win32icon:$tmp\package.ico"
    }
    & "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll @flags "/resource:$payload,payload" "/win32manifest:$PSScriptRoot\ThemePack.manifest" "/out:$candidate" "$PSScriptRoot\Bundle.cs" "$PSScriptRoot\Installer.cs" "$PSScriptRoot\WebPicture.cs"
    if($LASTEXITCODE){throw 'Theme installer compilation failed'}
    $test=Start-Process -FilePath $candidate -ArgumentList '/test' -WindowStyle Hidden -Wait -PassThru
    if($test.ExitCode -ne 0){throw "Embedded package validation failed ($($test.ExitCode))"}
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output))
    Copy-Item -LiteralPath $candidate -Destination $Output -Force
    [pscustomobject]@{Theme=$ThemeName;Id=$id;Mappings=$seen.Count;UniquePNG=if($WebPEncoder){0}else{$files.Count};UniqueWebP=if($WebPEncoder){$files.Count}else{0};Skipped=($theme.Icons.Count-$items.Count);Bytes=(Get-Item -LiteralPath $Output).Length;SHA256=(Get-FileHash -LiteralPath $Output).Hash.ToLowerInvariant();Output=$Output}
}finally{
    if([IO.Directory]::Exists($tmp) -and [IO.Path]::GetDirectoryName($tmp).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($tmp) -match '^SunnyDock-Pack-[a-f0-9]{32}$'){
        [IO.Directory]::Delete($tmp,$true)
    }
}
