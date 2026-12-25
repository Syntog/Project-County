<#
.SYNOPSIS
    Validate one County terrain export and create a separate Unreal inspection map.
.DESCRIPTION
    -CheckOnly prints the manual import transform without starting the editor.
    By default UnrealEditor-Cmd must already be installed and ProjectCountyEditor built.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$CountySource,
    [string]$UE='E:\Unreal Engine\UE_5.7',
    [switch]$CheckOnly
)
$ErrorActionPreference='Stop'
if($CountySource -notmatch '^[a-zA-Z]:[\\/]' -or $CountySource.Substring(2) -match '[:*?"<>|]' -or
   $CountySource.Length -gt 230 -or [IO.DriveInfo]::new($CountySource.Substring(0,3)).DriveType -ne 'Fixed'){
    throw 'Choose an absolute export folder on a local fixed drive.'
}
$tile=[IO.DirectoryInfo]::new([IO.Path]::GetFullPath($CountySource).TrimEnd('\','/'))
$id=$tile.Name
if($id -cnotmatch '^County_[0-9a-fA-F]{32}$'){throw 'Choose the County_ folder created by Export Landscape.'}
for($dir=$tile;$null -ne $dir;$dir=$dir.Parent){
    if(!$dir.Exists -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Missing or linked terrain folder.'}
}
$raw=[IO.FileInfo]::new([IO.Path]::Combine($tile.FullName,'Terrain.r16'))
$meta=[IO.FileInfo]::new([IO.Path]::Combine($tile.FullName,'Terrain.json'))
foreach($file in $raw,$meta){
    if(!$file.Exists -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Missing or linked $($file.Name)."}
}
if($raw.Length -ne 510050 -or $meta.Length -lt 1 -or $meta.Length -gt 8192){throw 'Unexpected terrain data size.'}
$tileInfo=[IO.File]::ReadAllText($meta.FullName) | ConvertFrom-Json
if($tileInfo.width -ne 505 -or $tileInfo.height -ne 505 -or $tileInfo.orientation -cne 'North first' -or
   $tileInfo.byteOrder -cne 'little'){throw 'Expected 505 by 505 little endian samples, north first.'}
function Test-CountyNumber($value,[double]$low,[double]$high){
    if(($value -isnot [double] -and $value -isnot [int] -and $value -isnot [long]) -or
       [double]::IsNaN($value) -or $value -lt $low -or $value -gt $high){throw 'Invalid terrain dimensions or scale.'}
}
Test-CountyNumber $tileInfo.xyScale 5.5 800000
Test-CountyNumber $tileInfo.zScale 12.8 5000
Test-CountyNumber $tileInfo.zOffset -1000000 1000000
Test-CountyNumber $tileInfo.spanMetres 28 4032000
if([Math]::Abs($tileInfo.spanMetres-$tileInfo.xyScale*5.04) -gt .001){throw 'Span and scale do not agree.'}
Write-Host "505 x 505, 8 x 8 components, 1 section each, 63 quads per section"
Write-Host "Scale X and Y $($tileInfo.xyScale), Z $($tileInfo.zScale)"
Write-Host "Actor location X and Y $(-252*$tileInfo.xyScale), Z $($tileInfo.zOffset) cm"
if($CheckOnly){return}

$base=(Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$editor=Join-Path $UE 'Engine\Binaries\Win64\UnrealEditor-Cmd.exe'
$map=Join-Path $base "Content\Generated\Landscapes\$id.umap"
if(Test-Path -LiteralPath $map){throw 'That tile already exists. Export a new one to create a second map.'}
if(!(Test-Path -LiteralPath $editor -PathType Leaf)){throw 'Pass -UE with the Unreal 5.7 installation folder.'}
if(!(Test-Path -LiteralPath "$base\Binaries\Win64\UnrealEditor-ProjectCounty.dll" -PathType Leaf)){
    throw 'Run Build.ps1 -Step Editor first.'
}
$run=Join-Path $base ('Local\LandscapeImports\Run-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($run)|Out-Null
Write-Host "Unreal Editor log folder $run"
$arguments=@(('"{0}\ProjectCounty.uproject"' -f $base),'-run=CountyLandscapeImport',
    ('-CountySource="{0}"' -f $tile.FullName),'-AllowCommandletRendering','-RenderOffscreen','-d3d12',
    '-unattended','-nosound','-nosplash','-NoLiveCoding','-nop4','-stdout','-FullStdOutLogOutput',
    ('-abslog="{0}\Import.log"' -f $run))
$process=Start-Process -FilePath $editor -ArgumentList $arguments -WorkingDirectory $base -PassThru -Wait -WindowStyle Hidden -RedirectStandardOutput "$run\output.txt" -RedirectStandardError "$run\error.txt"
$marker="COUNTY_LANDSCAPE_SAVED /Game/Generated/Landscapes/$id 505x505 verified"
$logs=@("$run\output.txt","$run\Import.log") | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
if($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $map -PathType Leaf) -or
   (Get-Item -LiteralPath $map).Length -lt 1 -or
   !$logs -or !(Select-String -LiteralPath $logs -SimpleMatch -Pattern $marker -Quiet)){
    throw "Editor import failed or did not verify the tile. Inspect $run"
}
Write-Host "Verified map $map"
