param([switch]$Icons,[switch]$Capture,[switch]$Start,[switch]$Render,[switch]$Runtime,[switch]$Catalog,[switch]$OpticsOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
Push-Location -LiteralPath $root
try {
    & "$root\src\build.ps1" -Checks
    Set-Location -LiteralPath $root
    $checks=@('Optics')
    if(!$OpticsOnly){
        if($Render){$checks+='Render'}else{$checks+='Layout'}
        if($Icons){$checks+='Icons'}
        if($Catalog){$checks+='Catalog'}
        if($Capture){$checks+='Capture'}
        if($Start){$checks+='Start'}
        if($Runtime){$checks+='Runtime'}
    }
    foreach($check in $checks){
        & "$PSScriptRoot\bin\DockChecks.exe" /studioTest $check
        if($LASTEXITCODE -ne 0){throw "$check failed ($LASTEXITCODE)"}
    }
} finally { Pop-Location }
