# Regenerate the bundled Start overflow key without loading SunnyDock or
# touching the installed profile. Use the same WPF runtime as src/build.ps1.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -STA -File $PSCommandPath
    if ($LASTEXITCODE -ne 0) { throw "Windows PowerShell export failed ($LASTEXITCODE)." }
    return
}

$root = Split-Path -Parent $PSScriptRoot
$icons = Join-Path $root 'icons'
$index = Join-Path $icons 'index.json'
$json = [IO.File]::ReadAllText($index)
$entries = [regex]::Matches($json, '(?m)^\s*"up"\s*:\s*"(?<file>sunny-[0-9a-f]{64}\.png)"')
if ($entries.Count -ne 1) { throw 'Expected one bundled up entry in icons/index.json.' }

# A private namespace also allows repeated exports in one Windows PowerShell
# session after edits to the drawing code.
$scope = 'ChevronExport' + [Guid]::NewGuid().ToString('N')
$source = [IO.File]::ReadAllText((Join-Path $root 'src\SilverChevron.cs'))
$code = @"
namespace $scope {
$source
    public static class Exporter {
        public static byte[] Png(){
            var key=SilverChevron.Create();
            if(key.PixelWidth!=600 || key.PixelHeight!=600 || key.Format!=PixelFormats.Pbgra32)
                throw new InvalidOperationException("Expected a 600px premultiplied BGRA key.");
            const int size=640, pad=20, stride=4*size;
            byte[] pixels=new byte[size*stride];
            key.CopyPixels(pixels,stride,pad*stride+4*pad);
            var canvas=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,pixels,stride);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(canvas));
            using(var stream=new System.IO.MemoryStream()){
                png.Save(stream);
                return stream.ToArray();
            }
        }
    }
}
"@
$fx = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$refs = @("$fx\WPF\WindowsBase.dll", "$fx\WPF\PresentationCore.dll", "$fx\System.Xaml.dll")
$type = Add-Type -TypeDefinition $code -ReferencedAssemblies $refs -PassThru |
    Where-Object { $_.Name -eq 'Exporter' }
[byte[]]$bytes = $type::Png()
$sha = [Security.Cryptography.SHA256]::Create()
try { $digest = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant() }
finally { $sha.Dispose() }
$file = "sunny-$digest.png"
$path = Join-Path $icons $file
if ([IO.File]::Exists($path)) {
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $digest) {
        throw "Existing PNG does not match its filename: $path"
    }
} else {
    $output = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try { $output.Write($bytes, 0, $bytes.Length) }
    finally { $output.Dispose() }
}

# Preserve every unrelated mapping, whitespace and line ending.
$old = $entries[0].Groups['file']
if ($old.Value -ne $file) {
    $next = $json.Remove($old.Index, $old.Length).Insert($old.Index, $file)
    [IO.File]::WriteAllText($index, $next, [Text.UTF8Encoding]::new($false))
}
Write-Output $file
