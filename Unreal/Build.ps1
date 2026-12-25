[CmdletBinding()]
param([ValidateSet('All','Editor','Game','Cook','Surface','Simulation','Stage')][string]$Step='All',
      [string]$UE='E:\Unreal Engine\UE_5.7',[ValidateSet('Shipping','Development')][string]$Config='Shipping')
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
$project=Join-Path $base 'ProjectCounty.uproject'
$log=Join-Path $base 'Local\Logs'
$stage=Join-Path $base ('Artifacts\'+$Config)
$sim=Join-Path $base 'Local\Simulation'
New-Item -ItemType Directory -Path $log,$stage,$sim -Force|Out-Null
function Invoke-CountyBuild([string]$name,[string]$exe,[string[]]$options) {
    $out=Join-Path $log "$name.txt"
    Write-Host "Building $name in $out"
    & $exe @options *> $out
    if($LASTEXITCODE -ne 0){ Get-Content $out -Tail 35|Out-Host;throw "$name failed ($LASTEXITCODE)" }
}
$oldTemp=$env:TEMP;$oldTmp=$env:TMP
$cli=$env:DOTNET_CLI_HOME
$oldUAT=$env:uebp_LogFolder;$oldFinal=$env:uebp_FinalLogFolder;$oldSaved=$env:uebp_EngineSavedFolder
try {
    $env:TEMP=$log; $env:TMP=$log
    $env:uebp_LogFolder=Join-Path $base 'Local\UAT\Logs'
    $env:uebp_FinalLogFolder=Join-Path $base 'Local\UAT\Final'
    $env:uebp_EngineSavedFolder=Join-Path $base 'Local\UAT\Engine'
    New-Item -ItemType Directory -Path $env:uebp_LogFolder,$env:uebp_FinalLogFolder,$env:uebp_EngineSavedFolder,"$base\Content" -Force|Out-Null
    if($Step -in 'All','Editor','Game'){
        $net=(Get-ChildItem "$UE\Engine\Binaries\ThirdParty\DotNet" -Recurse -Filter dotnet.exe|Select-Object -First 1).FullName
        foreach($target in @('ProjectCountyEditor','ProjectCounty')){
            $editor=($target -eq 'ProjectCountyEditor')
            if(($Step -eq 'Editor' -and !$editor) -or ($Step -eq 'Game' -and $editor)){continue}
            $type=if($editor){'Development'}else{$Config}
            Invoke-CountyBuild $target $net @("$UE\Engine\Binaries\DotNET\UnrealBuildTool\UnrealBuildTool.dll",$target,'Win64',$type,"-Project=$project",'-NoHotReload','-NoUBA','-NoUBTMakefiles',"-Log=$log\$target.log")
        }
    }
    if($Step -in 'All','Surface'){
        if(!(Test-Path "$base\Content\CountySurface.uasset")){
            Invoke-CountyBuild 'Material' "$UE\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" @($project,'-run=CountySurface','-NullRHI','-unattended','-nosound','-NoLiveCoding','-stdout',"-abslog=$log\Surface.log")
            if(!(Test-Path "$base\Content\CountySurface.uasset")){throw 'Missing CountySurface'}
        }
    }
    if($Step -in 'All','Cook'){
        Invoke-CountyBuild 'Package' "$UE\Engine\Build\BatchFiles\RunUAT.bat" @('BuildCookRun',"-project=$project",'-installed','-nop4','-platform=Win64',"-clientconfig=$Config",'-skipbuild','-skipbuildeditor','-nocompileeditor','-cook','-map=/Engine/Maps/Entry','-stage','-pak','-compressed','-archive',"-archivedirectory=$stage",'-unattended','-utf8output','-nodebuginfo')
    }
    if($Step -in 'All','Simulation'){
        $env:DOTNET_CLI_HOME="$base\Local\Dotnet"
        Invoke-CountyBuild 'Simulation' 'dotnet' @('publish',"$base\Simulation\Host\CountyHost.csproj",'-c','Release','--no-self-contained','-p:EnableBridge=true','-p:UseSharedCompilation=false','-p:NuGetAudit=false','-o',$sim)
    }
    if($Step -in 'All','Stage'){
        $bin=Join-Path $stage 'Windows\ProjectCounty\Binaries\Win64'
        if(!(Test-Path "$stage\Windows\ProjectCounty.exe") -or !(Test-Path "$sim\CountyHost.exe")){throw 'Build both the simulation and game first.'}
        $target=Join-Path $bin 'Simulation'
        New-Item -ItemType Directory -Force $target |Out-Null
        Copy-Item -Path "$sim\*" -Destination $target -Force -Recurse -Exclude '*.pdb'
        Copy-Item -LiteralPath "$base\..\Assets\StreamingAssets\city-growth-ruleset.json" -Destination $target -Force
        Copy-Item -LiteralPath "$base\..\Play Windows\Clipper2-License.txt" -Destination $target -Force
        Write-Host "Ready: $stage\Windows\ProjectCounty.exe"
    }
} finally {
    $env:TEMP=$oldTemp; $env:TMP=$oldTmp
    $env:DOTNET_CLI_HOME=$cli
    $env:uebp_LogFolder=$oldUAT;$env:uebp_FinalLogFolder=$oldFinal;$env:uebp_EngineSavedFolder=$oldSaved
}
