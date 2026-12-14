<#
.SYNOPSIS
  Probes the original game's vision callback (_unit_GetVision) and name lookup (_misc_GetUnitNameBySID).

.DESCRIPTION
  Starts the hidden Windows editor with one pair of units a time (the same ParitySetup spawn path as run-price.ps1)
  and at game time 3 calls the game's own _unit_GetVision for every body object near the middle and
  _misc_GetUnitNameBySID for a few sids. Logs PARITY sight and PARITY name lines (docs/behavior/vision.md,
  docs/ui/text.md) and restores the game files when done.

.EXAMPLE
  .\tools\parity_mod\run-sight.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $GameFolder
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameFolder).Path
$editor = Join-Path $game 'editor.exe'
$logFolder = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'cossacks/log'
$encoding = [Text.Encoding]::GetEncoding(28591)
$newline = "`r`n"
$startupPath = Join-Path $game 'scripts/editor.inc/onautoruneditor.inc'
if (Get-Process editor,cossacks -ErrorAction SilentlyContinue) { throw 'Close Cossacks 3 and its editor before probing.' }

$pairs = @(
    'a=1 peaeng;b=1 drummer;nation=eng;gap=6',
    'a=1 pikeman;b=1 hussar;nation=eng;gap=6',
    'a=1 musketeer;b=1 priest;nation=eng;gap=6'
)
$names = @('engcen', 'eurmil', 'rustem', 'pikeman', 'eng', 'peaeng')

$setup = Get-Content (Join-Path $PSScriptRoot 'scripts/editor.inc/paritysetup.inc') |
    Where-Object { $_ -match '^\s+\[\*\] =' -and $_ -notmatch 'EditorForm' }
$orderStart = [Array]::IndexOf($setup, '      [*] = ;_unit_IdleGridResetUnits;')
if ($orderStart -lt 0) { throw 'ParitySetup order section missing.' }
$spawnTemplate = $setup[0..($orderStart - 1)]

$progressPath = Join-Path $game 'data/scripts/progress/progress.inc/nothing.inc'
$originalProgress = [IO.File]::ReadAllBytes($progressPath)
$original = [IO.File]::ReadAllBytes($startupPath)
$text = $encoding.GetString($original)
$anchor = 'Code : struct.begin'
$at = $text.IndexOf($anchor)
if ($at -lt 0) { throw 'Editor startup section missing.' }

$probe = @(
    '      [*] = ;if (lastprogresstime < 3) and (gametime >= 3) then',
    '      [*] = ;begin',
    '      [*] = ;   var psightHnd : Integer;',
    '      [*] = ;   var psightObj : Pointer;',
    '      [*] = ;   var psightU : Integer;',
    '      [*] = ;   var psightSid : String;',
    '      [*] = ;   var psightRad : Integer;',
    '      [*] = ;   var psightRaw : Integer;',
    '      [*] = ;   var psightBuilt : Boolean;',
    '      [*] = ;   var psightName : String;',
    '      [*] = ;   var psightKey : String;',
    '      [*] = ;   gIntegerList.Clear;',
    '      [*] = ;   _misc_MakeListObjectsInRadius(0, 0, 40, True, (1 shl gc_obj_material_body), 0, False, gIntegerList);',
    '      [*] = ;   for psightU := 0 to gIntegerList.GetCount - 1 do',
    '      [*] = ;   begin',
    '      [*] = ;      psightHnd := gIntegerList.Get(psightU);',
    '      [*] = ;      psightObj := _unit_GetTObj(psightHnd);',
    '      [*] = ;      if (psightObj <> nil) then',
    '      [*] = ;      begin',
    '      [*] = ;         psightSid := GetGameObjectBaseNameByHandle(psightHnd);',
    '      [*] = ;         psightRad := 0;',
    '      [*] = ;         _unit_GetVision(psightRad, psightHnd);',
    '      [*] = ;         psightRaw := gObjProp[TObj(psightObj).cid][TObj(psightObj).id].vision;',
    '      [*] = ;         psightBuilt := TObj(psightObj).bbuilt;',
    '      [*] = ;         Log(''PARITY sight sid='' + psightSid + '' raw='' + IntToStr(psightRaw) + '' radius='' + IntToStr(psightRad) + '' built='' + BoolToStr(psightBuilt));',
    '      [*] = ;      end;',
    '      [*] = ;   end;'
)
foreach ($n in $names) {
    $probe += @(
        "      [*] = ;   psightKey := '$n';",
        "      [*] = ;   psightName := '';",
        "      [*] = ;   _misc_GetUnitNameBySID(psightKey, psightName);",
        "      [*] = ;   Log('PARITY name sid=' + psightKey + ' text=[' + psightName + ']');"
    )
}
$probe += @('      [*] = ;end;', '')

$progressText = $encoding.GetString($originalProgress)
$progressAnchor = '      [*] = ;gProgress.lastprogresstime := gametime;'
$progressAt = $progressText.IndexOf($progressAnchor)
if ($progressAt -lt 0) { throw 'Progress state section missing.' }
$progressCode = ($probe -join $newline)

try {
    [IO.File]::WriteAllBytes($progressPath, $encoding.GetBytes($progressText.Insert($progressAt, ($progressCode + $newline))))
    foreach ($settings in $pairs) {
        $spawn = $spawnTemplate | ForEach-Object {
            if ($_ -match 'var settings : String') { "      [*] = ;var settings : String = '$settings';" } else { $_ }
        }
        $marker = 'PARITY sight=' + [Guid]::NewGuid().ToString('N')
        $startup = @(
            "      [*] = ;Log('$marker');",
            '      [*] = ;SetRandomKey(1);',
            '      [*] = ;MapWorldUpdateTerrainData(0, 0);',
            '      [*] = ;TopologyBuild;'
        ) + $spawn
        [IO.File]::WriteAllBytes($startupPath, $encoding.GetBytes($text.Insert($at + $anchor.Length, $newline + ($startup -join $newline))))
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
                $done = if ($log) { @(Select-String -LiteralPath $log.FullName -Pattern 'PARITY name sid=peaeng' -SimpleMatch).Count -gt 0 } else { $false }
            } until ($done -or $session.HasExited -or [DateTime]::UtcNow -gt $launch.AddSeconds(45))
            if (!$done) { throw "Vision probe did not finish for [$settings]. See $($log.FullName)." }
            Select-String -LiteralPath $log.FullName -Pattern 'PARITY sight sid=|PARITY name sid=' | ForEach-Object { $_.Line }
        }
        finally {
            if (!$session.HasExited) { Stop-Process -InputObject $session -Force }
            $session.WaitForExit()
        }
    }
}
finally {
    Get-Process editor -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        try {
            [IO.File]::WriteAllBytes($startupPath, $original)
            [IO.File]::WriteAllBytes($progressPath, $originalProgress)
            break
        }
        catch {
            Start-Sleep -Milliseconds 500
        }
    }
}
