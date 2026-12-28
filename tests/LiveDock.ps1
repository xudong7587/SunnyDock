# Run from a 64-bit PowerShell after building native/dist. The timestamps
# measure PostMessage -> first successful UpdateLayeredWindow, not scanout.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if ([IntPtr]::Size -ne 8 -or ![BitConverter]::IsLittleEndian -or ![Diagnostics.Stopwatch]::IsHighResolution) {
    throw 'LiveDock requires x64 Windows PowerShell with a high-resolution clock.'
}
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'native\dist'
$exe = Join-Path $dist 'SunnyDock.exe'
foreach ($path in @($root, (Join-Path $root 'native'), $dist, $exe)) {
    if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected link in test executable path: $path"
    }
}

if (!('SunnyDockTest.HiddenDock' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace SunnyDockTest {
    public static class HiddenDock {
        delegate bool Visitor(IntPtr h, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visitor, IntPtr state);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder text, int count);
        [DllImport("user32.dll", ExactSpelling=true, SetLastError=true)]
        static extern bool PostMessageW(IntPtr h, uint message, IntPtr wParam, IntPtr lParam);
        static bool Matches(IntPtr h, int childId) {
            int pid;
            if (h==IntPtr.Zero || GetWindowThreadProcessId(h,out pid)==0 || pid!=childId || IsWindowVisible(h)) return false;
            var name=new StringBuilder(128);
            return GetClassName(h,name,name.Capacity)>0 && name.ToString()=="SunnyDock.Rust.View.1";
        }
        public static IntPtr Find(Process child) {
            IntPtr handle=IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr unused) {
                if (!Matches(h,child.Id)) return true;
                handle=h;
                return false;
            },IntPtr.Zero);
            return handle;
        }
        public static long Send(Process child, IntPtr handle, long dock, long widget) {
            if (child.HasExited || !Matches(handle,child.Id)) throw new InvalidOperationException("Lost the hidden smoke window.");
            long start=Stopwatch.GetTimestamp();
            if (!PostMessageW(handle,0x8000+23,new IntPtr(dock),new IntPtr(widget))) throw new Win32Exception();
            return start;
        }
    }
}
'@
}

function Wait-LiveDockFrame([long]$Since, [string]$Expected) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.ElapsedMilliseconds -lt 2000) {
        if ($child.HasExited) { throw "Smoke test exited early ($($child.ExitCode))." }
        if ([IO.File]::Exists($log)) {
            $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
            try {
                $reader = [IO.StreamReader]::new($stream)
                try { $lines = $reader.ReadToEnd() -split '\n' } finally { $reader.Dispose() }
            } finally { $stream.Dispose() }
            # Only accept complete lines. A previous round can have the same
            # words, but cannot have a timestamp after this PostMessage call.
            if ($lines.Length -gt 1 -and $lines[-2] -match '^(\d+) ([a-f0-9]{16} [a-f0-9]{16}) ([a-f0-9]{16})$') {
                $ticks = [long]$Matches[1]
                if ($ticks -ge $Since -and (!$Expected -or $Matches[2] -eq $Expected)) {
                    return [pscustomobject]@{ Ticks=$ticks; Digest=$Matches[3] }
                }
            }
        }
        [Threading.Thread]::Sleep(5)
    }
    throw "No matching submitted frame for '$Expected'. Rebuild native/dist with /smoke live feedback."
}

function Send-LiveDockFrame {
    $dock = [BitConverter]::ToInt64($values.Dock,0)
    $widget = [BitConverter]::ToInt64($values.Widget,0)
    $expected = '{0:x16} {1:x16}' -f $dock,$widget
    $start = [SunnyDockTest.HiddenDock]::Send($child,$window,$dock,$widget)
    $frame = Wait-LiveDockFrame $start $expected
    [pscustomobject]@{
        Digest = $frame.Digest
        Milliseconds = ($frame.Ticks-$start)*1000.0/[Diagnostics.Stopwatch]::Frequency
    }
}

