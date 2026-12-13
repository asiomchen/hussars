<#
.SYNOPSIS
  Army shape over time, original against Hussars: unit count, mean x, spread along x (depth) and along z (width), front and back.

.DESCRIPTION
  The original needs a log with `PARITY pos` lines (ParityLog since the per-unit positions were added).
  Hussars needs a replay written by parity-run --replay-dir. Both are printed at the same game seconds,
  side A first, then B.

.EXAMPLE
  .\tools\parity_mod\compare-geometry.ps1 -Log "$HOME\Documents\cossacks\log\cos_261213_185810.log" -Replay .artifacts\parity-replays\combat-c_pike_musk-1.json
#>
param(
    [Parameter(Mandatory)][string]$Log,
    [Parameter(Mandatory)][string]$Replay,
    [double]$Step = 3,
    [double]$Offset = 0     # seconds to add to the original's clock (positive: the original starts later)
)
$inv = [Globalization.CultureInfo]::InvariantCulture

function Shape($xs, $zs) {
    if ($xs.Count -eq 0) { return [pscustomobject]@{ n = 0; mx = 0; sx = 0; sz = 0; lo = 0; hi = 0 } }
    $mx = ($xs | Measure-Object -Average).Average; $mz = ($zs | Measure-Object -Average).Average
    $vx = (($xs | ForEach-Object { ($_ - $mx) * ($_ - $mx) }) | Measure-Object -Average).Average
    $vz = (($zs | ForEach-Object { ($_ - $mz) * ($_ - $mz) }) | Measure-Object -Average).Average
    [pscustomobject]@{ n = $xs.Count; mx = $mx; sx = [math]::Sqrt($vx); sz = [math]::Sqrt($vz)
        lo = ($xs | Measure-Object -Minimum).Minimum; hi = ($xs | Measure-Object -Maximum).Maximum }
}

# original: (t, side) -> shape
$orig = @{}
$setup = [regex]::Match((Get-Content $Log -Raw), 'PARITY setup done t=(\S+)')
$t0 = if ($setup.Success) { [double]::Parse($setup.Groups[1].Value, $inv) } else { $null }   # the order is given here; without it, the first sample stands in
$pending = $null
foreach ($line in Select-String -Path $Log -Pattern 'PARITY pos t=') {
    $m = [regex]::Match($line.Line, 'PARITY pos t=(\S+) s=(\d) (.*)$')
    $t = [double]::Parse($m.Groups[1].Value, $inv); if ($null -eq $t0) { $t0 = $t }
    $xs = @(); $zs = @()
    foreach ($e in $m.Groups[3].Value.Split(',', [StringSplitOptions]::RemoveEmptyEntries)) {
        $p = $e.Split(':'); $xs += [int]$p[1] / 100.0; $zs += [int]$p[2] / 100.0
    }
    $orig["{0:N0}/{1}" -f [math]::Round($t - $t0), $m.Groups[2].Value] = Shape $xs $zs
}

# ours
$j = Get-Content $Replay -Raw | ConvertFrom-Json
$side = $j.units | ForEach-Object { $_.side }
function OursAt($t, $s) {
    $f = $null; foreach ($fr in $j.frames) { if ($fr.time -le $t + 1e-9) { $f = $fr } else { break } }
    $xs = @(); $zs = @()
    for ($i = 0; $i -lt $side.Count; $i++) { if ($side[$i] -ne $s) { continue }; $p = $f.poses[$i]; if ($p.hp -gt 0) { $xs += $p.x; $zs += $p.z } }
    Shape $xs $zs
}

'{0,5} | {1,-45} | {2}' -f 't', 'ORIGINAL   n     mx    sx    sz   [front .. back]', 'HUSSARS'
foreach ($s in 0, 1) {
    "side $(if ($s -eq 0) { 'A (pikemen)' } else { 'B (musketeers)' })"
    for ($t = 0.0; $t -le 70; $t += $Step) {
        $key = "{0:N0}/{1}" -f [math]::Round($t - $Offset), $s
        if (-not $orig.ContainsKey($key)) { continue }
        $o = $orig[$key]; $h = OursAt $t $s
        '{0,5:N0} | {1,5} {2,6:N1} {3,5:N1} {4,5:N1}  [{5,6:N1} .. {6,6:N1}] | {7,5} {8,6:N1} {9,5:N1} {10,5:N1}  [{11,6:N1} .. {12,6:N1}]' -f $t, $o.n, $o.mx, $o.sx, $o.sz, $o.lo, $o.hi, $h.n, $h.mx, $h.sx, $h.sz, $h.lo, $h.hi
    }
}
