[CmdletBinding()]
param([ValidateSet('All','Editor','Game','Cook','Partition','Surface','Simulation','Stage','Preview','Archive')][string]$Step='All',
      [string]$UE=$(if($env:UE_ROOT){$env:UE_ROOT}else{'E:\Unreal Engine\UE_5.9'}),[ValidateSet('Shipping','Development')][string]$Config='Shipping',
      [string]$NativeCook)
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
$project=Join-Path $base 'ProjectCounty.uproject'
$log=Join-Path $base 'Local\Logs'
$stage=Join-Path $base ('Artifacts\'+$Config)
$sim=Join-Path $base 'Local\Simulation'
if($Config -ne 'Shipping' -and $Step -in 'All','Stage','Preview'){throw "Use a Shipping build for player verification."}
if($Step -eq 'Preview' -and $NativeCook){throw 'Use Stage with -NativeCook.'}
New-Item -ItemType Directory -Path $log,$stage,$sim -Force|Out-Null
function Invoke-CountyBuild([string]$name,[string]$exe,[string[]]$options) {
    $out=Join-Path $log "$name.txt"
    Write-Host "Building $name in $out"
    & $exe @options *> $out
    if($LASTEXITCODE -ne 0){ Get-Content $out -Tail 35|Out-Host;throw "$name failed ($LASTEXITCODE)" }
}
$oldTemp=$env:TEMP;$oldTmp=$env:TMP
$oldUE=$env:UE_ROOT
$oldSDKs=$env:UE_SDKS_ROOT
$cli=$env:DOTNET_CLI_HOME
$oldUAT=$env:uebp_LogFolder;$oldFinal=$env:uebp_FinalLogFolder;$oldSaved=$env:uebp_EngineSavedFolder
try {
    $env:TEMP=$log; $env:TMP=$log
    $env:UE_ROOT=$UE
    # An optional, worktree-local AutoSDK keeps compiler selection isolated.
    if(!$oldSDKs -and (Test-Path -LiteralPath "$base\Local\Toolchains\HostWin64\Win64" -PathType Container)){
        $env:UE_SDKS_ROOT="$base\Local\Toolchains"
    }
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
    if($Step -eq 'Surface'){
        if(!(Test-Path "$base\Content\CountySurface.uasset")){
            Invoke-CountyBuild 'Material' "$UE\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" @($project,'-run=CountySurface','-NullRHI','-unattended','-nosound','-NoLiveCoding','-stdout',"-abslog=$log\Surface.log")
            if(!(Test-Path "$base\Content\CountySurface.uasset")){throw 'Missing CountySurface'}
        }
    }
    if($Step -in 'All','Partition'){
        & "$base\BuildTools\Cook-CountyPartition.ps1" -UE $UE
    }
    if($Step -eq 'Cook'){
        $started=[DateTime]::UtcNow
        Invoke-CountyBuild 'NativeCook' "$base\Cook Native Content.cmd" @('-Batch')
        $receipt=Get-ChildItem -Path "$base\Local\NativeCook\Run-*\success.txt" -File |
            Where-Object {$_.LastWriteTimeUtc -ge $started} | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        if(!$receipt){throw 'The editor returned without producing a valid Windows cook.'}
        $NativeCook=Join-Path $receipt.DirectoryName 'Windows'
        Write-Host "Cooked assets in $NativeCook"
    }
    # Optional conventional UAT archive for a workstation with writable engine intermediates.
    if($Step -eq 'Archive'){
        if(!(Test-Path "$base\Content\CountySurface.uasset")){throw 'Build the surface first.'}
        Invoke-CountyBuild 'Package' "$UE\Engine\Build\BatchFiles\RunUAT.bat" @('BuildCookRun',"-project=$project",'-installed','-nop4','-platform=Win64',"-clientconfig=$Config",'-skipbuild','-skipbuildeditor','-nocompileeditor','-cook','-map=/Engine/Maps/Entry','-stage','-pak','-compressed','-archive',"-archivedirectory=$stage",'-unattended','-utf8output','-nodebuginfo')
    }
    if($Step -in 'All','Simulation','Preview','Stage','Archive'){
        $env:DOTNET_CLI_HOME="$base\Local\Dotnet"
        Invoke-CountyBuild 'Simulation' 'dotnet' @('publish',"$base\Simulation\Host\CountyHost.csproj",'-c','Release','--no-self-contained','-p:EnableBridge=true','-p:UseSharedCompilation=false','-p:NuGetAudit=false','-o',$sim)
        if(!(Test-Path -LiteralPath "$sim\CountyTerrainLab.dll" -PathType Leaf)){throw 'Simulation publish omitted CountyTerrainLab.dll.'}
        # Rasterize the fixed title at double size. The packaged HUD uses a small
        # bitmap font for controls and cannot rely on a runtime Slate font atlas.
        Add-Type -AssemblyName System.Drawing
        $wordmark=[Drawing.Bitmap]::new(1272,170)
        $graphics=[Drawing.Graphics]::FromImage($wordmark)
        $face=[Drawing.Font]::new('Arial',130,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
        try {
            $graphics.TextRenderingHint=[Drawing.Text.TextRenderingHint]::AntiAliasGridFit
            $graphics.DrawString('PROJECT COUNTY',$face,[Drawing.Brushes]::White,-9,4)
            $wordmark.Save("$sim\Interface\CountyWordmark.png",[Drawing.Imaging.ImageFormat]::Png)
        } finally { $face.Dispose();$graphics.Dispose();$wordmark.Dispose() }
    }
    if($Step -in 'All','Stage','Preview'){
        if($Step -ne 'Preview' -and !$NativeCook) {
            $receipts=Get-ChildItem -Path "$base\Local\NativeCook\Run-*\success.txt" -File |
                Sort-Object LastWriteTimeUtc -Descending
            $receipt=$receipts | Where-Object { Test-Path -LiteralPath "$($_.DirectoryName)\partition.txt" } |
                Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
            if(!$receipt){$receipt=$receipts|Select-Object -First 1}
            if(!$receipt){throw 'No completed native cook. Run Cook Native Content.cmd before Stage.'}
            $NativeCook=Join-Path $receipt.DirectoryName 'Windows'
        }
        $windows=& "$base\BuildTools\Test-CountyDiagnostic.ps1" -UE $UE -NativeCook $NativeCook -PassThru -KeepStage
        $run=Split-Path $windows -Parent
        $output=Join-Path $stage (Split-Path $run -Leaf)
        & "$base\BuildTools\Make-Preview.ps1" -Stage $windows -Output $output
        $verify=Join-Path $base ('Local\Check-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
        Write-Host "Verifying packaged player in $verify"
        $player=Start-Process -FilePath "$output\MilCaminos.exe" -ArgumentList @('--test',('"{0}"' -f $verify)) -WindowStyle Hidden -PassThru -Wait
        Get-Content -LiteralPath "$verify\test.log" -Tail 6 | Out-Host
        if($player.ExitCode -ne 0){throw 'Packaged game failed its self-test.'}
        if($NativeCook -and (Test-Path -LiteralPath (Join-Path (Split-Path $NativeCook -Parent) 'partition.txt'))){
            $id=(Get-Content -LiteralPath "$output\UnrealPlayer\package.json" -Raw | ConvertFrom-Json).id
            & "$base\BuildTools\Test-CountyWorldBLD.ps1" -PlayerRoot "$verify\Players\$id"
            & "$base\BuildTools\Test-CountyGameplay.ps1" -PlayerRoot "$verify\Players\$id" -Partition -Signal -Placement -Roads -Settlements -SkipTour
        }
        Write-Host "Verified player in $output"
    }
    if($Step -eq 'Archive'){
        $bin=Join-Path $stage 'Windows\ProjectCounty\Binaries\Win64'
        if(!(Test-Path "$stage\Windows\ProjectCounty.exe") -or !(Test-Path "$sim\CountyHost.exe")){throw 'Build both the simulation and game first.'}
        $target=Join-Path $bin 'Simulation'
        New-Item -ItemType Directory -Force $target |Out-Null
        Copy-Item -Path "$sim\*" -Destination $target -Force -Recurse -Exclude '*.pdb'
        if(!(Test-Path -LiteralPath "$target\CountyTerrainLab.dll" -PathType Leaf)){throw 'Archive omitted CountyTerrainLab.dll.'}
        Copy-Item -LiteralPath "$base\..\Assets\StreamingAssets\city-growth-ruleset.json" -Destination $target -Force
        Copy-Item -LiteralPath "$base\..\Play Windows\Clipper2-License.txt" -Destination $target -Force
        Write-Host "Ready: $stage\Windows\ProjectCounty.exe"
    }
} finally {
    $env:UE_ROOT=$oldUE
    $env:UE_SDKS_ROOT=$oldSDKs
    $env:TEMP=$oldTemp; $env:TMP=$oldTmp
    $env:DOTNET_CLI_HOME=$cli
    $env:uebp_LogFolder=$oldUAT;$env:uebp_FinalLogFolder=$oldFinal;$env:uebp_EngineSavedFolder=$oldSaved
}
