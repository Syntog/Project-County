<#
.SYNOPSIS
    Run a rendered world tour and optional save migrations on the Win64 player.
.DESCRIPTION
    PlayerRoot is either a staged Windows folder or an extracted Players\<id>
    folder from MilCaminos.exe --test. Save paths are read only. Every test
    uses its own scratch copy and keeps results under Unreal\Local\Gameplay.
.EXAMPLE
    .\Test-CountyGameplay.ps1 -PlayerRoot $windows -SkipTour -LabViews
    Render a new 250-mile coastal world from overview to individual trees.
.EXAMPLE
    .\Test-CountyGameplay.ps1 -PlayerRoot $windows -SkipTour -OverlayViews
    Inspect planning, boundary and survey overlays in a generated settlement.
.EXAMPLE
    .\Test-CountyGameplay.ps1 -PlayerRoot $windows -SkipTour -Signal -Placement
    Place two empty cities with independent targets and toggle three overlays while paused.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PlayerRoot,
    [string[]]$UnitySave=@(),
    [string]$UnityCapture,
    [switch]$SkipTour,
    [switch]$Workshop,
    [switch]$Signal,
    [switch]$Placement,
    [switch]$Roads,
    [switch]$Settlements,
    [switch]$Partition,
    [switch]$Terrain,
    [switch]$LabViews,
    [switch]$OverlayViews
)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$bin=(Resolve-Path -LiteralPath "$PlayerRoot\ProjectCounty\Binaries\Win64").Path
$player=Join-Path $bin 'ProjectCounty-Win64-Shipping.exe'
$root=Join-Path $base ('Local\Gameplay\Run-'+[Guid]::NewGuid().ToString('N').Substring(0,12))
if(Test-Path -LiteralPath $root){throw 'Scratch run already exists.'}
if($SkipTour -and !$UnitySave.Count -and !$Workshop -and !$Terrain -and !$LabViews -and !$OverlayViews -and !$Partition -and !$Signal -and !$Placement -and !$Roads -and !$Settlements){throw 'Select a gameplay test.'}
if($UnityCapture -and !$UnitySave.Count){throw 'Provide the matching Unity save as the first import.'}
Write-Host "Writing results to $root"

