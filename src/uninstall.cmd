@echo off
if not exist "%~dp0RomRedux.exe" goto missing
start "" "%~dp0RomRedux.exe" --uninstall
exit /b
:missing
echo RomRedux.exe is not in this folder. Delete the folder by hand.
pause
