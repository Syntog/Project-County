# Run only the cooked lab with an isolated user directory, including the real
# renderer. Works on both a staged player and a verified launcher extraction.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$PlayerRoot,[ValidateRange(1,3)][int]$View=1)
$ErrorActionPreference='Stop'
$player=(Resolve-Path -LiteralPath $PlayerRoot).Path
$bin="$player\ProjectCounty\Binaries\Win64"
$run=Join-Path (Split-Path $PSScriptRoot) ('Local\WorldBLD\Run-'+[guid]::NewGuid().ToString('N').Substring(0,10))
New-Item -ItemType Directory -Path $run | Out-Null
Write-Host "WorldBLD lab results in $run"
$options=@('-WorldBLDLab',"-WorldBLDView=$View",'-WorldBLDAutoExit','-unattended','-nosound','-nosplash',
    '-windowed','-ResX=1600','-ResY=900','-ForceRes','-RenderOffscreen','-d3d12',
    ('-UserDir="{0}"' -f $run),('-WorldBLDReport="{0}\results.json"' -f $run),
    ('-WorldBLDScreenshot="{0}\lab.png"' -f $run))
$process=Start-Process -FilePath "$bin\ProjectCounty-Win64-Shipping.exe" -WorkingDirectory $bin -ArgumentList $options -WindowStyle Hidden -PassThru
if(!$process.WaitForExit(120000)){
    $process.Kill()
    throw "Lab timed out. Inspect $run"
}
$process.Refresh()
if($process.ExitCode -ne 0){throw "Lab exited $($process.ExitCode). Inspect $run"}
$result=Get-Content -LiteralPath "$run\results.json" -Raw | ConvertFrom-Json
if(!$result.shippingBuild -or $result.editorBuild -or $result.map -ne '/Game/Lab/WorldBLDLab'){
    throw 'Expected WorldBLDLab in a Shipping player.'
}
foreach($module in 'WorldBLDEditor','RoadBLDEditorToolkit','CityBLDEditor','CrowdBLDEditor','TwinBLDEditor'){
    if($result.observations.$module -ne $false){throw "Unexpected editor module $module"}
}
if(!(Test-Path -LiteralPath "$run\lab.png" -PathType Leaf)){throw 'Missing lab screenshot.'}
# Keep negative capability results visible. A missing asset or skipped call is
# a regression even when the kit is known to return no renderable geometry.
$obs=$result.observations
if(!$obs.cityBLDLowriseStyleLoaded -or !$obs.cityBLDGenerateRequested -or !$obs.cityBLDParcelBuildingSpawned -or
   $obs.cityBLDFloorHeights -ne 2 -or !$obs.roadBLDRebuildRequested -or $obs.roadBLDLanes -ne 2 -or
   $obs.cityBLDRenderedLots -ne $obs.cityBLDParcelCount -or $obs.cityBLDRenderedLots -lt 2){
    throw "Incomplete kit exercise. See $run\results.json"
}
$checks=@($result.checks.PSObject.Properties)
$failures=@($checks | Where-Object {!$_.Value} | ForEach-Object Name)
$unexpected=@($failures | Where-Object {$_ -notin 'cityBLDLowrise','roadBLDAutomaticMesh'})
if($checks.Count -lt 32 -or $unexpected.Count){throw "Missing or failed kit checks $($unexpected -join ', '). See $run\results.json"}
if($failures.Count){Write-Warning "No mesh observed for $($failures -join ', ')"}
Write-Host "WorldBLD $($checks.Count-$failures.Count)/$($checks.Count) checks passed on $($result.engineVersion)"
