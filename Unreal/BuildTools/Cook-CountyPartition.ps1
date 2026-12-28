<#
.SYNOPSIS
    Generate, import and cook the Alpine Pass World Partition map for Windows.
.DESCRIPTION
    -CheckOnly verifies the local inputs without building or launching Unreal.
    -CheckOnly -NativeCook <Windows folder> checks an existing cook independently.
    Completed source assets are reused. Partial imports are never overwritten.
#>
[CmdletBinding()]
param(
    [string]$UE=$(if($env:UE_ROOT){$env:UE_ROOT}else{'E:\Unreal Engine\UE_5.9'}),
    [switch]$CheckOnly,
    [string]$NativeCook
)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$project="$base\ProjectCounty.uproject"
$editor="$UE\Engine\Binaries\Win64\UnrealEditor-Cmd.exe"
$source="$base\Local\NativeLandscape\County_524237901448466d1e2d8d575d694c49"
$surface="$base\Content\CountySurface.uasset"
$map="$base\Content\County\AlpinePass.umap"
$material="$base\Content\County\M_AlpinePass.uasset"
$actors="$base\Content\__ExternalActors__\County\AlpinePass"
$marker='COUNTY_LANDSCAPE_SAVED /Game/County/AlpinePass'

function Assert-CountyFile([string]$Path) {
    $item=[IO.FileInfo]::new($Path)
    if(!$item.Exists -or $item.Length -eq 0 -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw "Missing, empty or linked file $Path"
    }
}

function Assert-CountyPackage([string]$Path,[switch]$Cooked) {
    Assert-CountyFile $Path
    # Legacy package header used by the Windows -SkipZenStore cook.
    $reader=[IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if($reader.ReadUInt32() -ne [Convert]::ToUInt32('9E2A83C1',16)){throw "Invalid Unreal package header in $Path"}
    } finally {$reader.Dispose()}
    if($Cooked){Assert-CountyFile ([IO.Path]::ChangeExtension($Path,'uexp'))}
}

function Confirm-CountyHeightmap {
    # The source is a single fixed, verified Alpine Pass export. Comparing both
    # hashes also verifies the units, orientation and recipe across PS versions.
    Assert-CountyFile "$source\Terrain.r16"
    Assert-CountyFile "$source\Terrain.json"
    if((Get-FileHash -LiteralPath "$source\Terrain.r16").Hash -ne '524237901448466D1E2D8D575D694C4936D3DA9BA38551B489E1B6281BB1187A' -or
       (Get-FileHash -LiteralPath "$source\Terrain.json").Hash -ne 'F624AFE6D98052F969602E414C7B318CCCD3C1906F6F2C2F9B812311C6474746'){
        throw 'The local heightmap or settings have changed.'
    }
    Write-Host 'Verified Alpine Pass heightmap and metadata, 505 x 505 north-first samples.'
}

function Test-CountyPartitionSource {
    if(!(Test-Path -LiteralPath $map) -and !(Test-Path -LiteralPath $material) -and
        !(Test-Path -LiteralPath $actors)){return $false}
    if(!(Test-Path -LiteralPath $map -PathType Leaf) -or !(Test-Path -LiteralPath $material -PathType Leaf) -or
        !(Test-Path -LiteralPath $actors -PathType Container)){
        throw "Incomplete Alpine Pass assets. Existing files preserved. Inspect $base\Content and the previous Import.log."
    }
    Assert-CountyPackage $map
    Assert-CountyPackage $material
    $packages=@(Get-ChildItem -LiteralPath $actors -File -Filter '*.uasset' -Recurse)
    if($packages.Count -lt 16){throw "Incomplete import. Expected at least 16 external actor packages in $actors. Existing files preserved."}
    foreach($package in $packages){Assert-CountyPackage $package.FullName}
    Write-Host "Verified Alpine Pass map, material and $($packages.Count) external actor packages."
    return $true
}

