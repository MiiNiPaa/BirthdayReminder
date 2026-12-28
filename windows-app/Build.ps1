param(
    [switch]$Test,
    [switch]$DesktopCheck,
    [switch]$NotificationCheck,
    [switch]$TaskbarBand,
    [string]$ZigPath = 'zig',
    [ValidateSet('anycpu', 'x64')]
    [string]$Platform = 'anycpu',
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
)

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The .NET Framework C# compiler is required to build Birthday Reminder.'
}

$outputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$framework = Split-Path $compiler -Parent
$windowsMetadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$iconPath = Join-Path $PSScriptRoot 'assets\BirthdayReminder.ico'
$iconOptions = @("/win32icon:$iconPath", "/resource:$iconPath,BirthdayReminder.AppIcon.ico")
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
$references = @(
    '/reference:System.Drawing.dll'
    '/reference:System.Net.Http.dll'
    '/reference:System.Windows.Forms.dll'
    '/reference:System.Web.Extensions.dll'
    "/reference:$framework\System.Runtime.dll"
    "/reference:$framework\System.Runtime.WindowsRuntime.dll"
    "/reference:$windowsMetadata\Windows.Foundation.winmd"
    "/reference:$windowsMetadata\Windows.Data.winmd"
    "/reference:$windowsMetadata\Windows.UI.winmd"
)
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

if ($Version) {
    $versionSource = Join-Path $outputDirectory 'ReleaseVersion.cs'
    @"
[assembly: System.Reflection.AssemblyVersion("$Version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$Version.0")]
"@ | Set-Content -LiteralPath $versionSource -Encoding utf8
    $sources += $versionSource
}

if ($TaskbarBand) {
    $zig = Get-Command $ZigPath -CommandType Application -ErrorAction Stop
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    $target = switch ($architecture) {
        'X64' { 'x86_64-windows-gnu' }
        'X86' { 'x86-windows-gnu' }
        'Arm64' { 'aarch64-windows-gnu' }
        default { throw "Unsupported Explorer architecture: $architecture." }
    }
    $bandSource = Join-Path $PSScriptRoot 'deskband\DeskBand.cpp'
    $bandExports = Join-Path $PSScriptRoot 'deskband\DeskBand.def'
    $bandDll = Join-Path $outputDirectory 'BirthdayReminder.Taskbar.3.dll'
    $previousZigCache = $env:ZIG_GLOBAL_CACHE_DIR
    try {
        $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $PSScriptRoot 'bin\zig-cache'
        & $zig.Source c++ -target $target -std=c++17 -O2 -shared -s -fno-exceptions -fno-rtti `
            -o $bandDll $bandSource $bandExports -lcomctl32 -lgdi32 -luser32 -lole32 -luuid -luxtheme
        if ($LASTEXITCODE -ne 0) {
            throw "DeskBand compilation failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        $env:ZIG_GLOBAL_CACHE_DIR = $previousZigCache
    }
}

$executable = Join-Path $outputDirectory 'BirthdayReminder.exe'
& $compiler /nologo /codepage:65001 /target:winexe "/platform:$Platform" /main:BirthdayReminder.Program "/out:$executable" @iconOptions @references @sources
if ($LASTEXITCODE -ne 0) {
    throw "Application compilation failed with exit code $LASTEXITCODE."
}

$localeOutput = Join-Path $outputDirectory 'locales'
New-Item -ItemType Directory -Path $localeOutput -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'locales') -Filter '*.json' -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $localeOutput -Force
}

if ($Test -or $DesktopCheck -or $NotificationCheck) {
    $testExecutable = Join-Path $outputDirectory 'BirthdayReminder.Tests.exe'
    $testSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' -File | ForEach-Object FullName)
    & $compiler /nologo /codepage:65001 /target:exe "/platform:$Platform" /main:BirthdayReminder.AppTests "/out:$testExecutable" @iconOptions @references @sources @testSources
    if ($LASTEXITCODE -ne 0) {
        throw "Test compilation failed with exit code $LASTEXITCODE."
    }

    $repository = Split-Path $PSScriptRoot -Parent
    if ($DesktopCheck) {
        & (Join-Path $repository 'windows-prototype\Test-InteractiveDesktop.ps1')
        & $testExecutable (Join-Path $repository 'data') --desktop
    }
    elseif ($NotificationCheck) {
        & $testExecutable --notification
    }
    else {
        & $testExecutable (Join-Path $repository 'data')
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE."
    }
}

Write-Output $executable
