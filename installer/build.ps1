# Rebuild the web installer using the x64 .NET Framework compiler included with Windows.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$download = Join-Path $root 'download'
$output = Join-Path $download 'ZMS-PERF-GS-Setup.exe'
$icon = Join-Path ([IO.Path]::GetTempPath()) ('zms-' + [Guid]::NewGuid().ToString('N') + '.ico')
$app = Join-Path $PSScriptRoot 'payload\app.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $zip = [IO.Compression.ZipFile]::OpenRead($app)
    try {
        $entry = $zip.GetEntry('app/assets/brand.ico')
        if (!$entry) { throw 'The application icon is missing.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $icon)
    } finally { $zip.Dispose() }
    [IO.Directory]::CreateDirectory($download) | Out-Null
    $argsList = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warn:4', '/warnaserror+',
        "/out:$output", "/win32icon:$icon", "/win32manifest:$PSScriptRoot\setup.manifest",
        '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll', '/reference:System.Web.Extensions.dll',
        '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll',
        "/resource:$app,zms.app.zip", "/resource:$PSScriptRoot\payload\models.json,zms.models.json",
        "/resource:$root\docs\ZMS-PERF-GS-User-Guide.pdf,zms.guide.pdf",
        "/resource:$PSScriptRoot\Ensure-Prerequisites.ps1,zms.Ensure-Prerequisites.ps1")
    foreach ($helper in @('Install-Runtime.ps1', 'install_runtime.py', 'runtime-lock.json', 'sitecustomize.py')) {
        $argsList += "/resource:$PSScriptRoot\runtime\$helper,zms.$helper"
    }
    $argsList += @("$PSScriptRoot\Downloads.cs", "$PSScriptRoot\Install.cs", "$PSScriptRoot\Setup.cs")
    & $compiler @argsList
    if ($LASTEXITCODE -ne 0) { throw "Compiler returned $LASTEXITCODE." }
    Get-FileHash -Algorithm SHA256 -LiteralPath $output
} finally {
    if ([IO.File]::Exists($icon)) { [IO.File]::Delete($icon) }
}
