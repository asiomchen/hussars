<#
.SYNOPSIS
  Measures how long the original takes to train one unit (economy.csv e_train_* rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed with the producer building (a finished one, spawned like a unit) for player 0 and
  one pikeman for player 1. At game time 3 it orders one unit with the game's own _unit_OrderProduce; the progress state then logs the
  first moment the player's counter of that unit type is above 0. The result is that moment minus the order time.

.EXAMPLE
  .\tools\parity_mod\run-train.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('e_train_peasant', 'e_train_musketeer'),
    [int] $Runs = 3,
    [int] $Speed = 14   # the progress loop clamps the speed to 14 (1.4 times normal)
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$newline = "`r`n"
$invariant = [Globalization.CultureInfo]::InvariantCulture
$startupPath = 'scripts/editor.inc/onautoruneditor.inc'
$progressPath = 'data/scripts/progress/progress.inc/nothing.inc'
if (Get-Process editor, cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before measuring.' }

$economyCsv = Join-Path $PSScriptRoot '../../tests/parity/economy.csv'
$cases = Get-Content -LiteralPath $economyCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv |
    Where-Object { $_.scenario -in $Scenario -and [int]$_.run -le $Runs }
if (!$cases) { throw 'No train rows.' }

$setup = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
$orderStart = [Array]::IndexOf($setup, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }

$saved = @{}
foreach ($path in @($startupPath, $progressPath)) { $saved[$path] = [IO.File]::ReadAllBytes((Join-Path $game $path)) }
function Restore-Files { foreach ($path in $saved.Keys) { [IO.File]::WriteAllBytes((Join-Path $game $path), $saved[$path]) } }
function Write-Text([string] $Path, [string] $Text) { [IO.File]::WriteAllBytes((Join-Path $game $Path), $encoding.GetBytes($Text)) }
function Add-Code([string] $Text, [string] $Anchor, [string[]] $Code, [switch] $After) {
    $index = $Text.IndexOf($Anchor, [StringComparison]::Ordinal)
    if ($index -lt 0) { throw "Missing hook anchor: $Anchor" }
    $body = $Code -join $newline
    if ($After) { $index += $Anchor.Length; $body = $newline + $body } else { $body += $newline }
    return $Text.Insert($index, $body)
}

$results = foreach ($case in $cases) {
    $s = @{}
    foreach ($pair in $case.settings.Split(';')) { $k, $v = $pair.Split('=', 2); $s[$k] = $v }
    $seed = [int]$case.run
    $marker = 'PARITY train=' + [Guid]::NewGuid().ToString('N')

    $spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
        if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=1 $($s.producer);b=1 pikeman;nation=$($s.nation);gap=10';" }
        # the producer is a building: the game's WriteNew creates and finishes it only with the buildings race
        elseif ($_ -match 'fracename := gc_racename_units') { $_ + ' if (side = 0) then TPlayerArgs(parg).fracename := gc_racename_buildings;' }
        else { $_ }
    }
    $startup = @(
        "      [*] = ;Log('$marker');"
        "      [*] = ;SetRandomExtKey64(0, $seed);"
        "      [*] = ;SetTimeSpeedFactor($Speed);"
        '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
        '      [*] = ;TopologyBuild;'
    ) + $spawn + @('      [*] = ;gbool_editor_peacemode := True;')

    # the unit counter of the ordered type is the "it stands" signal; gPlayer[1].stat.resonlife[0] is the already-logged flag (nothing else uses it here)
    $progressCode = @(
        '      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then'
        '      [*] = ;begin'
        "      [*] = ;   var hznation : String = '$($s.nation)';"
        "      [*] = ;   var hzunit : String = '$($s.unit)';"
        '      [*] = ;   var hzcid : Integer = _country_GetIDBySID(hznation);'
        '      [*] = ;   var hzid : Integer = _unit_ConvertObjSIDToID(hzcid, hzunit);'
        '      [*] = ;   var hzplayer : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzbuilding : Integer = GetGameObjectHandleByIndex(0, hzplayer);'
        '      [*] = ;   var hzobj : Pointer = _unit_GetTObj(hzbuilding);',
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 0;'
        '      [*] = ;   _unit_OrderProduce(hzbuilding, hzcid, hzid, 1);'
        "      [*] = ;   Log('PARITY train ordered t=' + FloatToStr(GetGameTime()) + ' building=' + IntToStr(hzbuilding) + ' unit=' + IntToStr(hzid) + ' have=' + IntToStr(gPlayer[0].counter.all[hzcid][hzid]) + ' orders=' + IntToStr(TObj(hzobj).orders[0].itype));"
        '      [*] = ;end;'
        '      [*] = ;if (gametime >= 3) and (gPlayer[1].stat.resonlife[0] = 0) then'
        '      [*] = ;begin'
        "      [*] = ;   var hznation2 : String = '$($s.nation)';"
        '      [*] = ;   var hzcid2 : Integer = _country_GetIDBySID(hznation2);'
        "      [*] = ;   var hzunit2 : String = '$($s.unit)';"
        '      [*] = ;   var hzid2 : Integer = _unit_ConvertObjSIDToID(hzcid2, hzunit2);'
        '      [*] = ;   if (gPlayer[0].counter.all[hzcid2][hzid2] > 0) then'
        '      [*] = ;   begin'
        '      [*] = ;      gPlayer[1].stat.resonlife[0] := 1;'
        "      [*] = ;      Log('PARITY train stands t=' + FloatToStr(GetGameTime()));"
        '      [*] = ;   end;'
        '      [*] = ;end;'
        '      [*] = ;if (floor(gametime / 10) > floor(lastprogresstime / 10)) then'
        "      [*] = ;   Log('PARITY train tick t=' + FloatToStr(gametime));"
    )

    try {
        Write-Text $startupPath (Add-Code $encoding.GetString($saved[$startupPath]) 'Code : struct.begin' $startup -After)
        Write-Text $progressPath (Add-Code $encoding.GetString($saved[$progressPath]) '      [*] = ;gProgress.lastprogresstime := gametime;' $progressCode)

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
                if ($log) {
                    $text = Get-Content -LiteralPath $log.FullName -Raw
                    $ordered = [regex]::Match($text, 'PARITY train ordered t=(\S+) building=(\d+) unit=(-?\d+) have=(-?\d+) orders=(-?\d+)')
                    $stands = [regex]::Match($text, 'PARITY train stands t=(\S+)')
                }
            } until (($log -and $ordered.Success -and $stands.Success) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(240))
            if (!$log -or !$ordered.Success -or !$stands.Success) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        $t0 = [double]::Parse($ordered.Groups[1].Value, $invariant); $t1 = [double]::Parse($stands.Groups[1].Value, $invariant)
        [pscustomobject]@{ scenario = $case.scenario; run = $seed; ordered = $t0; stands = $t1; seconds = [math]::Round($t1 - $t0, 3) }
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
