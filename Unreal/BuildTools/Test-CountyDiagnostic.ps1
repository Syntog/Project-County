<#
.SYNOPSIS
  Runs the Shipping player and simulation on an isolated set of engine assets.
.DESCRIPTION
  Build Game (Shipping) and Simulation using Build.ps1. Pass -NativeCook with
  the Windows folder produced by Cook Native Content.cmd for the game cook.
  Omit it for the comparison preview. Both paths stage inside the project.
  Only a native run can verify the project's own material and shader library.
.EXAMPLE
  .\Test-CountyDiagnostic.ps1 -UE $env:UE_ROOT -Lab $env:COUNTY_PLAYABLE_LAB
#>
[CmdletBinding()]
param(
    [string]$UE=$env:UE_ROOT,
    [string]$Lab=$env:COUNTY_PLAYABLE_LAB,
    [string]$NativeCook,
    [switch]$PassThru,
    [ValidateRange(30,1200)][int]$TimeoutSeconds=240,
    [switch]$KeepStage
)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if(!$UE) {throw 'Set UE_ROOT or pass -UE with the UE installation folder containing Engine.'}
$engine=(Resolve-Path -LiteralPath (Join-Path $UE 'Engine')).Path
$native=![string]::IsNullOrWhiteSpace($NativeCook)
$partition=$false
if($PassThru -and !$KeepStage){throw '-PassThru requires -KeepStage.'}
if($native) {
    $cook=(Resolve-Path -LiteralPath $NativeCook).Path
    $contentName='ProjectCounty'
    $run=Split-Path $cook -Parent
    $partition=Test-Path -LiteralPath "$run\partition.txt" -PathType Leaf
    if($partition) {
        & "$PSScriptRoot\Cook-CountyPartition.ps1" -CheckOnly -NativeCook $cook
    }
    if((Get-Content -LiteralPath "$run\success.txt" -Raw).Trim() -ne (Split-Path $run -Leaf)) {
        throw 'Use a completed Windows cook from Cook Native Content.cmd.'
    }
    foreach($required in 'ProjectCounty\AssetRegistry.bin','ProjectCounty\Content\CountySurface.uasset') {
        if(!(Test-Path -LiteralPath "$cook\$required" -PathType Leaf)){throw "Native cook lacks $required"}
    }
} else {
    if(!$Lab) {$Lab=Join-Path $base '..\..\Unreal Engine Testing Lab\Playable'}
    $Lab=(Resolve-Path -LiteralPath $Lab).Path
    $cook=Join-Path $Lab 'Unreal\Saved\Cooked\Windows'
    $contentName='CountyPlay'
    $labTarget=Get-Content -Raw -LiteralPath "$Lab\Unreal\Binaries\Win64\CountyPlay.target" | ConvertFrom-Json
}
if(!(Test-Path -LiteralPath "$cook\Engine\Content\Maps\Entry.umap")){throw "Missing Windows entry map in $cook"}
$name='ProjectCounty-Win64-Shipping'
$target=Get-Content -Raw -LiteralPath "$base\Binaries\Win64\$name.target" | ConvertFrom-Json
$version=Get-Content -Raw -LiteralPath "$engine\Build\Build.version" | ConvertFrom-Json
if($target.TargetName -ne 'ProjectCounty' -or $target.Configuration -ne 'Shipping' -or
    $target.Platform -ne 'Win64' -or (!$native -and $labTarget.Platform -ne 'Win64')) {throw 'Expected Win64 Shipping receipts.'}
foreach($field in 'MajorVersion','MinorVersion','PatchVersion','Changelist') {
    if($target.Version.$field -ne $version.$field -or (!$native -and $labTarget.Version.$field -ne $version.$field)) {
        throw "Unreal version mismatch in $field. Use the same engine to compile and cook."
    }
}
$simulation=Join-Path $base 'Local\Simulation'
foreach($required in "$base\Binaries\Win64\$name.exe","$simulation\CountyHost.exe","$simulation\CountyCore.dll","$simulation\CountyTerrainLab.dll",
        "$simulation\StreamingAssets\city-growth-ruleset.json","$simulation\Resources\CedarCoastBoundaries.json") {
    if(!(Test-Path -LiteralPath $required -PathType Leaf)){throw "Build Game and Simulation first. Missing $required"}
}

