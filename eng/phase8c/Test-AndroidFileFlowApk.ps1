# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ApkPath,
    [Parameter(Mandatory)][string] $AndroidSdkDirectory,
    [Parameter(Mandatory)][string] $BuildToolsVersion,
    [ValidateSet('Validation', 'Default')][string] $Mode = 'Validation'
)

$ErrorActionPreference = 'Stop'
$apk = (Resolve-Path -LiteralPath $ApkPath).ProviderPath
$sdk = (Resolve-Path -LiteralPath $AndroidSdkDirectory).ProviderPath
$buildTools = Join-Path $sdk "build-tools/$BuildToolsVersion"
$aapt2 = Join-Path $buildTools 'aapt2.exe'
$signer = Join-Path $buildTools 'apksigner.bat'
$analyzer = Join-Path $sdk 'cmdline-tools/latest/bin/apkanalyzer.bat'
$android = 'http://schemas.android.com/apk/res/android'
$ruleName = 'phase8c_no_data_transfer'
$validation = $Mode -eq 'Validation'
$package = if ($validation) { 'com.companyname.furinachronicle.validation.phase8c6' } else { 'com.dakang233.furinachronicle.app' }

function Invoke-AndroidTool([string] $Path, [string[]] $Arguments) {
    $lines = & $Path @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Path) failed with exit code $LASTEXITCODE." }
    $lines -join "`n"
}

[xml] $manifest = Invoke-AndroidTool $analyzer @('manifest', 'print', $apk)
$application = $manifest.DocumentElement.SelectSingleNode('application')
if ($manifest.DocumentElement.GetAttribute('package') -cne $package) {
    throw "APK does not have the expected $Mode package ID ($package)."
}
$allowBackup = $application.GetAttribute('allowBackup', $android)
$fullBackupContent = $application.GetAttribute('fullBackupContent', $android)
$rulesRef = $application.GetAttribute('dataExtractionRules', $android)
$resources = Invoke-AndroidTool $aapt2 @('dump', 'resources', $apk)
$ruleEntry = [regex]::Match($resources, "(?m)^\s+resource (0x[0-9a-f]+) xml/$ruleName\s*$")

if ($validation) {
    if ($allowBackup -cne 'false' -or $fullBackupContent -cne 'false' -or
        !$ruleEntry.Success -or $rulesRef -cne "@ref/$($ruleEntry.Groups[1].Value)") {
        throw 'Validation APK does not disable backup and reference its exclusion rules.'
    }

    [xml] $rules = Invoke-AndroidTool $analyzer @('resources', 'xml', '--file', "/res/xml/$ruleName.xml", $apk)
    $domains = @('root', 'file', 'database', 'sharedpref', 'external', 'device_root',
        'device_file', 'device_database', 'device_sharedpref')
    foreach ($modeName in 'cloud-backup', 'device-transfer') {
        $sections = $rules.SelectNodes("/data-extraction-rules/$modeName")
        if ($sections.Count -ne 1) { throw "Expected one $modeName section." }
        $entries = @($sections.Item(0).SelectNodes('*'))
        $actual = @($entries | ForEach-Object { $_.GetAttribute('domain') })
        if ($entries.Count -ne $domains.Count -or
            (Compare-Object $domains $actual -CaseSensitive) -or
            ($entries | Where-Object { $_.Name -cne 'exclude' -or $_.GetAttribute('path') -cne '.' })) {
            throw "$modeName must exclude every documented data domain at its root."
        }
    }
} elseif ($allowBackup -cne 'true' -or $fullBackupContent -or $rulesRef -or $ruleEntry.Success) {
    throw 'Default APK backup policy or resource table differs from the expected default.'
}

$badging = Invoke-AndroidTool $aapt2 @('dump', 'badging', $apk)
$abi = [regex]::Match($badging, "(?m)^native-code: (.+)$")
if (!$abi.Success) { throw 'Could not identify the APK ABI.' }
$signing = Invoke-AndroidTool $signer @('verify', '--print-certs', $apk)
$certificate = [regex]::Match($signing, '(?m)^Signer #1 certificate DN: (.+)$')
$certificateSha256 = [regex]::Match($signing, '(?m)^Signer #1 certificate SHA-256 digest: ([0-9a-f]+)$')
if (!$certificate.Success -or !$certificateSha256.Success) { throw 'Could not identify the APK signer.' }

[pscustomobject]@{
    Mode = $Mode
    Package = $package
    VersionName = $manifest.DocumentElement.GetAttribute('versionName', $android)
    VersionCode = $manifest.DocumentElement.GetAttribute('versionCode', $android)
    Abi = @([regex]::Matches($abi.Groups[1].Value, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })
    AllowBackup = $allowBackup
    FullBackupContent = $fullBackupContent
    DataExtractionRules = $rulesRef
    Certificate = $certificate.Groups[1].Value
    CertificateSha256 = $certificateSha256.Groups[1].Value
    ApkSha256 = (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash
    ApkPath = $apk
}
