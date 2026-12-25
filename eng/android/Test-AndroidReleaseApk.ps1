# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrWhiteSpace()][string] $ApkPath,
    [Parameter(Mandatory)][ValidateNotNullOrWhiteSpace()][string] $ChecksumPath,
    [Parameter(Mandatory)][ValidateNotNullOrWhiteSpace()][string] $ExpectedVersionName,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int] $ExpectedVersionCode,
    # Obtain this public certificate digest independently of the files under test.
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string] $ExpectedSignerSha256,
    [string] $AndroidSdkDirectory = $env:ANDROID_SDK_ROOT
)

$ErrorActionPreference = 'Stop'
$ordinal = [StringComparison]::Ordinal
$apkName = (Get-Item -LiteralPath $ApkPath).Name
$checksums = @(Get-Content -LiteralPath $ChecksumPath | ForEach-Object {
    # SHA256SUMS uses GNU text mode (two spaces); also allow the GNU binary marker.
    $row = [regex]::Match($_, '\A([^ \t]+) [ *](.+)\z')
    if ($row.Success -and [string]::Equals($row.Groups[2].Value, $apkName, $ordinal)) {
        $row.Groups[1].Value
    }
})
if ($checksums.Count -ne 1 -or $checksums[0] -cnotmatch '\A[0-9a-fA-F]{64}\z') {
    throw "Expected exactly one valid SHA-256 checksum row for '$apkName'."
}

$info = & (Join-Path $PSScriptRoot 'Get-AndroidApkInfo.ps1') -ApkPath $ApkPath -AndroidSdkDirectory $AndroidSdkDirectory
$package = 'com.dakang233.furinachronicle.app'
$label = 'FurinaChronicle'
if (![string]::Equals($info.PackageName, $package, $ordinal)) {
    throw "Expected formal release package ID '$package', found '$($info.PackageName)'."
}
if (![string]::Equals($info.ApplicationLabel, $label, $ordinal)) {
    throw "Expected default application label '$label', found '$($info.ApplicationLabel)'."
}
if (!$info.LauncherLabelsComplete -or !$info.LauncherLabels.Count -or
    @($info.LauncherLabels | Where-Object { ![string]::Equals($_, $label, $ordinal) }).Count) {
    throw "Expected every launcher to have the default label '$label'."
}
if ($info.Abis.Count -ne 1 -or ![string]::Equals($info.Abis[0], 'arm64-v8a', $ordinal)) {
    throw "Expected only arm64-v8a native libraries, found '$($info.Abis -join ', ')'."
}
if (![string]::Equals($info.VersionName, $ExpectedVersionName, $ordinal) -or $info.VersionCode -ne $ExpectedVersionCode) {
    throw "Expected version '$ExpectedVersionName' ($ExpectedVersionCode), found '$($info.VersionName)' ($($info.VersionCode))."
}
if (![string]::Equals($info.SignerSha256, $ExpectedSignerSha256, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'APK signing certificate SHA-256 does not match the independently trusted digest.'
}
if (![string]::Equals($info.Sha256, $checksums[0], [StringComparison]::OrdinalIgnoreCase)) {
    throw "APK SHA-256 does not match the checksum for '$apkName'."
}

$info
