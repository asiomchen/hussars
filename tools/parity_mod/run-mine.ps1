<#
.SYNOPSIS
  Measures how much gold the original's mine pays per minute for N peasants inside (economy.csv e_mine_* rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed with `peasants` peasants for player 0 and a finished mine at the map middle (the
  game's WriteNew with the buildings race). At game time 4 every peasant is ordered inside with _unit_OrderGoInside, and from then on the
  progress state calls _player_ProcessResourceIncome every tick (the editor does not run the player's income by itself). The player's
  gold is read at the order and `minutes` later; per_min is the difference divided by `minutes`. -Trace logs every change of the gold
  amount: the size and rhythm of the income steps.

.EXAMPLE
  .\tools\parity_mod\run-mine.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 2 -Speed 40
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('e_mine_gold_1', 'e_mine_gold_3', 'e_mine_gold_5'),
    [int] $Runs = 3,
    [switch] $Trace,   # log every change of the gold amount
    [double] $Minutes = 0,   # override the row's minutes (a short debugging run)
    [int] $Speed = 14   # SetTimeSpeedFactor: 10 is normal speed; the progress loop's own caps (7, 10, 14) are patched to this number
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
if (!$cases) { throw 'No mine rows.' }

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
    if ($Minutes -gt 0) { $s.minutes = [string]$Minutes }
    $marker = 'PARITY mine=' + [Guid]::NewGuid().ToString('N')

    $spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
        if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=$($s.peasants) peaeng;b=0 pikeman;nation=$($s.nation);gap=10';" }
        else { $_ }
    }
    $startup = @(
        "      [*] = ;Log('$marker');"
        "      [*] = ;SetRandomExtKey64(0, $seed);"
        "      [*] = ;SetTimeSpeedFactor($Speed);"
        '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
        '      [*] = ;TopologyBuild;'
    ) + $spawn + @('      [*] = ;gbool_editor_peacemode := True;')

    # gPlayer[1].stat.resonlife[0..4] carry the state between ticks (nothing else uses player 1's stats here):
    # 0 = nothing placed yet / 1 = placed / 2 = ordered / 3 = done, 1 = gold at the order, 2 = game time of the order times 100,
    # 3 = the mine, 4 = the gold amount last seen
    $progressCode = @(
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 0) and (gametime >= 3) and ((not gPlayer[0].res[1]) > 1000) then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 1;'
        "      [*] = ;   var hznation : String = '$($s.nation)';"
        "      [*] = ;   var hzmine : String = '$($s.mine)';"
        '      [*] = ;   var hzcid : Integer = _country_GetIDBySID(hznation);'
        '      [*] = ;   var hzplayer : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzparg : Pointer = StateMachineGetArgDataByInd(GetPlayerStateMachineHandle(hzplayer), gc_argplayer_plr);'
        '      [*] = ;   TPlayerArgs(hzparg).fposx := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fposz := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fracename := gc_racename_buildings;'
        '      [*] = ;   TPlayerArgs(hzparg).fbasename := hzmine;'
        '      [*] = ;   TPlayerArgs(hzparg).fcid := -hzcid;'
        '      [*] = ;   PlayerExecuteStateByHandle(hzplayer, ''WriteNew'');'
        "      [*] = ;   Log('PARITY mine placed t=' + FloatToStr(GetGameTime()));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 1) and (gametime >= 4) then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 2;'
        '      [*] = ;   var hzplayer2 : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   gIntegerList.Clear;'
        '      [*] = ;   var hzmineHnd : Integer = 0;'
        '      [*] = ;   var hzi : Integer;'
        '      [*] = ;   for hzi := 0 to GetPlayerGameObjectsCountByHandle(hzplayer2) - 1 do'
        '      [*] = ;   begin'
        '      [*] = ;      var hzh : Integer = GetGameObjectHandleByIndex(hzi, hzplayer2);'
        '      [*] = ;      var hzo : Pointer = _unit_GetTObj(hzh);'
        '      [*] = ;      if (hzo <> nil) then'
        '      [*] = ;      begin'
        '      [*] = ;         if (gObjProp[TObj(hzo).cid][TObj(hzo).id].bbuilding) then hzmineHnd := hzh'
        '      [*] = ;         else gIntegerList.Add(hzh);'
        '      [*] = ;      end;'
        '      [*] = ;   end;'
        '      [*] = ;   gPlayer[1].stat.resonlife[3] := hzmineHnd;'
        '      [*] = ;   var hzcount : Integer = gIntegerList.GetCount;'
        '      [*] = ;   var hzj : Integer;'
        '      [*] = ;   for hzj := 0 to hzcount - 1 do'
        '      [*] = ;   begin'
        '      [*] = ;      _unit_ClearOrders(gIntegerList.Get(hzj));'
        '      [*] = ;      _unit_OrderGoInside(gIntegerList.Get(hzj), hzmineHnd);'
        '      [*] = ;   end;'
        '      [*] = ;   gPlayer[1].stat.resonlife[1] := not gPlayer[0].res[4];'
        '      [*] = ;   gPlayer[1].stat.resonlife[4] := not gPlayer[0].res[4];'
        '      [*] = ;   gPlayer[1].stat.resonlife[2] := floor(gametime * 100);'
        "      [*] = ;   Log('PARITY mine ordered t=' + FloatToStr(GetGameTime()) + ' peasants=' + IntToStr(hzcount) + ' mine=' + IntToStr(hzmineHnd) + ' have=' + IntToStr(gPlayer[1].stat.resonlife[1]));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and (deltatime > 0) then _player_ProcessResourceIncome(0, deltatime);'
        $(if ($Trace) { "      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and ((not gPlayer[0].res[4]) <> gPlayer[1].stat.resonlife[4]) then begin gPlayer[1].stat.resonlife[4] := not gPlayer[0].res[4]; Log('PARITY mine gold t=' + FloatToStr(GetGameTime()) + ' have=' + IntToStr(not gPlayer[0].res[4]) + ' income=' + IntToStr(gPlayer[0].counter.resincome[4])); end;" })
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and (gametime - gPlayer[1].stat.resonlife[2] / 100 >= ' + ([double]$s.minutes * 60) + ') then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 3;'
        "      [*] = ;   Log('PARITY mine end t=' + FloatToStr(GetGameTime()) + ' have=' + IntToStr(not gPlayer[0].res[4]) + ' income=' + IntToStr(gPlayer[0].counter.resincome[4]));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and (floor(gametime / 30) > floor(lastprogresstime / 30)) then'
        "      [*] = ;   Log('PARITY mine tick t=' + FloatToStr(gametime) + ' have=' + IntToStr(not gPlayer[0].res[4]) + ' income=' + IntToStr(gPlayer[0].counter.resincome[4]));"
    )
    $progressCode = @($progressCode | Where-Object { $_ })   # the trace line is $null without -Trace
    try {
        Write-Text $startupPath (Add-Code $encoding.GetString($saved[$startupPath]) 'Code : struct.begin' $startup -After)
        $progressText = Add-Code $encoding.GetString($saved[$progressPath]) '      [*] = ;gProgress.lastprogresstime := gametime;' $progressCode
        $progressText = [regex]::Replace($progressText, 'gc_settings_gamespeed_[012]', [string]$Speed)
        Write-Text $progressPath $progressText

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
                    $ordered = [regex]::Match($text, 'PARITY mine ordered t=(\S+) peasants=(\d+) mine=(-?\d+) have=(-?\d+)')
                    $stands = [regex]::Match($text, 'PARITY mine end t=(\S+) have=(-?\d+) income=(-?\d+)')
                }
            } until (($log -and $ordered.Success -and $stands.Success) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(900))
            if (!$log -or !$ordered.Success -or !$stands.Success) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        $total = [int]$stands.Groups[2].Value - [int]$ordered.Groups[4].Value
        $row = [pscustomobject]@{ scenario = $case.scenario; run = $seed; peasants = [int]$ordered.Groups[2].Value; income = [int]$stands.Groups[3].Value; total = $total; per_min = [math]::Round($total / [double]$s.minutes, 2) }
        Write-Host ($row | ConvertTo-Json -Compress)
        $row
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
