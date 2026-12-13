<#
.SYNOPSIS
  Lines up Hussars battle replays (parity-run --replay-dir) with the original game's PARITY logs, second by second.

.DESCRIPTION
  Both sides are reduced to what the original's ParityLog records: alive count, hit points and mean x for each side.
  The replays also give what the original cannot (spread of each army, how many units walk), printed as extra columns.
  Prints the mean over seeds at each step, then the milestones: first damage to each side, when each side
  reaches half strength, and the end.

.EXAMPLE
  .\tools\parity_mod\compare-replay.ps1 -Replays .artifacts\parity-replays -Logs "$HOME\Documents\cossacks\log" -Seeds 1..5
#>
param(
    [Parameter(Mandatory)][string]$Replays,
    [Parameter(Mandatory)][string]$Logs,
    [string]$Scenario = 'c_pike_musk',
    [int[]]$Seeds = 1..5,
    [double]$Step = 2,
    [string[]]$LogFiles   # original logs in run order; default: every log in -Logs that holds one PARITY battle, newest 10
)

$inv = [Globalization.CultureInfo]::InvariantCulture
function Num($s) { [double]::Parse($s, $inv) }

# ---- original: PARITY lines of each log
if (-not $LogFiles) {
    $LogFiles = Get-ChildItem $Logs -Filter 'cos_*.log' | Sort-Object LastWriteTime |
        Where-Object { (Select-String -Path $_.FullName -Pattern 'PARITY setup done' -SimpleMatch -Quiet) } |
        Select-Object -Last 10 | ForEach-Object FullName
}
$orig = foreach ($f in $LogFiles) {
    $text = Get-Content $f -Raw
    $start = [regex]::Matches($text, 'PARITY setup done t=(\S+)')
    if ($start.Count -ne 1) { continue }
    $t0 = Num $start[0].Groups[1].Value
    $rows = foreach ($m in [regex]::Matches($text, 'PARITY t=(\S+) n0=(\d+) n1=(\d+) hp0=(\d+) hp1=(\d+) x0=(\S+) x1=(\S+)')) {
        [pscustomobject]@{ T = (Num $m.Groups[1].Value) - $t0; NA = [int]$m.Groups[2].Value; NB = [int]$m.Groups[3].Value
            HA = [int]$m.Groups[4].Value; HB = [int]$m.Groups[5].Value; XA = Num $m.Groups[6].Value; XB = Num $m.Groups[7].Value }
    }
    , @($rows | Where-Object { $_.T -ge 0 })
}

# ---- ours: replay frames
$ours = foreach ($seed in $Seeds) {
    $path = Join-Path $Replays "combat-$Scenario-$seed.json"
    if (-not (Test-Path $path)) { continue }
    $j = Get-Content $path -Raw | ConvertFrom-Json
    $side = $j.units | ForEach-Object { $_.side }
    $rows = foreach ($f in $j.frames) {
        $n = 0, 0; $hp = 0, 0; $sx = 0.0, 0.0; $sxx = 0.0, 0.0; $walk = 0, 0
        for ($i = 0; $i -lt $side.Count; $i++) {
            $p = $f.poses[$i]; if ($p.hp -le 0) { continue }
            $s = $side[$i]; $n[$s]++; $hp[$s] += $p.hp; $sx[$s] += $p.x; $sxx[$s] += $p.x * $p.x; if ($p.walking) { $walk[$s]++ }
        }
        $sd = 0, 1 | ForEach-Object { if ($n[$_] -gt 1) { [math]::Sqrt([math]::Max(0, $sxx[$_] / $n[$_] - [math]::Pow($sx[$_] / $n[$_], 2))) } else { 0 } }
        [pscustomobject]@{ T = [double]$f.time; NA = $n[0]; NB = $n[1]; HA = $hp[0]; HB = $hp[1]
            XA = if ($n[0]) { $sx[0] / $n[0] } else { 0 }; XB = if ($n[1]) { $sx[1] / $n[1] } else { 0 }
            SdA = $sd[0]; SdB = $sd[1]; WA = $walk[0]; WB = $walk[1] }
    }
    , @($rows)
}

function At($rows, $t) { $b = $null; foreach ($r in $rows) { if ($r.T -le $t + 1e-9) { $b = $r } else { break } }; if (-not $b) { $b = $rows[0] }; $b }
function Mean($runs, $t, $prop) { ($runs | ForEach-Object { (At $_ $t).$prop } | Measure-Object -Average).Average }
function Milestone($runs, $pred) {
    $v = foreach ($r in $runs) { $hit = $r | Where-Object { & $pred $_ } | Select-Object -First 1; if ($hit) { $hit.T } }
    if ($v) { '{0,6:N1} (n={1})' -f ($v | Measure-Object -Average).Average, @($v).Count } else { '   -' }
}

$end = [math]::Max(($orig | ForEach-Object { $_[-1].T } | Measure-Object -Maximum).Maximum, ($ours | ForEach-Object { $_[-1].T } | Measure-Object -Maximum).Maximum)
"{0} original runs, {1} Hussars runs" -f @($orig).Count, @($ours).Count
"{0,5} | {1,-39} | {2,-39} | ours: spread / walking" -f 't', 'ORIGINAL  nA   nB   hpA   hpB    xA    xB', 'HUSSARS   nA   nB   hpA   hpB    xA    xB'
for ($t = 0.0; $t -le $end; $t += $Step) {
    $o = 'NA', 'NB', 'HA', 'HB', 'XA', 'XB' | ForEach-Object { Mean $orig $t $_ }
    $h = 'NA', 'NB', 'HA', 'HB', 'XA', 'XB', 'SdA', 'SdB', 'WA', 'WB' | ForEach-Object { Mean $ours $t $_ }
    '{0,5:N0} | {1,5:N0} {2,5:N0} {3,6:N0} {4,6:N0} {5,6:N1} {6,6:N1}  | {7,5:N0} {8,5:N0} {9,6:N0} {10,6:N0} {11,6:N1} {12,6:N1} | sd {13,4:N1}/{14,4:N1} walk {15,3:N0}/{16,3:N0}' -f $t, $o[0], $o[1], $o[2], $o[3], $o[4], $o[5], $h[0], $h[1], $h[2], $h[3], $h[4], $h[5], $h[6], $h[7], $h[8], $h[9]
}
''
'milestone                               original      hussars'
foreach ($m in @(
    @('first damage to A (hpA < start)', { param($r) $r.HA -lt 9000 }),
    @('A down to 95 men', { param($r) $r.NA -le 95 }),
    @('first damage to B', { param($r) $r.HB -lt 7000 }),
    @('B down to 75 men', { param($r) $r.NB -le 75 }),
    @('B down to 50 men', { param($r) $r.NB -le 50 }),
    @('B down to 25 men', { param($r) $r.NB -le 25 }),
    @('B down to 5 men', { param($r) $r.NB -le 5 }),
    @('B wiped out', { param($r) $r.NB -eq 0 }))) {
    '{0,-36} {1,-14} {2}' -f $m[0], (Milestone $orig $m[1]), (Milestone $ours $m[1])
}
