@echo off
setlocal EnableExtensions DisableDelayedExpansion
echo Verifying the Mil Caminos multiplayer package...
"%~dp0MilCaminos.exe" --lan-check
exit /b %errorlevel%
