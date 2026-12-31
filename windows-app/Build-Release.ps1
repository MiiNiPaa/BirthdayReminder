[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [ValidatePattern('^\d+\.\d+\.\d+(-[A-Za-z0-9][A-Za-z0-9.-]*)?$')]
    [string]$ReleaseName = $Version,
    [Parameter(Mandatory)]
    [string]$WixBin,
    [string]$ZigPath = 'zig'
)

$ErrorActionPreference = 'Stop'
if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Build the x64 release on Windows x64 so the DeskBand matches Explorer.'
}

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$binDirectory = Join-Path $PSScriptRoot 'bin'
$releaseDirectory = Join-Path $binDirectory 'releases'
$work = Join-Path $binDirectory ('release-build-' + [Guid]::NewGuid().ToString('N'))
$applicationBuild = Join-Path $work 'application'
$payload = Join-Path $work 'payload'
$stagedLocales = Join-Path $payload 'locales'
$archiveDirectory = Join-Path $work 'portable'
$releaseBaseName = "BirthdayReminder-$ReleaseName-x64"
$zipName = "$releaseBaseName-portable.zip"
$msiName = "$releaseBaseName.msi"

try {
    & (Join-Path $PSScriptRoot 'Build.ps1') -Test -TaskbarBand -ZigPath $ZigPath -Platform x64 -Version $Version -OutputDirectory $applicationBuild
    New-Item -ItemType Directory -Path $stagedLocales, $archiveDirectory, $releaseDirectory -Force | Out-Null

    foreach ($name in @('BirthdayReminder.exe', 'BirthdayReminder.Taskbar.3.dll')) {
        Copy-Item -LiteralPath (Join-Path $applicationBuild $name) -Destination $payload
    }
    foreach ($name in @('EN-US.json', 'RU-RU.json')) {
        Copy-Item -LiteralPath (Join-Path $applicationBuild "locales/$name") -Destination $stagedLocales
    }

    Get-ChildItem -LiteralPath $payload | Copy-Item -Destination $archiveDirectory -Recurse
    Set-Content -LiteralPath (Join-Path $archiveDirectory 'portable.json') -Value '{}' -Encoding ascii
    Compress-Archive -Path (Join-Path $archiveDirectory '*') -DestinationPath (Join-Path $work $zipName)

    $helperSource = Join-Path $PSScriptRoot 'installer\InstallFramework.cs'
    $helper = Join-Path $work 'InstallFramework.exe'
    & $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /reference:System.Windows.Forms.dll "/out:$helper" $helperSource
    if ($LASTEXITCODE -ne 0) {
        throw "Runtime helper compilation failed with exit code $LASTEXITCODE."
    }

    $zig = Get-Command $ZigPath -CommandType Application -ErrorAction Stop
    $taskbarSource = Join-Path $PSScriptRoot 'installer\TaskbarUpgrade.cpp'
    $taskbarHelper = Join-Path $work 'TaskbarUpgrade.dll'
    $previousZigCache = $env:ZIG_GLOBAL_CACHE_DIR
    try {
        $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $binDirectory 'zig-cache'
        & $zig.Source c++ -target x86_64-windows-gnu -std=c++17 -O2 -shared -s -fno-exceptions -fno-rtti `
            -o $taskbarHelper $taskbarSource -lmsi -lole32 -luser32 -ladvapi32
        if ($LASTEXITCODE -ne 0) {
            throw "Taskbar upgrade helper compilation failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        $env:ZIG_GLOBAL_CACHE_DIR = $previousZigCache
    }

    & (Join-Path $PSScriptRoot 'installer\Build-Installer.ps1') -WixBin $WixBin -Version $Version `
        -Payload $payload -FrameworkHelper $helper -TaskbarUpgradeHelper $taskbarHelper -OutputMsi (Join-Path $work $msiName)

    foreach ($name in @($zipName, $msiName)) {
        Copy-Item -LiteralPath (Join-Path $work $name) -Destination $releaseDirectory -Force
        Get-Item -LiteralPath (Join-Path $releaseDirectory $name)
    }
}
finally {
    if (Test-Path -LiteralPath $work -PathType Container) {
        $resolvedWork = (Resolve-Path -LiteralPath $work).Path
        $resolvedBin = (Resolve-Path -LiteralPath $binDirectory).Path
        if ([IO.Path]::GetDirectoryName($resolvedWork) -eq $resolvedBin -and
            [IO.Path]::GetFileName($resolvedWork) -match '^release-build-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $resolvedWork -Recurse -Force
        }
    }
}
