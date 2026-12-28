# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PublishDirectory,
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [string] $PublicCertificates,
    [Parameter(Mandatory)] [string] $Signer,
    [string] $MakeNsis = 'makensis.exe'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
$public = (Resolve-Path -LiteralPath $PublicCertificates).ProviderPath
$signCommand = (Resolve-Path -LiteralPath $Signer).ProviderPath
$compiler = (Get-Command $MakeNsis -CommandType Application).Source
$release = [IO.Path]::GetFullPath($ReleaseDirectory)
$entry = 'FurinaChronicle.Windows.exe'
$versionText = (Get-Item -LiteralPath (Join-Path $source $entry)).VersionInfo.ProductVersion
if ($versionText -notmatch '^(\d+\.\d+\.\d+\.\d+)(?:\+|$)') { throw 'Expected a four-part product version.' }
$version = $Matches[1]
$name = "FurinaChronicle-$version-win-x64"
$payload = Join-Path $release $name
$installer = Join-Path $release "$name-Setup.exe"
$icon = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../src/FurinaChronicle.Windows/Assets/AppIcon/FurinaChronicle.ico'))
$rootName = 'Dakang233-Root-CA.cer'
$issuerName = 'Dakang233-Code-Signing-Issuing-CA-01.cer'
$leafName = 'Dakang233-FurinaChronicle-Windows.cer'
$root = Join-Path $public $rootName
$issuer = Join-Path $public $issuerName
$leaf = Join-Path $public $leafName
$leafHash = (Get-FileHash -LiteralPath $leaf).Hash
$rootHash = (Get-FileHash -LiteralPath $root).Hash
if ($rootHash -ne '94135C0CF2716E9F7371C9CAFCF9DE242E1267B293E25F58AB6C28F8787A900D' -or
    (Get-FileHash -LiteralPath $issuer).Hash -ne 'DC371CB0C004AE8C0D254B900B3E4DFEBF4E5830A4F048ACB5BA97EBB38B7820') {
    throw 'Unexpected root or code signing CA.'
}
if ((Test-Path -LiteralPath $release) -or $release.StartsWith("$source\", [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Provide a new release directory outside the publish directory.'
}
foreach ($item in (Get-ChildItem -LiteralPath $source -Force -Recurse)) {
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $item.Name -match '[$"]|\.(key|pfx|p12|p8|pem|dpapi|jks|keystore|cer|crt)$') {
        throw "Unexpected payload entry $($item.Name)"
    }
}

function Invoke-PackageSigner([string] $Path) {
    & $signCommand $Path
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $Path." }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.GetCertHashString('SHA256') -ne $leafHash) {
        throw "Signature verification failed for $Path."
    }
}

function Write-Checksums([string] $Directory, [switch] $Recurse) {
    $manifest = Join-Path $Directory 'SHA256SUMS.txt'
    $lines = Get-ChildItem -LiteralPath $Directory -File -Recurse:$Recurse -Force |
        Where-Object FullName -ne $manifest | Sort-Object FullName | ForEach-Object {
            $relative = [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\', '/')
            $hash = (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()
            "$hash  $relative"
        }
    Set-Content -LiteralPath $manifest -Value $lines -Encoding utf8NoBOM
}

# Work on a copy. The unsigned Publish-WinUI output remains available.
$work = [IO.Directory]::CreateTempSubdirectory('FurinaSetup-').FullName
$test = Join-Path $work 'Test-CodeSigningRoot.exe'
$removeList = Join-Path $work 'UninstallFiles.nsh'
try {
    & $compiler /V2 /WX /INPUTCHARSET UTF8 "/DTEST_EXE=$test" "/DROOT_CERT=$root" "/DWRONG_CERT=$issuer" (Join-Path $PSScriptRoot 'windows/Test-CodeSigningRoot.nsi')
    if ($LASTEXITCODE) { throw 'Failed to build certificate test.' }
    $result = Start-Process -FilePath $test -WindowStyle Hidden -Wait -PassThru
    if ($result.ExitCode) { throw "In-memory certificate test failed at step $($result.ExitCode)." }

    New-Item -ItemType Directory -Path $release | Out-Null
    Copy-Item -LiteralPath $source -Destination $payload -Recurse
    $certificates = New-Item -ItemType Directory -Path (Join-Path $payload 'Certificates')
    Copy-Item -LiteralPath $root, $issuer, $leaf -Destination $certificates.FullName
    Copy-Item -LiteralPath $root -Destination $release
    $importer = Join-Path $payload 'FurinaChronicle.Importer.exe'
    if ((Get-FileHash $importer).Hash -ne (Get-FileHash (Join-Path $payload $entry)).Hash -or
        (Get-FileHash (Join-Path $payload 'FurinaChronicle.Importer.pri')).Hash -ne
        (Get-FileHash (Join-Path $payload 'FurinaChronicle.Windows.pri')).Hash) {
        throw 'Importer entry must use the same verified WinUI host.'
    }
    foreach ($file in @($entry, 'FurinaChronicle.Windows.dll', 'FurinaChronicle.Core.dll',
        'FurinaChronicle.Infrastructure.dll', 'FurinaChronicle.Services.dll', 'FurinaChronicle.Presentation.dll',
        'FurinaChronicle.Markdown.dll', 'EmbeddedYae\FurinaChronicle.Yae.exe')) {
        Invoke-PackageSigner (Join-Path $payload $file)
    }
    Copy-Item -LiteralPath (Join-Path $payload $entry) -Destination $importer -Force
    Add-Content -LiteralPath (Join-Path $payload 'BUILD-INFO.txt') -Value @(
        "ProductVersion: $versionText"
        "Signer SHA-256: $leafHash"
        "Root SHA-256: $rootHash"
    )
    Write-Checksums $payload -Recurse

    # Delete only the exact installed files, then empty directories from the bottom up.
    $instructions = foreach ($item in (Get-ChildItem -LiteralPath $payload -Recurse -Force | Sort-Object FullName -Descending)) {
        $path = [IO.Path]::GetRelativePath($payload, $item.FullName)
        if ($item.PSIsContainer) { 'RMDir "$INSTDIR\' + $path + '"' }
        elseif ($path -ne $entry) { 'Delete "$INSTDIR\' + $path + '"' }
    }
    Set-Content -LiteralPath $removeList -Value $instructions -Encoding utf8BOM

    & $compiler /V2 /WX /INPUTCHARSET UTF8 "/DVERSION=$version" "/DOUTPUT=$installer" "/DAPP_ICON=$icon" "/DPAYLOAD=$payload" "/DREMOVE_LIST=$removeList" "/DSIGNER=$signCommand" (Join-Path $PSScriptRoot 'windows/FurinaChronicle.nsi')
    if ($LASTEXITCODE) { throw 'NSIS packaging failed.' }
    Invoke-PackageSigner $installer
    & (Join-Path $PSScriptRoot 'windows/Test-WindowsExecutionLevels.ps1') -Directory $payload -Installer $installer
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, "$payload.zip")
    Write-Checksums $release
    Write-Host "Verified Windows release $release"
} finally {
    foreach ($file in @($test, $removeList)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($work)
}
