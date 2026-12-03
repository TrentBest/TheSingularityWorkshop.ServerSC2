[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ArtifactZipPath,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$PackageStoreRoot,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Fa-f0-9]{64}$')]
    [string]$ExpectedSha256
)

$ErrorActionPreference = 'Stop'
$expectedDigest = $ExpectedSha256.ToLowerInvariant()
$archivePath = (Resolve-Path -LiteralPath $ArtifactZipPath).Path
$storeRoot = [System.IO.Path]::GetFullPath($PackageStoreRoot)
$targetDirectory = Join-Path $storeRoot $expectedDigest
$executableName = 'SingularityBot.ObserverHost.exe'
$manifestName = 'observer-host-package.json'

Add-Type -AssemblyName System.IO.Compression
$archiveStream = [System.IO.File]::OpenRead($archivePath)
try {
    $archive = [System.IO.Compression.ZipArchive]::new(
        $archiveStream, [System.IO.Compression.ZipArchiveMode]::Read, $false)
}
catch {
    $archiveStream.Dispose()
    throw
}

try {
    $expectedNames = @($executableName, $manifestName)
    $actualNames = @($archive.Entries | ForEach-Object { $_.FullName })
    $actualNameSet = ($actualNames | Sort-Object) -join '|'
    $expectedNameSet = ($expectedNames | Sort-Object) -join '|'
    if ($actualNames.Count -ne 2 -or $actualNameSet -cne $expectedNameSet) {
        throw 'Observer package archive must contain exactly the executable and package manifest at its root.'
    }

    $manifestEntry = $archive.GetEntry($manifestName)
    $executableEntry = $archive.GetEntry($executableName)
    if ($null -eq $manifestEntry -or $null -eq $executableEntry) {
        throw 'Observer package archive is missing a required root entry.'
    }
    if ($manifestEntry.Length -gt 16384 -or $executableEntry.Length -gt 536870912) {
        throw 'Observer package archive entries exceed the allowed package bounds.'
    }

    $manifestReader = [System.IO.StreamReader]::new($manifestEntry.Open())
    try {
        $manifest = $manifestReader.ReadToEnd() | ConvertFrom-Json
    }
    finally {
        $manifestReader.Dispose()
    }

    if ($manifest.schema -cne 'singularitybot.observer-host-package.v1' -or
        $manifest.runtime -cne 'win-x64' -or
        $manifest.executable -cne $executableName -or
        $manifest.sourceCommit -notmatch '^[A-Fa-f0-9]{40}$' -or
        [long]$manifest.sizeBytes -le 0 -or
        $manifest.sha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        $manifest.sha256.ToLowerInvariant() -cne $expectedDigest) {
        throw 'Observer package manifest does not match the pinned win-x64 package contract.'
    }

    $memory = [System.IO.MemoryStream]::new()
    try {
        $executableStream = $executableEntry.Open()
        try {
            $executableStream.CopyTo($memory)
        }
        finally {
            $executableStream.Dispose()
        }
        $executableBytes = $memory.ToArray()
    }
    finally {
        $memory.Dispose()
    }

    if ($executableBytes.LongLength -ne [long]$manifest.sizeBytes) {
        throw 'Observer executable byte count does not match the package manifest.'
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $actualDigest = [System.BitConverter]::ToString($sha.ComputeHash($executableBytes)).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }

    if ($actualDigest -cne $expectedDigest) {
        throw 'Observer executable SHA-256 does not match the trusted expected digest.'
    }

    if (Test-Path -LiteralPath $storeRoot) {
        if (([System.IO.File]::GetAttributes($storeRoot) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Observer package store root cannot be a reparse point.'
        }
    }

    if (Test-Path -LiteralPath $targetDirectory) {
        if (([System.IO.File]::GetAttributes($targetDirectory) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Pinned observer package directory cannot be a reparse point.'
        }
        $existingExecutable = Join-Path $targetDirectory $executableName
        $existingManifest = Join-Path $targetDirectory $manifestName
        if (-not (Test-Path -LiteralPath $existingExecutable -PathType Leaf) -or
            -not (Test-Path -LiteralPath $existingManifest -PathType Leaf)) {
            throw 'The pinned package directory already exists but is incomplete; refusing to overwrite it.'
        }

        if (([System.IO.File]::GetAttributes($existingExecutable) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0 -or
            ([System.IO.File]::GetAttributes($existingManifest) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Existing observer package files cannot be reparse points.'
        }
        $existingHash = (Get-FileHash -LiteralPath $existingExecutable -Algorithm SHA256).Hash.ToLowerInvariant()
        $existingMetadata = Get-Content -LiteralPath $existingManifest -Raw | ConvertFrom-Json
        $existingSize = (Get-Item -LiteralPath $existingExecutable).Length
        if ($existingHash -cne $expectedDigest -or
            $existingMetadata.schema -cne 'singularitybot.observer-host-package.v1' -or
            $existingMetadata.runtime -cne 'win-x64' -or
            $existingMetadata.executable -cne $executableName -or
            $existingMetadata.sourceCommit -notmatch '^[A-Fa-f0-9]{40}

        Write-Output $targetDirectory
        return
    }

    if ($PSCmdlet.ShouldProcess($targetDirectory, 'Register verified observer package')) {
        [System.IO.Directory]::CreateDirectory($storeRoot) | Out-Null
        if (([System.IO.File]::GetAttributes($storeRoot) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Observer package store root cannot be a reparse point.'
        }

        $stagingDirectory = Join-Path $storeRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
        [System.IO.Directory]::CreateDirectory($stagingDirectory) | Out-Null
        try {
            [System.IO.File]::WriteAllBytes((Join-Path $stagingDirectory $executableName), $executableBytes)
            $manifestStream = $manifestEntry.Open()
            try {
                $manifestFile = [System.IO.File]::Create((Join-Path $stagingDirectory $manifestName))
                try { $manifestStream.CopyTo($manifestFile) }
                finally { $manifestFile.Dispose() }
            }
            finally {
                $manifestStream.Dispose()
            }

            [System.IO.Directory]::Move($stagingDirectory, $targetDirectory)
        }
        finally {
            if (Test-Path -LiteralPath $stagingDirectory) {
                Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
            }
        }
    }

    Write-Output $targetDirectory
}
finally {
    $archive.Dispose()
    $archiveStream.Dispose()
}
 -or
            [long]$existingMetadata.sizeBytes -ne $existingSize -or
            $existingMetadata.sha256.ToLowerInvariant() -cne $expectedDigest) {
            throw 'The pinned package directory already exists with different or invalid content; refusing to overwrite it.'
        }

        Write-Output $targetDirectory
        return
    }

    if ($PSCmdlet.ShouldProcess($targetDirectory, 'Register verified observer package')) {
        [System.IO.Directory]::CreateDirectory($storeRoot) | Out-Null
        if (([System.IO.File]::GetAttributes($storeRoot) -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'Observer package store root cannot be a reparse point.'
        }

        $stagingDirectory = Join-Path $storeRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
        [System.IO.Directory]::CreateDirectory($stagingDirectory) | Out-Null
        try {
            [System.IO.File]::WriteAllBytes((Join-Path $stagingDirectory $executableName), $executableBytes)
            $manifestStream = $manifestEntry.Open()
            try {
                $manifestFile = [System.IO.File]::Create((Join-Path $stagingDirectory $manifestName))
                try { $manifestStream.CopyTo($manifestFile) }
                finally { $manifestFile.Dispose() }
            }
            finally {
                $manifestStream.Dispose()
            }

            [System.IO.Directory]::Move($stagingDirectory, $targetDirectory)
        }
        finally {
            if (Test-Path -LiteralPath $stagingDirectory) {
                Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
            }
        }
    }

    Write-Output $targetDirectory
}
finally {
    $archive.Dispose()
    $archiveStream.Dispose()
}
