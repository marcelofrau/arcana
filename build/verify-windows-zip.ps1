param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $Path).Path)
try {
    $entries = @($archive.Entries | ForEach-Object { $_.FullName })
    foreach ($expected in @('arcana.exe', 'arcana-cli.exe')) {
        if (@($entries | Where-Object { $_ -ceq $expected }).Count -ne 1) {
            throw "ZIP must contain exactly one '$expected'."
        }
    }
    $executables = @($entries | Where-Object { $_ -match '\.exe$' })
    if ($executables.Count -ne 2) { throw 'ZIP must contain exactly two executables.' }
    $runtimeFiles = @($entries | Where-Object { $_ -match '\.(dll|so|dylib|pdb)$' })
    if ($runtimeFiles.Count -ne 0) { throw "ZIP contains standalone runtime files: $($runtimeFiles -join ', ')" }
    Write-Host "Verified single-file GUI and CLI in $Path"
}
finally {
    $archive.Dispose()
}
