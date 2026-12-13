<#
.SYNOPSIS
  Measures the original's food upkeep and famine deaths (economy.csv e_upkeep_* and e_famine_* rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed with `count` units for player 0 (and one pikeman for player 1, only so the
  editor has two sides) in peace mode. At game time 3 it logs the food stock (famine rows: after setting it to 0), `minutes` later it
  logs the stock again and how many of the units are alive. The famine rule in units/unit.inc/nothing.inc only runs in game mode, so
  for famine rows the runner patches that one mode check to `True` (restored afterwards, like every file it touches).

.EXAMPLE
  .\tools\parity_mod\run-economy.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('e_upkeep_musketeer', 'e_famine_musketeer'),
    [int] $Runs = 3,
    [int] $Speed = 10,   # SetTimeSpeedFactor: 10 is normal game speed, 14 is the fastest the game itself offers
    [double] $Minutes = 0,   # shorter probe than the csv row
    [int] $Count = 0   # other number of units than the csv row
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
$unitPath = 'data/scripts/units/unit.inc/nothing.inc'
if (Get-Process editor, cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before measuring.' }

$economyCsv = Join-Path $PSScriptRoot '../../tests/parity/economy.csv'
$cases = Get-Content -LiteralPath $economyCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv |
    Where-Object { $_.scenario -in $Scenario -and [int]$_.run -le $Runs }
if (!$cases) { throw 'No upkeep or famine rows.' }

$setup = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
$orderStart = [Array]::IndexOf($setup, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }

$saved = @{}
foreach ($path in @($startupPath, $progressPath, $unitPath)) { $saved[$path] = [IO.File]::ReadAllBytes((Join-Path $game $path)) }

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
    $unitCount = if ($Count -gt 0) { $Count } else { [int]$s.count }
    $runMinutes = if ($Minutes -gt 0) { $Minutes } else { [double]::Parse($s.minutes, $invariant) }
    $seconds = [int]($runMinutes * 60)
    $endTime = 3 + $seconds
    $famine = $case.kind -eq 'famine'
    $marker = 'PARITY eco=' + [Guid]::NewGuid().ToString('N')

    $spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
        if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=$unitCount $($s.unit);b=1 pikeman;nation=$($s.nation);gap=40';" } else { $_ }
    }
    $startup = @(
        "      [*] = ;Log('$marker');"
        "      [*] = ;SetRandomExtKey64(0, $seed);"
        "      [*] = ;SetTimeSpeedFactor($Speed);"
        '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
        '      [*] = ;TopologyBuild;'
    ) + $spawn + @('      [*] = ;gbool_editor_peacemode := True;')

    $startCode = @('      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then', '      [*] = ;begin')
    $startCode += @('      [*] = ;   _control_MoveCameraToPosition(0, 0, 0, True);', '      [*] = ;   var hzcx2, hzcy2, hzcz2 : Float;', '      [*] = ;   GetCameraTargetPosition(hzcx2, hzcy2, hzcz2);', "      [*] = ;   Log('PARITY camera at 3 s x=' + FloatToStr(hzcx2) + ' y=' + FloatToStr(hzcy2) + ' z=' + FloatToStr(hzcz2));")
    if ($famine) { $startCode += '      [*] = ;   _res_SetResToPlayerByIndex(0, 1, 0);' }
    $startCode += @(
        "      [*] = ;   Log('PARITY eco start t=' + FloatToStr(GetGameTime()) + ' food=' + IntToStr(not gPlayer[0].res[1]) + ' consume=' + IntToStr(gPlayer[0].counter.resconsume[1]) + ' difficulty=' + IntToStr(gPlayer[0].difficulty));"
        '      [*] = ;end;'
    )
    $tickCode = @(
        '      [*] = ;if (gametime >= 3) and (deltatime > 0) then _player_ProcessResourceConsume(0, deltatime);',
        '      [*] = ;if (floor(gametime / 30) > floor(lastprogresstime / 30)) then',
        "      [*] = ;   Log('PARITY eco tick t=' + FloatToStr(gametime) + ' food=' + IntToStr(not gPlayer[0].res[1]) + ' setres=' + IntToStr(not gPlayer[0].setres[1]) + ' rem=' + IntToStr(gPlayer[0].counter.resconsumeremains[1]) + ' consume=' + IntToStr(gPlayer[0].counter.resconsume[1]));"
    )
    $endCode = @(
        "      [*] = ;if (lastprogresstime < $endTime) and (gametime >= $endTime) then"
        '      [*] = ;begin'
        '      [*] = ;   gIntegerList.Clear;'
        '      [*] = ;   _misc_MakeListObjectsInRadius(0, 0, 200, True, (1 shl gc_obj_material_body) or (1 shl gc_obj_material_iron), 0, False, gIntegerList);'
        '      [*] = ;   var hzn : Integer = 0;'
        '      [*] = ;   var hzu : Integer;'
        '      [*] = ;   for hzu := 0 to gIntegerList.GetCount - 1 do'
        '      [*] = ;   begin'
        '      [*] = ;      var hzobj : Pointer = _unit_GetTObj(gIntegerList.Get(hzu));'
        '      [*] = ;      if (hzobj <> nil) then'
        '      [*] = ;      begin'
        '      [*] = ;         if (not TObj(hzobj).bdead) then'
        '      [*] = ;         begin'
        '      [*] = ;            if (TObj(hzobj).pl = 0) then hzn := hzn + 1;'
        '      [*] = ;         end;'
        '      [*] = ;      end;'
        '      [*] = ;   end;'
        "      [*] = ;   Log('PARITY eco end t=' + FloatToStr(GetGameTime()) + ' food=' + IntToStr(not gPlayer[0].res[1]) + ' alive=' + IntToStr(hzn) + ' famine=' + BoolToStr(gPlayer[0].bfamine));"
        '      [*] = ;end;'
    )

    try {
        Write-Text $startupPath (Add-Code $encoding.GetString($saved[$startupPath]) 'Code : struct.begin' $startup -After)
        Write-Text $progressPath (Add-Code $encoding.GetString($saved[$progressPath]) '      [*] = ;gProgress.lastprogresstime := gametime;' ($startCode + $tickCode + $endCode))
        if ($famine) {
            # the famine check is the first game-mode test after `gProfile.bFamine`: let it run in the editor too
            $unitText = $encoding.GetString($saved[$unitPath])
            $famineAt = $unitText.IndexOf('if gProfile.bFamine and (gPlayer[plInd].bfamine)', [StringComparison]::Ordinal)
            if ($famineAt -lt 0) { throw 'Famine rule not found in the unit script.' }
            $modeTest = 'if (gInterface.gamemode=gc_gamemode_game) or (gInterface.gamemode=gc_gamemode_spectator) then'
            $modeAt = $unitText.IndexOf($modeTest, $famineAt, [StringComparison]::Ordinal)
            if ($modeAt -lt 0) { throw 'Famine game-mode test not found.' }
            Write-Text $unitPath $unitText.Remove($modeAt, $modeTest.Length).Insert($modeAt, 'if True then')
        }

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
                    $first = [regex]::Match($text, 'PARITY eco start t=(\S+) food=(-?\d+) consume=(-?\d+) difficulty=(-?\d+)')
                    $last = [regex]::Match($text, 'PARITY eco end t=(\S+) food=(-?\d+) alive=(\d+) famine=(\S+)')
                }
            } until (($log -and $first.Success -and $last.Success) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(90 + $seconds * 10.0 / $Speed))
            if (!$log -or !$first.Success -or !$last.Success) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        [pscustomobject]@{
            scenario = $case.scenario; run = $seed; start_t = $first.Groups[1].Value; end_t = $last.Groups[1].Value
            food_start = [int]$first.Groups[2].Value; food_end = [int]$last.Groups[2].Value
            food_used = [int]$first.Groups[2].Value - [int]$last.Groups[2].Value
            consume = [int]$first.Groups[3].Value; difficulty = [int]$first.Groups[4].Value
            alive = [int]$last.Groups[3].Value; deaths = $unitCount - [int]$last.Groups[3].Value; famine = $last.Groups[4].Value
        }
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
