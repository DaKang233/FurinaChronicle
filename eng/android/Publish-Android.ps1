# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [Parameter(Mandatory)][ValidateSet('test', 'development', 'production')][string] $Channel,
    [string] $ExpectedProductionSignerSha256 = $env:ANDROID_PRODUCTION_SIGNER_SHA256,
    [switch] $Arm64
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$Channel = $Channel.ToLowerInvariant()
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $repoRoot 'src/FurinaChronicle.App/FurinaChronicle.App.csproj'
$applicationId, $title, $fileName = switch ($Channel) {
    'test' { 'com.dakang233.furinachronicle.ci', 'FurinaChronicle CI Test', 'FurinaChronicle-Android-CI-Test.apk' }
    'development' { 'com.dakang233.furinachronicle.dev', 'FurinaChronicle Dev', 'FurinaChronicle-Android-Dev.apk' }
    'production' { 'com.dakang233.furinachronicle.app', 'FurinaChronicle', 'FurinaChronicle-android.apk' }
}
$requireArm64 = $Channel -ne 'test' -or $Arm64

$signingInputs = @($env:ANDROID_KEYSTORE_BASE64, $env:ANDROID_KEY_ALIAS,
    $env:ANDROID_KEY_PASSWORD, $env:ANDROID_STORE_PASSWORD)
$configured = @($signingInputs | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
if ($Channel -eq 'test') {
    if ($configured) { throw 'The CI test channel must not receive release signing inputs.' }
} elseif ($configured -ne 4) {
    throw "Configure all four Android signing inputs for the $Channel channel. No test APK will be substituted."
}
if ($Channel -eq 'production' -and $ExpectedProductionSignerSha256 -notmatch '\A[0-9a-fA-F]{64}\z') {
    throw 'Configure ANDROID_PRODUCTION_SIGNER_SHA256 with the trusted production certificate SHA-256 (64 hex digits).'
}

$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $outputPath) -and
    (!(Test-Path -LiteralPath $outputPath -PathType Container) -or
     (Get-ChildItem -LiteralPath $outputPath -Force | Select-Object -First 1))) {
    throw 'Use a new or empty Android artifact output directory; it must not contain files from any previous build.'
}
$tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$workspace = [IO.Directory]::CreateDirectory((Join-Path $tempRoot ('fc-android-' + [guid]::NewGuid().ToString('N'))))
$apkDirectory = $workspace.CreateSubdirectory('publish')
$keyStorePath = Join-Path $workspace.FullName 'signing.p12'

try {
    $version = (& dotnet msbuild $project -nologo '-p:TargetFramework=net10.0-android' '-p:Configuration=Release' `
        '-p:FurinaRequireReliableVersion=true' '-t:ResolveFurinaVersion' `
        '-getProperty:ApplicationDisplayVersion,ApplicationVersion,FurinaResolvedDirty' | Out-String | ConvertFrom-Json).Properties
    $commit = & git -C $repoRoot rev-parse HEAD
    $publishArguments = @(
        'publish', $project,
        '--framework', 'net10.0-android',
        '--configuration', 'Release',
        '--artifacts-path', (Join-Path $workspace.FullName 'build'),
        '--output', $apkDirectory.FullName,
        "-p:AndroidSdkDirectory=$env:ANDROID_SDK_ROOT",
        "-p:JavaSdkDirectory=$env:JAVA_HOME",
        '-p:AndroidPackageFormats=apk',
        '-p:EmbedAssembliesIntoApk=true',
        '-p:FurinaRequireReliableVersion=true',
        "-p:ApplicationId=$applicationId",
        "-p:ApplicationTitle=$title"
    )
    if ($Channel -eq 'test') {
        # Let the Android workload generate a disposable SDK debug keystore for this invocation.
        $publishArguments += @('-p:AndroidKeyStore=false', "-p:_ApkDebugKeyStore=$keyStorePath")
    } else {
        [IO.File]::WriteAllBytes($keyStorePath, [Convert]::FromBase64String($env:ANDROID_KEYSTORE_BASE64))
        $publishArguments += @(
            '-p:AndroidKeyStore=true',
            "-p:AndroidSigningKeyStore=$keyStorePath",
            "-p:AndroidSigningKeyAlias=$env:ANDROID_KEY_ALIAS",
            '-p:AndroidSigningKeyPass=env:ANDROID_KEY_PASSWORD',
            '-p:AndroidSigningStorePass=env:ANDROID_STORE_PASSWORD'
        )
    }
    if ($requireArm64) {
        $publishArguments += @('--runtime', 'android-arm64')
    }
    & dotnet @publishArguments
    $apks = @(Get-ChildItem -LiteralPath $apkDirectory.FullName -File -Filter '*-Signed.apk')
    if ($apks.Count -ne 1) { throw "Expected one signed APK, found $($apks.Count)." }
    $apk = $apks[0]
    $info = & "$PSScriptRoot/Get-AndroidApkInfo.ps1" -ApkPath $apk.FullName
    if ($info.PackageName -cne $applicationId -or $info.ApplicationLabel -cne $title -or
        !$info.LauncherLabelsComplete -or !$info.LauncherLabels.Count -or @($info.LauncherLabels -cne $title).Count) {
        throw "The APK must use the $Channel package ID $applicationId and application/launcher label '$title'."
    }
    if ($info.VersionName -cne $version.ApplicationDisplayVersion -or $info.VersionCode -ne [int]$version.ApplicationVersion) {
        throw 'The packaged Android version does not match the version resolved by the repository.'
    }
    if ($requireArm64 -and ($info.Abis.Count -ne 1 -or $info.Abis[0] -cne 'arm64-v8a')) {
        throw 'The APK must contain only arm64-v8a native libraries.'
    }
    if ($Channel -eq 'production' -and $info.SignerSha256 -ine $ExpectedProductionSignerSha256) {
        throw 'The signed APK does not match the trusted production certificate SHA-256.'
    }

    $null = [IO.Directory]::CreateDirectory($outputPath)
    Copy-Item -LiteralPath $apk.FullName -Destination (Join-Path $outputPath $fileName)
    "$($info.Sha256)  $fileName" | Set-Content -LiteralPath (Join-Path $outputPath 'SHA256SUMS.txt') -Encoding utf8NoBOM
    [ordered]@{
        channel = $Channel
        commit = $commit
        source_dirty = $version.FurinaResolvedDirty -eq 'true'
        package_name = $info.PackageName
        application_label = $info.ApplicationLabel
        version_name = $info.VersionName
        version_code = $info.VersionCode
        min_sdk = $info.MinSdk
        abi = ($info.Abis -join ',')
        sha256 = $info.Sha256
        signer_sha256 = $info.SignerSha256
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outputPath 'BUILD-INFO.json') -Encoding utf8NoBOM
    foreach ($file in 'README.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
        Copy-Item -LiteralPath (Join-Path $repoRoot $file) -Destination $outputPath
    }
    Write-Output "Android $Channel APK: $($info.PackageName) '$($info.ApplicationLabel)' $($info.VersionName) ($($info.VersionCode)); $($info.Abis -join ', ')"
    Write-Output "APK signer SHA-256: $($info.SignerSha256)"
} finally {
    # This directory and its children were created by this invocation.
    $workspace.Delete($true)
}
