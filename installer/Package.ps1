# Run after both binaries are built and (optionally) signed.
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '..\dist'))

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$directory = (Resolve-Path -LiteralPath $OutputDirectory).Path
$app = Get-Item -LiteralPath (Join-Path $directory 'Pconnect.exe')
$setup = Get-Item -LiteralPath (Join-Path $directory "Pconnect-Setup-$version.exe")
$config = Get-Item -LiteralPath (Join-Path $root 'config.json')

foreach ($file in $app, $setup) {
    $metadata = $file.VersionInfo
    $actual = "$($metadata.FileMajorPart).$($metadata.FileMinorPart).$($metadata.FileBuildPart)"
    if ($actual -ne $version) { throw "$($file.Name) is $actual, expected $version" }
}
$settings = Get-Content -LiteralPath $config.FullName -Raw -Encoding utf8 | ConvertFrom-Json
if (!$settings.defaultProfile -or $settings.defaultProfile -notin $settings.profiles.name) {
    throw 'The bundled configuration has no valid default profile.'
}

$portable = Join-Path $directory "Pconnect-Portable-$version.zip"
$temp = Join-Path $directory ("portable-" + [guid]::NewGuid().ToString('N') + '.zip')
try {
    Compress-Archive -LiteralPath $app.FullName, $config.FullName -DestinationPath $temp -CompressionLevel Optimal
    $archive = [IO.Compression.ZipFile]::OpenRead($temp)
    try {
        if ($archive.Entries.Count -ne 2) { throw 'Unexpected content in the portable archive.' }
        foreach ($file in $app, $config) {
            $entry = $archive.GetEntry($file.Name)
            if (!$entry) { throw "$($file.Name) is missing from the portable archive." }
            $stream = $entry.Open()
            try { $inside = Get-FileHash -InputStream $stream -Algorithm SHA256 }
            finally { $stream.Dispose() }
            if ($inside.Hash -ne (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) {
                throw "Archive verification failed for $($file.Name)"
            }
        }
    } finally { $archive.Dispose() }
    [IO.File]::Move($temp, $portable, $true)
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}

$hashes = foreach ($path in $app.FullName, $setup.FullName, $portable) {
    $hash = Get-FileHash -LiteralPath $path -Algorithm SHA256
    $hash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($path)
}
$hashes | Set-Content -LiteralPath (Join-Path $directory 'SHA256SUMS.txt') -Encoding ascii
$hashes
