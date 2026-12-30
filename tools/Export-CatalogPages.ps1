param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string]$DataDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'data')
)

$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$numberTypes = [int], [long], [double], [decimal]

function Test-AnnualBirthday($Birthday) {
    $month = $Birthday.month
    $day = $Birthday.day
    foreach ($part in $month, $day) {
        if ($null -eq $part -or $numberTypes -notcontains $part.GetType() -or $part -ne [Math]::Truncate($part)) {
            return $false
        }
    }
    return $month -ge 1 -and $month -le 12 -and $day -ge 1 -and $day -le [DateTime]::DaysInMonth(2000, $month)
}

$sources = @(Get-ChildItem -LiteralPath $DataDirectory -Filter '*.json' -File | Sort-Object Name)
if ($sources.Count -eq 0) { throw "No catalog JSON files in $DataDirectory." }

$entries = [ordered]@{}
$assets = [ordered]@{}
foreach ($source in $sources) {
    $bytes = [IO.File]::ReadAllBytes($source.FullName)
    $text = $utf8.GetString($bytes).TrimStart([char]0xfeff)
    if (!$text.TrimStart().StartsWith('{')) { throw "Expected a universe object in $($source.Name)." }
    $universe = ConvertFrom-Json -InputObject $text
    $id = $universe.universeId
    $language = $universe.language
    if ($id -cnotmatch '\A[a-z0-9][a-z0-9-]*\z' -or $language -cnotmatch '\A[A-Z]{2,8}(-[A-Z0-9]{1,8})*\z' -or !$universe.timestamp) {
        throw "Invalid catalog metadata in $($source.Name)."
    }
    if (!$entries.Contains($id)) {
        $entries[$id] = [ordered]@{ universeId = $id; names = [ordered]@{}; characterCount = 0; birthdayCount = 0; files = [ordered]@{} }
    }
    $entry = $entries[$id]
    if ($entry.files.Contains($language)) { throw "Duplicate publication file for $id / $language." }
    if ($universe.name) { $entry.names[$language] = [string]$universe.name }
    if ($language -eq 'EN-US') {
        $characters = @($universe.characters | Where-Object { $null -ne $_ })
        $entry.characterCount = $characters.Count
        $entry.birthdayCount = @($characters | Where-Object { Test-AnnualBirthday $_.birthday }).Count
    }
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($algorithm.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant() }
    finally { $algorithm.Dispose() }
    $entry.files[$language] = [ordered]@{ language = $language; sha256 = $hash }
    $assets[$hash] = $bytes
}

$universes = @(
    foreach ($id in ($entries.Keys | Sort-Object)) {
        $entry = $entries[$id]
        if (!$entry.names['EN-US']) { throw "Missing named EN-US catalog for $id." }
        [ordered]@{
            universeId = $id
            names = $entry.names
            characterCount = $entry.characterCount
            birthdayCount = $entry.birthdayCount
            files = @($entry.files.Values)
        }
    }
)

$output = [IO.Path]::GetFullPath($OutputDirectory)
$filesDirectory = Join-Path $output 'files'
[void][IO.Directory]::CreateDirectory($filesDirectory)
foreach ($hash in $assets.Keys) {
    [IO.File]::WriteAllBytes((Join-Path $filesDirectory "$hash.json"), $assets[$hash])
}
[IO.File]::WriteAllText((Join-Path $output '.nojekyll'), '', $utf8)
[IO.File]::WriteAllText((Join-Path $output '.gitattributes'), "files/*.json -text`n", $utf8)
$index = [ordered]@{ schemaVersion = 1; universes = $universes } | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText((Join-Path $output 'catalog.json'), $index + [Environment]::NewLine, $utf8)
Write-Output "Exported $($universes.Count) universes and $($assets.Count) files to $output"
