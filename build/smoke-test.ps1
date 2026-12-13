param([Parameter(Mandatory = $true)][string]$CliPath)
$ErrorActionPreference = 'Stop'
$CliPath = (Resolve-Path $CliPath).Path
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('arcana-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $temporary | Out-Null
function Invoke-Arcana([string[]]$Arguments) {
    & $CliPath @Arguments --no-color --log-level error
    if ($LASTEXITCODE -ne 0) { throw "Arcana command failed with exit code $LASTEXITCODE" }
}
try {
    $source = Join-Path $temporary 'sample [one].txt'
    [IO.File]::WriteAllText($source, 'Arcana package verification')
    $zip = Join-Path $temporary 'sample.zip'
    $output = Join-Path $temporary 'out'
    Invoke-Arcana -Arguments @('compress', $source, '-o', $zip, '-p', 'smoke-test-only')
    Invoke-Arcana -Arguments @('extract', $zip, $output, '-p', 'smoke-test-only')
    if ([IO.File]::ReadAllText((Join-Path $output 'sample [one].txt')) -ne [IO.File]::ReadAllText($source)) {
        throw 'Extracted bytes differ from the source.'
    }
    $json = & $CliPath list $zip --json -p smoke-test-only --log-level error
    if ($LASTEXITCODE -ne 0) { throw 'JSON listing failed.' }
    $entries = $json | ConvertFrom-Json
    if ($entries.Count -ne 1 -or $entries[0].Path -ne 'sample [one].txt') { throw 'Unexpected JSON listing.' }

    $ar = Join-Path $temporary 'fallback.a'
    $contents = 'fallback test!'
    $header = "!<arch>`n" + 'sample.txt/'.PadRight(16) + '0'.PadRight(12) +
        '0'.PadRight(6) + '0'.PadRight(6) + '100644'.PadRight(8) +
        "$($contents.Length)".PadRight(10) + [char]96 + "`n"
    [IO.File]::WriteAllBytes($ar, [Text.Encoding]::ASCII.GetBytes($header + $contents))
    $fallbackJson = & $CliPath list $ar --json --log-level error
    if ($LASTEXITCODE -ne 0) { throw 'Hawkynt fallback listing failed.' }
    $fallbackEntries = $fallbackJson | ConvertFrom-Json
    if ($fallbackEntries.Count -ne 1 -or $fallbackEntries[0].Path -ne 'sample.txt') {
        throw 'Unexpected Hawkynt fallback listing.'
    }
    $fallbackOutput = Join-Path $temporary 'fallback-out'
    Invoke-Arcana -Arguments @('extract', $ar, $fallbackOutput)
    if ([IO.File]::ReadAllText((Join-Path $fallbackOutput 'sample.txt')) -ne $contents) {
        throw 'Hawkynt fallback extracted bytes differ from the source.'
    }

    $verboseSource = Join-Path $temporary 'verbose-input'
    New-Item -ItemType Directory $verboseSource | Out-Null
    foreach ($i in 0..11) {
        [IO.File]::WriteAllText((Join-Path $verboseSource ('verbose-{0:D2}.txt' -f $i)), "sample $i")
    }
    $verboseArchive = Join-Path $temporary 'verbose.zip'
    Invoke-Arcana -Arguments @('compress', $verboseSource, '-o', $verboseArchive)
    foreach ($mode in @('--verbose', '--verbose-all')) {
        $verboseDestination = Join-Path $temporary ("out-" + $mode.Substring(2))
        $outputLines = & $CliPath extract $verboseArchive $verboseDestination $mode --no-color --log-level error
        if ($LASTEXITCODE -ne 0) { throw "$mode extraction failed." }
        $paths = @($outputLines | Where-Object { $_ -match '^verbose-input[\\/]verbose-\d{2}\.txt$' })
        $expected = if ($mode -eq '--verbose') { 10 } else { 12 }
        if ($paths.Count -ne $expected -or @($paths | Select-Object -Unique).Count -ne $expected) {
            throw "$mode reported an unexpected file list."
        }
    }
    Write-Host 'Package smoke test passed: encrypted ZIP, JSON, Hawkynt AR, and verbose extraction.'
}
finally { Remove-Item $temporary -Recurse -Force }
