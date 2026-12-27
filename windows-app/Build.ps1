param([switch]$Test, [switch]$DesktopCheck, [switch]$NotificationCheck)

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The .NET Framework C# compiler is required to build Birthday Reminder.'
}

$outputDirectory = Join-Path $PSScriptRoot 'bin'
$framework = Split-Path $compiler -Parent
$windowsMetadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$iconPath = Join-Path $PSScriptRoot 'assets\BirthdayReminder.ico'
$iconOptions = @("/win32icon:$iconPath", "/resource:$iconPath,BirthdayReminder.AppIcon.ico")
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
$references = @(
    '/reference:System.Drawing.dll'
    '/reference:System.Windows.Forms.dll'
    '/reference:System.Web.Extensions.dll'
    "/reference:$framework\System.Runtime.dll"
    "/reference:$framework\System.Runtime.WindowsRuntime.dll"
    "/reference:$windowsMetadata\Windows.Foundation.winmd"
    "/reference:$windowsMetadata\Windows.Data.winmd"
    "/reference:$windowsMetadata\Windows.UI.winmd"
)
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

$executable = Join-Path $outputDirectory 'BirthdayReminder.exe'
& $compiler /nologo /codepage:65001 /target:winexe /main:BirthdayReminder.Program "/out:$executable" @iconOptions @references @sources
if ($LASTEXITCODE -ne 0) {
    throw "Application compilation failed with exit code $LASTEXITCODE."
}

if ($Test -or $DesktopCheck -or $NotificationCheck) {
    $testExecutable = Join-Path $outputDirectory 'BirthdayReminder.Tests.exe'
    $testSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' -File | ForEach-Object FullName)
    & $compiler /nologo /codepage:65001 /target:exe /main:BirthdayReminder.AppTests "/out:$testExecutable" @iconOptions @references @sources @testSources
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
