# Build and run an offline copy. Test previews and WebView data stay under tests/bin.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    foreach ($test in 'StudioQueue','StudioFilters') {
        node ".\tests\$test.js"
        if ($LASTEXITCODE -ne 0) { throw "$test failed" }
    }
    & .\src\build.ps1
    Set-Location -LiteralPath $root
    $stage=Join-Path $PSScriptRoot 'bin\studio'
    $output=Join-Path $stage 'tests'
    $runtime=Join-Path $stage 'webview2'
    New-Item -ItemType Directory -Path $output,$runtime -Force | Out-Null
    $exe=Join-Path $stage 'StudioChecks.exe'
    Copy-Item -LiteralPath .\src\SunnyDock.exe -Destination $exe
    Copy-Item -LiteralPath .\src\build.ps1 -Destination $stage
    Copy-Item -LiteralPath .\tests\StudioChecks.js -Destination $output
    Get-ChildItem -LiteralPath .\src\webview2 -File -Filter '*.dll' | Copy-Item -Destination $runtime
    $test=Start-Process -FilePath $exe -ArgumentList '/studioTest' -WindowStyle Hidden -PassThru
    if (!$test.WaitForExit(130000)) { throw 'Studio test timed out' }
    Get-Content -LiteralPath "$output\studio-test.log" -Encoding UTF8
    if ($test.ExitCode -ne 0) { throw "Studio verification failed ($($test.ExitCode))" }
} finally { Pop-Location }
