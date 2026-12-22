#Requires -Version 7.2
[CmdletBinding()]
param([switch] $AuditPayload)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Version = ([xml](Get-Content -LiteralPath (Join-Path $Root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Use a three-part release version in Directory.Build.props.' }
$Out = Join-Path $Root 'dist'
$Artifacts = Join-Path $Root 'artifacts'
$Vendor = Join-Path $Artifacts 'vendor'
$BuildDir = Join-Path $Artifacts ('release-' + [Guid]::NewGuid().ToString('N'))
$Stage = Join-Path $BuildDir 'stage'
$Source = Join-Path $BuildDir 'source'
$Compiler = Join-Path $Artifacts 'inno/tools/ISCC.exe'
function Assert-CommandResult([string] $Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step returned exit code $LASTEXITCODE." }
}
function Test-StandaloneApps([string] $Folder) {
    foreach ($file in @('SDC.exe','DeckManager.exe')) {
        $app = Join-Path $Folder $file
        $test = Start-Process -FilePath $app -ArgumentList '--self-test' -PassThru -WindowStyle Hidden -WorkingDirectory $Folder
        try {
            if (-not $test.WaitForExit(45000)) { throw "Timeout while verifying $file" }
            if ($test.ExitCode -ne 0) { throw "$file failed startup checks with exit code $($test.ExitCode)" }
            Write-Host "Verified startup and shutdown of $file."
        }
        finally { $test.Dispose() }
    }
}
function New-ReleaseArchive([string] $Folder,[string] $Name) {
    $file = Join-Path $BuildDir $Name
    [IO.Compression.ZipFile]::CreateFromDirectory($Folder,$file,[IO.Compression.CompressionLevel]::Fastest,$false)
    [IO.File]::Move($file,(Join-Path $Out $Name),$true)
}
function Test-Tree([string] $Expected,[string] $Actual) {
    $checks=0
    foreach ($item in Get-ChildItem -LiteralPath $Expected -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($Expected,$item.FullName)
        $copy = Join-Path $Actual $relative
        if ((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            throw "Incorrect packaged file $relative"
        }
        $checks++
    }
    if ((Get-ChildItem -LiteralPath $Actual -File -Recurse).Count -ne $checks) { throw 'Unexpected files in package.' }
    Write-Host "Matched $checks extracted files to staging."
}
Push-Location -LiteralPath $Root
try {
    & (Join-Path $PSScriptRoot 'Fetch.ps1')
    foreach ($folder in @($Out, $Stage, $Source, (Join-Path $Stage 'Drivers'), (Join-Path $Source 'artifacts/vendor'))) {
        $null=New-Item -ItemType Directory -Path $folder -Force
    }
    dotnet restore Deckshift.sln --locked-mode
    Assert-CommandResult 'Restore'
    dotnet build Deckshift.sln --no-restore -c Release -v:q
    Assert-CommandResult 'Build'
    dotnet test tests/Deckshift.Tests -c Release --no-build --no-restore -v:q
    Assert-CommandResult 'Unit tests'
    dotnet run --project tests/Deckshift.Smoke -c Release --no-build --no-restore -- --native --integration --screens
    Assert-CommandResult 'Windows integration'
    foreach ($app in @('Deckshift','DeckManager')) {
        $publish = Join-Path $BuildDir $app
        dotnet publish "src/$app" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:RestorePackagesWithLockFile=false -p:NuGetLockFilePath="$BuildDir/$app-lock.json" -o $publish -v:q
        Assert-CommandResult "Publish $app"
        $name = if ($app -eq 'Deckshift') { 'SDC.exe' } else { 'DeckManager.exe' }
        Copy-Item -LiteralPath (Join-Path $publish $name) -Destination $Stage
    }
    Copy-Item -LiteralPath (Join-Path $Vendor 'libVIIPER.dll') -Destination $Stage
    foreach ($driver in @('USBip-0.9.8.1-x64.exe','ViGEmBus_1.22.0_x64_x86_arm64.exe')) {
        Copy-Item -LiteralPath (Join-Path $Vendor $driver) -Destination (Join-Path $Stage 'Drivers')
    }
    Copy-Item -LiteralPath 'packaging/Notices' -Recurse -Destination $Stage
    Copy-Item -LiteralPath 'packaging/Start here.txt','README.md' -Destination $Stage
    foreach ($base in @($Stage,$Source)) {
        $screens = Join-Path $base 'docs/screens'
        $null = New-Item -ItemType Directory -Force -Path $screens
        Copy-Item -LiteralPath 'docs/screens/sdc.png','docs/screens/deck-manager.png','docs/screens/quick-settings.png','docs/screens/vice-city.png','docs/screens/pointer.png','docs/screens/haptics.png','docs/screens/input-health.png','docs/screens/new-preset.png' -Destination $screens
    }
    Test-StandaloneApps $Stage
    & $Compiler "/DStage=$Stage" "/DRelease=$Version" /Q (Join-Path $PSScriptRoot 'Deckshift.iss')
    Assert-CommandResult 'Inno Setup'
    if ($AuditPayload) {
        $testDir = Join-Path $BuildDir 'extracted-setup'
        # This build omits registry, shortcuts, uninstall metadata and app launch.
        & $Compiler "/DStage=$Stage" "/DRelease=$Version" /DValidatePayload /Q (Join-Path $PSScriptRoot 'Deckshift.iss')
        Assert-CommandResult 'Test installer compile'
        $extract = Start-Process -FilePath (Join-Path $Artifacts 'PayloadCheck.exe') -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR="' + $testDir + '"')) -WindowStyle Hidden -Wait -PassThru
        if ($extract.ExitCode -ne 0) { throw "Test installer failed $($extract.ExitCode)" }
        Test-Tree $Stage $testDir
    }
    Set-Content -LiteralPath (Join-Path $Stage 'Portable.txt') -Encoding utf8 -Value 'Keep this file with both apps for portable ZIP updates. Close both apps before extracting a new build to a fresh folder.'
    New-ReleaseArchive $Stage 'SDC-Portable-x64.zip'
    if ($AuditPayload) {
        $unzipped = Join-Path $BuildDir 'extracted-portable'
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $Out 'SDC-Portable-x64.zip'),$unzipped)
        Test-Tree $Stage $unzipped
        Test-StandaloneApps $unzipped
    }
    # Keep the regular solution lock files and developer builds independent of publishing.
    dotnet restore Deckshift.sln --locked-mode -v:q
    Assert-CommandResult 'Post-publish restore'
    foreach ($dir in @('src','tests','packaging','reports','site')) {
        foreach ($item in Get-ChildItem -LiteralPath $dir -Recurse -File) {
            $relative = [IO.Path]::GetRelativePath($Root,$item.FullName)
            if ($relative -match '(^|[\\/])(bin|obj|TestResults|node_modules|\.wrangler)([\\/]|$)') { continue }
            if ($item.Extension -notin @('.cs','.csproj','.xaml','.ico','.manifest','.json','.ps1','.iss','.txt','.md','.js','.mjs','.sql','.html','.css','.png','.webp')) { continue }
            $dest = Join-Path $Source $relative
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
            Copy-Item -LiteralPath $item.FullName -Destination $dest
        }
    }
    Copy-Item -LiteralPath 'README.md','Deckshift.sln','.gitignore','NuGet.config','Directory.Build.props' -Destination $Source
    foreach ($file in @('viiper-src.zip','usbip-src.zip','vigem-src.zip')) {
        Copy-Item -LiteralPath (Join-Path $Vendor $file) -Destination (Join-Path $Source 'artifacts/vendor')
    }
    New-ReleaseArchive $Source 'SDC-Source.zip'
    $hashes = foreach ($file in @('SDC-Setup-x64.exe','SDC-Portable-x64.zip','SDC-Source.zip')) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $Out $file) -Algorithm SHA256).Hash
        "$hash  $file"
    }
    Set-Content -LiteralPath (Join-Path $Out 'SHA256SUMS.txt') -Value $hashes -Encoding ascii
    Get-ChildItem -LiteralPath $Out | Select-Object Name,Length
}
finally {
    Pop-Location
    # The only recursively removed directory is this run's private workspace under artifacts.
    if ((Test-Path -LiteralPath $BuildDir) -and
        ([IO.Path]::GetFileName($BuildDir) -match '^release-[a-f0-9]{32}$') -and
        ([IO.Directory]::GetParent((Resolve-Path -LiteralPath $BuildDir).Path).FullName -eq (Resolve-Path -LiteralPath $Artifacts).Path)) {
        Remove-Item -Recurse -Force -LiteralPath $BuildDir
    }
}
