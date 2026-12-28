# Copy licensed UE 5.9 installations locally. Never modify the source projects.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$KitPlugins,
    [string]$UE=$(if($env:UE_ROOT){$env:UE_ROOT}else{'E:\Unreal Engine\UE_5.9'})
)
$ErrorActionPreference='Stop'
$destination=Join-Path $PSScriptRoot '..\Plugins'
$plugins=[ordered]@{WorldBLD='1.5.0'; RoadBLD='1.8.9'; CityBLD='1.5.8'; CrowdBLD='0.1.7'; TwinBLD='0.6.6'}
foreach($name in $plugins.Keys){
    $path=Join-Path $destination $name
    $source=if($name -eq 'WorldBLD'){"$UE\Engine\Plugins\Marketplace\WorldBLD"}else{Join-Path $KitPlugins $name}
    $exists=Test-Path -LiteralPath $path
    if($exists){$source=$path}
    $descriptor=Get-Content -LiteralPath "$source\$name.uplugin" -Raw | ConvertFrom-Json
    if($descriptor.EngineVersion -ne '5.9.0' -or $descriptor.VersionName -ne $plugins[$name]){
        throw "Expected $name $($plugins[$name]) for UE 5.9.0 at $source"
    }
    # The engine launcher lacks UnrealGame manifests. Compile its supplied source
    # at project scope. The other kits require their vendor binaries and objects.
    $entries=@("$name.uplugin",'Config','Content','Resources','Source')
    if($name -ne 'WorldBLD'){
        $entries+='Binaries'
        if($name -ne 'TwinBLD'){$entries+='Intermediate'}
    }
    foreach($entry in $entries){
        if(!(Test-Path -LiteralPath "$source\$entry")){throw "Missing $source\$entry"}
    }
    if($exists){Write-Host "Using existing $name at $path"; continue}
    New-Item -ItemType Directory -Path $path | Out-Null
    foreach($entry in $entries){Copy-Item -LiteralPath "$source\$entry" -Destination $path -Recurse}
    Write-Host "Installed $name $($descriptor.VersionName) locally."
}
