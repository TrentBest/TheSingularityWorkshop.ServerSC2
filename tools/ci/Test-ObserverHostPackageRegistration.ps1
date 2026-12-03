$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$registerScript = Join-Path $repoRoot 'tools/Register-ObserverHostPackage.ps1'
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('ServerSC2.ObserverPackageRegistration.' + [Guid]::NewGuid().ToString('N'))

function New-TestArchive([string]$SourceDirectory, [string]$ArchivePath) {
    $stream = [System.IO.File]::Create($ArchivePath)
    $archive = [System.IO.Compression.ZipArchive]::new(
        $stream, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $SourceDirectory -File) {
            $entry = $archive.CreateEntry($file.Name, [System.IO.Compression.CompressionLevel]::Optimal)
            $inputStream = [System.IO.File]::OpenRead($file.FullName)
            $outputStream = $entry.Open()
            try { $inputStream.CopyTo($outputStream) }
            finally {
                $outputStream.Dispose()
                $inputStream.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
        $stream.Dispose()
    }
}

function Write-TestManifest([string]$Directory, [string]$Digest, [long]$SizeBytes) {
    $manifest = [ordered]@{
        schema = 'singularitybot.observer-host-package.v1'
        sourceCommit = ('a' * 40)
        runtime = 'win-x64'
        executable = 'SingularityBot.ObserverHost.exe'
        sizeBytes = $SizeBytes
        sha256 = $Digest
    }
    $json = $manifest | ConvertTo-Json -Compress
    [System.IO.File]::WriteAllText(
        (Join-Path $Directory 'observer-host-package.json'), $json)
}

[System.IO.Directory]::CreateDirectory($tempRoot) | Out-Null
try {
    $validSource = Join-Path $tempRoot 'valid-source'
    [System.IO.Directory]::CreateDirectory($validSource) | Out-Null
    $payload = [System.Text.Encoding]::UTF8.GetBytes('synthetic-observer-package-payload')
    $executablePath = Join-Path $validSource 'SingularityBot.ObserverHost.exe'
    [System.IO.File]::WriteAllBytes($executablePath, $payload)
    $digest = (Get-FileHash -LiteralPath $executablePath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-TestManifest $validSource $digest $payload.LongLength

    $validArchive = Join-Path $tempRoot 'valid-package.zip'
    New-TestArchive $validSource $validArchive
    $storeRoot = Join-Path $tempRoot 'store'
    $registeredPath = Join-Path $storeRoot $digest

    $result = & $registerScript -ArtifactZipPath $validArchive -PackageStoreRoot $storeRoot -ExpectedSha256 $digest -Confirm:$false
    if ($result -ne $registeredPath) {
        throw 'Registration returned an unexpected content-addressed package path.'
    }
    $registeredExecutable = Join-Path $registeredPath 'SingularityBot.ObserverHost.exe'
    if (-not (Test-Path -LiteralPath $registeredExecutable -PathType Leaf) -or
        (Get-FileHash -LiteralPath $registeredExecutable -Algorithm SHA256).Hash.ToLowerInvariant() -cne $digest) {
        throw 'Registered observer executable is missing or failed SHA-256 verification.'
    }

    $repeat = & $registerScript -ArtifactZipPath $validArchive -PackageStoreRoot $storeRoot -ExpectedSha256 $digest -Confirm:$false
    if ($repeat -ne $registeredPath) {
        throw 'Idempotent registration returned an unexpected path.'
    }

    $wrongPinRejected = $false
    try {
        & $registerScript -ArtifactZipPath $validArchive -PackageStoreRoot (Join-Path $tempRoot 'wrong-pin-store') -ExpectedSha256 ('0' * 64) -Confirm:$false | Out-Null
    }
    catch { $wrongPinRejected = $true }
    if (-not $wrongPinRejected) {
        throw 'Registration accepted a package under the wrong trusted digest.'
    }

    $tamperedSource = Join-Path $tempRoot 'tampered-source'
    [System.IO.Directory]::CreateDirectory($tamperedSource) | Out-Null
    $tamperedBytes = [byte[]]$payload.Clone()
    $tamperedBytes[0] = $tamperedBytes[0] -bxor 1
    [System.IO.File]::WriteAllBytes(
        (Join-Path $tamperedSource 'SingularityBot.ObserverHost.exe'),
        $tamperedBytes)
    Copy-Item -LiteralPath (Join-Path $validSource 'observer-host-package.json') -Destination $tamperedSource
    $tamperedArchive = Join-Path $tempRoot 'tampered-package.zip'
    New-TestArchive $tamperedSource $tamperedArchive

    $tamperRejected = $false
    $tamperedStore = Join-Path $tempRoot 'tampered-store'
    try {
        & $registerScript -ArtifactZipPath $tamperedArchive -PackageStoreRoot $tamperedStore -ExpectedSha256 $digest -Confirm:$false | Out-Null
    }
    catch { $tamperRejected = $true }
    if (-not $tamperRejected -or (Test-Path -LiteralPath $tamperedStore)) {
        throw 'Registration did not fail closed for tampered executable bytes.'
    }

    Write-Output 'PASS observer package registration: manifest, digest, idempotency, wrong-pin and tamper checks'
}
finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force
    }
}
