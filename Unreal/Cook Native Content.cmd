@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem Generate the project material and Windows content through Unreal's commandlets.
rem All output belongs to this project. This step never installs or publishes a build.
set "BASE=%~dp0"
if not defined UE_ROOT set "UE_ROOT=E:\Unreal Engine\UE_5.9"
set "EDITOR=%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe"
set "PROJECT=%BASE%ProjectCounty.uproject"
set "NATIVE=%BASE%Local\NativeCook"
set "ID=Run-%RANDOM%-%RANDOM%"
set "RUN=%NATIVE%\%ID%"
if exist "%RUN%" goto :error
mkdir "%RUN%" || goto :error
echo Mil Caminos - Unreal Engine 5.9 Windows content
echo Logs and cooked files will go into "%RUN%"
if not exist "%EDITOR%" (
    echo Set UE_ROOT to the folder containing the Unreal 5.9 Engine directory.
    goto :error
)
if not exist "%BASE%Binaries\Win64\UnrealEditor-ProjectCounty.dll" (
    echo Build the ProjectCountyEditor target first.
    goto :error
)
if not exist "%BASE%Content\CountySurface.uasset" (
    echo [1/2] Creating the CountySurface material...
    "%EDITOR%" "%PROJECT%" -run=CountySurface -NullRHI -unattended -nosound -nosplash -NoLiveCoding -stdout -FullStdOutLogOutput -abslog="%RUN%\Material.log"
    if errorlevel 1 goto :error
    if not exist "%BASE%Content\CountySurface.uasset" (
        echo Unreal closed before saving CountySurface. No build has been produced.
        goto :error
    )
)
echo [2/2] Cooking the Windows entry map, materials and shaders. This may take several minutes.
"%EDITOR%" "%PROJECT%" -run=Cook -TargetPlatform=Windows -Map=/Engine/Maps/Entry+/Game/Lab/WorldBLDLab+/RoadBLD/RoadBLD/Blueprints/Data/RoadKits_System/RP_DefaultRoadPreset+/CityBLD/CityBLDSampleContent/Styles/BuildingStyles/BuildingStyle_Lowpoly_AmericanLowrise -CookDir="%BASE%Content" -OutputDir="%RUN%\[Platform]" -SkipZenStore -unversioned -unattended -nosound -nosplash -NoLiveCoding -stdout -CrashForUAT -abslog="%RUN%\Cook.log"
if errorlevel 1 goto :error
for %%F in ("Engine\Content\Maps\Entry.umap" "ProjectCounty\AssetRegistry.bin" "ProjectCounty\Content\CountySurface.uasset" "ProjectCounty\Content\ShaderArchive-ProjectCounty-PCD3D_SM6-PCD3D_SM6.ushaderbytecode" "ProjectCounty\Content\ShaderArchive-Global-PCD3D_SM6-PCD3D_SM6.ushaderbytecode") do (
    if not exist "%RUN%\Windows\%%~F" (
        echo Missing required output "%%~F"
        goto :error
    )
)
>"%RUN%\success.txt" echo %ID%
echo SUCCESS - Windows content ready for staging and verification.
if /i not "%~1"=="-Batch" pause
exit /b 0
:error
echo FAILED - See the log messages above and the files in "%RUN%".
if /i not "%~1"=="-Batch" pause
exit /b 1
