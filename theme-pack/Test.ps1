# Run in Windows PowerShell 5.1 against an installer built from this repository.
# All install paths point to a new temporary profile. The only program launched
# with /applyTheme is a disposable test executable that records the arguments.
param([Parameter(Mandatory=$true)][string]$Package,[string]$SourceProfile)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Web.Extensions,System.IO.Compression,System.Drawing
$file=(Resolve-Path -LiteralPath $Package).Path
$tmp=Join-Path ([IO.Path]::GetTempPath()) ('SunnyDock-Import-'+[Guid]::NewGuid().ToString('N'))
$appdir=Join-Path $tmp 'Programs\SunnyDock'
$app=Join-Path $appdir 'SunnyDock.exe'
$profile=Join-Path $tmp 'SunnyDock'
$library=Join-Path $profile 'workshop\themes'
$utf=[Text.UTF8Encoding]::new($false,$true)
function Check([bool]$Ok,[string]$Message){
    if(!$Ok){throw $Message}
}
function Proxy([string]$Version){
    $src=@"
using System.IO;
using System.Reflection;
[assembly:AssemblyVersion("$Version")]
[assembly:AssemblyCompany("xudong7587")]
class Stub{
    static void Main(string[] args){File.WriteAllLines("request.txt",args);}
}
"@
    [void][IO.Directory]::CreateDirectory($appdir)
    [IO.File]::WriteAllText("$tmp\stub.cs",$src)
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 "/out:$app" "$tmp\stub.cs"
    if($LASTEXITCODE){throw 'Could not build the isolated test client.'}
}
function BadPackage([string]$Path,[string]$Name,[byte[]]$Bytes){
    $out=[IO.Compression.ZipArchive]::new([IO.File]::Create($Path),[IO.Compression.ZipArchiveMode]::Create)
    try{
        $manifest=[ordered]@{Name='Synthetic';Style='Test';LayoutPrompt='';Icons=@(@{Key='win';Title='Start';Asset=$Name})}
        $raw=$utf.GetBytes(($manifest|ConvertTo-Json -Compress -Depth 5))
        $dst=$out.CreateEntry('theme.json').Open()
        try{$dst.Write($raw,0,$raw.Length)}finally{$dst.Dispose()}
        $dst=$out.CreateEntry('icons/'+$Name).Open()
        try{$dst.Write($Bytes,0,$Bytes.Length)}finally{$dst.Dispose()}
    }finally{$out.Dispose()}
    $bad=$null;$rejected=$false
    $stream=[IO.File]::OpenRead($Path)
    try{
        $bad=[SunnyDockTheme.Bundle]::new($stream)
        [void]$bad.Install($tmp)
    }catch{$rejected=$true}
    finally{if($bad){$bad.Dispose()};$stream.Dispose()}
    Check $rejected 'A corrupt package was accepted.'
    Check (!(Test-Path -LiteralPath $profile)) 'Corrupt package changed the profile.'
}
$bundle=$null
[void][IO.Directory]::CreateDirectory($tmp)
try{
    $test=Start-Process -FilePath $file -ArgumentList '/test' -WindowStyle Hidden -Wait -PassThru
    Check ($test.ExitCode -eq 0) 'Embedded validation failed.'
    $assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $bundle=[SunnyDockTheme.Bundle]::Open()
    $bundle.Verify()
    $name=$bundle.Design.Name
    $id=[SunnyDockTheme.Bundle]::Id($name)
    $path=Join-Path $library "$id.json"
    $blocked=$false
    try{[void]$bundle.Install($tmp)}catch{$blocked=$true}
    Check ($blocked -and !(Test-Path -LiteralPath $profile)) 'Cannot install before SunnyDock.'
    Proxy '1.1.19.0'
    Check (![SunnyDockTheme.Bundle]::SupportsApply($app)) 'Old client should only import.'
    BadPackage "$tmp\bad.zip" '../outside.png' ([byte[]]@(1,2,3))
    BadPackage "$tmp\bad.zip" $bundle.Design.Icons[0].Asset ([byte[]]@(4,5,6))
    $web=@($bundle.Design.Icons|Where-Object {$_.Asset -cmatch '\.webp$'})
    if($web.Count){
        # Even a correct transfer digest cannot make an animation, text
        # chunk or unexpected codec valid for a static theme icon.
        [byte[]]$malformed=[Text.Encoding]::ASCII.GetBytes('RIFF....WEBPXMP ....XX')
        [BitConverter]::GetBytes([int]14).CopyTo($malformed,4)
        [BitConverter]::GetBytes([int]2).CopyTo($malformed,16)
        BadPackage "$tmp\bad.zip" ('local-'+[SunnyDockTheme.Bundle]::Hash($malformed)+'.webp') $malformed
    }
    'PASS missing client, version gate, traversal and digest rejection before writes'

    [void][IO.Directory]::CreateDirectory($profile)
    $glass=Join-Path $profile 'glass.json'
    [IO.File]::WriteAllText($glass,'{"theme":"untouched","iconSize":33}')
    $config=(Get-FileHash -LiteralPath $glass).Hash
    Check ($bundle.Install($tmp) -ceq $name) 'Fresh installation.'
    $raw=[IO.File]::ReadAllText($path,$utf)
    $record=$raw|ConvertFrom-Json
    Check ($record.Name -ceq $name -and $record.Style -ceq $bundle.Design.Style -and $record.LayoutPrompt -ceq $bundle.Design.LayoutPrompt) 'Theme metadata.'
    Check ($raw -notmatch '(?i)([a-z]:\\|\\users\\|\\appdata\\|https?://|sk-[\w-]{16,}|github_pat_|PRIVATE KEY|"(Options|Description|apiKey|access_token)"\s*:)') 'Private data or alternatives included.'
    Check ($record.Icons.Count -eq $bundle.Design.Icons.Count) 'Mapping count.'
    $images=@(Get-ChildItem -LiteralPath "$profile\icons" -File)
    Check ($images.Count -eq $bundle.IconCount) 'Unexpected installed assets.'
    foreach($img in $images){
        Check ($img.Name -ceq ('local-'+(Get-FileHash -LiteralPath $img.FullName).Hash.ToLowerInvariant()+'.png')) 'Incorrect installed hash.'
        $bitmap=[Drawing.Image]::FromFile($img.FullName)
        try{Check ($bitmap.Width -gt 0 -and $bitmap.Height -gt 0) 'Cannot decode installed image.'}finally{$bitmap.Dispose()}
    }
    foreach($row in $record.Icons){
        Check (Test-Path -LiteralPath (Join-Path "$profile\icons" $row.Asset)) 'Missing selected asset.'
    }
    if($web.Count){
        $localNames=@{}
        foreach($row in $record.Icons){$localNames[$row.Key]=$row.Asset}
        foreach($row in $web){
            $decoded=$bundle.Picture($row.Asset)
            $expected='local-'+[SunnyDockTheme.Bundle]::Hash($decoded)+'.png'
            Check ($localNames[$row.Key] -ceq $expected) 'WebP mapping did not follow the PNG content hash.'
        }
        Check ($raw -notmatch '\.webp') 'Transport filename leaked into local theme.'
        $img=[Drawing.Image]::FromFile((Join-Path "$profile\icons" $localNames[$web[0].Key]))
        try{Check ([Math]::Abs($img.HorizontalResolution-96) -lt 0.1 -and [Math]::Abs($img.VerticalResolution-96) -lt 0.1) 'Decoded DPI changed.'}finally{$img.Dispose()}
        'PASS static WebP policy, 96 DPI, local PNG content addresses and rule remapping'
    }
    # Optional read-only check against the selected art on the build machine.
    # Only decode the exact artwork referenced by the source manifest.
    if($SourceProfile){
        Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public static class Quality {
    public static double Error,Weight,Minimum=double.PositiveInfinity;
    static byte[] Pixels(Bitmap b){
        var d=b.LockBits(new Rectangle(0,0,b.Width,b.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            var raw=new byte[b.Width*b.Height*4];
            for(int y=0;y<b.Height;y++)Marshal.Copy(d.Scan0+y*d.Stride,raw,4*y*b.Width,4*b.Width);
            return raw;
        }finally{b.UnlockBits(d);}
    }
    public static void Compare(string original,string installed){
        using(var a=new Bitmap(original))
        using(var b=new Bitmap(installed)){
            if(a.Width!=b.Width||a.Height!=b.Height)throw new Exception("Dimensions changed");
            var x=Pixels(a);var y=Pixels(b);
            double weight=0,error=0;
            for(int i=0;i<x.Length;i+=4){
                if(x[i+3]!=y[i+3])throw new Exception("Alpha changed");
                double z=x[i+3]/255.0;
                for(int k=i;k<i+3;k++){double e=(x[k]-y[k])*z;error+=e*e;}
                weight+=3*z*z;
            }
            Weight+=weight;Error+=error;
            if(error>0)Minimum=Math.Min(Minimum,10*Math.Log10(65025*weight/error));
        }
    }
}
'@
        $source=Join-Path $SourceProfile "workshop\themes\$id.json"
        $selected=([IO.File]::ReadAllText($source,$utf)|ConvertFrom-Json).Icons
        if($selected.Count -ne $record.Icons.Count){
            $tools=Join-Path $SourceProfile 'release-work\'
            $selected=@($selected|Where-Object {!$_.Key.StartsWith($tools,[StringComparison]::OrdinalIgnoreCase)})
        }
        Check ($selected.Count -eq $record.Icons.Count) 'Source mapping count changed.'
        $verified=@{}
        for($i=0;$i -lt $selected.Count;$i++){
            $old=$selected[$i];$new=$record.Icons[$i]
            Check ($old.Title -ceq $new.Title -and $old.Asset -cmatch '^(sunny|local)-[a-f0-9]{64}\.png$') 'Source row changed.'
            if($verified.ContainsKey($old.Asset)){
                Check ($verified[$old.Asset] -ceq $new.Asset) 'Duplicate mapping drift.'
                continue
            }
            $inputPath=Join-Path "$SourceProfile\icons" $old.Asset
            Check ($old.Asset.EndsWith((Get-FileHash -LiteralPath $inputPath).Hash.ToLowerInvariant()+'.png')) 'Source hash mismatch.'
            [Quality]::Compare($inputPath,(Join-Path "$profile\icons" $new.Asset))
            $verified[$old.Asset]=$new.Asset
        }
        "PASS $($verified.Count) selected icons retain dimensions and exact alpha."
        if([Quality]::Error -gt 0){
            $psnr=10*[Math]::Log10(65025*[Quality]::Weight/[Quality]::Error)
            'Alpha-weighted PSNR {0:N2} dB, minimum {1:N2} dB' -f $psnr,[Quality]::Minimum
        }
    }
    "PASS $($images.Count) decoded PNGs, $($record.Icons.Count) mappings, prompts, public fields and filenames"
    $stamp=(Get-Item -LiteralPath $path).LastWriteTimeUtc
    Check ($bundle.Install($tmp) -ceq $name -and (Get-Item -LiteralPath $path).LastWriteTimeUtc -eq $stamp) 'Repeat rewrote a theme.'
    $icon=$images[0].FullName
    [IO.File]::Delete($icon)
    Check ($bundle.Install($tmp) -ceq $name -and (Test-Path -LiteralPath $icon)) 'Missing asset repair failed.'
    $record.Style='A local edit'
    $edited=$record|ConvertTo-Json -Depth 6 -Compress
    [IO.File]::WriteAllText($path,$edited,$utf)
    $next=$bundle.Install($tmp)
    Check ($next -cne $name -and $bundle.Install($tmp) -ceq $next) 'Name conflict or idempotence.'
    Check ([IO.File]::ReadAllText($path,$utf) -ceq $edited -and @(Get-ChildItem -LiteralPath $library -File).Count -eq 2) 'Original theme overwritten or repeated conflict created duplicates.'
    [IO.File]::WriteAllBytes($icon,[byte[]]@(42))
    $blocked=$false
    try{[void]$bundle.Install($tmp)}catch{$blocked=$true}
    Check ($blocked -and (Get-Item -LiteralPath $icon).Length -eq 1) 'Existing different asset overwritten.'
    [IO.File]::Delete($icon)
    Check ($bundle.Install($tmp) -ceq $next -and (Get-FileHash -LiteralPath $glass).Hash -eq $config) 'Original preferences changed.'
    'PASS idempotence, repair, collision handling, profile and original theme preservation'

    Proxy '1.1.22.0'
    Check ([SunnyDockTheme.Bundle]::SupportsApply($app)) 'New client must support immediate application.'
    $proc=[SunnyDockTheme.Bundle]::RequestApply($tmp,$next)
    try{Check ($proc.WaitForExit(5000) -and $proc.ExitCode -eq 0) 'Application request did not finish.'}finally{$proc.Dispose()}
    $command=[IO.File]::ReadAllLines("$appdir\request.txt")
    Check ($command.Count -eq 2 -and $command[0] -ceq '/applyTheme' -and $command[1] -ceq [SunnyDockTheme.Bundle]::Id($next)) 'Did not target the actual installed series.'
    'PASS application request dispatch to the correct theme hash in isolated client'
}finally{
    if($bundle){$bundle.Dispose()}
    $actual=[IO.Path]::GetFullPath($tmp)
    if([IO.Path]::GetDirectoryName($actual).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($actual) -match '^SunnyDock-Import-[a-f0-9]{32}$' -and
        !((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
