$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$launcher = Split-Path -Parent $PSScriptRoot
$source = Get-ChildItem -LiteralPath $launcher -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
$test = Join-Path $PSScriptRoot 'IncrementalCheck.cs'
$output = Join-Path ([IO.Path]::GetTempPath()) ("CountyIncrementalCheck-{0}.exe" -f [Guid]::NewGuid())
try {
    & $compiler /nologo /target:exe /main:ProjectCounty.Launcher.IncrementalCheck "/out:$output" `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll `
        /r:System.Web.Extensions.dll $source $test
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the launcher tests.' }
    & $output
    if ($LASTEXITCODE -ne 0) { throw 'Incremental update check failed.' }
}
finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
