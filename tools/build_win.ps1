# Builds the engine libraries and the Unity Windows player, then packs build/Hussars-win64.zip (the game plus Install.cmd).
#
#   powershell -ExecutionPolicy Bypass -File tools\build_win.ps1
#
# Optional: $env:UNITY_PATH = full path of Unity.exe (default: newest 6000.7.x in Unity Hub). Close the Unity editor first:
# a project can only be open in one editor, and the batch build needs it.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$unity = $env:UNITY_PATH
if (-not $unity) {
    $unity = Get-ChildItem 'C:\Program Files\Unity\Hub\Editor\6000.7*\Editor\Unity.exe' -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $unity -or -not (Test-Path $unity)) { throw 'Unity 6.7 (6000.7.x) not found. Install it with Unity Hub or set UNITY_PATH.' }

Write-Host '== 1/3 Engine libraries'
dotnet build "$root\Hussars.slnx" -c Release
if ($LASTEXITCODE) { throw 'dotnet build failed' }

Write-Host "== 2/3 Unity build ($unity)"
$out = "$root\build\win"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force "$root\build" | Out-Null
$log = "$root\build\unity-build-win.log"
$run = Start-Process $unity -Wait -PassThru -ArgumentList "-batchmode -nographics -quit -projectPath `"$root\unity`" -executeMethod Hussars.EditorTools.BuildScript.BuildWindows -logFile `"$log`""   # Unity.exe is a GUI program: & would not wait for it
if ($run.ExitCode -or -not (Test-Path "$out\Hussars\Hussars.exe")) {
    Get-Content $log -Tail 40
    throw "Unity build failed (log: $log)"
}

Write-Host '== 3/3 Package'
Get-ChildItem "$out\Hussars" -Directory | Where-Object { $_.Name -like '*DoNotShip*' -or $_.Name -like '*ButDontShip*' } | Remove-Item -Recurse -Force
Copy-Item "$root\tools\win\Install.cmd" "$out\Install.cmd"
Copy-Item "$root\tools\win\Install.ps1" "$out\Install.ps1"
$zip = "$root\build\Hussars-win64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
Write-Host "Done: $out\Hussars\Hussars.exe  and  $zip"
Write-Host 'Install: unzip, run Install.cmd (copies to %LOCALAPPDATA%\Programs\Hussars and adds a Start Menu shortcut).'
