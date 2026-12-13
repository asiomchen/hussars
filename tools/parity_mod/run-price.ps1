<#
.SYNOPSIS
  Reads the prices the original game charges for the next unit, from its own _unit_GetCostByID.

.DESCRIPTION
  Starts the hidden Windows editor with one pikeman a side, sets the player's counter of the unit to `have`, calls
  _unit_GetCostByID and logs one PARITY price line per row (economy.csv e_price_*). Restores the game file when done.

.EXAMPLE
  .\tools\parity_mod\run-price.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @()   # default: every e_price_* row
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$newline = "`r`n"
$invariant = [Globalization.CultureInfo]::InvariantCulture
$startupPath = Join-Path $game 'scripts/editor.inc/onautoruneditor.inc'
if (Get-Process editor,cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before reading prices.' }

$economyCsv = Join-Path $PSScriptRoot '../../tests/parity/economy.csv'
$rows = Get-Content -LiteralPath $economyCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv |
    Where-Object { $_.kind -eq 'price' -and ($Scenario.Count -eq 0 -or $_.scenario -in $Scenario) -and $_.run -eq '1' }
if (!$rows) { throw 'No price rows.' }

$setup = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
$orderStart = [Array]::IndexOf($setup, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }
$spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
    if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=1 pikeman;b=1 pikeman;nation=eng;gap=20';" } else { $_ }
}

# the script compiler may cap the locals of one section: declare them once and assign them per row
$prices = @(
    '      [*] = ;var hzsid : String = ''eng'';'
    '      [*] = ;var hzcid : Integer = _country_GetIDBySID(hzsid);'
    '      [*] = ;var hzpid : Integer = 0;'
    '      [*] = ;var hzfood : Integer = 0;'
    '      [*] = ;var hzwood : Integer = 0;'
    '      [*] = ;var hzstone : Integer = 0;'
    '      [*] = ;var hzgold : Integer = 0;'
    '      [*] = ;var hziron : Integer = 0;'
    '      [*] = ;var hzcoal : Integer = 0;'
)
$prices += foreach ($row in $rows) {
    $s = @{}
    foreach ($pair in $row.settings.Split(';')) { $k, $v = $pair.Split('=', 2); $s[$k] = $v }
    @(
        "      [*] = ;hzsid := '$($s.unit)';"
        "      [*] = ;hzpid := _unit_ConvertObjSIDToID(hzcid, hzsid);"
        "      [*] = ;gPlayer[0].counter.all[hzcid][hzpid] := $($s.have);"
        '      [*] = ;_unit_GetCostByID(hzcid, hzpid, 0, hzfood, hzwood, hzstone, hzgold, hziron, hzcoal);'
        "      [*] = ;Log('PARITY price row=$($row.scenario) food=' + IntToStr(hzfood) + ' wood=' + IntToStr(hzwood) + ' stone=' + IntToStr(hzstone) + ' gold=' + IntToStr(hzgold) + ' iron=' + IntToStr(hziron) + ' coal=' + IntToStr(hzcoal));"
    )
}
$progressPath = Join-Path $game 'data/scripts/progress/progress.inc/nothing.inc'
$originalProgress = [IO.File]::ReadAllBytes($progressPath)
$original = [IO.File]::ReadAllBytes($startupPath)
$text = $encoding.GetString($original)
$anchor = 'Code : struct.begin'
$at = $text.IndexOf($anchor)
if ($at -lt 0) { throw 'Editor startup section missing.' }
$marker = 'PARITY price=' + [Guid]::NewGuid().ToString('N')
$startup = @(
    "      [*] = ;Log('$marker');"
    '      [*] = ;SetRandomKey(1);'
    '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
    '      [*] = ;TopologyBuild;'
) + $spawn
# the counters and prices are only set up once the game runs: read them at game time 3, like the pilot's orders
$progressText = $encoding.GetString($originalProgress)
$progressAnchor = '      [*] = ;gProgress.lastprogresstime := gametime;'
$progressAt = $progressText.IndexOf($progressAnchor)
if ($progressAt -lt 0) { throw 'Progress state section missing.' }
$progressCode = @('      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then', '      [*] = ;begin') + $prices + @('      [*] = ;end;', '')
try {
    [IO.File]::WriteAllBytes($progressPath, $encoding.GetBytes($progressText.Insert($progressAt, ($progressCode -join $newline))))
    [IO.File]::WriteAllBytes($startupPath, $encoding.GetBytes($text.Insert($at + $anchor.Length, $newline + ($startup -join $newline))))
    $launch = [DateTime]::UtcNow
    $session = Start-Process -FilePath $editor -WorkingDirectory $game -WindowStyle Hidden -PassThru
    $log = $null
    try {
        do {
            Start-Sleep -Seconds 1
            if (!$log) {
                $log = Get-ChildItem -LiteralPath $logFolder -Filter 'cos_*.log' |
                    Where-Object { $_.LastWriteTimeUtc -ge $launch.AddSeconds(-1) } |
                    Where-Object { Select-String -LiteralPath $_.FullName -Pattern $marker -SimpleMatch -Quiet } |
                    Select-Object -First 1
            }
            $found = if ($log) { @(Select-String -LiteralPath $log.FullName -Pattern 'PARITY price row=' -SimpleMatch).Count } else { 0 }
        } until ($found -ge @($rows).Count -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(90))
        if ($found -lt @($rows).Count) { throw "Only $found of $(@($rows).Count) prices logged. See $($log.FullName)." }
        Select-String -LiteralPath $log.FullName -Pattern 'PARITY price row=' -SimpleMatch | ForEach-Object {
            $m = [regex]::Match($_.Line, 'row=(\S+) food=(-?\d+) wood=(-?\d+) stone=(-?\d+) gold=(-?\d+) iron=(-?\d+) coal=(-?\d+)')
            [pscustomobject]@{ scenario = $m.Groups[1].Value; food = $m.Groups[2].Value; wood = $m.Groups[3].Value; stone = $m.Groups[4].Value
                gold = $m.Groups[5].Value; iron = $m.Groups[6].Value; coal = $m.Groups[7].Value }
        }
    }
    finally {
        if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
        $session.WaitForExit()
    }
}
finally {
    [IO.File]::WriteAllBytes($startupPath, $original)
    [IO.File]::WriteAllBytes($progressPath, $originalProgress)
}
