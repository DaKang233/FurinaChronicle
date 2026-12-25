# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$publish = Join-Path $PSScriptRoot 'Publish-Android.ps1'
$workspace = [IO.Directory]::CreateTempSubdirectory('fc-android-preflight-')
$output = Join-Path $workspace.FullName 'output'
$signingNames = @('ANDROID_KEYSTORE_BASE64', 'ANDROID_KEY_ALIAS', 'ANDROID_KEY_PASSWORD',
    'ANDROID_STORE_PASSWORD', 'ANDROID_PRODUCTION_SIGNER_SHA256')
$savedEnvironment = @{}

function Assert-Rejected([string] $Channel, [string] $Reason) {
    try {
        & $publish -Channel $Channel -OutputDirectory $output
        throw "The $Channel build was not rejected."
    } catch {
        if (!$_.Exception.Message.Contains($Reason, [StringComparison]::Ordinal)) { throw }
    }
    Write-Output "PASS ${Channel}: $Reason"
}

try {
    foreach ($name in $signingNames) {
        $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
    Assert-Rejected production 'No test APK will be substituted.'
    Assert-Rejected development 'No test APK will be substituted.'
    $env:ANDROID_KEYSTORE_BASE64 = 'not-a-keystore'
    Assert-Rejected production 'No test APK will be substituted.'
    Assert-Rejected test 'must not receive release signing inputs.'

    $env:ANDROID_KEY_ALIAS = 'test-placeholder'
    $env:ANDROID_KEY_PASSWORD = 'test-placeholder'
    $env:ANDROID_STORE_PASSWORD = 'test-placeholder'
    Assert-Rejected production 'Configure ANDROID_PRODUCTION_SIGNER_SHA256'
    $env:ANDROID_PRODUCTION_SIGNER_SHA256 = 'not-a-fingerprint'
    Assert-Rejected production 'Configure ANDROID_PRODUCTION_SIGNER_SHA256'
    if (Test-Path -LiteralPath $output) { throw 'Preflight failures must not create an artifact directory.' }

    foreach ($name in $signingNames) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
    $null = [IO.Directory]::CreateDirectory($output)
    $sentinel = Join-Path $output 'existing.txt'
    'keep me' | Set-Content -LiteralPath $sentinel
    Assert-Rejected test 'Use a new or empty Android artifact output directory'
    if ((Get-Content -LiteralPath $sentinel -Raw).Trim() -cne 'keep me') { throw 'The previous output was changed.' }
} finally {
    foreach ($name in $savedEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process')
    }
    $workspace.Delete($true)
}
