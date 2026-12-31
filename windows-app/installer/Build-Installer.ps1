param(
    [Parameter(Mandatory)][string]$WixBin,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$FrameworkHelper,
    [Parameter(Mandatory)][string]$TaskbarUpgradeHelper,
    [Parameter(Mandatory)][string]$OutputMsi,
    [string]$Source = (Join-Path $PSScriptRoot 'BirthdayReminder.wxs')
)

$ErrorActionPreference = 'Stop'
$candle = (Get-Item -LiteralPath (Join-Path $WixBin 'candle.exe')).FullName
$light = (Get-Item -LiteralPath (Join-Path $WixBin 'light.exe')).FullName
$work = Split-Path -Parent $OutputMsi
$wixObject = Join-Path $work 'BirthdayReminder.wixobj'
$russianMsi = Join-Path $work 'BirthdayReminder.ru-RU.msi'
$transform = Join-Path $work 'BirthdayReminder.ru-RU.mst'

$productCode = [Guid]::NewGuid().ToString('B').ToUpperInvariant()
& $candle -nologo -arch x64 "-dProductVersion=$Version" "-dProductCode=$productCode" "-dPayload=$Payload" `
    "-dFrameworkHelper=$FrameworkHelper" "-dTaskbarUpgradeHelper=$TaskbarUpgradeHelper" -out $wixObject $Source
if ($LASTEXITCODE -ne 0) {
    throw "WiX compilation failed with exit code $LASTEXITCODE."
}

# ICE91 warns about using LocalAppData on a per-machine install. This package is per-user only.
foreach ($language in @('en-US', 'ru-RU')) {
    $package = if ($language -eq 'en-US') { $OutputMsi } else { $russianMsi }
    $localization = Join-Path $PSScriptRoot "$language.wxl"
    & $light -nologo -sice:ICE91 -ext WixUIExtension "-cultures:$language" -loc $localization -out $package $wixObject
    if ($LASTEXITCODE -ne 0) {
        throw "MSI build or validation failed for $language with exit code $LASTEXITCODE."
    }
}

$installer = New-Object -ComObject WindowsInstaller.Installer
$base = $russian = $record = $view = $summary = $null
try {
    $base = $installer.OpenDatabase($OutputMsi, 1)
    $russian = $installer.OpenDatabase($russianMsi, 0)
    if (-not $russian.GenerateTransform($base, $transform)) {
        throw 'Failed to generate the Russian MSI language transform.'
    }
    # Validate the product code. The transform intentionally changes its language.
    $null = $russian.CreateTransformSummaryInfo($base, $transform, 0, 2)

    # msiexec selects the embedded transform with the matching language ID.
    # The first language in the template remains the English fallback.
    $record = $installer.CreateRecord(2)
    $null = $record.GetType().InvokeMember('StringData', 'SetProperty', $null, $record, @(1, '1049'))
    $null = $record.SetStream(2, $transform)
    $view = $base.OpenView('INSERT INTO `_Storages` (`Name`, `Data`) VALUES (?, ?)')
    $null = $view.Execute($record)
    $null = $view.Close()
    $summary = $base.GetType().InvokeMember('SummaryInformation', 'GetProperty', $null, $base, @(1))
    $null = $summary.GetType().InvokeMember('Property', 'SetProperty', $null, $summary, @(7, 'x64;1033,1049'))
    $null = $summary.Persist()
    $null = $base.Commit()
}
finally {
    foreach ($object in @($summary, $view, $record, $russian, $base, $installer)) {
        if ($null -ne $object) {
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($object)
        }
    }
}
