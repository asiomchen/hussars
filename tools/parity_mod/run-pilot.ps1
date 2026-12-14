param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder,
    [ValidateRange(1, 100)]
    [int] $Runs = 1,
    [int] $FirstSeed = 1,
    # the settings column of a combat.csv row, e.g. 'a=100 hussar;b=100 musketeer;nation=eng;gap=20;minutes=5'
    [string] $Settings = 'a=100 pikeman;b=100 musketeer;nation=eng;gap=20;minutes=5',
    [switch] $OpenWater
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$hook = Join-Path $game 'scripts/editor.inc/onautoruneditor.inc'
$progress = Join-Path $game 'data/scripts/progress/progress.inc/nothing.inc'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$originalHook = [IO.File]::ReadAllBytes($hook)
$originalProgress = [IO.File]::ReadAllBytes($progress)
# One log line per shot of a unit with a scatter (archers, guns): when, which weapon.
$shotScript = Join-Path $game 'data/scripts/lib/unit.script'
$originalShot = [IO.File]::ReadAllBytes($shotScript)
$shotText = $encoding.GetString($originalShot)
$shotAnchor = '      _weapon_CalcShotDispertion(goHnd, disp, tx, ty, tz, tx, ty, tz);'
$shotAt = $shotText.IndexOf($shotAnchor, [StringComparison]::Ordinal)
if ($shotAt -lt 0) { throw 'Missing shot hook anchor in unit.script.' }
$shotHook = $shotText.Insert($shotAt + $shotAnchor.Length, "
      Log('PARITY shot t=' + FloatToStr(GetGameTime()) + ' w=' + IntToStr(weapind) + ' s=' + IntToStr(TObj(pobj).pl) + ' h=' + IntToStr(goHnd));")
$hookText = $encoding.GetString($originalHook)
$progressText = $encoding.GetString($originalProgress)
$newline = "`r`n"
$hookAnchor = 'Code : struct.begin'
$progressAnchor = '      [*] = ;gProgress.lastprogresstime := gametime;'
$hookPosition = $hookText.IndexOf($hookAnchor)
$progressPosition = $progressText.IndexOf($progressAnchor)
if ($hookPosition -lt 0 -or $progressPosition -lt 0) { throw 'Editor or progress state section missing.' }
if (Get-Process editor,cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before running the pilot.' }

$source = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
# the scenario: the settings string replaces the default of ParitySetup; the counts and the gap feed the checks below
$settingsText = ($Settings -split ';' | Where-Object { $_ -notmatch '^minutes=' }) -join ';'
$source = $source | ForEach-Object { $_ -replace "'a=100 pikeman;b=100 musketeer;nation=eng;gap=20'", "'$settingsText'" }
$gapValue = if ($Settings -match 'gap=([\d.]+)') { $Matches[1] } else { '20' }
$limitSeconds = if ($Settings -match 'minutes=([\d.]+)') { [double]$Matches[1] * 60 } else { 300.0 }
$countA = if ($Settings -match '(?:^|;)a=(\d+) ') { [int]$Matches[1] } else { 100 }
$countB = if ($Settings -match '(?:^|;)b=(\d+) ') { [int]$Matches[1] } else { 100 }
$orderStart = [Array]::IndexOf($source, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }
$spawn = $source[0..($orderStart - 1)]
# the order half runs in the progress state, so it gets its own copy of the settings it reads
$volleyValue = if ($Settings -match '(?:^|;)mode=volley') { 1 } else { 0 }
$orders = @("      [*] = ;var gap : Float = $gapValue;", "      [*] = ;var volleyOn : Integer = $volleyValue;") + $source[$orderStart..($source.Length - 1)]
$snapshot = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritylog.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' }
$terrain = @()
if ($OpenWater) {
    $terrain = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'scripts/openwater.inc')
    $landMaterials = '(1 shl gc_obj_material_body) or (1 shl gc_obj_material_iron)'
    $orders = $orders.Replace($landMaterials, '(1 shl gc_obj_material_wood)')
    $snapshot = $snapshot.Replace($landMaterials, '(1 shl gc_obj_material_wood)')
}
$progressCode = @(
    '      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then'
    '      [*] = ;begin'
) + $orders + @(
    '      [*] = ;end;'
    '      [*] = ;if (gametime >= 4) and (Floor(gametime) > Floor(lastprogresstime)) then'
    '      [*] = ;begin'
) + $snapshot + @('      [*] = ;end;', '')

$invariant = [Globalization.CultureInfo]::InvariantCulture
$elapsedPattern = 'PARITY setup done t=(\S+) found=(\d+) ordered=(\d+)'
$facingPattern = 'PARITY facing sums x0=(\S+) x1=(\S+)'
$samplePattern = 'PARITY t=(\S+) n0=(\d+) n1=(\d+) hp0=(\d+) hp1=(\d+)'
try {
    [IO.File]::WriteAllBytes($shotScript, $encoding.GetBytes($shotHook))
    [IO.File]::WriteAllBytes($progress, $encoding.GetBytes($progressText.Insert($progressPosition, ($progressCode -join $newline))))
    for ($run = 0; $run -lt $Runs; $run++) {
        $seed = $FirstSeed + $run
        $marker = 'PARITY pilot=' + [Guid]::NewGuid().ToString('N')
        $startup = @(
            "      [*] = ;Log('$marker seed=$seed');"
            "      [*] = ;SetRandomKey($seed);"
            "      [*] = ;SetRandomExtKey64(0, $seed);"
            '      [*] = ;SetTimeSpeedFactor(10);'
        ) + $terrain + @(
            '      [*] = ;MapWorldUpdateTerrainData(0, 0);'
            '      [*] = ;TopologyBuild;'
        ) + $spawn
        [IO.File]::WriteAllBytes($hook, $encoding.GetBytes($hookText.Insert($hookPosition + $hookAnchor.Length, $newline + ($startup -join $newline))))
        $launchTime = [DateTime]::UtcNow
        $pilot = Start-Process -FilePath $editor -WorkingDirectory $game -WindowStyle Hidden -PassThru
        $log = $null
        $result = $null
        try {
            $deadline = $launchTime.AddSeconds(1.5 * $limitSeconds + 60)
            while ([DateTime]::UtcNow -lt $deadline -and !$pilot.HasExited -and !$result) {
                Start-Sleep -Seconds 1
                if (!$log) {
                    $log = Get-ChildItem -LiteralPath $logFolder -Filter 'cos_*.log' |
                        Where-Object { $_.LastWriteTimeUtc -ge $launchTime.AddSeconds(-1) } |
                        Sort-Object LastWriteTimeUtc -Descending |
                        Where-Object { Select-String -LiteralPath $_.FullName -Pattern $marker -SimpleMatch -Quiet } |
                        Select-Object -First 1
                }
                if (!$log) {
                    if ([DateTime]::UtcNow -gt $launchTime.AddSeconds(35)) { throw 'The editor did not log the pilot startup marker.' }
                    continue
                }
                $lines = Get-Content -LiteralPath $log.FullName
                $logText = $lines -join $newline
                $start = [regex]::Match($logText, $elapsedPattern)
                if (!$start.Success -or [int]$start.Groups[2].Value -ne ($countA + $countB) -or
                    $start.Groups[2].Value -ne $start.Groups[3].Value) {
                    if ([DateTime]::UtcNow -gt $launchTime.AddSeconds(45)) { throw "The pilot did not issue all the orders. See $($log.FullName)." }
                    continue
                }
                $facing = [regex]::Match($logText, $facingPattern)
                if (!$facing.Success -or [double]::Parse($facing.Groups[1].Value, $invariant) -lt ($countA - 0.1) -or
                    [double]::Parse($facing.Groups[2].Value, $invariant) -gt (0.1 - $countB)) {
                    throw "The units did not start facing each other. See $($log.FullName)."
                }
                $startTime = [double]::Parse($start.Groups[1].Value, $invariant)
                foreach ($line in $lines) {
                    $sample = [regex]::Match($line, $samplePattern)
                    if (!$sample.Success) { continue }
                    $duration = [double]::Parse($sample.Groups[1].Value, $invariant) - $startTime
                    $aliveA = [int]$sample.Groups[2].Value
                    $aliveB = [int]$sample.Groups[3].Value
                    if ($aliveA -eq 0 -or $aliveB -eq 0 -or $duration -ge $limitSeconds) {
                        $result = [pscustomobject]@{
                            seed = $seed
                            duration_s = [Math]::Round([Math]::Min($limitSeconds, $duration), 3)
                            alive_a = $aliveA
                            alive_b = $aliveB
                            hp_a = [int]$sample.Groups[4].Value
                            hp_b = [int]$sample.Groups[5].Value
                            log = $log.FullName
                        }
                        break
                    }
                }
            }
            if (!$result) { throw "No terminal sample for seed $seed. See $($log.FullName)." }
            $result
        }
        finally {
            if (!$pilot.HasExited) { Stop-Process -InputObject $pilot -Force }
            $pilot.WaitForExit()
        }
    }
}
finally {
    [IO.File]::WriteAllBytes($hook, $originalHook)
    [IO.File]::WriteAllBytes($progress, $originalProgress)
    [IO.File]::WriteAllBytes($shotScript, $originalShot)
}
