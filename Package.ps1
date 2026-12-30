# Run after publishing the Release build. Compatible with Windows PowerShell 5.1 and 7.
param(
    [string]$PublishDirectory = 'artifacts/v1.3.12',
    [string]$PackagesDirectory,
    [string]$Version = '1.3.12'
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $output = (Resolve-Path -LiteralPath $PublishDirectory).Path
    $exe = Join-Path $output 'LinuxInventory.exe'
    if ((Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne "$Version.0") {
        throw "Expected LinuxInventory.exe version $Version.0"
    }
    $assets = Get-Content -LiteralPath 'obj/project.assets.json' -Raw | ConvertFrom-Json
    $roots = if ($PackagesDirectory) {
        (Resolve-Path -LiteralPath $PackagesDirectory).Path
    } else { @($assets.packageFolders.PSObject.Properties.Name) }

    function Find-RestoredPackage([string]$id) {
        $prefix = "$id/"
        $versioned = @($assets.libraries.PSObject.Properties.Name | Where-Object { $_.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
        if ($versioned.Count -eq 0) {
            $versioned = @($assets.project.frameworks.PSObject.Properties.Value | ForEach-Object { $_.downloadDependencies } |
                Where-Object { $_.name -eq $id } | ForEach-Object { "$id/$(($_.version.Trim('[',']').Split(',')[0]).Trim())" } | Select-Object -Unique)
        }
        if ($versioned.Count -ne 1) { throw "Could not determine the restored version of $id." }
        foreach ($root in $roots) {
            $folder = Join-Path $root $versioned[0].ToLowerInvariant()
            if (Test-Path -LiteralPath $folder -PathType Container) { return $folder }
        }
        throw "Restored package $($versioned[0]) not found."
    }

    $licenses = [Collections.Generic.List[string]]::new()
    $ssh = Find-RestoredPackage 'SSH.NET'
    $spec = [xml](Get-Content -LiteralPath (Join-Path $ssh 'ssh.net.nuspec') -Raw)
    $metadata = $spec.package.metadata
    if ($metadata.license.'#text' -ne 'MIT' -or !$metadata.copyright) { throw 'Unexpected SSH.NET license metadata.' }
    $logging = Find-RestoredPackage 'Microsoft.Extensions.Logging.Abstractions'
    $mit = Get-Content -LiteralPath (Join-Path $logging 'LICENSE.TXT') -Raw
    $licenses.Add("SSH.NET $($metadata.version)")
    $licenses.Add($mit.Replace('Copyright (c) .NET Foundation and Contributors', $metadata.copyright))
    foreach ($id in @(
        'BouncyCastle.Cryptography',
        'Microsoft.Extensions.Logging.Abstractions',
        'Microsoft.Extensions.DependencyInjection.Abstractions',
        'Microsoft.NETCore.App.Runtime.win-x64',
        'Microsoft.WindowsDesktop.App.Runtime.win-x64'
    )) {
        $folder = Find-RestoredPackage $id
        $licenses.Add("$id $(Split-Path -Leaf $folder)")
        $source = @(Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Name -like 'LICENSE*' -or $_.Name -like 'THIRD-PARTY-NOTICES*' } | Sort-Object Name)
        if (!$source) { throw "Missing license for $id" }
        foreach ($file in $source) { $licenses.Add((Get-Content -LiteralPath $file.FullName -Raw)) }
    }
    $licenses | Set-Content -LiteralPath (Join-Path $output 'THIRD-PARTY-NOTICES.txt') -Encoding utf8
    $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    "$hash  LinuxInventory.exe" | Set-Content -LiteralPath (Join-Path $output 'SHA256.txt') -Encoding ascii
    "Executable SHA256 $hash"
} finally { Pop-Location }
