# Builds the first version of the project (needs ViGEmBus to run) with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = "$PSScriptRoot\..\build\legacy"; $core = "$PSScriptRoot\Core.cs", "$PSScriptRoot\..\shared\Native.cs"
New-Item -ItemType Directory -Force $out | Out-Null
foreach ($b in @('UcomDriver', 'App', 'winexe'), @('RumbleLab', 'RumbleLab', 'winexe'), @('SelfTest', 'SelfTest', 'exe')) {
    & $csc /nologo /optimize /platform:x64 "/target:$($b[2])" "/out:$out\$($b[0]).exe" $core "$PSScriptRoot\$($b[1]).cs"
    if ($LASTEXITCODE) { throw "$($b[0]) failed to build" }
}
"built in $out"