$diag=[IO.Path]::GetFullPath((Join-Path $base 'Local\Diagnostics'))
$root=Join-Path $diag ('Run-'+[guid]::NewGuid().ToString('N').Substring(0,10))
if(Test-Path -LiteralPath $root){throw "Test directory already exists: $root"}
$stage=Join-Path $root 'Windows'
$project=Join-Path $stage 'ProjectCounty'
$bin=Join-Path $project 'Binaries\Win64'
$work=Join-Path $root 'User'
$stageRoot=$stage+'\'
[IO.Directory]::CreateDirectory($work)|Out-Null
[IO.Directory]::CreateDirectory($bin)|Out-Null

# Use only paths inside the designated source roots and this fresh staging area.
function Copy-CountyDiagnosticFile([string]$Source,[string]$Relative,[string]$Destination) {
    if($Relative -match '(^|[\\/])\.\.([\\/]|$)|:|^[\\/]'){throw "Invalid manifest entry $Relative"}
    $to=[IO.Path]::GetFullPath((Join-Path $stage $Destination))
    if(!$to.StartsWith($stageRoot,[StringComparison]::OrdinalIgnoreCase)){throw "Not a stage path: $to"}
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))|Out-Null
    [IO.File]::Copy((Join-Path $Source $Relative),$to,$true)
}