function Invoke-CountyScenario([string]$name,[string]$source) {
    $test=Join-Path $root $name
    $saved=Join-Path $test 'Saved'
    $screens=Join-Path $saved 'CountyTests'
    $mode='-CountyTour'
    $result='tour.txt'
    $captures=@('Starter','Mountains','Regional','Navigation','Overview')
    if($name -eq 'Roads'){
        $mode='-CountyRoadTest'
        $result='roads.txt'
        $captures=@('GraniteSetup','Narrows','Span','Portal','Junction','EastPortal','Approach',
            'BridgeRide','Entrance','Tunnel','Daylight')
    }
    if($name -eq 'Settlements'){
        $mode='-CountySettlementTest'
        $result='settlements.txt'
        $captures=@('LocalMarkets','Neighborhood','Grocery','Processor','Fields','Farmstead','Campus','TradeAreas','Council','Annexation')
    }
    if($name -eq 'Signal'){
        $mode='-CountySignalTest'
        $result='signal.txt'
        $captures=@('Title','Dashboard','Roads','TerrainTray','Water','Cities','Farms','Measure','Overlays','Saves','Directory','Menu','Setup','GovernmentPanel','CityPanel','Network','Quality','ReportOptions','HouseholdTarget')
    }
    if($name -eq 'Placement'){
        $mode='-CountySignalTest'
        $result='placement.txt'
        $captures=@('CityPlacement','CityPlaced','OverlayOff','OwnershipOn','FertilityOn','RoadNetworkOn','OverlayRestored','CityGrowing')
    }
    if($name -eq 'Partition'){
        $mode='-CountyPartitionTest'
        $result='partition.txt'
        $captures=@('Native','Northwest','Southeast','HighLakes','FullMap','SettlementOff','SettlementOn','SettlementRestored')
    }
    if($name -eq 'Terrain'){
        $mode='-CountyTerrainTest'
        $result='terrain.txt'
        $captures=@('CedarVista','Morning','Dusk','Street','Highlands','Valley','Lake','Bend','ViewSettings','Slope')
    }
    if($name -eq 'LabViews'){
        $mode='-CountyTerrainTest'
        $result='labviews.txt'
        $captures=@('Overview','Headland','Bay','Shore','Bank','Grove','Mountains','Orbit','Fit','Horizon','LookUp')
    }
    if($name -eq 'OverlayViews'){
        $mode='-CountyTerrainTest'
        $result='overlayviews.txt'
        $captures=@('Town','Blocks','Properties','Access','Compliance','History','RoadNetwork',
            'City','Phases','TownLimits','Fertility','Survey','Boundaries','RegionalFertility')
    }
    if($name -eq 'Workshop'){
        $mode='-CountyWorkshopTest'
        $result='workshop.txt'
        $captures=@('BlockLab','Frontage','Housing','Government','Survey','Replay')
    }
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
    if($name -in 'LabViews','OverlayViews'){$options+="-County$name"}
    if($name -eq 'Placement'){$options+='-CountyPlacementTest'}
    if($name -eq 'Import-1' -and $UnityCapture){
        # Restrict reads to two known entries. Never extract paths supplied by the archive.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $UnityCapture).Path)
        try {
            $meta=$zip.GetEntry('report.json')
            $shot=$zip.GetEntry('screenshot.png')
            if(!$meta -or !$shot -or $meta.Length -gt 8MB -or $shot.Length -gt 64MB){throw 'Expected a Unity debug capture.'}
            $reader=[IO.StreamReader]::new($meta.Open())
            try {$camera=$reader.ReadToEnd() | ConvertFrom-Json} finally {$reader.Dispose()}
            if($camera.mapId -cnotmatch '^PCW[0-9A-Z-]{8,96}$'){throw 'Invalid map code.'}
            $options+=@('-CountyReference',"-RefMap=$($camera.mapId)")
            $coords=@{X=$camera.focusX;Z=$camera.focusZ;Yaw=($camera.heading-90)%360;Pitch=$camera.pitch;Span=$camera.range/.31}
            foreach($key in $coords.Keys){
                $n=[double]$coords[$key]
                if([double]::IsNaN($n) -or [Math]::Abs($n) -gt 4000000){throw 'Invalid camera.'}
                $options+="-Ref$key="+$n.ToString('F7',[Globalization.CultureInfo]::InvariantCulture)
            }
            [IO.Directory]::CreateDirectory($screens)|Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($shot,"$screens\Unity.png")
            $captures+='Reference'
            $captures+='Arterials'
        } finally {$zip.Dispose()}
    }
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
    if($name -eq 'Roads'){
        foreach($surface in 'asphalt','gravel','worn'){
            $binding=Get-Content -LiteralPath "$screens\$surface.txt" -Raw
            if($binding -notmatch '^PASS color=1 normal=1 roughness=1 .*mips=10 '){throw "Missing pavement inputs on $surface"}
        }
        $regular=[Drawing.Bitmap]::new("$screens\BridgeRide.png")
        $neutral=[Drawing.Bitmap]::new("$screens\FlatSurface.png")
        try {
            $change=0
            for($y=676;$y -lt 896;$y+=3){for($x=570;$x -lt 1040;$x+=3){
                if([math]::Abs([int]$regular.GetPixel($x,$y).G-[int]$neutral.GetPixel($x,$y).G) -gt 4){$change++}
            }}
            Write-Host "Pavement normal comparison changed $change samples on the deck."
            if($change -lt 120){throw 'Pavement normal map had no visible effect.'}
        } finally {$regular.Dispose();$neutral.Dispose()}
    }
    if($name -eq 'Placement'){
        if($status -ne 'PASS towns=2 residents=0 target=31 speed=3 seconds=0 overlays=3'){throw "Unexpected placement result $status"}
    } elseif($status -notmatch '^PASS roads=\d+ farms=\d+ (shapes|residents)=\d+$'){throw "Unexpected test result $status"}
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
            if($namePart -eq 'Title'){
                $letters=0
                for($j=690;$j -lt 790;$j+=2){for($i=206;$i -lt 750;$i+=2){
                    $pixel=$image.GetPixel($i,$j)
                    if($pixel.R -gt 216 -and $pixel.G -gt 216 -and $pixel.B -gt 216){$letters++}
                }}
                if($letters -lt 400){throw 'Missing Project County title in the Windows player.'}
            }
        } finally { $image.Dispose() }
    }
    if($name -eq 'Placement'){
        # Exclude toolbars and menus. Only count pixels that return to their
        # original color when all layers are switched off at this same camera.
        $before=[Drawing.Bitmap]::new("$screens\OverlayOff.png")
        $after=[Drawing.Bitmap]::new("$screens\OverlayRestored.png")
        try {
            foreach($layer in 'OwnershipOn','FertilityOn','RoadNetworkOn'){
                $selected=[Drawing.Bitmap]::new("$screens\$layer.png")
                try {
                    $changed=0
                    for($y=210;$y -lt 690;$y+=6){for($x=420;$x -lt 1140;$x+=6){
                        $a=$before.GetPixel($x,$y)
                        $b=$after.GetPixel($x,$y)
                        if([Math]::Abs([int]$a.R-$b.R)+[Math]::Abs([int]$a.G-$b.G)+[Math]::Abs([int]$a.B-$b.B) -gt 16){continue}
                        $c=$selected.GetPixel($x,$y)
                        if([Math]::Abs([int]$a.R-$c.R)+[Math]::Abs([int]$a.G-$c.G)+[Math]::Abs([int]$a.B-$c.B) -gt 25){$changed++}
                    }}
                    # Road strokes occupy a narrow strip. Title and soil
                    # overlays should be visible across a much larger area.
                    $minimum=if($layer -eq 'RoadNetworkOn'){6}else{120}
                    Write-Host "$layer changed and restored $changed terrain samples."
                    if($changed -lt $minimum){throw "Expected a visible change when toggling $layer."}
                } finally {$selected.Dispose()}
            }
        } finally {$before.Dispose();$after.Dispose()}
    }
    if($name -eq 'OverlayViews'){
        # Same camera over the settlement. Compare equal sample counts in
        # town and beyond its limits, tolerating temporal antialiasing.
        $baseView=[Drawing.Bitmap]::new("$screens\City.png")
        $phases=[Drawing.Bitmap]::new("$screens\Phases.png")
        try {
            $inside=0;$outside=0
            for($y=250;$y -lt 650;$y+=5){for($x=0;$x -lt 1600;$x+=5){
                if(($x -ge 200 -and $x -lt 600) -or ($x -ge 1000 -and $x -lt 1400)){continue}
                $a=$baseView.GetPixel($x,$y);$b=$phases.GetPixel($x,$y)
                if([Math]::Abs([int]$a.R-$b.R)+[Math]::Abs([int]$a.G-$b.G)+[Math]::Abs([int]$a.B-$b.B) -gt 30){
                    if($x -ge 600 -and $x -lt 1000){$inside++}else{$outside++}
                }
            }}
            Write-Host "City phases changed $inside central and $outside outlying samples."
            if($inside -lt 150 -or $outside -gt 640){throw 'Expected a visible phase tint limited to the settlement.'}
        } finally {$baseView.Dispose();$phases.Dispose()}
    }
    if($name -eq 'Workshop'){
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $path=Join-Path $saved 'TestCounties\Reports'
        $archive=Get-ChildItem -LiteralPath $path -Filter 'CountyReport.zip' -Recurse -File
        $zip=[IO.Compression.ZipFile]::OpenRead($archive.FullName)
        try {
            foreach($part in 'report.json','city-development.json','frames.csv','workshop.txt','Snapshot.county','screenshot.png','diagnostic.png'){
                if($zip.GetEntry($part).Length -lt 10){throw "Missing or empty report entry $part"}
            }
        } finally {$zip.Dispose()}
        $pair=Get-ChildItem -LiteralPath $path -Filter 'Comparison.png' -Recurse -File
        $timings=Get-Content -LiteralPath (Join-Path $pair.DirectoryName 'frames.csv') -TotalCount 2
        if($timings.Count -ne 2 -or $timings[0] -notlike 'sample,frame_ms,wall_ms,*' -or
            $timings[0].Split(',').Length -ne $timings[1].Split(',').Length -or $timings[1] -notlike '0,*'){
            throw 'Missing or invalid frame timings for the paired capture.'
        }
        $image=[Drawing.Bitmap]::new($pair.FullName)
        try {
            if($image.Width -ne 3200 -or $image.Height -ne 900){throw 'Wrong size for paired views.'}
            $changed=0
            for($j=10;$j -lt 250;$j+=12){for($i=10;$i -lt 300;$i+=12){
                if($image.GetPixel($i,$j).ToArgb() -ne $image.GetPixel($i+1600,$j).ToArgb()){$changed++}
            }}
            if($changed -lt 100){throw 'Expected the HUD to disappear in the second view.'}
        } finally {$image.Dispose()}
    }
    if($name -eq 'Terrain'){
        $raw=Get-ChildItem -LiteralPath "$saved\TestCounties\Landscapes" -Filter 'Terrain.r16' -File -Recurse
        if(@($raw).Count -ne 1 -or $raw.Length -ne 505*505*2){throw 'Incorrect Landscape dimensions.'}
        $meta=Get-Content -LiteralPath "$($raw.DirectoryName)\Terrain.json" -Raw|ConvertFrom-Json
        if($meta.width -ne 505 -or $meta.height -ne 505 -or $meta.zScale -le 0 -or
            $meta.centerEast -ne 132000 -or $meta.centerNorth -ne 232000 -or $meta.maxMetres-$meta.minMetres -lt 2000 -or
            [Math]::Abs($meta.xyScale*504-1000000) -gt .01){throw 'Incorrect Landscape scale.'}
        $samples=[UInt16[]]::new(505*505)
        [Buffer]::BlockCopy([IO.File]::ReadAllBytes($raw.FullName),0,$samples,0,$raw.Length)
        $min=65535;$max=0
        foreach($v in $samples){if($v -lt $min){$min=$v};if($v -gt $max){$max=$v}}
        $unit=$meta.zScale/12800
        if($min -eq $max -or [Math]::Abs(($min-32768)*$unit+$meta.zOffset/100-$meta.minMetres) -gt $unit -or
            [Math]::Abs(($max-32768)*$unit+$meta.zOffset/100-$meta.maxMetres) -gt $unit){throw 'Landscape elevation mismatch.'}
        if((Get-FileHash "$screens\Morning.png").Hash -eq (Get-FileHash "$screens\Dusk.png").Hash){throw 'Lighting did not change.'}
        Write-Host "Landscape validated at $($raw.DirectoryName)"
    }
    if($name -eq 'Partition'){
        $rows=@(Get-Content -LiteralPath "$screens\cells.txt")
        if($rows.Count -ne 13 -or $rows[0] -ne 'overview 16 ffffffffffffffff' -or
            $rows[1] -notmatch '^northwest ([1-9]|1[0-5]) [a-f0-9]{16}$' -or
            $rows[2] -notmatch '^southeast ([1-9]|1[0-5]) [a-f0-9]{16}$' -or
            $rows[1].Split(' ')[2] -eq $rows[2].Split(' ')[2] -or
            $rows[3] -ne 'return 16 ffffffffffffffff' -or $rows[4] -ne 'edited 16 ffffffffffffffff' -or
            $rows[10] -ne 'full 16 ffffffffffffffff'){
            throw 'Native cell coverage did not change and recover as expected.'
        }
        $steps='lakes','mapSW','mapSE','mapNW','mapNE','full','town','road'
        for($i=0;$i -lt $steps.Count;$i++){
            if($rows[$i+5] -notmatch ('^'+$steps[$i]+' ([1-9]|1[0-6]) [a-f0-9]{16}$')){
                throw "Missing streamed terrain at $($steps[$i])"
            }
        }
        foreach($row in $rows){Write-Host $row}
    }
    Write-Host "$name $status"
}
Add-Type -AssemblyName System.Drawing
$oldTemp=$env:TEMP;$oldTmp=$env:TMP;$oldLocal=$env:LOCALAPPDATA;$oldNet=$env:DOTNET_ROOT
try {
    if(Test-Path -LiteralPath "$bin\Simulation\runtime\dotnet.exe"){$env:DOTNET_ROOT="$bin\Simulation\runtime"}
    if(!$SkipTour){Invoke-CountyScenario 'Tour' ''}
    if($Roads){Invoke-CountyScenario 'Roads' ''}
    if($Signal){Invoke-CountyScenario 'Signal' ''}
    if($Placement){Invoke-CountyScenario 'Placement' ''}
    if($Settlements){Invoke-CountyScenario 'Settlements' ''}
    if($Workshop){Invoke-CountyScenario 'Workshop' ''}
    if($Terrain){Invoke-CountyScenario 'Terrain' ''}
    if($LabViews){Invoke-CountyScenario 'LabViews' ''}
    if($OverlayViews){Invoke-CountyScenario 'OverlayViews' ''}
    if($Partition){Invoke-CountyScenario 'Partition' ''}
    $index=0
    foreach($file in $UnitySave){$index++; Invoke-CountyScenario "Import-$index" $file}
} finally {
    $env:TEMP=$oldTemp;$env:TMP=$oldTmp;$env:LOCALAPPDATA=$oldLocal;$env:DOTNET_ROOT=$oldNet
}
