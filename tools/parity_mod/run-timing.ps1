param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [string[]] $Scenario = @('walk_pikeman', 'hit_pikeman', 'hit_musketeer'),
    [ValidateRange(1, 16)]
    [int] $ChannelWidthTiles = 1
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$newline = "`r`n"
$invariant = [Globalization.CultureInfo]::InvariantCulture
if (Get-Process editor,cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before capturing timings.' }

$timingCsv = Join-Path $PSScriptRoot '../../tests/parity/timing.csv'
$navalCsv = Join-Path $PSScriptRoot '../../tests/parity/naval.csv'
$cases = @(Get-Content -LiteralPath $timingCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv) +
    @(Get-Content -LiteralPath $navalCsv | Where-Object { $_ -notmatch '^#' } | ConvertFrom-Csv)
foreach ($id in $Scenario) {
    if (!$cases.Where({ $_.scenario -eq $id -and $_.kind -in @('walk', 'hits', 'turn', 'shipturn', 'shipchannel') })) {
        throw "Unknown timing scenario: $id."
    }
}
$cases = $cases | Where-Object { $_.scenario -in $Scenario }

$startupPath = 'scripts/editor.inc/onautoruneditor.inc'
$progressPath = 'data/scripts/progress/progress.inc/nothing.inc'
$endpointPath = 'data/scripts/units/unit.inc/onendpointreached.inc'
$damagePath = 'data/scripts/lib/miscext2.script'
$shotPath = 'data/scripts/lib/unit.script'
$landPath = 'data/scripts/misc/projectile.inc/doexplode.inc'
$saved = @{}
$paths = @($startupPath, $progressPath)
if ($cases.kind -contains 'walk') { $paths += $endpointPath }
if ($cases.kind -contains 'hits' -or $cases.kind -contains 'turn') { $paths += $damagePath; $paths += $shotPath; $paths += $landPath }
foreach ($path in $paths) { $saved[$path] = [IO.File]::ReadAllBytes((Join-Path $game $path)) }

function Write-Hook([string] $Path, [string] $Anchor, [string[]] $Code, [switch] $After) {
    $scriptText = $encoding.GetString($saved[$Path])
    $index = $scriptText.IndexOf($Anchor, [StringComparison]::Ordinal)
    if ($index -lt 0) { throw "Missing timing hook anchor in $Path." }
    $body = $Code -join $newline
    if ($After) { $index += $Anchor.Length; $body = $newline + $body }
    else { $body += $newline }
    [IO.File]::WriteAllBytes((Join-Path $game $Path), $encoding.GetBytes($scriptText.Insert($index, $body)))
}

$setup = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
$orderStart = [Array]::IndexOf($setup, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }
$spawn = $setup[0..($orderStart - 1)]

$openWater = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'scripts/openwater.inc')

# Collision cells are half a tile. The land strip runs from x=-1.5 to x=1.5.
$makeChannel = @(
    '      [*] = ;var stripX, stripZ : Integer;'
    '      [*] = ;for stripZ := -GetMapHeight to GetMapHeight - 1 do'
    "      [*] = ;   if (stripZ < -$ChannelWidthTiles) or (stripZ >= $ChannelWidthTiles) then"
    '      [*] = ;      for stripX := -3 to 2 do'
    '      [*] = ;         MapDrawCollision(stripX/2 + 0.25, stripZ/2 + 0.25, 0, 0, False);'
    '      [*] = ;for stripZ := -(GetMapHeight div 2) to (GetMapHeight div 2) - 1 do'
    "      [*] = ;   if (Abs(stripZ) >= ($ChannelWidthTiles + 1)/2) then"
    '      [*] = ;      for stripX := -1 to 1 do SetHeightData(stripX, stripZ, 1);'
    "      [*] = ;if (GetMapCollisionTag(0.25, -$ChannelWidthTiles/2 + 0.25, False) = gc_collisiontag_water) and (GetMapCollisionTag(0.25, $ChannelWidthTiles/2 - 0.25, False) = gc_collisiontag_water) and (GetMapCollisionTag(0.25, -$ChannelWidthTiles/2 - 0.25, False) = 0) and (GetMapCollisionTag(0.25, $ChannelWidthTiles/2 + 0.25, False) = 0) then"
    "      [*] = ;   Log('PARITY channel width=$ChannelWidthTiles');"
    '      [*] = ;TerrainUpdate(True, False);'
    '      [*] = ;_misc_SetShoresCollision;'
)

