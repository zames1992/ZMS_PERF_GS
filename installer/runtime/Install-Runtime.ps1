[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Stage,
    [Parameter(Mandatory=$true)][string]$Cache
)

$ErrorActionPreference = 'Stop'
$stageRoot = [IO.Path]::GetFullPath($Stage)
$cacheRoot = [IO.Path]::GetFullPath($Cache)
$runtimeRoot = [IO.Path]::Combine($stageRoot, 'runtime')
if (-not [IO.Directory]::Exists($stageRoot) -or (Test-Path -LiteralPath $runtimeRoot)) {
    throw 'Choose a fresh setup staging folder without an existing runtime.'
}

$manifestPath = Join-Path $PSScriptRoot 'runtime-lock.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$bootstrapItems = @($manifest.artifacts | Where-Object { $_.kind -eq 'bootstrap' })
if ($manifest.schema -ne 1 -or $bootstrapItems.Count -ne 1) {
    throw 'Unsupported runtime manifest.'
}
$bootstrap = $bootstrapItems[0]
if ($bootstrap.file -cne 'python-3.12.9-embed-amd64.zip') {
    throw 'Unexpected bootstrap archive.'
}

Add-Type -AssemblyName System.IO.Compression
$archivePath = [IO.Path]::Combine($cacheRoot, $bootstrap.file)
$viewer = [IO.Path]::Combine($runtimeRoot, 'viewer')
$stream = [IO.File]::Open($archivePath, 'Open', 'Read', 'Read')
try {
    $hasher = [Security.Cryptography.SHA256]::Create()
    try {
        $actual = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '')
    } finally {
        $hasher.Dispose()
    }
    if ($actual -ne $bootstrap.sha256 -or $stream.Length -ne [int64]$bootstrap.size) {
        throw 'CPython bootstrap failed integrity verification.'
    }
    $stream.Position = 0
    [void][IO.Directory]::CreateDirectory($viewer)
    $prefix = $viewer + [IO.Path]::DirectorySeparatorChar
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
    try {
        foreach ($entry in $archive.Entries) {
            # This published archive is flat: every entry is a CPython file.
            if ($entry.FullName -notmatch '^[a-zA-Z0-9_-][a-zA-Z0-9._-]*$') {
                throw 'Unexpected entry in the CPython bootstrap archive.'
            }
            $destination = $prefix + $entry.FullName
            $inputStream = $entry.Open()
            try {
                $outputStream = [IO.File]::Open($destination, 'CreateNew', 'Write', 'None')
                try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
            } finally {
                $inputStream.Dispose()
            }
        }
    } finally {
        $archive.Dispose()
    }
} finally {
    $stream.Dispose()
}

$pythonExe = Join-Path $viewer 'python.exe'
$script = Join-Path $PSScriptRoot 'install_runtime.py'
# Inherited Python user settings cannot affect the embedded interpreter's paths.
& $pythonExe -I -B -X utf8 $script --stage $stageRoot --cache $cacheRoot
if ($LASTEXITCODE -ne 0) { throw "Portable runtime preparation failed (exit $LASTEXITCODE)." }