$id = [Guid]::NewGuid().ToString('N')
$work = Join-Path ([IO.Path]::GetTempPath()) "SunnyDock-Live-$id"
$log = Join-Path $work 'frames.txt'
$child = $null
New-Item -Path $work -ItemType Directory | Out-Null
try {
    # Scope the temporary profile and probe to this child only. No shutdown
    # signal, desktop input, named-instance lookup or installed binary is used.
    $start = [Diagnostics.ProcessStartInfo]::new($exe,'/smoke')
    $start.UseShellExecute = $false
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $dist
    $start.EnvironmentVariables['LOCALAPPDATA'] = $work
    $start.EnvironmentVariables['SUNNYDOCK_LIVE_TEST'] = $id
    $child = [Diagnostics.Process]::Start($start)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($child.HasExited) { throw "Smoke test failed to start ($($child.ExitCode))." }
        $window = [SunnyDockTest.HiddenDock]::Find($child)
        if ($window -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 40
    } while ($timer.ElapsedMilliseconds -lt 8000)
    if ($window -eq [IntPtr]::Zero) { throw 'No hidden window owned by the smoke test process.' }
    $null = Wait-LiveDockFrame 0 ''
    Start-Sleep -Milliseconds 4800  # Allow the smoke test's hover sweep to settle.

    $names = 'opacity','frost','highlight','shadow','refraction','radius'
    $low = @{
        Dock   = [byte[]](8,0,24,12,10,10,0,0x53)
        Widget = [byte[]](56,12,21,11,18,7,1,0x53)
    }
    $high = @{
        Dock   = [byte[]](46,76,80,60,85,24,0,0x53)
        Widget = [byte[]](95,81,88,71,73,15,1,0x53)
    }
    $values = @{ Dock=$low.Dock.Clone(); Widget=$low.Widget.Clone() }
    $previous = Send-LiveDockFrame  # Unmeasured baseline in manual widget mode.
    $results = foreach ($target in @($high,$low)) {
        foreach ($scope in 'Dock','Widget') {
            for ($i=0; $i -lt $names.Length; $i++) {
                $values[$scope][$i] = $target[$scope][$i]
                $frame = Send-LiveDockFrame
                [pscustomobject]@{
                    Control = "$scope.$($names[$i])"
                    Value = $values[$scope][$i]
                    Milliseconds = [math]::Round($frame.Milliseconds,3)
                    PixelsChanged = $previous.Digest -ne $frame.Digest
                }
                $previous = $frame
            }
        }
    }
    if (!$child.WaitForExit(18000)) { throw 'The smoke test did not exit on its own.' }
    if ($child.ExitCode -ne 0) { throw "Smoke test failed ($($child.ExitCode))." }
    $times = @($results.Milliseconds | Sort-Object)
    $unchanged = @($results | Where-Object { !$_.PixelsChanged })
    if ($VerbosePreference -eq 'Continue') { $results | Format-Table | Out-String | Write-Verbose }
    if ($times.Count -ne 24) { throw "Expected 24 submitted frames, got $($times.Count)." }
    if ($unchanged.Count) { throw "Identical frame pixels: $($unchanged.Control -join ', ')" }
    [pscustomobject]@{
        Submitted = $times.Count
        PixelsChanged = $times.Count - $unchanged.Count
        P50ms = $times[11]
        P95ms = $times[22]
        MaxMs = $times[-1]
    }
} finally {
    if ($child) {
        if (!$child.HasExited) { [void]$child.WaitForExit(18000) }
        $child.Dispose()
    }
    # Windows can create an empty Microsoft\Windows\Caches tree in the
    # child's LOCALAPPDATA. Only remove this run's log and empty directories.
    $folders = @()
    $folder = $work
    foreach ($part in @('', 'Microsoft', 'Windows', 'Caches')) {
        if ($part) { $folder = Join-Path $folder $part }
        if (![IO.Directory]::Exists($folder)) { break }
        if ([IO.File]::GetAttributes($folder) -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to clean a linked test directory: $folder"
        }
        $folders += $folder
    }
    if ([IO.File]::Exists($log)) { Remove-Item -LiteralPath $log -Force }
    for ($i=$folders.Count-1; $i -ge 0; $i--) {
        [IO.Directory]::Delete($folders[$i],$false)
    }
}
