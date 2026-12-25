@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "BASE=%~dp0"
if not defined UE_ROOT set "UE_ROOT=E:\Unreal Engine\UE_5.7"
if /i "%~1"=="-UE" set "UE_ROOT=%~2"
echo Mil Caminos - Alpine Pass World Partition
echo Close the Unreal editor before building. The cook can take several minutes.
echo [1/2] Compiling the editor target...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%BASE%Build.ps1" -Step Editor -UE "%UE_ROOT%"
if errorlevel 1 goto :error
echo [2/2] Preparing the terrain and cooking both Windows maps...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%BASE%BuildTools\Cook-CountyPartition.ps1" -UE "%UE_ROOT%"
if errorlevel 1 goto :error
echo SUCCESS - Native landscape cook verified. No player was staged or published.
pause
exit /b 0
:error
echo FAILED - Review the error above.
echo Editor build log "%BASE%Local\Logs\ProjectCountyEditor.txt"
echo Cook logs "%BASE%Local\NativeCook\Run-*"
pause
exit /b 1
