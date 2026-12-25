<#
.SYNOPSIS
  Runs the Shipping player and simulation on an isolated set of engine assets.
.DESCRIPTION
  First build Game (Shipping) and Simulation using Build.ps1. This diagnostic
  requires the same Unreal installation and a successful local Playable lab
  cook. It stages loose engine content, never the lab game, maps or launcher.
  No assets are cooked here. This cannot qualify a production package, test
  /Game/CountySurface or substitute for testing the complete release.
.EXAMPLE
  .\Test-CountyDiagnostic.ps1 -UE $env:UE_ROOT -Lab $env:COUNTY_PLAYABLE_LAB
#>
[CmdletBinding()]
param(
    [string]$UE=$env:UE_ROOT,
    [string]$Lab=$env:COUNTY_PLAYABLE_LAB,
    [ValidateRange(30,1200)][int]$TimeoutSeconds=240,
    [switch]$KeepStage
)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if(!$UE) {throw 'Set UE_ROOT or pass -UE with the UE installation folder containing Engine.'}
if(!$Lab) {$Lab=Join-Path $base '..\..\Unreal Engine Testing Lab\Playable'}
$engine=(Resolve-Path -LiteralPath (Join-Path $UE 'Engine')).Path
$Lab=(Resolve-Path -LiteralPath $Lab).Path
$cook=Join-Path $Lab 'Unreal\Saved\Cooked\Windows'
$manifest=Get-ChildItem -Path "$Lab\Builds\Unreal-*\Windows\Manifest_UFSFiles_Win64.txt" -File |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if(!$manifest -or !(Test-Path -LiteralPath "$cook\Engine\Content\Maps\Entry.umap")) {
    throw 'Missing the lab Windows engine cook or staging manifest. Pass -Lab pointing to the Playable lab folder.'
}
$name='ProjectCounty-Win64-Shipping'
$target=Get-Content -Raw -LiteralPath "$base\Binaries\Win64\$name.target" | ConvertFrom-Json
$labTarget=Get-Content -Raw -LiteralPath "$Lab\Unreal\Binaries\Win64\CountyPlay.target" | ConvertFrom-Json
$version=Get-Content -Raw -LiteralPath "$engine\Build\Build.version" | ConvertFrom-Json
if($target.TargetName -ne 'ProjectCounty' -or $target.Configuration -ne 'Shipping' -or
    $target.Platform -ne 'Win64' -or $labTarget.Platform -ne 'Win64') {throw 'Expected Win64 Shipping game and Windows lab receipts.'}
foreach($field in 'MajorVersion','MinorVersion','PatchVersion','Changelist') {
    if($target.Version.$field -ne $version.$field -or $labTarget.Version.$field -ne $version.$field) {
        throw "Unreal version mismatch in $field. Use one engine installation for the lab and game."
    }
}
$simulation=Join-Path $base 'Local\Simulation'
foreach($required in "$base\Binaries\Win64\$name.exe","$simulation\CountyHost.exe","$simulation\CountyCore.dll",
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
    Write-Host "Local diagnostic only. Results in $work"
    foreach($item in $target.RuntimeDependencies) {
        if($item.Type -notin 'UFS','NonUFS'){continue}
        $tag,$path=$item.Path.Split('/',2)
        switch($tag) {
            '$(ProjectDir)' {Copy-CountyDiagnosticFile $base $path "ProjectCounty/$path"}
            '$(EngineDir)'  {Copy-CountyDiagnosticFile $engine $path "Engine/$path"}
            default {throw "Unexpected dependency $($item.Path)"}
        }
    }
    foreach($row in [IO.File]::ReadLines($manifest.FullName)) {
        $path=$row.Split([char]9,2)[0]
        if(!$path.StartsWith('Engine/')){continue}
        if([IO.File]::Exists((Join-Path $cook $path))) {
            Copy-CountyDiagnosticFile $cook $path $path
        } elseif($path -match '\.(uasset|umap|uexp|ubulk|uptnl)$') {
            throw "Required cooked engine asset is missing: $path"
        } else {
            Copy-CountyDiagnosticFile $engine $path.Substring(7) $path
        }
    }
    # Engine shaders are split between Global and project-named archives.
    # Mount only these compiled shaders. Never mount the old game's packages.
    $shaders=Join-Path $cook 'CountyPlay\Content'
    foreach($file in Get-ChildItem -LiteralPath $shaders -File -Filter 'ShaderArchive-*.ushaderbytecode') {
        if($file.Name -notmatch '^ShaderArchive-(CountyPlay|Global)-PCD3D_SM[56]-PCD3D_SM[56]\.ushaderbytecode$'){continue}
        Copy-CountyDiagnosticFile $shaders $file.Name ('ProjectCounty/Content/'+$file.Name.Replace('CountyPlay','ProjectCounty'))
    }
    foreach($shader in 'ProjectCounty','Global') {
        if(!(Test-Path -LiteralPath "$project\Content\ShaderArchive-$shader-PCD3D_SM6-PCD3D_SM6.ushaderbytecode")) {
            throw "Missing SM6 shader archive for $shader"
        }
    }
    foreach($ini in Get-ChildItem -LiteralPath "$base\Config" -File -Filter '*.ini') {
        Copy-CountyDiagnosticFile $base ('Config/'+$ini.Name) ('ProjectCounty/Config/'+$ini.Name)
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
    Write-Host 'The diagnostic uses fallback materials. Verify a native cook separately before release.'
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
