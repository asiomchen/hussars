<#
.SYNOPSIS
  Measures how much the original's peasants gather in a fixed time (economy.csv e_gather_wood and e_gather_stone rows).

.DESCRIPTION
  Starts the hidden Windows editor once per row and seed with `peasants` peasants for player 0 standing next to a cluster of trees or
  stones 6 tiles from a storehouse at the map middle. At game time 3 the progress state creates the storehouse (the game's WriteNew)
  and the resource objects (CreatePlayerGameObjectHandleByHandle in the env race, as the map generator does), and at game time 4 it
  gives every peasant _unit_OrderGainResource on the first tree (the list helper aborts on trees). The player's amount of the resource is read when the order is given and
  `minutes` later; per_min is the difference divided by `minutes`.

.EXAMPLE
  .\tools\parity_mod\run-gather.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 2 -Speed 40
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('e_gather_wood', 'e_gather_stone'),
    [int] $Runs = 3,
    [int] $FirstRun = 1,   # skip rows already recorded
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
    Where-Object { $_.scenario -in $Scenario -and [int]$_.run -le $Runs -and [int]$_.run -ge $FirstRun }
if (!$cases) { throw 'No gather rows.' }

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
    $marker = 'PARITY gather=' + [Guid]::NewGuid().ToString('N')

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

    # gPlayer[1].stat.resonlife[0..3] carry the state between ticks (nothing else uses player 1's stats here):
    # 0 = nothing placed yet / 1 = placed / 2 = ordered / 3 = done, 1 = amount at the order, 2 = game time of the order times 100
    $restype = @{ food = 1; wood = 2; stone = 3 }[$s.res]
    $basename = @{ wood = 'leaftree'; stone = 'stones' }[$s.res]
    $progressCode = @(
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 0) and (gametime >= 3) and ((not gPlayer[0].res[1]) > 1000) then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 1;'
        "      [*] = ;   var hznation : String = '$($s.nation)';"
        "      [*] = ;   var hzsto : String = '$(if ($s.res -eq 'food') { 'eurmil' } else { 'eursto' })';"
        "      [*] = ;   var hzbase : String = '$basename';"
        '      [*] = ;   var hzcid : Integer = _country_GetIDBySID(hznation);'
        '      [*] = ;   var hzplayer : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzparg : Pointer = StateMachineGetArgDataByInd(GetPlayerStateMachineHandle(hzplayer), gc_argplayer_plr);'
        '      [*] = ;   TPlayerArgs(hzparg).fposx := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fposz := 0;'
        '      [*] = ;   TPlayerArgs(hzparg).fracename := gc_racename_buildings;'
        '      [*] = ;   TPlayerArgs(hzparg).fbasename := hzsto;'
        '      [*] = ;   TPlayerArgs(hzparg).fcid := -hzcid;'
        '      [*] = ;   PlayerExecuteStateByHandle(hzplayer, ''WriteNew'');'
        '      [*] = ;   var hzmill : Integer = TPlayerArgs(hzparg).fresult;'
        "      [*] = ;   Log('PARITY gather placed ' + hzsto + ' handle=' + IntToStr(hzmill));"
    ) + $(if ($s.res -eq 'food') { @(
        # WriteNew skips the built-state script that seeds a mill's fields, so seed them here (the mill's own call)
        '      [*] = ;   _unit_DoSeedWheat(hzmill, False);'
    ) } else { @() }) + @(
        '      [*] = ;   var hzenv : Integer = GetPlayerHandleByName(gc_racename_env);'
        '      [*] = ;   var hzk : Integer;'
        "      [*] = ;   for hzk := 0 to $(if ($s.res -eq 'food') { -1 } else { 5 }) do"
        '      [*] = ;   begin'
        "      [*] = ;      var hzx : Float = -$($s.dist) + (hzk div 3) * 1.5;"
        '      [*] = ;      var hzz : Float = ((hzk mod 3) - 1) * 1.5;'
        '      [*] = ;      var hzhnd : Integer = CreatePlayerGameObjectHandleByHandle(hzenv, gc_racename_env, hzbase, hzx, RayCastHeight(hzx, hzz), hzz);'
        '      [*] = ;      if (hzk = 1) then gPlayer[1].stat.resonlife[3] := hzhnd;'
        '      [*] = ;      var hzres : Pointer = _res_GetTRes(hzhnd);'
        '      [*] = ;      if (hzres <> nil) then TRes(hzres).hp := 10000000;'
        "      [*] = ;      Log('PARITY gather node ' + IntToStr(hzhnd) + ' x=' + FloatToStr(hzx));"
        '      [*] = ;   end;'
        '      [*] = ;end;'
        # sown fields ripen after 4 * 21.875 s (env nothing.inc), so food peasants start at 95 s
        "      [*] = ;if (gPlayer[1].stat.resonlife[0] = 1) and (gametime >= $(if ($s.res -eq 'food') { 95 } else { 4 })) then"
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 2;'
        '      [*] = ;   gIntegerList.Clear;'
        '      [*] = ;   var hzplayer2 : Integer = GetPlayerHandleByIndex(0);'
        '      [*] = ;   var hzi : Integer;'
        '      [*] = ;   for hzi := 0 to GetPlayerGameObjectsCountByHandle(hzplayer2) - 1 do'
        '      [*] = ;   begin'
        '      [*] = ;      var hzh : Integer = GetGameObjectHandleByIndex(hzi, hzplayer2);'
        '      [*] = ;      var hzo : Pointer = _unit_GetTObj(hzh);'
        '      [*] = ;      if (hzo <> nil) then'
        '      [*] = ;         if (not gObjProp[TObj(hzo).cid][TObj(hzo).id].bbuilding) then gIntegerList.Add(hzh);'
        '      [*] = ;   end;'
        '      [*] = ;   var hzcount : Integer = gIntegerList.GetCount;'
    ) + $(if ($s.res -eq 'food') { @(
        # the mill's own tag state orders its fields when it is built; take the field nearest the peasants
        '      [*] = ;   var hzenv2 : Integer = GetPlayerHandleByName(gc_racename_env);'
        '      [*] = ;   var hzbest : Float = 1000;'
        '      [*] = ;   var hzfields : Integer = 0;'
        '      [*] = ;   var hzq : Integer;'
        '      [*] = ;   for hzq := 0 to GetPlayerGameObjectsCountByHandle(hzenv2) - 1 do'
        '      [*] = ;   begin'
        '      [*] = ;      var hze : Integer = GetGameObjectHandleByIndex(hzq, hzenv2);'
        '      [*] = ;      var hzr : Pointer = _res_GetTRes(hze);'
        '      [*] = ;      if (hzr <> nil) then'
        '      [*] = ;         if (TRes(hzr).itype = gc_resource_type_food) then'
        '      [*] = ;         begin'
        '      [*] = ;            hzfields := hzfields + 1;'
        '      [*] = ;            var hzd : Float = VectorDistance(-5, 0, 0, GetGameObjectPositionXByHandle(hze), 0, GetGameObjectPositionZByHandle(hze));'
        '      [*] = ;            if (hzd < hzbest) then'
        '      [*] = ;            begin'
        '      [*] = ;               hzbest := hzd;'
        '      [*] = ;               gPlayer[1].stat.resonlife[3] := hze;'
        '      [*] = ;            end;'
        '      [*] = ;         end;'
        '      [*] = ;   end;'
        "      [*] = ;   Log('PARITY gather fields n=' + IntToStr(hzfields) + ' nearest=' + FloatToStr(hzbest));"
    ) } else { @() }) + @(
        "      [*] = ;   Log('PARITY gather listed n=' + IntToStr(hzcount));"
        '      [*] = ;   var hzj : Integer;'
        '      [*] = ;   for hzj := 0 to hzcount - 1 do'
        '      [*] = ;   begin'
        "      [*] = ;      if (hzj = 0) then Log('PARITY gather order step 1');"
        '      [*] = ;      _unit_ClearOrders(gIntegerList.Get(hzj));'
        "      [*] = ;      if (hzj = 0) then Log('PARITY gather order step 2');"
        "      [*] = ;      _unit_OrderGainResource(gIntegerList.Get(hzj), gPlayer[1].stat.resonlife[3], GetGameObjectPositionXByHandle(gPlayer[1].stat.resonlife[3]), GetGameObjectPositionZByHandle(gPlayer[1].stat.resonlife[3]));"
        "      [*] = ;      if (hzj = 0) then Log('PARITY gather order step 3');"
        '      [*] = ;   end;'
        "      [*] = ;   gPlayer[1].stat.resonlife[1] := not gPlayer[0].res[$restype];"
        '      [*] = ;   gPlayer[1].stat.resonlife[2] := floor(gametime * 100);'
        "      [*] = ;   Log('PARITY gather ordered t=' + FloatToStr(GetGameTime()) + ' peasants=' + IntToStr(hzcount) + ' have=' + IntToStr(gPlayer[1].stat.resonlife[1]));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and (gametime - gPlayer[1].stat.resonlife[2] / 100 >= ' + ([double]$s.minutes * 60) + ') then'
        '      [*] = ;begin'
        '      [*] = ;   gPlayer[1].stat.resonlife[0] := 3;'
        "      [*] = ;   Log('PARITY gather end t=' + FloatToStr(GetGameTime()) + ' have=' + IntToStr(not gPlayer[0].res[$restype]));"
        '      [*] = ;end;'
        '      [*] = ;if (gPlayer[1].stat.resonlife[0] = 2) and (floor(gametime / 30) > floor(lastprogresstime / 30)) then'
        "      [*] = ;   Log('PARITY gather tick t=' + FloatToStr(gametime) + ' have=' + IntToStr(not gPlayer[0].res[$restype]));"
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
                if ($log) {
                    $text = Get-Content -LiteralPath $log.FullName -Raw
                    $ordered = [regex]::Match($text, 'PARITY gather ordered t=(\S+) peasants=(\d+) have=(-?\d+)')
                    $stands = [regex]::Match($text, 'PARITY gather end t=(\S+) have=(-?\d+)')
                }
            } until (($log -and $ordered.Success -and $stands.Success) -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(900))
            if (!$log -or !$ordered.Success -or !$stands.Success) { throw "No result for $($case.scenario) run $seed. See $($log.FullName)." }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
        $total = [int]$stands.Groups[2].Value - [int]$ordered.Groups[3].Value
        $row = [pscustomobject]@{ scenario = $case.scenario; run = $seed; peasants = [int]$ordered.Groups[2].Value; total = $total; per_min = [math]::Round($total / [double]$s.minutes, 2) }
        Write-Host ($row | ConvertTo-Json -Compress)
        $row
    }
    finally { Restore-Files }
}
$results | Format-Table -AutoSize | Out-String -Width 200
