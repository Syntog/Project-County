<#
.SYNOPSIS
    Run a rendered world tour and optional save migrations on the Win64 player.
.DESCRIPTION
    PlayerRoot is either a staged Windows folder or an extracted Players\<id>
    folder from MilCaminos.exe --test. Save paths are read only. Every test
    uses its own scratch copy and keeps results under Unreal\Local\Gameplay.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PlayerRoot,
    [string[]]$UnitySave=@(),
    [switch]$SkipTour
)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$bin=(Resolve-Path -LiteralPath "$PlayerRoot\ProjectCounty\Binaries\Win64").Path
$player=Join-Path $bin 'ProjectCounty-Win64-Shipping.exe'
$root=Join-Path $base ('Local\Gameplay\Run-'+[Guid]::NewGuid().ToString('N').Substring(0,12))
if(Test-Path -LiteralPath $root){throw 'Scratch run already exists.'}
if($SkipTour -and !$UnitySave.Count){throw 'Select a tour or a save to check.'}
Write-Host "Writing results to $root"

function Invoke-CountyScenario([string]$name,[string]$source) {
    $test=Join-Path $root $name
    $saved=Join-Path $test 'Saved'
    $screens=Join-Path $saved 'CountyTests'
    $mode='-CountyTour'
    $result='tour.txt'
    $captures=@('Starter','Mountains','Regional','Navigation','Overview')
    if($source) {
        $item=Get-Item -LiteralPath $source
        if($item.Extension -ne '.county' -or $item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Expected a regular .county archive.'}
        $hash=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        $import=Join-Path $saved 'TestCounties\Import'
        [IO.Directory]::CreateDirectory($import)|Out-Null
        $fixture=Join-Path $import 'Fixture.county'
        [IO.File]::Copy($item.FullName,$fixture,$false)
        $mode='-CountyMigrationTest'
        $result='migration.txt'
        $captures=@('Imported')
    }
    $env:TEMP=$test
    $env:TMP=$test
    $env:LOCALAPPDATA=$test
    [IO.Directory]::CreateDirectory($test)|Out-Null
    $options=@($mode,'-unattended','-nosound','-nosplash','-windowed','-ResX=1600','-ResY=900',
        '-ForceRes','-RenderOffscreen','-d3d12',('-UserDir="{0}"' -f $test))
    $process=Start-Process -FilePath $player -ArgumentList $options -WindowStyle Hidden -WorkingDirectory $bin -PassThru
    try {
        $null=$process.Handle
        if(!$process.WaitForExit(240000)){$process.Kill();$process.WaitForExit();throw "Timed out in $name"}
        $process.WaitForExit()
        $process.Refresh()
        if($process.ExitCode -ne 0){throw "Player failed with $($process.ExitCode)"}
    } finally { $process.Dispose() }
    if(Test-Path -LiteralPath "$screens\result.txt"){throw (Get-Content -LiteralPath "$screens\result.txt" -Raw)}
    $status=(Get-Content -LiteralPath "$screens\$result" -Raw).Trim()
    if($status -notmatch '^PASS roads=\d+ farms=\d+ (shapes|residents)=\d+$'){throw "Unexpected test result $status"}
    if($source) {
        foreach($file in $fixture,$item.FullName) {
            if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash){throw 'The Unity source changed during this test.'}
        }
        if(@(Get-ChildItem -LiteralPath "$saved\TestCounties\SaveGames" -File -Filter 'Converted - *.county').Count -ne 1){
            throw 'Expected one separate Unreal save.'
        }
    } else {
        if((Get-Content -LiteralPath "$screens\material.txt" -Raw).Trim() -ne '/Game/CountySurface.CountySurface'){
            throw 'The native tour did not use CountySurface.'
        }
    }
    foreach($namePart in $captures) {
        $image=[Drawing.Bitmap]::new("$screens\$namePart.png")
        try {
            if($image.Width -ne 1600 -or $image.Height -ne 900){throw "Invalid $namePart capture."}
            $colors=[Collections.Generic.HashSet[int]]::new()
            for($j=0;$j -lt 900;$j+=30){for($i=0;$i -lt 1600;$i+=32){$null=$colors.Add($image.GetPixel($i,$j).ToArgb())}}
            if($colors.Count -lt 16){throw "Empty $namePart capture."}
        } finally { $image.Dispose() }
    }
    Write-Host "$name $status"
}
Add-Type -AssemblyName System.Drawing
$oldTemp=$env:TEMP;$oldTmp=$env:TMP;$oldLocal=$env:LOCALAPPDATA;$oldNet=$env:DOTNET_ROOT
try {
    if(Test-Path -LiteralPath "$bin\Simulation\runtime\dotnet.exe"){$env:DOTNET_ROOT="$bin\Simulation\runtime"}
    if(!$SkipTour){Invoke-CountyScenario 'Tour' ''}
    $index=0
    foreach($file in $UnitySave){$index++; Invoke-CountyScenario "Import-$index" $file}
} finally {
    $env:TEMP=$oldTemp;$env:TMP=$oldTmp;$env:LOCALAPPDATA=$oldLocal;$env:DOTNET_ROOT=$oldNet
}
