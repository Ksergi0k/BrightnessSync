$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $test = Join-Path $env:TEMP ("BrightnessSync-" + [guid]::NewGuid() + ".exe")
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:BrightnessSync.Tests /reference:System.Management.dll "/out:$test" BrightnessSync.cs Dashboard.cs Windows.cs Tests.cs
    if ($LASTEXITCODE) { throw "Test build failed" }
    & $test
    if ($LASTEXITCODE) { throw "Tests failed" }
} finally {
    if (Test-Path -LiteralPath $test) { Remove-Item -LiteralPath $test }
    Pop-Location
}
