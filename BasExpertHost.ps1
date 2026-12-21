$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$env:BAS_STATE_FILE = Join-Path $PSScriptRoot 'states.txt'
$env:BAS_INTERNAL_STABILIZE = '0'
$env:BAS_STABLE_PASS = '1'
[IO.File]::WriteAllText($env:BAS_STATE_FILE, '')
try {
    $direction = Join-Path $PSScriptRoot 'Direction.ps1'
    $lighting = Join-Path $PSScriptRoot 'Lighting.ps1'
    $stop = Join-Path $PSScriptRoot 'stop'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ($env:BAS_MODE -notin @('TRAIN','RESTORE_FROM_BACKUPS') -and $env:BAS_LAUNCHER_ACTION -eq 'LightingOnly') { $rc=30 }
    else {
        while ($true) {
            if (Test-Path -LiteralPath $stop) { exit 130 }
            Write-Host "[BAS] FullStable Pass $env:BAS_STABLE_PASS (same process)"
            $global:LASTEXITCODE = 0
            & $direction
            $rc = $LASTEXITCODE
            if ($env:BAS_MODE -in @('TRAIN','RESTORE_FROM_BACKUPS')) { break }
            if ($rc -notin @(10,12)) { break }
            if ($rc -eq 12) { [IO.File]::WriteAllText($env:BAS_STATE_FILE, '') }
            $env:BAS_INTERNAL_STABILIZE = '1'
            $env:BAS_STABLE_PASS = ([int]$env:BAS_STABLE_PASS + 1).ToString()
            if ([int]$env:BAS_STABLE_PASS -gt 100) { throw 'FullStable exceeded 100 passes; inspect current maps.' }
        }
    }
    if ($rc -notin @(0,11,20,30)) { exit $rc }
    Write-Host ("[BAS] direction / score: {0:N2} sec" -f $watch.Elapsed.TotalSeconds)
    if (Test-Path -LiteralPath $stop) { exit 130 }
    if ($env:BAS_MODE -notin @('TRAIN','RESTORE_FROM_BACKUPS') -and $rc -ne 20 -and $env:BAS_LIGHT_MODE -ne 'SKIP') {
        $watch.Restart()
        $global:LASTEXITCODE = 0
        & $lighting
        $lr = $LASTEXITCODE
        Write-Host ("[BAS] lighting: {0:N2} sec" -f $watch.Elapsed.TotalSeconds)
        if ($lr -ne 0) { exit $lr }
    }
    exit 0
}
catch {
    Write-Host ("[BAS ERROR] "+$_.Exception.Message)
    Write-Host $_.InvocationInfo.PositionMessage
    exit 1
}