$process=$null
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try {
    Write-Host "Staging $contentName shaders. Results in $work"
    foreach($item in $target.RuntimeDependencies) {
        if($item.Type -notin 'UFS','NonUFS'){continue}
        $tag,$path=$item.Path.Split('/',2)
        switch($tag) {
            '$(ProjectDir)' {Copy-CountyDiagnosticFile $base $path "ProjectCounty/$path"}
            '$(EngineDir)'  {Copy-CountyDiagnosticFile $engine $path "Engine/$path"}
            default {throw "Unexpected dependency $($item.Path)"}
        }
    }
    # Use the game's receipt and the stock runtime data. No writable Engine
    # directory or staging manifest from a different project is required.
    foreach($ini in 'Base','BaseCompat','BaseDeviceProfiles','BaseEngine','BaseGame','BaseGameUserSettings',
        'BaseHardware','BaseInput','BaseInstallBundle','BaseMaterialExpressions','BaseRuntimeOptions',
        'BaseScalability','ConfigRedirects','ConsoleVariables','PluginBase','Layouts/DefaultLayout',
        'Layouts/UE4ClassicLayout','VulkanPC/DataDrivenPlatformInfo','Windows/BaseWindowsEngine',
        'Windows/BaseWindowsInput','Windows/DataDrivenPlatformInfo','Windows/WindowsGame','Windows/WindowsInput') {
        Copy-CountyDiagnosticFile $engine "Config/$ini.ini" "Engine/Config/$ini.ini"
    }
    foreach($plugin in $target.RuntimeDependencies | Where-Object {$_.Path -like '*.uplugin'}) {
        if(!$plugin.Path.StartsWith('$(EngineDir)/')){continue}
        $pluginDir=Split-Path (Join-Path $engine $plugin.Path.Split('/',2)[1]) -Parent
        foreach($dir in 'Config','Content\Localization') {
            if(!(Test-Path -LiteralPath "$pluginDir\$dir")){continue}
            foreach($f in Get-ChildItem -LiteralPath "$pluginDir\$dir" -File -Recurse) {
                $path=$f.FullName.Substring($engine.Length+1).Replace('\','/')
                if($path -notmatch '/Config/(Localization/)?[^/]+\.ini$|/Content/Localization/[^/]+/([^/]+\.locmeta|en/[^/]+\.locres)$'){continue}
                Copy-CountyDiagnosticFile $engine $path "Engine/$path"
            }
        }
    }
    foreach($asset in 'Engine.locmeta','en/Engine.locres') {
        Copy-CountyDiagnosticFile $engine "Content/Localization/Engine/$asset" "Engine/Content/Localization/Engine/$asset"
    }
    $icu=Join-Path $engine 'Content\Internationalization\English'
    foreach($file in Get-ChildItem -LiteralPath "$icu\icudt78l" -Recurse -File) {
        $path=$file.FullName.Substring($icu.Length+1)
        Copy-CountyDiagnosticFile $icu $path "Engine/Content/Internationalization/$path"
    }
    foreach($file in Get-ChildItem -LiteralPath "$cook\Engine" -File -Recurse) {
        $path=$file.FullName.Substring($cook.Length+1).Replace('\','/')
        if($path -match '\.(uasset|umap|uexp|ubulk|uptnl|ufont)$|^Engine/GlobalShaderCache-PCD3D_SM[56]\.bin$') {
            Copy-CountyDiagnosticFile $cook $path $path
        }
    }
    if($native) {
        Copy-CountyDiagnosticFile $cook 'ProjectCounty/AssetRegistry.bin' 'ProjectCounty/AssetRegistry.bin'
        # Project-local kit content comes only from the Windows cooker.
        foreach($kit in 'WorldBLD','RoadBLD','CityBLD','CrowdBLD') {
            $kitContent="$cook\ProjectCounty\Plugins\$kit\Content"
            if(!(Test-Path -LiteralPath $kitContent)){continue}
            foreach($file in Get-ChildItem -LiteralPath $kitContent -File -Recurse) {
                $path=$file.FullName.Substring($cook.Length+1).Replace('\','/')
                if($path -match '\.(uasset|umap|uexp|ubulk|uptnl|ufont)$'){Copy-CountyDiagnosticFile $cook $path $path}
            }
        }
        foreach($file in Get-ChildItem -LiteralPath "$cook\ProjectCounty\Content" -File -Recurse) {
            $path=$file.FullName.Substring($cook.Length+1).Replace('\','/')
            if($path -match '\.(uasset|umap|uexp|ubulk|uptnl|ufont)$'){Copy-CountyDiagnosticFile $cook $path $path}
        }
    }
    $shaders=Join-Path $cook "$contentName\Content"
    foreach($file in Get-ChildItem -LiteralPath $shaders -File -Filter 'ShaderArchive-*.ushaderbytecode') {
        if($file.Name -notmatch "^ShaderArchive-($contentName|Global)-PCD3D_SM[56]-PCD3D_SM[56]\.ushaderbytecode$"){continue}
        Copy-CountyDiagnosticFile $shaders $file.Name ('ProjectCounty/Content/'+$file.Name.Replace($contentName,'ProjectCounty'))
    }
    foreach($shader in 'ProjectCounty','Global') {
        if(!(Test-Path -LiteralPath "$project\Content\ShaderArchive-$shader-PCD3D_SM6-PCD3D_SM6.ushaderbytecode")) {
            throw "Missing SM6 shader archive for $shader"
        }
    }
    foreach($ini in Get-ChildItem -LiteralPath "$base\Config" -File -Filter '*.ini') {
        Copy-CountyDiagnosticFile $base ('Config/'+$ini.Name) ('ProjectCounty/Config/'+$ini.Name)
    }
    if($partition){
        # A single persistent world keeps the simulation alive while the
        # streaming source is activated or retired. Never point an older
        # cook at a missing map or change the developer's editor startup map.
        $iniPath="$project\Config\DefaultEngine.ini"
        $settings=[IO.File]::ReadAllText($iniPath)
        if(!$settings.Contains('GameDefaultMap=/Engine/Maps/Entry')){throw 'Unexpected game default map.'}
        [IO.File]::WriteAllText($iniPath,$settings.Replace('GameDefaultMap=/Engine/Maps/Entry','GameDefaultMap=/Game/County/AlpinePass'))
        & "$PSScriptRoot\Cook-CountyPartition.ps1" -CheckOnly -NativeCook $stage
    }
    Copy-Item -LiteralPath "$base\Binaries\Win64\$name.exe" -Destination $bin
    Copy-Item -LiteralPath $simulation -Destination "$bin\Simulation" -Recurse
    $env:TEMP=$work
    $env:TMP=$work
    $options=@('-CountyTest','-unattended','-nosound','-nosplash','-windowed','-ResX=1600','-ResY=900','-ForceRes',
        '-RenderOffscreen','-d3d12',('-UserDir="{0}"' -f $work),'-stdout','-FullStdOutLogOutput')
    $process=Start-Process -FilePath "$bin\$name.exe" -ArgumentList $options -WindowStyle Hidden -WorkingDirectory $bin -PassThru -RedirectStandardOutput "$work\client.out" -RedirectStandardError "$work\client.err"
    $null=$process.Handle
    if(!$process.WaitForExit($TimeoutSeconds*1000)) {
        $process.Kill()
        $process.WaitForExit()
        throw "Diagnostic timed out after $TimeoutSeconds seconds"
    }
    $process.WaitForExit()
    $process.Refresh()
    if($process.ExitCode -ne 0){throw "Shipping player exited $($process.ExitCode)"}
    $tests=Join-Path $work 'Saved\CountyTests'
    $result=Get-Content -LiteralPath "$tests\result.txt" -Raw
    if($result.Trim() -notmatch '^PASS grid=([1-9][0-9]+) roads=([1-9][0-9]*) population=([1-9][0-9]*) shapes=([1-9][0-9]*)$') {
        throw "Missing or invalid test result: $result"
    }
    $roadCount=[int]$Matches[2]
    $save=@(Get-ChildItem -LiteralPath "$work\Saved\TestCounties" -Filter '*.county' -Recurse -File)
    if($save.Count -ne 1){throw 'Expected one new test save.'}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($save[0].FullName)
    try {
        foreach($entry in 'info.json','map.json','water.bin') {
            if($zip.GetEntry($entry).Length -le 0){throw "No $entry in save."}
        }
        $reader=[IO.StreamReader]::new($zip.GetEntry('info.json').Open())
        try { $info=$reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        if($info.name -ne 'Smoke' -or $info.roads -ne $roadCount -or $info.towns -lt 1){throw 'Save and player disagree.'}
    } finally { $zip.Dispose() }
    Add-Type -AssemblyName System.Drawing
    $image=[Drawing.Bitmap]::new("$tests\CedarWorks.png")
    try {
        $colors=[Collections.Generic.HashSet[int]]::new()
        for($j=0;$j -lt 32;$j++) {
            for($i=0;$i -lt 48;$i++) {
                $null=$colors.Add($image.GetPixel([int]($i*$image.Width/48),[int]($j*$image.Height/32)).ToArgb())
            }
        }
        if($image.Width -lt 640 -or $image.Height -lt 360 -or $colors.Count -lt 16){throw 'Test screenshot was blank or too small.'}
        Write-Host "$result | $($image.Width)x$($image.Height) | $tests"
    } finally { $image.Dispose() }
    $material=(Get-Content -LiteralPath "$tests\material.txt" -Raw).Trim()
    if($native -and $material -ne '/Game/CountySurface.CountySurface'){throw "Native material missing. Loaded $material"}
    if(!$native -and $material -ne '/Engine/EditorMaterials/Dataflow/DataflowVertexMaterial.DataflowVertexMaterial'){
        throw "The preview requires a lit vertex material. Loaded $material"
    }
    Write-Host "Verified surface $material"
    if($PassThru){Write-Output $stage}
} finally {
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
    if(!$KeepStage -and (!$process -or $process.HasExited)) {
        $resolved=(Resolve-Path -LiteralPath $stage).Path
        if($resolved -eq $stage -and $resolved.StartsWith($diag+'\Run-',[StringComparison]::OrdinalIgnoreCase) -and
           [IO.Path]::GetFileName($resolved) -eq 'Windows') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
    if($process){$process.Dispose()}
}
