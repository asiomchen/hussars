<#
.SYNOPSIS
  Measures what an academy upgrade does in the original: its research time, what it takes, and the value it changes (economy.csv u_* rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed. At game time 3 the progress state builds an academy for player 0 (the game's WriteNew),
  gives the player plenty of everything, and logs the probed value ("before"). At game time 4 it does what the interface does for a research click
  (writeupgrade.inc): _unit_OrderUpgrade, _unit_ApplyUpgradeCostBySID, inprogress and timestart. Each progress step looks for upgstate.done and logs
  the research time and the probed value ("after"). Prerequisites are not checked (the order functions never do).
  Probes: damage:SID:SLOT, shield:SID, eff:RES (resefficiency), speed:SID (objbase.speed), fieldlife.

.EXAMPLE
  .\tools\parity_mod\run-upgrade.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3 -Speed 40
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @(),
    [int] $Runs = 3,
    [int] $FirstRun = 1,
    [int] $Speed = 14
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$newline = "`r`n"
$startupPath = 'scripts/editor.inc/onautoruneditor.inc'
$progressPath = 'data/scripts/progress/progress.inc/nothing.inc'
if (Get-Process editor, cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before measuring.' }

$economyCsv = Join-Path $PSScriptRoot '../../tests/parity/economy.csv'
$cases = Get-Content -LiteralPath $economyCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv |
    Where-Object { $_.kind -eq 'upgrade' -and ($Scenario.Count -eq 0 -or $_.scenario -in $Scenario) -and [int]$_.run -le $Runs -and [int]$_.run -ge $FirstRun }
if (!$cases) { throw 'No upgrade rows.' }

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

function Probe-Code([string] $Probe, [string] $Tag, [string] $C) {
    $p = $Probe.Split(':')
    $lines = @()
    $resIndex = @{ food = 1; wood = 2; stone = 3; gold = 4; iron = 5; coal = 6 }
    switch ($p[0]) {
        'damage' {
            $lines += "      [*] = ;   var hzsid$Tag : String = '$($p[1])';"
            $lines += "      [*] = ;   var hzid$Tag : Integer = _unit_ConvertObjSIDToID($C, hzsid$Tag);"
            $lines += "      [*] = ;   Log('PARITY upg $Tag value=' + IntToStr(gPlayer[0].objbase[$C][hzid$Tag].weapon[0].damage) + ',' + IntToStr(gPlayer[0].objbase[$C][hzid$Tag].weapon[1].damage) + ',' + IntToStr(gPlayer[0].objbase[$C][hzid$Tag].weapon[2].damage));"
        }
        'shield' {
            $lines += "      [*] = ;   var hzsid$Tag : String = '$($p[1])';"
            $lines += "      [*] = ;   var hzid$Tag : Integer = _unit_ConvertObjSIDToID($C, hzsid$Tag);"
            $lines += "      [*] = ;   Log('PARITY upg $Tag value=' + IntToStr(gPlayer[0].objbase[$C][hzid$Tag].shield));"
        }
        'speed' {
            $lines += "      [*] = ;   var hzsid$Tag : String = '$($p[1])';"
            $lines += "      [*] = ;   var hzid$Tag : Integer = _unit_ConvertObjSIDToID($C, hzsid$Tag);"
            $lines += "      [*] = ;   Log('PARITY upg $Tag value=' + FloatToStr(gPlayer[0].objbase[$C][hzid$Tag].speed));"
        }
        'eff' { $lines += "      [*] = ;   Log('PARITY upg $Tag value=' + IntToStr(gPlayer[0].resefficiency[$C][$($resIndex[$p[1]])]));" }
        'fieldlife' { $lines += "      [*] = ;   Log('PARITY upg $Tag value=' + IntToStr(gPlayer[0].fieldlife));" }
        default { throw "Unknown probe $Probe" }
    }
    return $lines
}

$results = foreach ($case in $cases) {
    $s = @{}
    foreach ($pair in $case.settings.Split(';')) { $k, $v = $pair.Split('=', 2); $s[$k] = $v }
    $seed = [int]$case.run
    $marker = 'PARITY upgrade=' + [Guid]::NewGuid().ToString('N')
    $spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
        if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=1 peaeng;b=0 pikeman;nation=$($s.nation);gap=10';" } else { $_ }
    }
    $startup = @(
        "      [*] = ;Log('$marker');"
        "      [*] = ;SetRandomExtKey64(0, $seed);"
        "      [*] = ;SetTimeSpeedFactor($Speed);"
        '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
        '      [*] = ;TopologyBuild;'
    ) + $spawn + @('      [*] = ;gbool_editor_peacemode := True;')

    # gPlayer[1].stat.resonlife: 0 = state (0 waiting, 1 academy placed, 2 ordered, 3 done), 1 = academy handle, 2 = order time * 1000, 3 = upgrade index
    $progressCode = @(
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 0) and (gametime >= 3) and ((not gPlayer[0].res[1]) > 1000) then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 1;'
        "      [*] = ;   var hznation : String = '$($s.nation)';"
        "      [*] = ;   var hzbase : String = '$($s.upgrade.Split('.')[0])';"
        '      [*] = ;   var hzcid : Integer = _country_GetIDBySID(hznation);'
        '      [*] = ;   var hzplayer : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzparg : Pointer = StateMachineGetArgDataByInd(GetPlayerStateMachineHandle(hzplayer), gc_argplayer_plr);'
        '      [*] = ;   TPlayerArgs(hzparg).fposx := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fposz := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fracename := gc_racename_buildings;'
        '      [*] = ;   TPlayerArgs(hzparg).fbasename := hzbase;'
        '      [*] = ;   TPlayerArgs(hzparg).fcid := -hzcid;'
        '      [*] = ;   PlayerExecuteStateByHandle(hzplayer, ''WriteNew'');'
        '      [*] = ;   gPlayer[1].stat.resonlife[1] := TPlayerArgs(hzparg).fresult;'
        "      [*] = ;   Log('PARITY upg placed ' + hzbase + ' handle=' + IntToStr(gPlayer[1].stat.resonlife[1]));"
        '      [*] = ;   var hzr : Integer;'
        '      [*] = ;   for hzr := 1 to 6 do _res_AddResToPlayerByIndex(0, hzr, 1000000);'
        "      [*] = ;   Log('PARITY upg start-res ' + IntToStr(not gPlayer[0].res[1]) + ' ' + IntToStr(not gPlayer[0].res[2]) + ' ' + IntToStr(not gPlayer[0].res[3]) + ' ' + IntToStr(not gPlayer[0].res[4]) + ' ' + IntToStr(not gPlayer[0].res[5]) + ' ' + IntToStr(not gPlayer[0].res[6]));"
    ) + (Probe-Code $s.probe 'before' 'hzcid') + @(
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 1) and (gametime >= 4) then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 2;'
        "      [*] = ;   var hznation2 : String = '$($s.nation)';"
        "      [*] = ;   var hzupgsid : String = '$($s.upgrade)';"
        '      [*] = ;   var hzcid2 : Integer = _country_GetIDBySID(hznation2);'
        '      [*] = ;   var hzplayer2 : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzupg : Integer = _country_GetUpgradeIndexByUpgradeID(hzcid2, hzupgsid, False);'
        '      [*] = ;   gPlayer[1].stat.resonlife[3] := hzupg;'
        '      [*] = ;   if _unit_CanApplyUpgradeCostBySID(hzplayer2, hzcid2, hzupgsid) then'
        '      [*] = ;   begin'
        '      [*] = ;      _unit_OrderUpgrade(gPlayer[1].stat.resonlife[1], hzupgsid);'
        '      [*] = ;      _unit_ApplyUpgradeCostBySID(hzplayer2, hzcid2, hzupgsid);'
        '      [*] = ;      gPlayer[0].upgstate[hzcid2][hzupg].inprogress := True;'
        '      [*] = ;      gPlayer[0].upgstate[hzcid2][hzupg].timestart := GetGameTime;'
        '      [*] = ;   end;'
        '      [*] = ;   gPlayer[1].stat.resonlife[2] := floor(gametime * 1000);'
        "      [*] = ;   Log('PARITY upg ordered t=' + FloatToStr(GetGameTime()) + ' index=' + IntToStr(hzupg) );"
        "      [*] = ;   Log('PARITY upg after-cost ' + IntToStr(not gPlayer[0].res[1]) + ' ' + IntToStr(not gPlayer[0].res[2]) + ' ' + IntToStr(not gPlayer[0].res[3]) + ' ' + IntToStr(not gPlayer[0].res[4]) + ' ' + IntToStr(not gPlayer[0].res[5]) + ' ' + IntToStr(not gPlayer[0].res[6]));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) then'
        '      [*] = ;begin'
        "      [*] = ;   var hznation3 : String = '$($s.nation)';"
        '      [*] = ;   var hzcid3 : Integer = _country_GetIDBySID(hznation3);'
        '      [*] = ;   if gPlayer[0].upgstate[hzcid3][gPlayer[1].stat.resonlife[3]].done then'
        '      [*] = ;   begin'
        '      [*] = ;      gPlayer[1].stat.resonlife[0] := 3;'
        "      [*] = ;      Log('PARITY upg done t=' + FloatToStr(GetGameTime()) + ' took=' + FloatToStr(GetGameTime() - gPlayer[1].stat.resonlife[2] / 1000));"
    ) + (Probe-Code $s.probe 'after' 'hzcid3' | ForEach-Object { '   ' + $_ }) + @(
        "      [*] = ;      Log('PARITY upg end');"
        '      [*] = ;   end;'
        '      [*] = ;end;'
    )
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
                if ($log) { $text = Get-Content -LiteralPath $log.FullName -Raw; $end = $text -match 'PARITY upg end' }
            } until (($log -and $end) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(300))
            if (!$log -or !$end) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        $before = [regex]::Match($text, 'PARITY upg before value=(\S+)').Groups[1].Value
        $after = [regex]::Match($text, 'PARITY upg after value=(\S+)').Groups[1].Value
        $took = [regex]::Match($text, 'PARITY upg done t=\S+ took=(\S+)').Groups[1].Value
        $r0 = [regex]::Match($text, 'PARITY upg start-res ([\d -]+)').Groups[1].Value.Trim()
        $r1 = [regex]::Match($text, 'PARITY upg after-cost ([\d -]+)').Groups[1].Value.Trim()
        $cost = ($r0.Split(' ') | ForEach-Object -Begin { $i = 0; $b = $r1.Split(' ') } -Process { [int]$_ - [int]$b[$i]; $i++ }) -join ' '
        $row = [pscustomobject]@{ scenario = $case.scenario; run = $seed; before = $before; after = $after; seconds = $took; cost = $cost }
        Write-Host ($row | ConvertTo-Json -Compress)
        $row
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