function Confirm-CountyPartitionCook([string]$Windows) {
    $content=Join-Path $Windows 'ProjectCounty\Content'
    Assert-CountyPackage "$Windows\Engine\Content\Maps\Entry.umap" -Cooked
    Assert-CountyFile "$Windows\ProjectCounty\AssetRegistry.bin"
    Assert-CountyPackage "$content\CountySurface.uasset" -Cooked
    foreach($asset in 'M_Land','M_LabWater','T_LabWoodland','SM_A01_01'){
        Assert-CountyPackage "$content\Lab\$asset.uasset" -Cooked
    }
    foreach($layer in 'Grass','Rock','Soil','Sand','Snow'){
        Assert-CountyPackage "$content\Lab\T_Lab$layer.uasset" -Cooked
        Assert-CountyPackage "$content\Lab\T_Lab${layer}_BaseColor.uasset" -Cooked
    }
    Assert-CountyPackage "$content\County\AlpinePass.umap" -Cooked
    Assert-CountyPackage "$content\Lab\WorldBLDLab.umap" -Cooked
    Assert-CountyPackage "$Windows\ProjectCounty\Plugins\RoadBLD\Content\RoadBLD\Blueprints\Data\RoadKits_System\RP_DefaultRoadPreset.uasset" -Cooked
    Assert-CountyPackage "$Windows\ProjectCounty\Plugins\CityBLD\Content\CityBLDSampleContent\Styles\BuildingStyles\BuildingStyle_Lowpoly_AmericanLowrise.uasset" -Cooked
    Assert-CountyPackage "$content\County\M_AlpinePass.uasset" -Cooked
    foreach($name in 'ProjectCounty','Global'){
        Assert-CountyFile "$content\ShaderArchive-$name-PCD3D_SM6-PCD3D_SM6.ushaderbytecode"
    }
    $generated="$content\County\AlpinePass\_Generated_"
    if(!(Test-Path -LiteralPath $generated -PathType Container)){throw "Missing World Partition cells in $generated"}
    $cells=@(Get-ChildItem -LiteralPath $generated -Recurse -File -Filter '*.umap')
    if($cells.Count -lt 2){throw "Expected multiple World Partition cell maps in $generated"}
    foreach($cell in $cells){Assert-CountyPackage $cell.FullName -Cooked}
    Write-Host "Verified Entry, Alpine Pass, shaders, materials, registry and $($cells.Count) cooked World Partition cell maps."
    return $cells.Count
}

function Invoke-CountyEditorStep([string]$Name,[string[]]$Flags) {
    $log="$run\$Name.log"
    $stdout="$run\$Name.stdout.txt"
    $options=@(('"{0}"' -f $project))+$Flags+@('-unattended','-nosound','-nosplash','-NoLiveCoding',
        '-nop4','-stdout','-FullStdOutLogOutput',('-abslog="{0}"' -f $log))
    Write-Host "$Name is running. Follow progress in $log"
    $process=Start-Process -FilePath $editor -ArgumentList $options -WorkingDirectory $base -PassThru -Wait -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError "$run\$Name.stderr.txt"
    if($process.ExitCode -ne 0){throw "$Name exited with $($process.ExitCode). Inspect $log and $stdout"}
    if($Name -eq 'Import'){
        $logs=@($log,$stdout) | Where-Object {Test-Path -LiteralPath $_ -PathType Leaf}
        if(!$logs -or !(Select-String -LiteralPath $logs -SimpleMatch -Pattern $marker -Quiet)){
            throw "Editor did not verify the shipping landscape. Inspect $log"
        }
    }
}

if($NativeCook){
    if(!$CheckOnly){throw 'Use -NativeCook with -CheckOnly to inspect existing output.'}
    $null=Confirm-CountyPartitionCook (Resolve-Path -LiteralPath $NativeCook).Path
    return
}

Assert-CountyFile $project
Assert-CountyFile $editor
Assert-CountyFile "$base\Binaries\Win64\UnrealEditor-ProjectCounty.dll"
$generator="$base\Simulation\NativeLandscape\CountyNativeLandscape.csproj"
Assert-CountyFile $generator
$imported=Test-CountyPartitionSource
if($CheckOnly){
    Confirm-CountyHeightmap
    if(!$imported){Write-Host 'Alpine Pass is ready for its first import.'}
    Write-Host 'Preflight passed. No editor was launched or cook created.'
    return
}

