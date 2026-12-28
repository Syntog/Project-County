<#
.SYNOPSIS
  Packages a verified Win64 Shipping stage in a separate Windows folder.
.DESCRIPTION
  Run Test-CountyDiagnostic.ps1 -KeepStage first. Supply that run's Windows
  directory, not the lab archive. The stage must have a matching smoke pass.
  This script never edits the stage, Play Windows, or any installed runtime.
.EXAMPLE
  .\Make-Preview.ps1 -Stage .\Local\Diagnostics\Run-1234567890\Windows -Output .\Local\Preview
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Stage,
    [Parameter(Mandatory=$true)][string]$Output
)
$ErrorActionPreference='Stop'
$stageDir=(Resolve-Path -LiteralPath $Stage).Path
$outputDir=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if((Test-Path -LiteralPath $outputDir) -or $outputDir.StartsWith($stageDir+'\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose a new output directory outside the source stage.'
}
$game='ProjectCounty/Binaries/Win64'
$sim="$game/Simulation"
$receipt=Join-Path (Split-Path $stageDir -Parent) 'User\Saved\CountyTests\result.txt'
if(!(Test-Path -LiteralPath $receipt) -or (Get-Content $receipt -Raw) -notmatch '^PASS grid=') {
    throw 'Select the Windows folder from a successful Test-CountyDiagnostic -KeepStage run.'
}
$material=(Get-Content -LiteralPath (Join-Path (Split-Path $receipt -Parent) 'material.txt') -Raw).Trim()
$native=$material -eq '/Game/CountySurface.CountySurface'
if($native) {
    foreach($file in 'ProjectCounty\Content\CountySurface.uasset','ProjectCounty\AssetRegistry.bin'){
        if(!(Test-Path -LiteralPath "$stageDir\$file" -PathType Leaf)){throw "Missing native content $file"}
    }
} elseif($material -ne '/Engine/EditorMaterials/Dataflow/DataflowVertexMaterial.DataflowVertexMaterial') {
    throw "Unverified surface $material"
}
$source=Join-Path $PSScriptRoot 'Preview.cs'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$clipper=Join-Path $PSScriptRoot '..\..\Play Windows\Clipper2-License.txt'
$dotnet=Join-Path $env:ProgramFiles 'dotnet'
function Get-PreviewRuntimeVersion([string]$path) {
    $latest=Get-ChildItem -Directory -LiteralPath $path | Where-Object {$_.Name -match '^10\.\d+\.\d+$'} |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if(!$latest){throw "Missing the Windows x64 .NET 10 runtime in $path"}
    return $latest.Name
}
$fxr=Get-PreviewRuntimeVersion "$dotnet\host\fxr"
$runtime=Get-PreviewRuntimeVersion "$dotnet\shared\Microsoft.NETCore.App"
foreach($file in $source,$csc,$clipper,"$dotnet\dotnet.exe","$dotnet\LICENSE.txt","$dotnet\ThirdPartyNotices.txt",
    "$stageDir\$game\ProjectCounty-Win64-Shipping.exe","$stageDir\$sim\CountyCore.dll","$stageDir\$sim\CountyHost.dll","$stageDir\$sim\CountyTerrainLab.dll",
    "$stageDir\$sim\StreamingAssets\city-growth-ruleset.json","$stageDir\Engine\Content\Maps\Entry.umap") {
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw "Missing preview input: $file"}
}
$verified=(Get-Item -LiteralPath $receipt).LastWriteTimeUtc
foreach($binary in "$game\ProjectCounty-Win64-Shipping.exe","$sim\CountyCore.dll","$sim\CountyHost.dll","$sim\CountyTerrainLab.dll"){
    if((Get-Item -LiteralPath "$stageDir\$binary").LastWriteTimeUtc -gt $verified){throw "The player changed after testing. Verify a fresh stage first. Changed file: $binary"}
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$payload=Join-Path $outputDir 'UnrealPlayer'
[IO.Directory]::CreateDirectory($payload)|Out-Null
$zipPath=Join-Path $outputDir 'preview.zip'
$zip=[IO.Compression.ZipFile]::Open($zipPath,[IO.Compression.ZipArchiveMode]::Create)
$clock=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
$hash=[Security.Cryptography.SHA256]::Create()
$catalog=[Text.StringBuilder]::new()
$stats=@{ Count=0; Raw=0L }
$utf8=[Text.UTF8Encoding]::new($false)
function Get-PreviewHash([byte[]]$bytes) {
    return [BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-','').ToLowerInvariant()
}
function Add-PreviewFile([string]$file,[string]$relative) {
    $relative=$relative.Replace('\','/')
    if($relative -match '(^|/)(Saved|Intermediate|DerivedDataCache|Logs|\.git)/|\.(pdb|log|tmp|dmp)$'){return}
    $item=[IO.FileInfo]::new($file)
    if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Link in input: $relative"}
    $inputFile=$item.OpenRead()
    try {
        $digest=[BitConverter]::ToString($hash.ComputeHash($inputFile)).Replace('-','').ToLowerInvariant()
        $inputFile.Position=0
        $entry=$zip.CreateEntry($relative,[IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime=$clock
        $destination=$entry.Open()
        try { $inputFile.CopyTo($destination) } finally { $destination.Dispose() }
    } finally { $inputFile.Dispose() }
    $null=$catalog.Append($digest).Append([char]9).Append($item.Length).Append([char]9).Append($relative).Append([char]10)
    $stats.Count++
    $stats.Raw+=$item.Length
}
try {
    # A native stage can contain this game's cooked packages. Preview stages
    # may contain only the engine content and verified shader archives.
    foreach($folder in 'Engine','ProjectCounty') {
        foreach($f in Get-ChildItem -LiteralPath "$stageDir\$folder" -Recurse -File | Sort-Object FullName) {
            $path=$f.FullName.Substring($stageDir.Length+1).Replace('\','/')
            if($path -match '(^|/)(Saved|Intermediate|DerivedDataCache|Logs)/' -or $path.StartsWith("$sim/runtime/")){continue}
            if($path -match 'CountyPlay|\.(pak|ucas|utoc)$' -or
              ($path -match '^ProjectCounty/Content/' -and $path -notmatch '^ProjectCounty/Content/ShaderArchive-(Global|ProjectCounty)-PCD3D_SM[56]-PCD3D_SM[56]\.ushaderbytecode$' -and
               !($native -and $path -match '\.(uasset|uexp|ubulk|uptnl|ufont|umap)$'))) {
                throw "Unexpected content in preview stage: $path"
            }
            Add-PreviewFile $f.FullName $path
        }
    }
    Add-PreviewFile $clipper "$sim/Clipper2-License.txt"
    foreach($filename in 'dotnet.exe','LICENSE.txt','ThirdPartyNotices.txt'){
        Add-PreviewFile "$dotnet\$filename" "$sim/runtime/$filename"
    }
    foreach($folder in "host\fxr\$fxr","shared\Microsoft.NETCore.App\$runtime"){
        foreach($f in Get-ChildItem -LiteralPath "$dotnet\$folder" -Recurse -File | Sort-Object FullName) {
            Add-PreviewFile $f.FullName ("$sim/runtime/"+$f.FullName.Substring($dotnet.Length+1))
        }
    }
    $catalogBytes=$utf8.GetBytes($catalog.ToString())
    $entry=$zip.CreateEntry('player-files.tsv')
    $entry.LastWriteTime=$clock
    $stream=$entry.Open()
    try { $stream.Write($catalogBytes,0,$catalogBytes.Length) } finally { $stream.Dispose() }
} finally { $zip.Dispose() }

$archiveHash=(Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$zipBytes=(Get-Item -LiteralPath $zipPath).Length
# BuildFiles.cs counts all files, including the classic player, against 1 GiB.
$classic=(Get-ChildItem -LiteralPath "$PSScriptRoot\..\..\Play Windows" -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/]UnrealPlayer[\\/]' -and $_.Name -ne 'MilCaminos.exe' } |
    Measure-Object Length -Sum).Sum
# Reserve 1 MiB for the small bootstrap executable and JSON index.
if($classic+$zipBytes+1MB -gt 1GB){throw 'Combined Windows package exceeds the launcher download limit.'}
$buffer=[byte[]]::new(2MB)
$archive=[IO.File]::OpenRead($zipPath)
try {
    $index=0
    $parts=@(while($archive.Position -lt $archive.Length) {
        $length=[int][Math]::Min([int64]$buffer.Length,$archive.Length-$archive.Position)
        $offset=0
        while($offset -lt $length){
            $n=$archive.Read($buffer,$offset,$length-$offset)
            if($n -eq 0){throw 'Unexpected end of preview archive'}
            $offset+=$n
        }
        $index++
        $part='player-{0:d4}.part' -f $index
        $out=[IO.File]::Create((Join-Path $payload $part))
        try { $out.Write($buffer,0,$length) } finally { $out.Dispose() }
        [ordered]@{name=$part;bytes=$length;sha256=[BitConverter]::ToString($hash.ComputeHash($buffer,0,$length)).Replace('-','').ToLowerInvariant()}
    })
} finally { $archive.Dispose() }
$manifest=[ordered]@{
    format=1;id=$archiveHash.Substring(0,24);sha256=$archiveHash;bytes=$zipBytes;files=$stats.Count
    installedBytes=$stats.Raw;runtime=$runtime;material=$material;catalogHash=(Get-PreviewHash $catalogBytes);parts=$parts
}
$hash.Dispose()
$metadata=Join-Path $payload 'package.json'
[IO.File]::WriteAllText($metadata,($manifest|ConvertTo-Json -Depth 5),$utf8)
$launcher=Join-Path $outputDir 'MilCaminos.exe'
$beforeTemp=$env:TEMP
$beforeTmp=$env:TMP
try {
    $env:TEMP=$outputDir
    $env:TMP=$outputDir
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /debug- "/win32icon:$PSScriptRoot\..\..\Launcher\ProjectCounty.ico" "/out:$launcher" "/resource:$metadata,package.json" /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll $source
    if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $launcher)){throw 'Preview launcher compilation failed.'}
} finally { $env:TEMP=$beforeTemp; $env:TMP=$beforeTmp }
Remove-Item -LiteralPath $zipPath
Write-Host ("Preview {0}: {1} parts, {2:N1} MiB compressed. Test with: {3} --test <empty scratch directory>" -f $manifest.id,$parts.Count,($zipBytes/1MB),$launcher)