$orderPrefix = @(
    '      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then'
    '      [*] = ;begin'
    '      [*] = ;   var attacker : Integer = GetGameObjectHandleByIndex(0, GetPlayerHandleByIndex(0));'
    '      [*] = ;   if (attacker <> 0) and GetGameObjectPlayableObjectByHandle(attacker) then'
    '      [*] = ;   begin'
    '      [*] = ;      var actor : Pointer = _unit_GetTObj(attacker);'
    '      [*] = ;      TObj(actor).bsearchenemy := False;'
    '      [*] = ;      _unit_ClearOrders(attacker);'
    '      [*] = ;      var dx : Float = GetGameObjectTransformedVirtualDirectionXByHandle(attacker);'
    '      [*] = ;      var dz : Float = GetGameObjectTransformedVirtualDirectionZByHandle(attacker);'
    '      [*] = ;      var heading : Float = VectorAngle(1, 0, 0, dx, 0, dz);'
    '      [*] = ;      if (dz > 0) then heading := -heading;'
    '      [*] = ;      if (heading <> 0) then GameObjectVirtualTurnByHandle(attacker, heading);'
    '      [*] = ;      gbool_editor_peacemode := False;'
    "      [*] = ;      Log('PARITY timing start t=' + FloatToStr(GetGameTime()) + ' x=' + FloatToStr(GetGameObjectPositionXByHandle(attacker)) + ' facing=' + FloatToStr(GetGameObjectTransformedVirtualDirectionXByHandle(attacker)));"
)

