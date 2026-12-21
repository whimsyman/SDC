#Requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Vendor = Join-Path $Root 'artifacts/vendor'
$Tools = Join-Path $Root 'artifacts/inno'
$Cache = Join-Path $Root 'artifacts/inspect'
foreach ($directory in @($Vendor,$Cache,$Tools)) {
    $null = New-Item -ItemType Directory -Force -Path $directory
}
function Confirm-Artifact {
    param([string] $File, [string] $Digest)
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $File).Hash -ne $Digest) {
        throw "Digest mismatch. Check the source and remove the invalid download before retrying. $File"
    }
}
function Get-VerifiedPackage {
    param([string] $Name, [string] $Url, [string] $Digest, [string] $Directory = $Vendor)
    $file = Join-Path $Directory $Name
    if (-not (Test-Path -LiteralPath $file)) {
        Write-Host "Downloading $Name"
        $part = $file + '.' + [Guid]::NewGuid().ToString('N') + '.partial'
        try {
            Invoke-WebRequest -Uri $Url -OutFile $part -MaximumRetryCount 2 -TimeoutSec 240
            Confirm-Artifact $part $Digest
            Move-Item -LiteralPath $part -Destination $file
        }
        finally {
            if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part }
        }
    }
    Confirm-Artifact $file $Digest
}

Get-VerifiedPackage 'viiper.zip' 'https://github.com/DualSenseClient/VIIPER/releases/download/v1.0.1/libVIIPER-windows-amd64.zip' 'AC1281FEA5663E20B554DF0D2ABF0868B2223CE664465A4B02CF74B3F1C470A9'
Get-VerifiedPackage 'USBip-0.9.8.1-x64.exe' 'https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe' '38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A'
Get-VerifiedPackage 'ViGEmBus_1.22.0_x64_x86_arm64.exe' 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe' '89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A'
Get-VerifiedPackage 'viiper-src.zip' 'https://codeload.github.com/DualSenseClient/VIIPER/zip/refs/tags/v1.0.1' '21799C168CAE3FB0F6DD0CD65AD086BB405EBE6719E8946B88D2F9CF87959016'
Get-VerifiedPackage 'usbip-src.zip' 'https://codeload.github.com/vadimgrn/usbip-win2/zip/refs/tags/v.0.9.8.1' '39FDC6D115E77897C042994DDF8B5843AD5BCC77469A786EBF41688949C8FE4B'
Get-VerifiedPackage 'vigem-src.zip' 'https://codeload.github.com/nefarius/ViGEmBus/zip/refs/tags/v1.22.0' '82C02F995FF65D60CA0967C49200716F267994E6D37DBC66FBD381432D23724F'
Get-VerifiedPackage 'inno.zip' 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.4.3/tools.innosetup.6.4.3.nupkg' '9D67A2B1155CA5BC825475CEB907AA357C5FEB42E474CFD5347EDDEEF5AD92A5' $Cache

$lib = Join-Path $Vendor 'libVIIPER.dll'
$archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $Vendor 'viiper.zip'))
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('libVIIPER.dll'), $lib, $true)
}
finally { $archive.Dispose() }
Confirm-Artifact $lib '87BF15D6B25F7A4B082C8303448A26B046CB13A281C5F9AD830D6EE5BE1CC47B'
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $Cache 'inno.zip'),$Tools,$true)
foreach ($name in @('USBip-0.9.8.1-x64.exe','ViGEmBus_1.22.0_x64_x86_arm64.exe')) {
    $signature = Get-AuthenticodeSignature -LiteralPath (Join-Path $Vendor $name)
    if ($signature.Status -ne 'Valid') { throw "Windows could not verify $name. $($signature.StatusMessage)" }
}
Write-Host 'Pinned native dependencies and both driver signatures verified.'
