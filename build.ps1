Push-Location $PSScriptRoot
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:Sun.ico /resource:Sun.ico /reference:System.Management.dll /out:BrightnessSync.exe BrightnessSync.cs Dashboard.cs Windows.cs
    if ($LASTEXITCODE) { throw "Build failed" }
} finally { Pop-Location }