try {
    if ($saved.ContainsKey($endpointPath)) {
        Write-Hook $endpointPath '      [*] = ;var hnd: Integer = GetGameObjectMyHandle;' -After -Code @(
            '      [*] = ;if (arg_obj.pl = 0) and (GetGameTime() >= 3) then'
            "      [*] = ;   Log('PARITY timing stop t=' + FloatToStr(GetGameTime()) + ' x=' + FloatToStr(GetGameObjectMyPositionX) + ' epsilon=' + FloatToStr(GetGameObjectMyEpsilonDistance));"
        )
    }
    if ($saved.ContainsKey($damagePath)) {
        # This marker follows the HP subtraction in the direct unit-on-unit damage branch.
        Write-Hook $damagePath "                        //log('go=" -Code @(
            '                        if (TObj(pobj).pl = 0) and (TObj(pobj2).pl = 1) then'
            "                           Log('PARITY timing hit t=' + FloatToStr(GetGameTime()) + ' hp=' + IntToStr(TObj(pobj2).hp));"
        )
    }
    if ($saved.ContainsKey($shotPath)) {
        # One line per shot, after the aim point is scattered: how far it landed from the target.
        Write-Hook $shotPath '      _weapon_CalcShotDispertion(goHnd, disp, tx, ty, tz, tx, ty, tz);' -After -Code @(
            "      Log('PARITY timing shot t=' + FloatToStr(GetGameTime()) + ' weapon=' + IntToStr(weapind) + ' off=' + FloatToStr(VectorDistance(tx, 0, tz, GetGameObjectPositionXByHandle(trgHnd), 0, GetGameObjectPositionZByHandle(trgHnd))) + ' dist=' + FloatToStr(VectorDistance(GetGameObjectPositionXByHandle(goHnd), 0, GetGameObjectPositionZByHandle(goHnd), GetGameObjectPositionXByHandle(trgHnd), 0, GetGameObjectPositionZByHandle(trgHnd))));"
        )
    }
    if ($saved.ContainsKey($landPath)) {
        # Where each projectile came down, and where the target stands.
        Write-Hook $landPath '      [*] = ;   var explmedia : Integer = gc_obj_explmedia_default;' -Code @(
            "      [*] = ;   var dummyHnd : Integer = GetGameObjectHandleByIndex(0, GetPlayerHandleByIndex(1));",
            "      [*] = ;   Log('PARITY landing t=' + FloatToStr(GetGameTime()) + ' x=' + FloatToStr(px) + ' y=' + FloatToStr(py) + ' z=' + FloatToStr(pz) + ' tx=' + FloatToStr(GetGameObjectPositionXByHandle(dummyHnd)) + ' tz=' + FloatToStr(GetGameObjectPositionZByHandle(dummyHnd)) + ' ty=' + FloatToStr(GetGameObjectPositionYByHandle(dummyHnd)));"
        )
    }
    foreach ($case in $cases) {
        $settings = @{}
        foreach ($pair in $case.settings.Split(';')) {
            $key, $value = $pair.Split('=', 2)
            $settings[$key] = $value
        }
        $upgradeLines = @()
        if ($settings.upgrade) {
            # as the research completion does it: _player_ApplyUpgrade also rescales the step intervals of the player's ships already on the map
            $upgradeLines = @(
                "      [*] = ;      var hzupgsid : String = '$($settings.upgrade)';"
                "      [*] = ;      var hzupgnation : String = '$($settings.nation)';"
                '      [*] = ;      var hzupgcid : Integer = _country_GetIDBySID(hzupgnation);'
                '      [*] = ;      var hzupgind : Integer = _country_GetUpgradeIndexByUpgradeID(hzupgcid, hzupgsid, False);'
                '      [*] = ;      _player_ApplyUpgrade(GetPlayerHandleByIndex(0), 0, hzupgcid, hzupgind, False);'
                "      [*] = ;      Log('PARITY timing upgraded ' + hzupgsid + ' index=' + IntToStr(hzupgind));"
            )
        }
        $isWalk = $case.kind -eq 'walk'
        $isShipTurn = $case.kind -eq 'shipturn'
        $isChannel = $case.kind -eq 'shipchannel'
        $isNaval = $case.scenario -like 'n_*'
        $observe = @()
        if ($isChannel) {
            $spawnSettings = "a=1 $($settings.unit);b=0 pikeman;nation=$($settings.nation);gap=16"
            $orders = @('      [*] = ;      _unit_OrderMove(attacker, 8, 0, 1, 0, gc_obj_order_move_mode_default, True);')
            $observe = @(
                '      [*] = ;if (gametime > 3) and (Floor(gametime) > Floor(lastprogresstime)) then'
                '      [*] = ;begin'
                '      [*] = ;   var ship : Integer = GetGameObjectHandleByIndex(0, GetPlayerHandleByIndex(0));'
                '      [*] = ;   if (ship <> 0) and GetGameObjectPlayableObjectByHandle(ship) then'
                "      [*] = ;      Log('PARITY timing channel t=' + FloatToStr(GetGameTime()) + ' x=' + FloatToStr(GetGameObjectPositionXByHandle(ship)));"
                '      [*] = ;end;'
            )
            $eventPattern = 'PARITY timing channel t=(\S+) x=(\S+)'
            $eventCount = 1
        }
        elseif ($isShipTurn) {
            $spawnSettings = "a=1 $($settings.unit);b=0 pikeman;nation=$($settings.nation);gap=0"
            $orders = @("      [*] = ;      _unit_OrderMove(attacker, -$($settings.tiles), 0, -1, 0, gc_obj_order_move_mode_default, True);")
            $observe = @(
                '      [*] = ;if (gametime > 3) then'
                '      [*] = ;begin'
                '      [*] = ;   var ship : Integer = GetGameObjectHandleByIndex(0, GetPlayerHandleByIndex(0));'
                '      [*] = ;   if (ship <> 0) and GetGameObjectPlayableObjectByHandle(ship) then'
                '      [*] = ;      if (GetGameObjectTransformedVirtualDirectionXByHandle(ship) <= -0.98480775) then'
                "      [*] = ;         Log('PARITY timing turn t=' + FloatToStr(GetGameTime()));"
                '      [*] = ;end;'
            )
            $eventPattern = 'PARITY timing turn t=(\S+)'
            $eventCount = 1
        }
        elseif ($isWalk) {
            $spawnSettings = "a=1 $($settings.unit);b=0 pikeman;nation=$($settings.nation);gap=0"
            $orders = @("      [*] = ;      _unit_OrderMove(attacker, $($settings.tiles), 0, 1, 0, gc_obj_order_move_mode_default, True);")
            $eventPattern = 'PARITY timing stop t=(\S+) x=(\S+) epsilon=(\S+)'
            $eventCount = 1
        }
        else {
            $spawnSettings = "a=1 $($settings.unit);b=1 pikeman;nation=$($settings.nation);gap=$($settings.dist)"
            $orders = @(
                '      [*] = ;      var target : Integer = GetGameObjectHandleByIndex(0, GetPlayerHandleByIndex(1));'
                '      [*] = ;      if (target <> 0) and GetGameObjectPlayableObjectByHandle(target) then'
                '      [*] = ;      begin'
                '      [*] = ;         var dummy : Pointer = _unit_GetTObj(target);'
                '      [*] = ;         TObj(dummy).bsearchenemy := False;'
                '      [*] = ;         TObj(dummy).bstandground := True;'
                '      [*] = ;         TObj(dummy).hp := 10000;'
                '      [*] = ;         _unit_ClearOrders(target);'
            ) + $(if ($case.kind -eq 'turn') { @(
                ("      [*] = ;         var turnAngle : Float = $($settings.angle) * 3.14159265 / 180;"),
                ("      [*] = ;         var turnDist : Float = $($settings.dist);"),
                '      [*] = ;         SetGameObjectPositionByHandle(target, GetGameObjectPositionXByHandle(attacker) + turnDist * Cos(turnAngle), GetGameObjectPositionYByHandle(attacker), GetGameObjectPositionZByHandle(attacker) + turnDist * Sin(turnAngle));'
            ) } else { @() }) + @(
                '      [*] = ;         _unit_OrderAttack(attacker, target, True, True, True);'
                '      [*] = ;      end;'
            )
            $eventPattern = 'PARITY timing hit t=(\S+) hp=(\d+)'
            $eventCount = if ($case.kind -eq 'turn') { 1 } else { [int]$settings.hits }
        }
        $seed = [int]$case.run
        $marker = 'PARITY timing=' + [Guid]::NewGuid().ToString('N')
        $startup = @(
            "      [*] = ;Log('$marker $($case.scenario) run=$seed');"
            "      [*] = ;SetRandomKey($seed);"
            "      [*] = ;SetRandomExtKey64(0, $seed);"
            '      [*] = ;SetTimeSpeedFactor(10);'
        ) + $(if ($isNaval) { $openWater }) + $(if ($isChannel) { $makeChannel }) + @(
            '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
            '      [*] = ;TopologyBuild;'
        ) + ($spawn | ForEach-Object {
            if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = '$spawnSettings';" }
            elseif ($isNaval -and $_ -match 'var posz : Float') { '      [*] = ;      var posz : Float = 0;' }
            else { $_ }
        }) + @('      [*] = ;gbool_editor_peacemode := True;')
        Write-Hook $startupPath 'Code : struct.begin' -After -Code $startup
        Write-Hook $progressPath '      [*] = ;gProgress.lastprogresstime := gametime;' -Code (
            $observe + $orderPrefix + $upgradeLines + $orders + @('      [*] = ;   end;', '      [*] = ;end;')
        )

        $launchTime = [DateTime]::UtcNow
        $session = Start-Process -FilePath $editor -WorkingDirectory $game -WindowStyle Hidden -PassThru
        $log = $null
        try {
            do {
                Start-Sleep -Seconds 1
                if (!$log) {
                    $log = Get-ChildItem -LiteralPath $logFolder -Filter 'cos_*.log' |
                        Where-Object { $_.LastWriteTimeUtc -ge $launchTime.AddSeconds(-1) } |
                        Where-Object { Select-String -LiteralPath $_.FullName -Pattern $marker -SimpleMatch -Quiet } |
                        Select-Object -First 1
                }
                if ($log) {
                    $contents = Get-Content -LiteralPath $log.FullName -Raw
                    $start = [regex]::Match($contents, 'PARITY timing start t=(\S+) x=(\S+) facing=(\S+)')
                    $events = [regex]::Matches($contents, $eventPattern)
                    if ($isChannel -and $start.Success) {
                        if ($contents -notmatch "PARITY channel width=$ChannelWidthTiles(?:\s|$)") { throw "Invalid channel geometry in $($log.FullName)." }
                        $orderedAt = [double]::Parse($start.Groups[1].Value, $invariant)
                        $events = @($events | Where-Object {
                            $tickTime = [double]::Parse($_.Groups[1].Value, $invariant)
                            $x = [double]::Parse($_.Groups[2].Value, $invariant)
                            $tickTime -gt $orderedAt -and ($x -ge 7.5 -or $tickTime -ge $orderedAt + 120)
                        } | Select-Object -First 1)
                    }
                }
            } until (($log -and $start.Success -and $events.Count -ge $eventCount) -or
                $session.HasExited -or [DateTime]::UtcNow -gt $launchTime.AddSeconds(200))
            if (!$log -or !$start.Success -or $events.Count -lt $eventCount) {
                throw "Incomplete $($case.scenario) run $seed. See $($log.FullName)."
            }
            $startTime = [double]::Parse($start.Groups[1].Value, $invariant)
            $facing = [double]::Parse($start.Groups[3].Value, $invariant)
            if ($facing -lt 0.999) { throw "Incorrect starting heading in $($log.FullName)." }
            $eventTimes = $events | Select-Object -First $eventCount | ForEach-Object {
                [double]::Parse($_.Groups[1].Value, $invariant)
            }
            $first = $eventTimes[0] - $startTime
            if ($first -le 0) { throw "Timing event preceded the order in $($log.FullName)." }
            if ($isWalk) {
                $distance = [double]::Parse($events[0].Groups[2].Value, $invariant) - [double]::Parse($start.Groups[2].Value, $invariant)
                $epsilon = [double]::Parse($events[0].Groups[3].Value, $invariant)
                if ([Math]::Abs($distance - [double]$settings.tiles) -gt $epsilon + 0.001) {
                    throw "Unit stopped after $distance tiles. See $($log.FullName)."
                }
            }
            $seconds = if ($isWalk) { [Math]::Round($first, 3) }
            $turn = if ($isShipTurn) { [Math]::Round($first, 3) }
            $passes = if ($isChannel) { [int]([double]::Parse($events[0].Groups[2].Value, $invariant) -ge 7.5) }
            $firstHit = if (!$isWalk -and !$isShipTurn -and !$isChannel) { [Math]::Round($first, 3) }
            $interval = if ($eventCount -gt 1) { [Math]::Round(($eventTimes[-1] - $eventTimes[0]) / ($eventCount - 1), 3) }
            $channelWidth = if ($isChannel) { $ChannelWidthTiles }
            [pscustomobject]@{
                scenario = $case.scenario
                run = $seed
                seconds = $seconds
                turn_s = $turn
                passes = $passes
                channel_width = $channelWidth
                first_hit_s = $firstHit
                interval_s = $interval
                log = $log.FullName
            }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
    }
}
finally {
    foreach ($path in $paths) { [IO.File]::WriteAllBytes((Join-Path $game $path), $saved[$path]) }
}
