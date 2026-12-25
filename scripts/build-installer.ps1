# Packs the signed driver, its certificate and the settings window into one installer exe.
# Needs only what ships with Windows.
param([string]$Out)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $signed = "$root\driver\signed"; $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not $Out) { $Out = "$root\build\DragonRiseSetup.exe" }
foreach ($f in 'ucomxpad.inf', 'ucomxpad.cat', 'ucomxpad.dll', 'driver.cer') { if (-not (Test-Path "$signed\$f")) { throw "driver\signed\$f is missing. Run build-driver.ps1 and sign-driver.ps1 first." } }
New-Item -ItemType Directory -Force "$root\build\obj", (Split-Path $Out) | Out-Null
& $csc /nologo /optimize /platform:x64 /target:winexe "/out:$root\build\obj\settings.exe" "$root\shared\Native.cs" "$root\settings\Settings.cs"
if ($LASTEXITCODE) { throw 'settings window failed to build' }
& $csc /nologo /optimize /platform:x64 /target:winexe "/win32manifest:$root\installer\app.manifest" "/out:$Out" /r:Microsoft.CSharp.dll /r:System.Core.dll `
    "/resource:$signed\ucomxpad.inf,ucomxpad.inf" "/resource:$signed\ucomxpad.cat,ucomxpad.cat" "/resource:$signed\ucomxpad.dll,ucomxpad.dll" `
    "/resource:$signed\driver.cer,driver.cer" "/resource:$root\build\obj\settings.exe,settings.exe" "$root\installer\Setup.cs" "$root\installer\UsbPort.cs"
if ($LASTEXITCODE) { throw 'installer failed to build' }
"built $Out ($([math]::Round((Get-Item $Out).Length/1KB)) KB)"
