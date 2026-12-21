#Requires -Version 7.2
# Run on a development PC with no Deck attached. Does not install apps or edit sign-in.
[CmdletBinding()]
param([string] $Folder, [switch] $CheckUpdates)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Names = @('SDC','DeckManager')
$Identity = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$Prefix = "Local\Deckshift.$Identity."
$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$Bios = Get-ItemProperty -LiteralPath 'HKLM:\HARDWARE\DESCRIPTION\System\BIOS'
if ("$($Bios.SystemManufacturer) $($Bios.BaseBoardManufacturer)" -match 'Valve') {
    throw 'Use a development PC without a Deck for this automatic check.'
}
$Apps = @{}
$Started = @{}
$InitialLogin = @{}
function Test-EventPresent([string] $Name) {
    $eventObject = $null
    try {
        [Threading.EventWaitHandle]::TryOpenExisting(($Prefix + $Name),[ref] $eventObject)
    }
    finally {
        if ($eventObject) { $eventObject.Dispose() }
    }
}
foreach ($name in $Names) {
    if (Get-Process -Name $name -ErrorAction SilentlyContinue) { throw "$name is in use." }
    if ($Folder) { $Apps[$name] = Join-Path $Folder "$name.exe" }
    else {
        $project = if ($name -eq 'SDC') { 'Deckshift' } else { 'DeckManager' }
        $Apps[$name] = Join-Path $Root "src/$project/bin/Release/net10.0-windows/win-x64/$name.exe"
    }
    $Apps[$name] = (Resolve-Path -LiteralPath $Apps[$name]).Path
    $InitialLogin[$name] = (Get-ItemProperty -LiteralPath $RunKey).$name
}
try {
    foreach ($name in $Names) {
        $Started[$name]=Start-Process -WindowStyle Hidden -FilePath $Apps[$name] -ArgumentList '--tray' -PassThru
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (-not ((Test-EventPresent 'QuitController') -and (Test-EventPresent 'QuitManager'))) {
        if ($timer.Elapsed.TotalSeconds -gt 20) { throw 'Background listeners did not become ready.' }
        Start-Sleep -Milliseconds 100
    }
    foreach ($name in $Names) {
        $process=$Started[$name]
        $process.Refresh()
        if ($process.HasExited -or $process.MainWindowHandle -ne [IntPtr]::Zero) { throw "Unexpected background state for $name" }
        $second=Start-Process -WindowStyle Hidden -FilePath $Apps[$name] -ArgumentList '--tray' -PassThru
        if (-not $second.WaitForExit(15000) -or $second.ExitCode -ne 0 -or $process.HasExited) {
            throw "Single-instance check failed for $name"
        }
        $second.Dispose()
        Write-Host "$name active in background. The second instance exited."
    }
    $view = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting(($Prefix+'Status'),[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
    try {
        $reader = $view.CreateViewAccessor(0,256,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        try {
            $timer.Restart()
            while ($reader.ReadInt32(0) -eq 0 -and $timer.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 100 }
            if ($reader.ReadInt32(0) -notin (1..252)) { throw 'SDC did not publish a valid profile name.' }
            if ($reader.ReadInt32(252) -notin (0..101)) { throw 'Unexpected haptic level in quick settings.' }
            Write-Host "SDC published a profile on Deck Manager's read channel."
        }
        finally { $reader.Dispose() }
    }
    finally { $view.Dispose() }
    if ($CheckUpdates) {
        $cache = Join-Path $env:LOCALAPPDATA 'Deckshift/Updates'
        if (Test-Path -LiteralPath (Join-Path $cache 'manual')) { throw 'Automatic updates are disabled in Settings.' }
        $portable = Test-Path -LiteralPath (Join-Path (Split-Path -Parent $Apps.SDC) 'Portable.txt')
        $name = if ($portable) { 'portable.json' } else { 'setup.json' }
        $stamp = Join-Path $cache $name
        $version = (Get-Item -LiteralPath $Apps.SDC).VersionInfo.ProductVersion.Split('+')[0]
        $timer.Restart()
        while ($true) {
            if (Test-Path -LiteralPath $stamp) {
                $check = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
                if ($check.Version -eq $version -and ([DateTimeOffset]$check.Checked) -gt [DateTimeOffset]::UtcNow.AddMinutes(-30)) { break }
            }
            if ($timer.Elapsed.TotalSeconds -gt 120) { throw 'No recent automatic GitHub check.' }
            Start-Sleep -Milliseconds 400
        }
        Write-Host "Verified automatic update check for $version using $name."
    }
}
finally {
    foreach ($name in $Names) {
        $proc = $Started[$name]
        if ($proc -and -not $proc.HasExited) {
            $end=Start-Process -WindowStyle Hidden -FilePath $Apps[$name] -ArgumentList '--quit' -PassThru
            $null = $end.WaitForExit(15000)
            $end.Dispose()
        }
    }
    foreach ($name in $Names) {
        $proc = $Started[$name]
        if ($proc) {
            if (-not $proc.WaitForExit(12000) -or $proc.ExitCode -ne 0) { throw "Unexpected $name shutdown." }
            $proc.Dispose()
        }
        if ($InitialLogin[$name] -ne (Get-ItemProperty -LiteralPath $RunKey).$name) { throw "$name sign-in setting changed." }
    }
}
Write-Host 'Clean exits confirmed. No startup changes.'
