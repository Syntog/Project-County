# Compare published CountyHost processes without opening a player's profile.
# Run Build.ps1 -Step Simulation in both trees first. Timings include the
# host's file polling, simulation and scene snapshot, with no Unreal renderer.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [string]$Candidate = "$PSScriptRoot\..\Local\Simulation\CountyHost.exe",
    [ValidateRange(10,1000)][int]$Ticks = 80,
    [ValidateRange(1,10)][int]$Pairs = 2
)
$ErrorActionPreference = 'Stop'
$recipe = 'PCW21-CO-360183-50-50-50-50-R'
$hosts = @{Baseline=(Get-Item -LiteralPath $Baseline).FullName; Candidate=(Get-Item -LiteralPath $Candidate).FullName}
if($hosts.Baseline -eq $hosts.Candidate){throw 'Supply two different host locations.'}
$root = [IO.Directory]::CreateDirectory("$PSScriptRoot\..\Local\SimBench\$(Get-Date -Format yyyyMMdd-HHmmss-fff)").FullName
Write-Host "Simulation check in $root"

function Read-CountyText([IO.BinaryReader]$Reader) {
    $size = $Reader.ReadInt32()
    if($size -lt 0 -or $size -gt $Reader.BaseStream.Length-$Reader.BaseStream.Position){throw 'Invalid frame text length.'}
    [Text.Encoding]::UTF8.GetString($Reader.ReadBytes($size))
}

# Decode the full-frame header in Simulation/Host/Program.cs. The two ends
# publish closed files by rename, and allow only one outstanding request.
function Invoke-CountyOrder([hashtable]$Order) {
    $Order.grid = 129
    if(!$Order.span){$Order.span = 1100}
    [IO.File]::WriteAllText("$session\order.tmp",($Order | ConvertTo-Json -Compress))
    $timer = [Diagnostics.Stopwatch]::StartNew()
    [IO.File]::Move("$session\order.tmp","$session\order.json")
    $frame = "$session\frame.bin"
    while(![IO.File]::Exists($frame)){
        if($process.HasExited){throw "Host exited with code $($process.ExitCode) during $($Order.action)."}
        if($timer.Elapsed.TotalSeconds -gt 180){throw "Timeout during $($Order.action)."}
        [Threading.Thread]::Sleep(1)
    }
    $timer.Stop()
    # Windows can expose a rename just before it releases the file handle.
    # Retry the read on a sharing violation without ever resending the order.
    for($retry=0;;$retry++){
        try {$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($frame)); break}
        catch [IO.IOException] {
            if(($_.Exception.HResult -band 65535) -ne 32 -or $retry -ge 40){throw}
            [Threading.Thread]::Sleep(5)
        }
    }
    try {
        if($reader.ReadInt32() -ne 0x4D435507){throw 'Expected a full CountyHost frame.'}
        $ok = $reader.ReadBoolean()
        $state = [ordered]@{AutoFarms=$reader.ReadBoolean(); Rural=$reader.ReadBoolean()}
        $status = Read-CountyText $reader
        if(!$ok){throw "$($Order.action) failed. $status"}
        $null = Read-CountyText $reader # detail
        $state.Seed = Read-CountyText $reader
        $null = Read-CountyText $reader # save name
        $state.Region = Read-CountyText $reader
        foreach($key in 'X','Y','Span','Extent','Seconds','Yaw','Pitch','CameraX','CameraY','CameraSpan'){
            $state[$key] = $reader.ReadDouble()
        }
        $null = Read-CountyText $reader # network
        foreach($key in 'Population','Jobs','Towns','Farms','Roads'){$state[$key] = $reader.ReadInt32()}
        if($state.Seed -ne $recipe -or $state.Extent -ne 402336){throw 'Unexpected map recipe or extent.'}
        if($Order.action -eq 'load'){
            $count = $reader.ReadInt32()
            for($slot=0;$slot -lt $count;$slot++){$null = Read-CountyText $reader}
            $null = Read-CountyText $reader # location
            $null = Read-CountyText $reader # layers
            if($reader.ReadInt32() -ne 0 -or $reader.ReadInt32() -ne 10){throw 'Saved speed changed.'}
        }
        [pscustomobject]@{State=[pscustomobject]$state; Milliseconds=$timer.Elapsed.TotalMilliseconds}
    } finally {
        $reader.Dispose()
        [IO.File]::Delete($frame)
    }
}

