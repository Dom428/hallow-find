# Hallow Find uninstaller (run from Windows Settings > Apps, or directly).
# The file index (%LOCALAPPDATA%\HallowFind\index.bin - every file name on your drives) is always removed. Your settings are kept
# only if you say so.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Hallow Find'
Add-Type -AssemblyName System.Windows.Forms
$keep = [System.Windows.Forms.MessageBox]::Show("Uninstall Hallow Find?`n`nKeep your settings (hotkey, search engine, folders you left out) in case you reinstall?`n`nThe file index is removed either way.", 'Uninstall Hallow Find', 'YesNoCancel', 'Question')
if ($keep -eq 'Cancel') { return }
$exe = Join-Path $dest 'HallowFind.exe'
if ((Get-Process HallowFind -ErrorAction SilentlyContinue) -and (Test-Path $exe)) { & $exe --cmd quit | Out-Null; Start-Sleep -Seconds 2 }
Get-Process HallowFind -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) { Remove-Item (Join-Path $dir 'Hallow Find.lnk') -ErrorAction SilentlyContinue }
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'HallowFind' -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HallowFind' -Recurse -ErrorAction SilentlyContinue
# the index: file by file, then its folder if it's empty
$ix = Join-Path $env:LOCALAPPDATA 'HallowFind'
foreach ($n in 'index.bin', 'index.bin.tmp') { Remove-Item (Join-Path $ix $n) -Force -ErrorAction SilentlyContinue }
if ((Test-Path $ix) -and -not (Get-ChildItem $ix -Force)) { Remove-Item $ix -Force -ErrorAction SilentlyContinue }
if ($keep -eq 'No') { Remove-Item (Join-Path $env:APPDATA 'HallowFind') -Recurse -Force -ErrorAction SilentlyContinue }
# the folder holds this script, so remove it a moment after we exit
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show('Hallow Find is uninstalled, and its file index is gone.', 'Hallow Find') | Out-Null
