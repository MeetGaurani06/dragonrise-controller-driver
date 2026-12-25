# Builds the driver, runs the logic tests and checks the driver package. Signs and installs nothing.
# Output: build\driver (unsigned package) and build\tests.
param([string]$Wdk = $env:WDK_DIR)   # folder holding the extracted microsoft.windows.wdk.x64 NuGet package
$ErrorActionPreference = 'Stop'
if (-not $Wdk -or -not (Test-Path "$Wdk\c\Include\wdf\umdf\2.15\wdf.h")) { throw 'Pass -Wdk <folder of the extracted microsoft.windows.wdk.x64 package>. See README, "Building from source".' }
$root = Split-Path $PSScriptRoot; $pkg = "$root\build\driver"; $obj = "$root\build\obj"; $tst = "$root\build\tests"; $ver = '10.0.26100.0'
$kit = "${env:ProgramFiles(x86)}\Windows Kits\10"
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
$vc = (Get-ChildItem "$vs\VC\Tools\MSVC" | Sort-Object Name | Select-Object -Last 1).FullName
$bin = "$vc\bin\Hostx64\x64"; $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (Test-Path $pkg) { Remove-Item $pkg -Recurse }
New-Item -ItemType Directory -Force $pkg, $obj, $tst | Out-Null
function Run($exe) { & $exe @args; if ($LASTEXITCODE) { throw "$(Split-Path $exe -Leaf) failed ($LASTEXITCODE)" } }
$sys = "/I$vc\include", "/I$kit\Include\$ver\ucrt", "/I$kit\Include\$ver\um", "/I$kit\Include\$ver\shared"
$lib = "/LIBPATH:$vc\lib\x64", "/LIBPATH:$kit\Lib\$ver\ucrt\x64", "/LIBPATH:$kit\Lib\$ver\um\x64"

# Driver. PDBALTPATH keeps the path of this folder (and so your user name) out of the DLL.
Run "$bin\cl.exe" /nologo /c /W4 /WX /O2 /GS /guard:cf /MT /Zi "/Fd$obj\driver.pdb" "/Fo$obj\driver.obj" /DUNICODE /D_UNICODE /D_AMD64_ /DAMD64 /D_WIN32_WINNT=0x0A00 /DWINVER=0x0A00 /DNTDDI_VERSION=0x0A000008 `
    /DUMDF_VERSION_MAJOR=2 /DUMDF_VERSION_MINOR=15 /DUMDF_DRIVER "/external:I$Wdk\c\Include\wdf\umdf\2.15" "/external:I$Wdk\c\Include\$ver\um" "/external:I$Wdk\c\Include\$ver\shared" /external:W0 @sys "$root\driver\driver.c"
Run "$bin\link.exe" /nologo /DLL /DEBUG /PDBALTPATH:ucomxpad.pdb /OPT:REF /OPT:ICF /guard:cf /SUBSYSTEM:WINDOWS "/OUT:$pkg\ucomxpad.dll" "/PDB:$obj\ucomxpad.pdb" "/IMPLIB:$obj\ucomxpad.lib" "$obj\driver.obj" `
    "/LIBPATH:$Wdk\c\Lib\wdf\umdf\x64\2.15" "/LIBPATH:$Wdk\c\Lib\$ver\um\x64" @lib WdfDriverStubUm.lib VhfUm.lib ntdll.lib kernel32.lib
Copy-Item "$root\driver\ucomxpad.inf" $pkg

# Tests
Run "$bin\cl.exe" /nologo /W4 /WX /O2 /MT /LD "/Fo$obj\padtest.obj" "/Fe$tst\padtest.dll" "/I$root\driver" @sys "$root\tests\padtest.c" /link "/IMPLIB:$obj\padtest.lib" @lib
Run $csc /nologo /optimize /platform:x64 "/out:$tst\NativeTest.exe" "$root\shared\Native.cs" "$root\legacy\Core.cs" "$root\tests\NativeTest.cs"
Run $csc /nologo /optimize /platform:x64 "/out:$tst\LiveCheck.exe" "$root\shared\Native.cs" "$root\legacy\Core.cs" "$root\tests\LiveCheck.cs"
Run "$tst\NativeTest.exe"

# Package checks
Run "$Wdk\c\tools\$ver\x64\infverif.exe" /w "$pkg\ucomxpad.inf"
Run "$Wdk\c\bin\$ver\x86\Inf2Cat.exe" "/driver:$pkg" /os:10_X64 /uselocaltime
"driver package ready (unsigned): $pkg"
