# Supply the two staged Windows roots, built with the same CountyBenchmark.cpp.
# Only one player runs at once. Each launch gets an isolated profile and sim.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Candidate,
    [ValidateRange(1,10)][int]$Pairs=2,
    [switch]$Present,
    [switch]$ScreensOnly
)
$ErrorActionPreference='Stop'
$culture=[Globalization.CultureInfo]::InvariantCulture
$root=[IO.Directory]::CreateDirectory("$PSScriptRoot\..\Local\EngineBench\$(Get-Date -Format yyyyMMdd-HHmmss-fff)").FullName
Write-Host "Results in $root"
$players=@{}
foreach($role in 'Baseline','Candidate'){
    $path=if($role -eq 'Baseline'){$Baseline}else{$Candidate}
    $players[$role]=Get-Item -LiteralPath "$path\ProjectCounty\Binaries\Win64\ProjectCounty-Win64-Shipping.exe"
}
if($players.Baseline.FullName -eq $players.Candidate.FullName){throw 'Use two distinct builds.'}
$mode=if($ScreensOnly){'screens'}else{'timed'}
$outputMode=if($Present){'Window'}else{'Offscreen'}
$expected=if($ScreensOnly){3}else{19}
$fixed='PCW21-CO-360183-50-50-50-50-R'
$reference=$null
function Get-CountyPercentile($Sorted,[double]$P){
    $Sorted[[math]::Ceiling($Sorted.Count*$P)-1]
}
function Invoke-CountyRun([string]$Role,[int]$Pair){
    $player=$players[$Role]
    $test=[IO.Directory]::CreateDirectory("$root\$Pair-$Role").FullName
    $out="$test\Saved\CountyTests"
    $options=@('-CountyBenchmark','-unattended','-nosound','-nosplash','-windowed','-ResX=1920','-ResY=1080',
        '-ForceRes','-d3d12','-NoVSync',('-UserDir="{0}"' -f $test))
    if(!$Present){$options+='-RenderOffscreen'}
    if($ScreensOnly){$options+='-CountyBenchmarkScreens'}
    Write-Host "$(Get-Date -Format T) Starting pair $Pair $Role"
    $process=Start-Process -FilePath $player.FullName -ArgumentList $options -WorkingDirectory $player.DirectoryName -PassThru -WindowStyle Hidden
    try{
        $null=$process.Handle
        if(!$process.WaitForExit(240000)){$process.Kill();throw "Timeout in $test"}
        $process.Refresh()
        if($process.ExitCode -ne 0){throw "Player exited $($process.ExitCode) in $test"}
    }finally{$process.Dispose()}
    $result=(Get-Content -Raw -LiteralPath "$out\benchmark.txt").Trim()
    Write-Host $result
    if(!$result.StartsWith("PASS mode=$mode ")){throw "Failed run in $test"}
    $info=@{}
    foreach($entry in ($result -split ' ' | Select-Object -Skip 1)){
        $key,$value=$entry.Split('=',2)
        $info[$key]=$value
    }
    $version=if($Role -eq 'Baseline'){'5.7.1'}else{'5.9.0'}
    if(!$info.engine.StartsWith("$version-") -or $info.seed -ne $fixed -or $info.rhi -ne 'D3D12' -or
       $info.width -ne '1920' -or $info.height -ne '1080' -or $info.graphics -ne '3' -or $info.partition -ne '1' -or
       $info.screen_pct -ne '100.00' -or $info.max_fps -ne '0.00' -or $info.vsync -ne '0' -or $info.dynamic_res -ne '0'){
        throw "Unexpected build or rendering settings in $test"
    }
    $views=@(Import-Csv -LiteralPath "$out\benchmark-views.csv")
    if($views.Count -ne $expected -or $views[0].extent_m -ne '402336'){throw "Invalid view count or map extent in $test"}
    # Compare all world, camera and scene fields except the measured request latency.
    $signature=$views | Select-Object -Property * -ExcludeProperty ready_ms | ConvertTo-Json -Compress
    if(!$script:reference){$script:reference=$signature}
    elseif($signature -cne $script:reference){throw "Scene mismatch in $test. See benchmark-views.csv"}
    if($ScreensOnly){return}
    $frames=Import-Csv -LiteralPath "$out\benchmark-frames.csv"
    foreach($scene in 'overview','town','grove','stream'){
        $intervals=@($frames | Where-Object scenario -eq $scene | ForEach-Object {[double]::Parse($_.wall_ms,$culture)} | Sort-Object)
        $duration=($intervals | Measure-Object -Sum).Sum
        if(!$intervals.Count -or $intervals[0] -le 0 -or ($scene -ne 'stream' -and $duration -lt 5999)){throw "Incomplete $scene capture"}
        $latencies=@($views | Where-Object scenario -eq $scene | ForEach-Object {[double]::Parse($_.ready_ms,$culture)} | Sort-Object)
        [pscustomobject]@{
            Output=$outputMode; Pair=$Pair; Engine=$version; Scene=$scene; Frames=$intervals.Count
            WallMs=[Math]::Round($duration,3); FPS=[Math]::Round(1000*$intervals.Count/$duration,2)
            P50Ms=Get-CountyPercentile $intervals .5; P95Ms=Get-CountyPercentile $intervals .95
            P99Ms=Get-CountyPercentile $intervals .99; MaxMs=$intervals[-1]
            Over33ms=@($intervals | Where-Object {$_ -gt (1000/30)}).Count
            Over50ms=@($intervals | Where-Object {$_ -gt 50}).Count
            ReadyMeanMs=[Math]::Round(($latencies|Measure-Object -Average).Average,3)
            ReadyP95Ms=Get-CountyPercentile $latencies .95
            GenerationMs=$info.generation_ms; PeakPlayerMiB=$info.peak_working_set_mib
        }
    }
}
if($ScreensOnly){$Pairs=1}
for($pair=1;$pair -le $Pairs;$pair++){
    $roles=if($pair%2){'Baseline','Candidate'}else{'Candidate','Baseline'}
    foreach($role in $roles){
        $rows=Invoke-CountyRun $role $pair
        if(!$ScreensOnly){
            $rows | Export-Csv -LiteralPath "$root\summary.csv" -Append -Encoding UTF8
            $rows | Format-Table Engine,Scene,FPS,P95Ms,P99Ms,Over50ms,ReadyMeanMs | Out-Host
        }
    }
}
Write-Host "PASS. Matched settings and $expected views across $($Pairs*2) runs."
