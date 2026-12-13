<#
.SYNOPSIS
  Measures how long the original takes to build a building (economy.csv e_build_* rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed with `peasants` peasants for player 0 standing 3 tiles from the site. At game
  time 3 the game's own _player_ConstructBuildingList places the site at the map middle and orders all of them to build it. The progress
  state then logs the first moment the site's hit points rise above the 10 it starts with (the first hammer hit) and the moment it is
  finished. The row's seconds are finished minus first hit.

.EXAMPLE
  .\tools\parity_mod\run-build.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('e_build_house_1', 'e_build_house_10', 'e_build_barracks_10', 'e_build_mill_10'),
    [int] $Runs = 3,
    [switch] $Trace,   # log the site's hit points whenever they change (one line per hammer hit), to see when the builders start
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
if (!$cases) { throw 'No build rows.' }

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
    $marker = 'PARITY build=' + [Guid]::NewGuid().ToString('N')

    $spawn = $setup[0..($orderStart - 1)] | ForEach-Object {
        if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = 'a=$($s.peasants) peaeng;b=0 pikeman;nation=$($s.nation);gap=6';" }
        else { $_ }
    }
    $startup = @(
        "      [*] = ;Log('$marker');"
        "      [*] = ;SetRandomExtKey64(0, $seed);"
        "      [*] = ;SetTimeSpeedFactor($Speed);"
        '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
        '      [*] = ;TopologyBuild;'
    ) + $spawn + @('      [*] = ;gbool_editor_peacemode := True;')

    # gPlayer[1].stat.resonlife[0..2] carry the state between ticks (nothing else uses player 1's stats here): first hit logged, finished logged, site handle
    $progressCode = @(
        '      [*] = ;if (gPlayer[1].stat.resonlife[2] = 0) and (gametime >= 3) and ((not gPlayer[0].res[1]) > 1000) then   // resources are synced a tick or two after the start; a failed order (site 0) is tried again'
        '      [*] = ;begin'
        "      [*] = ;   var hznation : String = '$($s.nation)';"
        "      [*] = ;   var hzsid : String = '$($s.building)';"
        '      [*] = ;   var hzcid : Integer = _country_GetIDBySID(hznation);'
        '      [*] = ;   var hzplayer : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   gIntegerList.Clear;'
        '      [*] = ;   _misc_MakeListObjectsInRadius(0, 0, 200, True, (1 shl gc_obj_material_body) or (1 shl gc_obj_material_iron), 0, False, gIntegerList);'
        '      [*] = ;   var hzpeasants : Integer = gIntegerList.GetCount;'
        '      [*] = ;   var hzsite : Integer = _player_ConstructBuildingList(hzplayer, hzcid, hzsid, 0, 0, gIntegerList, True, False);'
        '      [*] = ;   gPlayer[1].stat.resonlife[2] := hzsite;'
        "      [*] = ;   Log('PARITY build ordered t=' + FloatToStr(GetGameTime()) + ' site=' + IntToStr(hzsite) + ' peasants=' + IntToStr(hzpeasants));"
        '      [*] = ;end;'
        '      [*] = ;if (gametime >= 3) and (gPlayer[1].stat.resonlife[2] <> 0) then'
        '      [*] = ;begin'
        '      [*] = ;   var hzobj : Pointer = _unit_GetTObj(gPlayer[1].stat.resonlife[2]);'
        '      [*] = ;   if (hzobj <> nil) then'
        '      [*] = ;   begin'
        '      [*] = ;      if (gPlayer[1].stat.resonlife[0] = 0) and (TObj(hzobj).hp > 10) then'
        '      [*] = ;      begin'
        '      [*] = ;         gPlayer[1].stat.resonlife[0] := 1;'
        "      [*] = ;         Log('PARITY build first t=' + FloatToStr(GetGameTime()) + ' hp=' + IntToStr(TObj(hzobj).hp) + ' builders=' + IntToStr(gCustomObjPoints[TObj(hzobj).cid, TObj(hzobj).id].builderCount) + ' maxhp=' + IntToStr(gPlayer[0].objbase[TObj(hzobj).cid][TObj(hzobj).id].maxhp));"
        '      [*] = ;      end;'
        '      [*] = ;      if (TObj(hzobj).hp <> gPlayer[1].stat.resonlife[3]) then'
        '      [*] = ;      begin'
        '      [*] = ;         gPlayer[1].stat.resonlife[3] := TObj(hzobj).hp;'
        $(if ($Trace) { "      [*] = ;         Log('PARITY build hp t=' + FloatToStr(GetGameTime()) + ' hp=' + IntToStr(TObj(hzobj).hp));" })
        '      [*] = ;      end;'
        '      [*] = ;      if (gPlayer[1].stat.resonlife[1] = 0) and (TObj(hzobj).bbuilt) then'
        '      [*] = ;      begin'
        '      [*] = ;         gPlayer[1].stat.resonlife[1] := 1;'
        "      [*] = ;         Log('PARITY build done t=' + FloatToStr(GetGameTime()) + ' hp=' + IntToStr(TObj(hzobj).hp));"
        '      [*] = ;      end;'
        '      [*] = ;   end;'
        '      [*] = ;end;'
        '      [*] = ;if (floor(gametime / 30) > floor(lastprogresstime / 30)) then'
        "      [*] = ;   Log('PARITY build tick t=' + FloatToStr(gametime));"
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
                    $ordered = [regex]::Match($text, 'PARITY build ordered t=(\S+) site=(-?\d+) peasants=(\d+)')
                    $first = [regex]::Match($text, 'PARITY build first t=(\S+) hp=(\d+) builders=(-?\d+) maxhp=(\d+)')
                    $stands = [regex]::Match($text, 'PARITY build done t=(\S+) hp=(\d+)')
                }
            } until (($log -and $ordered.Success -and $first.Success -and $stands.Success) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(900))
            if (!$log -or !$ordered.Success -or !$first.Success -or !$stands.Success) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        $t0 = [double]::Parse($ordered.Groups[1].Value, $invariant); $tf = [double]::Parse($first.Groups[1].Value, $invariant); $t1 = [double]::Parse($stands.Groups[1].Value, $invariant)
        $row = [pscustomobject]@{ scenario = $case.scenario; run = $seed; peasants = [int]$ordered.Groups[3].Value; builders = [int]$first.Groups[3].Value; first_hp = [int]$first.Groups[2].Value; maxhp = [int]$first.Groups[4].Value; ordered = $t0; first_hit = [math]::Round($tf - $t0, 3); done = [math]::Round($t1 - $t0, 3); seconds = [math]::Round($t1 - $tf, 3) }
        Write-Host ($row | ConvertTo-Json -Compress)
        $row
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