function Invoke-CountySession($Role,$Folder,[scriptblock]$Work) {
    $session = [IO.Directory]::CreateDirectory("$Folder\IPC").FullName
    $exe = $hosts[$Role]
    $argsText = '"{0}" {1} "{2}" --loopback-test' -f $session,$PID,$Folder
    $process = Start-Process -FilePath $exe -ArgumentList $argsText -WorkingDirectory (Split-Path $exe) `
        -WindowStyle Hidden -RedirectStandardError "$Folder\stderr.log" -PassThru
    try {& $Work}
    finally {
        if(!$process.HasExited){
            [IO.File]::WriteAllText("$session\stop",'')
            if(!$process.WaitForExit(10000)){$process.Kill(); $process.WaitForExit()}
        }
        $process.Dispose()
    }
}

function Assert-CountyState($Expected,$Actual) {
    foreach($field in $Expected.PSObject.Properties.Name){
        if($Actual.$field -ne $Expected.$field){throw "$field changed from $($Expected.$field) to $($Actual.$field)."}
    }
}

# Place the same city as CountyOverlayViews. Use the planner's 0.4 s
# cadence so one review is due per update, even on a slow computer.
$tick = @{action='tick'; dt=0.4; value=10}
$fixture = Invoke-CountySession Baseline "$root\Source" {
    $world = Invoke-CountyOrder @{action='new';kind='CO';seed=$recipe;span=5600}
    $town = Invoke-CountyOrder @{action='town';x=$world.State.X;y=$world.State.Y;pitch=79;startingHouseholds=125}
    if($town.State.Towns -ne 1 -or $town.State.Roads -lt 2){throw 'Missing settlement or regional roads.'}
    if($town.State.Population -eq 0){throw 'The county has no residents.'}
    (Invoke-CountyOrder @{action='save';name='Coastal';resumeSpeed=10}).State
}
$source = (Get-ChildItem -LiteralPath "$root\Source\SaveGames" -Filter '*.county' -File).FullName
$hash = (Get-FileHash -LiteralPath $source).Hash
Write-Host "Created $recipe with $($fixture.Population) residents and $($fixture.Roads) roads."

function Measure-CountySession($Role,$Pair) {
    $folder = [IO.Directory]::CreateDirectory("$root\$Pair-$Role").FullName
    $slots = [IO.Directory]::CreateDirectory("$folder\SaveGames").FullName
    $copy = Copy-Item -LiteralPath $source -Destination $slots -PassThru
    if((Get-FileHash -LiteralPath $copy.FullName).Hash -ne $hash){throw 'Fixture copy failed.'}
    Invoke-CountySession $Role $folder {
        $load = Invoke-CountyOrder @{action='load';name='Coastal'}
        Assert-CountyState $fixture $load.State
        for($i=0;$i -lt 10;$i++){$warm = Invoke-CountyOrder $tick}
        $times = for($i=0;$i -lt $Ticks;$i++){
            $update = Invoke-CountyOrder $tick
            $update.Milliseconds
        }
        $elapsed = ($times | Measure-Object -Sum).Sum
        $simulated = $update.State.Seconds - $warm.State.Seconds
        if([Math]::Abs($simulated-$Ticks*$tick.dt) -gt 0.00001){throw 'Incorrect simulation clock.'}
        if($update.State.Population -le $fixture.Population){throw 'Expected the new town to grow.'}
        $saved = Invoke-CountyOrder @{action='save';name='Advanced';resumeSpeed=10}
        $opened = Invoke-CountyOrder @{action='load';name='Advanced'}
        Assert-CountyState $update.State $saved.State
        Assert-CountyState $saved.State $opened.State
        if((Get-FileHash -LiteralPath $copy.FullName).Hash -ne $hash){throw 'Original save changed.'}
        $ordered = @($times | Sort-Object)
        $rate = [Math]::Round(1000*$simulated/$elapsed,3)
        Write-Host "Pair $Pair $Role passed. $rate simulated seconds per host second, $($opened.State.Population) residents."
        [pscustomobject]@{
            Pair=$Pair; Role=$Role; LoadMs=$load.Milliseconds; SaveMs=$saved.Milliseconds
            SimSecondsPerSecond=$rate; MeanMs=$elapsed/$Ticks; P95Ms=$ordered[[Math]::Ceiling($Ticks*0.95)-1]
            Start=$warm.State; End=$opened.State; TickMs=$times
        }
    }
}

# Reverse order for each subsequent pair to reduce warm-cache bias.
$results = for($pair=1;$pair -le $Pairs;$pair++){
    $roles = if($pair%2){'Baseline','Candidate'}else{'Candidate','Baseline'}
    foreach($role in $roles){Measure-CountySession $role $pair}
}
$report = [ordered]@{
    Hosts=$hosts; SourceSHA256=$hash; InitialState=$fixture; Grid=129; TargetHouseholds=125
    WarmupTicks=10; TickSeconds=$tick.dt; TimedTicks=$Ticks; Results=$results
}
$report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$root\results.json" -Encoding UTF8
foreach($row in $results){
    Assert-CountyState $results[0].Start $row.Start
    Assert-CountyState $results[0].End $row.End
}
Write-Host "PASS. Matched starting and ending states. See $root\results.json"
