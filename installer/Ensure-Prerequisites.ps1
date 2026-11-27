#requires -Version 5.1
# Checks the native x64 Microsoft Visual C++ runtime before installing ZMS PERF-GS.
# Exit 0 = ready, 3010 = restart Windows, 1223 = UAC cancelled, 1 = other failure.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Test-RequiredRuntime([string] $SystemDirectory) {
    foreach ($name in 'vcruntime140_1.dll', 'msvcp140_atomic_wait.dll') {
        if (-not [IO.File]::Exists([IO.Path]::Combine($SystemDirectory, $name))) {
            return $false
        }
    }
    return $true
}

function Test-ElevationCancelled([Exception] $Failure) {
    while ($null -ne $Failure) {
        if (($Failure -is [ComponentModel.Win32Exception] -and $Failure.NativeErrorCode -eq 1223) -or
            (($Failure.HResult -band 0xffff) -eq 1223)) {
            return $true
        }
        $Failure = $Failure.InnerException
    }
    return $false
}

$downloadDirectory = $null
$installer = $null
try {
    $architecture = $env:PROCESSOR_ARCHITEW6432
    if (-not $architecture) { $architecture = $env:PROCESSOR_ARCHITECTURE }
    if ($architecture -ne 'AMD64') {
        throw 'ZMS PERF-GS requires a Windows x64 PC.'
    }
    $systemDirectory = [Environment]::SystemDirectory
    if (-not [Environment]::Is64BitProcess) {
        $systemDirectory = Join-Path $env:SystemRoot 'Sysnative'
    }
    if (Test-RequiredRuntime $systemDirectory) { exit 0 }

    [Console]::WriteLine('Installing the Microsoft Visual C++ x64 runtime. Windows may ask for administrator approval.')
    $newDirectory = Join-Path ([IO.Path]::GetTempPath()) ('ZMS-vcredist-' + [Guid]::NewGuid().ToString('N'))
    $downloadDirectory = (New-Item -ItemType Directory -Path $newDirectory).FullName
    $installer = Join-Path $downloadDirectory 'vc_redist.x64.exe'
    $source = 'https://aka.ms/vs/17/release/vc_redist.x64.exe'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $installer -MaximumRedirection 8

    # Keep the checked file locked against writes or replacement through elevation.
    $guard = [IO.File]::Open($installer, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $signature = Get-AuthenticodeSignature -LiteralPath $installer
        if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate) {
            throw "Microsoft Visual C++ installer signature verification failed ($($signature.Status))."
        }
        $publisher = $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
        if ($publisher -cne 'Microsoft Corporation') {
            throw "The Visual C++ installer is signed by an unexpected publisher ($publisher)."
        }
        $process = Start-Process -FilePath $installer -ArgumentList '/install', '/passive', '/norestart' -Verb RunAs -Wait -PassThru
        $code = $process.ExitCode
    }
    finally {
        $guard.Dispose()
    }
    if ($code -in @(3010, 1641)) {
        [Console]::WriteLine('Restart Windows, then run the ZMS PERF-GS installer again.')
        exit 3010
    }
    if ($code -eq 1223 -or $code -eq 1602) {
        [Console]::Error.WriteLine('The Microsoft runtime installation was cancelled. Run setup again when ready.')
        exit 1223
    }
    if ($code -eq 1618) {
        throw 'Another Windows installation is in progress. Wait for it to finish, then run setup again.'
    }
    if ($code -ne 0 -and $code -ne 1638) {
        throw "Microsoft Visual C++ setup returned exit code $code."
    }
    if (-not (Test-RequiredRuntime $systemDirectory)) {
        throw 'The required x64 DLLs are still missing. Repair the Microsoft Visual C++ x64 Redistributable in Windows Installed apps, then run setup again.'
    }
    exit 0
}
catch {
    if (Test-ElevationCancelled $_.Exception) {
        [Console]::Error.WriteLine('Administrator approval was cancelled. Run setup again to install the Microsoft runtime.')
        exit 1223
    }
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
finally {
    if ($installer -and [IO.File]::Exists($installer)) {
        Remove-Item -LiteralPath $installer -ErrorAction SilentlyContinue
    }
    if ($downloadDirectory -and [IO.Directory]::Exists($downloadDirectory)) {
        try { [IO.Directory]::Delete($downloadDirectory, $false) } catch {}
    }
}
