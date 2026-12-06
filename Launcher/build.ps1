$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler is required.' }
$source = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
$output = Join-Path (Split-Path -Parent $PSScriptRoot) 'ProjectCountyLauncher.exe'
$panorama = Join-Path $PSScriptRoot 'CedarCoastPanorama.jpg'
$icon = Join-Path $PSScriptRoot 'ProjectCounty.ico'
$logo = Join-Path (Split-Path -Parent $PSScriptRoot) 'Assets/Resources/ProjectCountyLogo.png'
& $compiler /nologo /optimize+ /target:winexe /platform:anycpu "/out:$output" "/win32icon:$icon" "/resource:$logo,ProjectCounty.Launcher.Logo.png" "/resource:$panorama,ProjectCounty.Launcher.CedarCoastPanorama.jpg" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll $source
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output "Launcher built at $output"
