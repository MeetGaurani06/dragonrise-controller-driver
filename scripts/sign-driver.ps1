# Signs build\driver with a brand new self-made certificate and stores the result in driver\signed.
# The private key is deleted straight afterwards, so nothing else can ever be signed with it.
# Only the public certificate (driver.cer) is kept. Changes no trust settings; the installer does that.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $pkg = "$root\build\driver"; $out = "$root\driver\signed"
if (-not (Test-Path "$pkg\ucomxpad.cat")) { throw 'Run build-driver.ps1 first.' }
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName | Select-Object -Last 1
if (-not $signtool) { throw 'signtool.exe not found. Install the Windows SDK.' }
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=DragonRise Controller Driver (self-signed)' -CertStoreLocation Cert:\CurrentUser\My `
    -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(10) `
    -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}CA=false'   # code signing only, cannot issue certificates
try {
    & $signtool.FullName sign /q /fd SHA256 /sha1 $cert.Thumbprint "$pkg\ucomxpad.cat"
    if ($LASTEXITCODE) { throw 'signing failed' }
    New-Item -ItemType Directory -Force $out | Out-Null
    Copy-Item "$pkg\ucomxpad.inf", "$pkg\ucomxpad.cat", "$pkg\ucomxpad.dll" $out
    Export-Certificate -Cert $cert -FilePath "$out\driver.cer" | Out-Null
} finally { Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey }
"signed. certificate thumbprint: $($cert.Thumbprint)"
"private key deleted: $(-not (Test-Path "Cert:\CurrentUser\My\$($cert.Thumbprint)"))"
