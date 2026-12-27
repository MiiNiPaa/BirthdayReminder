param([switch]$DesktopCheck)

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw "The .NET Framework C# compiler was not found at '$compiler'."
}

$outputDirectory = Join-Path $PSScriptRoot 'bin'
$sourceFile = Join-Path $PSScriptRoot 'ReminderWindow.cs'
$executable = Join-Path $outputDirectory 'BirthdayReminder.Prototype.exe'
if ($DesktopCheck) {
    $sourceFile = Join-Path $PSScriptRoot 'DesktopCheck.cs'
    $executable = Join-Path $outputDirectory 'BirthdayReminder.DesktopCheck.exe'
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
& $compiler /nologo /target:winexe /codepage:65001 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/out:$executable" $sourceFile
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

Write-Output $executable
