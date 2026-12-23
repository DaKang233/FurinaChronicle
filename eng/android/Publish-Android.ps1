# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [switch] $Development
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $repoRoot 'src/FurinaChronicle.App/FurinaChronicle.App.csproj'
$outputPath = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$workspace = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('fc-android-' + [guid]::NewGuid().ToString('N'))))
$apkDirectory = $workspace.CreateSubdirectory('publish')
$keyStorePath = Join-Path $workspace.FullName 'signing.p12'

try {
    $publishArguments = @(
        'publish', $project,
        '--framework', 'net10.0-android',
        '--configuration', 'Release',
        '--output', $apkDirectory.FullName,
        "-p:AndroidSdkDirectory=$env:ANDROID_SDK_ROOT",
        "-p:JavaSdkDirectory=$env:JAVA_HOME",
        '-p:AndroidPackageFormats=apk',
        '-p:EmbedAssembliesIntoApk=true',
        '-p:FurinaRequireReliableVersion=true'
    )
    if (!$Development) {
        $publishArguments += '--no-restore'
    }

    $signingValues = @($env:ANDROID_KEYSTORE_BASE64, $env:ANDROID_KEY_ALIAS,
        $env:ANDROID_KEY_PASSWORD, $env:ANDROID_STORE_PASSWORD)
    $configured = @($signingValues | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
    if ($configured -eq $signingValues.Count) {
        [IO.File]::WriteAllBytes($keyStorePath, [Convert]::FromBase64String($env:ANDROID_KEYSTORE_BASE64))
        $publishArguments += @(
            '-p:AndroidKeyStore=true',
            "-p:AndroidSigningKeyStore=$keyStorePath",
            "-p:AndroidSigningKeyAlias=$env:ANDROID_KEY_ALIAS",
            '-p:AndroidSigningKeyPass=env:ANDROID_KEY_PASSWORD',
            '-p:AndroidSigningStorePass=env:ANDROID_STORE_PASSWORD'
        )
    } elseif ($Development -or $configured) {
        throw 'Configure all four Android signing inputs for this channel.'
    } else {
        Write-Warning 'Stable signing is unavailable. This CI APK uses the SDK development signature.'
    }

    if ($Development) {
        $publishArguments += @(
            '-p:ApplicationId=com.companyname.furinachronicle.dev',
            '-p:ApplicationTitle=FurinaChronicle Dev',
            '--runtime', 'android-arm64'
        )
    }
    & dotnet @publishArguments
    $apks = @(Get-ChildItem -LiteralPath $apkDirectory.FullName -File -Filter '*-Signed.apk')
    if ($apks.Count -ne 1) {
        throw "Expected one signed APK, found $($apks.Count)."
    }
    $apk = $apks[0]
    $fileName = if ($Development) { 'FurinaChronicle-Android-Dev.apk' } else { 'FurinaChronicle-android.apk' }
    $hash = (Get-FileHash -LiteralPath $apk.FullName -Algorithm SHA256).Hash.ToLowerInvariant()

    if ($Development) {
        $tools = Get-ChildItem -Directory (Join-Path $env:ANDROID_SDK_ROOT 'build-tools') |
            Where-Object { ($_.Name -as [version]) -and (Test-Path -LiteralPath (Join-Path $_.FullName 'apksigner.bat')) } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if (!$tools) { throw 'Android build tools with apksigner are required.' }
        $signing = (& (Join-Path $tools.FullName 'apksigner.bat') verify --print-certs $apk.FullName) -join "`n"
        $badging = (& (Join-Path $tools.FullName 'aapt.exe') dump badging $apk.FullName) -join "`n"
        $package = [regex]::Match($badging, "(?m)^package: name='com\.companyname\.furinachronicle\.dev' versionCode='([0-9]+)' versionName='([^']+)'")
        $abi = [regex]::Match($badging, "(?m)^native-code: 'arm64-v8a'\s*$")
        $minSdk = [regex]::Match($badging, "(?m)^sdkVersion:'([0-9]+)'")
        $signer = [regex]::Match($signing, "(?m)^Signer #1 certificate SHA-256 digest: ([0-9a-f]{64})\s*$")
        if (!$package.Success -or !$abi.Success -or !$minSdk.Success -or !$signer.Success) {
            throw 'The APK did not report the expected package ID, ARM64 ABI, SDK or signer.'
        }

        [ordered]@{
            commit = (& git -C $repoRoot rev-parse HEAD)
            version_name = $package.Groups[2].Value
            version_code = [int]$package.Groups[1].Value
            min_sdk = [int]$minSdk.Groups[1].Value
            abi = 'arm64-v8a'
            sha256 = $hash
            signer_sha256 = $signer.Groups[1].Value
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outputPath 'BUILD-INFO.json') -Encoding utf8NoBOM
    }
    Copy-Item -LiteralPath $apk.FullName -Destination (Join-Path $outputPath $fileName)
    "$hash  $fileName" | Set-Content -LiteralPath (Join-Path $outputPath 'SHA256SUMS.txt') -Encoding utf8NoBOM
    foreach ($file in 'README.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
        Copy-Item -LiteralPath (Join-Path $repoRoot $file) -Destination $outputPath
    }
} finally {
    # This directory and its children were created by this invocation.
    $workspace.Delete($true)
}
