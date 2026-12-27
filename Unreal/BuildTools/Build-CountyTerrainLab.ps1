# Invoked by CountyTerrainLab.targets in the project's ignored intermediate directory.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$MathSource)
$ErrorActionPreference='Stop'
if(!(Test-Path -LiteralPath $MathSource -PathType Leaf)){
    throw "UnrealMath.cpp is missing at $MathSource. Set UE_ROOT to your Unreal installation with engine source."
}

# Use the same Perlin lookup as the selected engine without vendoring its source.
$pattern='\bstatic\s+const\s+int32\s+Permutation\s*\[\s*512\s*\]\s*=\s*\{([0-9,\s]+)\}\s*;'
$tables=[regex]::Matches([IO.File]::ReadAllText($MathSource),$pattern)
if($tables.Count -ne 1){throw "Expected one Perlin permutation table in $MathSource"}
$values=$tables[0].Groups[1].Value.Trim().TrimEnd(',') -split '\s*,\s*'
if($values.Count -ne 512){throw 'Expected 512 Perlin permutation entries.'}
$seen=[bool[]]::new(256)
for($i=0;$i -lt 256;$i++){
    $n=[int]::Parse($values[$i])
    if($n -lt 0 -or $n -gt 255 -or $seen[$n] -or $n -ne [int]::Parse($values[$i+256])){
        throw "Expected two identical permutations of 0 through 255. Invalid entry $i in $MathSource"
    }
    $seen[$n]=$true
}
$header='constexpr int LabPermutation[256] = {'+($values[0..255] -join ',')+'};'
Set-Content -LiteralPath '.\CountyNoiseTables.inl' -Encoding Ascii -Value $header

$locator=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if(!(Test-Path -LiteralPath $locator)){throw 'Install Visual Studio C++ build tools and the Windows SDK.'}
$vs=& $locator -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'Missing the MSVC x64 compiler. Install the Visual Studio C++ workload.'}
$env:CountyVCVars=Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
$env:CountyTerrainSource=(Resolve-Path -LiteralPath "$PSScriptRoot\..\Simulation\TerrainLab\CountyTerrainLab.cpp").Path
# Keep the static CRT, compiler intermediates and generated include local to the
# kernel. This is one translation unit, including its portable source files.
& $env:ComSpec /d /s /c 'call "%CountyVCVars%" >nul && cl.exe /nologo /std:c++20 /utf-8 /O2 /EHsc /fp:precise /MT /LD /I. "%CountyTerrainSource%" /link /MACHINE:X64 /INCREMENTAL:NO /OUT:CountyTerrainLab.dll'
if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath '.\CountyTerrainLab.dll' -PathType Leaf)){
    throw "Building CountyTerrainLab.dll failed ($LASTEXITCODE)."
}