$id='Run-'+[Guid]::NewGuid().ToString('N').Substring(0,12)
$run="$base\Local\NativeCook\$id"
New-Item -ItemType Directory -Path $run | Out-Null
Write-Host "Alpine Pass logs and Windows output will go to $run"
$oldDotnet=$env:DOTNET_CLI_HOME
$oldUE=$env:UE_ROOT
try {
    $env:UE_ROOT=$UE
    $env:DOTNET_CLI_HOME="$base\Local\Dotnet"
    Write-Host 'Generating the Alpine Pass heightmap and checking all 255,025 samples...'
    & dotnet run --project $generator -c Release -p:UseSharedCompilation=false *> "$run\Heightmap.log"
    if($LASTEXITCODE -ne 0){throw "Heightmap generation failed. Inspect $run\Heightmap.log"}
    Confirm-CountyHeightmap
    if(!(Test-Path -LiteralPath $surface)){
        Invoke-CountyEditorStep 'Material' @('-run=CountySurface','-NullRHI')
    }
    Assert-CountyPackage $surface
    if(!(Test-Path -LiteralPath "$base\Content\CountyPavement.uasset")){
        Invoke-CountyEditorStep 'Pavement' @('-run=CountySurface','-RoadSurface','-NullRHI')
    }
    Assert-CountyPackage "$base\Content\CountyPavement.uasset"
    if(!(Test-Path -LiteralPath "$base\Content\CountyOverlay.uasset")){
        Invoke-CountyEditorStep 'Overlay' @('-run=CountySurface','-OverlaySurface','-NullRHI')
    }
    Assert-CountyPackage "$base\Content\CountyOverlay.uasset"
    if(!$imported){
        Invoke-CountyEditorStep 'Import' @('-run=CountyLandscapeImport','-CountyShipping',
            ('-CountySource="{0}"' -f $source),'-AllowCommandletRendering','-RenderOffscreen','-d3d12')
        if(!(Test-CountyPartitionSource)){throw "Import returned without saving Alpine Pass. Inspect $run\Import.log"}
    } else {
        Write-Host 'Reusing the complete Alpine Pass source assets. No source files will be replaced.'
    }
    if(!(Test-Path -LiteralPath "$base\Content\Lab\WorldBLDLab.umap")){
        Invoke-CountyEditorStep 'WorldBLDMap' @('-run=CountyWorldBLDMap','-NullRHI')
    }
    # Add just the two test presets and their dependencies, not entire libraries.
    $packages='/Engine/Maps/Entry+/Game/County/AlpinePass+/Game/Lab/WorldBLDLab' +
        '+/RoadBLD/RoadBLD/Blueprints/Data/RoadKits_System/RP_DefaultRoadPreset' +
        '+/CityBLD/CityBLDSampleContent/Styles/BuildingStyles/BuildingStyle_Lowpoly_AmericanLowrise'
    Invoke-CountyEditorStep 'Cook' @('-run=Cook','-TargetPlatform=Windows',
        "-Map=$packages",('-CookDir="{0}\Content"' -f $base),
        ('-OutputDir="{0}\[Platform]"' -f $run),'-SkipZenStore','-unversioned','-CrashForUAT')
    $count=Confirm-CountyPartitionCook "$run\Windows"
    if(Select-String -LiteralPath "$run\Cook.log" -Pattern 'Failed to compile Material|doesn.t have a valid ShaderMap' -Quiet){
        throw "Invalid cooked material. Inspect $run\Cook.log"
    }
    Assert-CountyPackage "$run\Windows\ProjectCounty\Content\CountyPavement.uasset" -Cooked
    Assert-CountyPackage "$run\Windows\ProjectCounty\Content\CountyOverlay.uasset" -Cooked
    Set-Content -LiteralPath "$run\partition.txt" -Value @('/Game/County/AlpinePass',"cells=$count") -Encoding Ascii
    Set-Content -LiteralPath "$run\success.txt" -Value $id -Encoding Ascii
    Write-Host "SUCCESS - Verified Windows partition cook in $run\Windows"
} finally {
    $env:DOTNET_CLI_HOME=$oldDotnet
    $env:UE_ROOT=$oldUE
}
