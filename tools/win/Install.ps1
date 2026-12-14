# Copies the game to %LOCALAPPDATA%\Programs\Hussars and adds a Start Menu shortcut. No admin rights needed.
# Hussars ships no game files: it reads your own Cossacks 3 install (Steam or GOG), and asks for the folder if it cannot find it.
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'Hussars'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Hussars'
if (-not (Test-Path (Join-Path $source 'Hussars.exe'))) { throw "Hussars.exe not found next to this script ($source)" }
if (Test-Path $target) { Remove-Item -Recurse -Force $target }
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$source\*" $target -Recurse
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hussars.lnk'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = Join-Path $target 'Hussars.exe'
$link.WorkingDirectory = $target
$link.Save()
Write-Host "Installed to $target"
Write-Host "Start Menu shortcut: $shortcut"
