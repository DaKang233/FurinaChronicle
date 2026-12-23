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
        $tools = Join-Path $env:ANDROID_SDK_ROOT 'build-tools/36.0.0'
        if (!(Test-Path -LiteralPath (Join-Path $tools 'apksigner.bat')) -or
            !(Test-Path -LiteralPath (Join-Path $tools 'aapt.exe'))) {
            throw 'Android SDK Build Tools 36.0.0 are required to validate the APK.'
        }
        $signing = (& (Join-Path $tools 'apksigner.bat') verify --print-certs $apk.FullName) -join "`n"
        $badging = (& (Join-Path $tools 'aapt.exe') dump badging $apk.FullName) -join "`n"
        $packageLine = [regex]::Match($badging, '(?m)^package:[^\r\n]*').Value
        $package = [regex]::Match($packageLine, "\bname='([^']+)'")
        $versionCode = [regex]::Match($packageLine, "\bversionCode='([0-9]+)'")
        $versionName = [regex]::Match($packageLine, "\bversionName='([^']+)'")
        $minSdk = [regex]::Match($badging, "(?m)^sdkVersion:\s*'([0-9]+)'")
        $signer = [regex]::Match($signing, "(?im)^Signer #1 certificate SHA-256 digest:\s*([0-9a-f]{64})\b")

        # Inspect packaged libraries directly since aapt's native-code line differs across SDK versions.
        $archive = [IO.Compression.ZipFile]::OpenRead($apk.FullName)
        try {
            $abis = @($archive.Entries | ForEach-Object {
                if ($_.FullName -cmatch '^lib/([^/]+)/[^/]+\.so$') { $Matches[1] }
            } | Sort-Object -Unique)
        } finally {
            $archive.Dispose()
        }
        Write-Output "APK manifest: $packageLine"
        Write-Output "APK native libraries: $($abis -join ', ')"
        if ($package.Groups[1].Value -cne 'com.companyname.furinachronicle.dev' -or
            !$versionCode.Success -or !$versionName.Success) {
            throw 'The APK manifest did not report the expected package ID and version.'
        }
        if ($abis.Count -ne 1 -or $abis[0] -cne 'arm64-v8a') {
            throw 'The APK must contain only arm64-v8a native libraries.'
        }
        if (!$minSdk.Success) { throw 'The APK manifest did not report the minimum SDK.' }
        if (!$signer.Success) { throw 'The APK signature check did not report the signer SHA-256 digest.' }

        [ordered]@{
            commit = (& git -C $repoRoot rev-parse HEAD)
            version_name = $versionName.Groups[1].Value
            version_code = [int]$versionCode.Groups[1].Value
            min_sdk = [int]$minSdk.Groups[1].Value
            abi = 'arm64-v8a'
            sha256 = $hash
            signer_sha256 = $signer.Groups[1].Value.ToLowerInvariant()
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
