# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrWhiteSpace()][string] $ApkPath,
    [string] $AndroidSdkDirectory = $env:ANDROID_SDK_ROOT
)

$ErrorActionPreference = 'Stop'

function Invoke-AndroidTool([string] $Executable, [string[]] $Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        $diagnostics = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $details = $diagnostics.GetAwaiter().GetResult().Trim()
        if ($process.ExitCode -ne 0) {
            throw "Android SDK tool '$(Split-Path -Leaf $Executable)' failed (exit $($process.ExitCode)). $details"
        }
        $output.GetAwaiter().GetResult() -replace "`r`n", "`n"
    } finally {
        $process.Dispose()
    }
}

function Read-AaptXmlTree([string] $Text) {
    # aapt indents each element and its attributes; attribute IDs avoid depending
    # on the namespace prefix used by the manifest author.
    $stack = [Collections.Generic.Stack[object]]::new()
    $root = $null
    foreach ($line in ($Text -split "`n")) {
        if ($line -cmatch '^( +)E: (\S+) \(line=\d+\)$') {
            $node = [pscustomobject]@{
                Indent = $Matches[1].Length
                Tag = $Matches[2]
                Attributes = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
                Children = [Collections.Generic.List[object]]::new()
            }
            while ($stack.Count -and $stack.Peek().Indent -ge $node.Indent) { [void] $stack.Pop() }
            if ($stack.Count) { $stack.Peek().Children.Add($node) }
            elseif ($null -eq $root) { $root = $node }
            else { throw 'Expected a single root in the APK manifest.' }
            $stack.Push($node)
        } elseif ($stack.Count -and $line -cmatch '^ +A: ([^=(]+)(?:\((0x[0-9a-f]+)\))?=(.*)$') {
            $key = if ($Matches.ContainsKey(2)) { $Matches[2] } else { $Matches[1] }
            $stack.Peek().Attributes.Add($key, $Matches[3])
        }
    }
    $root
}

function Get-LiteralAttribute($Node, [string] $Id) {
    $attribute = $null
    if ($Node.Attributes.TryGetValue($Id, [ref] $attribute) -and
        $attribute -cmatch '^"(.*)" \(Raw: ".*"\)$') {
        $Matches[1]
    }
}

if ([string]::IsNullOrWhiteSpace($AndroidSdkDirectory)) {
    throw 'Provide -AndroidSdkDirectory or set ANDROID_SDK_ROOT.'
}
$apk = Get-Item -LiteralPath $ApkPath
if ($apk -isnot [IO.FileInfo]) { throw 'ApkPath must be a file.' }
$sdk = Get-Item -LiteralPath $AndroidSdkDirectory
if ($sdk -isnot [IO.DirectoryInfo]) { throw 'AndroidSdkDirectory must be a directory.' }
$tools = Join-Path $sdk.FullName 'build-tools/36.0.0'
$aapt = Join-Path $tools ($IsWindows ? 'aapt.exe' : 'aapt')
# Run the SDK apksigner JAR directly, just like the SDK wrapper does, so
# Windows cmd.exe cannot reinterpret literal APK paths containing shell characters.
$apkSigner = Join-Path $tools 'lib/apksigner.jar'
if (!(Test-Path -LiteralPath $aapt -PathType Leaf) -or !(Test-Path -LiteralPath $apkSigner -PathType Leaf)) {
    throw 'Android SDK Build Tools 36.0.0 (aapt and apksigner) are required.'
}
$javaName = $IsWindows ? 'java.exe' : 'java'
$java = if ([string]::IsNullOrWhiteSpace($env:JAVA_HOME)) {
    (Get-Command $javaName -CommandType Application -TotalCount 1).Source
} else {
    Join-Path $env:JAVA_HOME "bin/$javaName"
}

# Keep the file open read-only while all tools inspect it; on Windows this
# prevents a concurrent writer or replacement between verification and hashing.
$readLock = [IO.File]::Open($apk.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
try {
    $signing = Invoke-AndroidTool $java @('-Dfile.encoding=UTF-8', '-jar', $apkSigner,
        'verify', '--verbose', '--print-certs', '--in', $apk.FullName)
    $signerCount = [regex]::Matches($signing, '(?m)^Number of signers: ([0-9]+)$')
    $signers = [regex]::Matches($signing, '(?m)^Signer #([0-9]+) certificate SHA-256 digest: ([0-9a-fA-F]{64})$')
    if ($signerCount.Count -ne 1 -or $signerCount[0].Groups[1].Value -cne '1' -or
        $signers.Count -ne 1 -or $signers[0].Groups[1].Value -cne '1') {
        throw 'The APK must have exactly one verified signer with a SHA-256 certificate digest.'
    }

    $badging = Invoke-AndroidTool $aapt @('dump', 'badging', $apk.FullName)
    $package = [regex]::Match($badging, "(?m)^package: name='([^']+)' versionCode='([0-9]+)' versionName='(.+?)'(?= [A-Za-z][A-Za-z0-9]*='|$)")
    $minSdk = [regex]::Match($badging, "(?m)^sdkVersion:'([0-9]+)'$")
    $versionCode = 0
    $minSdkLevel = 0
    if (!$package.Success -or ![int]::TryParse($package.Groups[2].Value, [ref] $versionCode) -or
        !$minSdk.Success -or ![int]::TryParse($minSdk.Groups[1].Value, [ref] $minSdkLevel) -or $minSdkLevel -lt 1) {
        throw 'APK badging did not report a package name, version name, integer version code and minimum SDK.'
    }

    $manifest = Read-AaptXmlTree (Invoke-AndroidTool $aapt @('dump', 'xmltree', $apk.FullName, 'AndroidManifest.xml'))
    $applications = @($manifest.Children | Where-Object Tag -CEQ 'application')
    if ($manifest.Tag -cne 'manifest' -or $applications.Count -ne 1) {
        throw 'Expected one application element in the APK manifest.'
    }
    $application = $applications[0]
    $labelId = '0x01010001'
    $nameId = '0x01010003'
    $applicationLabel = Get-LiteralAttribute $application $labelId
    if ($null -eq $applicationLabel) {
        $label = [regex]::Matches($badging, "(?m)^application-label:'(.*)'$")
        if ($label.Count -gt 1) { throw 'APK badging reported multiple default application labels.' }
        $applicationLabel = if ($label.Count -eq 1) { $label[0].Groups[1].Value } else { '' }
    }

    $launcherLabels = [Collections.Generic.List[string]]::new()
    $launcherLabelsComplete = $true
    $launchables = [regex]::Matches($badging, "(?m)^launchable-activity: name='([^']+)' +label='(.*)' icon='")
    foreach ($activity in ($application.Children | Where-Object { $_.Tag -cin @('activity', 'activity-alias') })) {
        $filters = @($activity.Children | Where-Object Tag -CEQ 'intent-filter' | Where-Object {
            ($_.Children | Where-Object { $_.Tag -ceq 'action' -and (Get-LiteralAttribute $_ $nameId) -ceq 'android.intent.action.MAIN' }) -and
            ($_.Children | Where-Object { $_.Tag -ceq 'category' -and (Get-LiteralAttribute $_ $nameId) -ceq 'android.intent.category.LAUNCHER' })
        })
        if (!$filters.Count) { continue }
        # Badging omits activity aliases and does not resolve filter overrides.
        # Surface incomplete evidence instead of treating an unknown label as inherited.
        if ($activity.Tag -ceq 'activity-alias' -or ($filters | Where-Object { $_.Attributes.ContainsKey($labelId) })) {
            $launcherLabelsComplete = $false
            continue
        }
        if (!$activity.Attributes.ContainsKey($labelId)) {
            $launcherLabels.Add($applicationLabel)
            continue
        }
        $activityLabel = Get-LiteralAttribute $activity $labelId
        if ($null -eq $activityLabel) {
            $name = Get-LiteralAttribute $activity $nameId
            if (!$name) { $launcherLabelsComplete = $false; continue }
            if ($name.StartsWith('.')) { $name = $package.Groups[1].Value + $name }
            elseif (!$name.Contains('.')) { $name = "$($package.Groups[1].Value).$name" }
            $activityBadging = @($launchables | Where-Object { $_.Groups[1].Value -ceq $name })
            if ($activityBadging.Count -ne 1 -or $activityBadging[0].Groups[2].Value -ceq '') {
                $launcherLabelsComplete = $false
                continue
            }
            $activityLabel = $activityBadging[0].Groups[2].Value
        }
        $launcherLabels.Add($activityLabel)
    }

    $archive = [IO.Compression.ZipFile]::OpenRead($apk.FullName)
    try {
        $abiSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -cmatch '\Alib/([^/]+)/[^/]+\.so\z') {
                if ($entry.Length -le 0) { throw 'APK contains an empty native library entry.' }
                [void] $abiSet.Add($Matches[1])
            }
        }
        [string[]] $abis = @($abiSet)
        [Array]::Sort($abis, [StringComparer]::Ordinal)
    } finally {
        $archive.Dispose()
    }
    if (!$abis.Count) { throw 'APK has no native libraries in lib/<abi>/.' }

    [pscustomobject]@{
        PackageName = $package.Groups[1].Value
        ApplicationLabel = $applicationLabel
        VersionName = $package.Groups[3].Value
        VersionCode = $versionCode
        MinSdk = $minSdkLevel
        Abis = $abis
        Sha256 = (Get-FileHash -InputStream $readLock -Algorithm SHA256).Hash.ToLowerInvariant()
        SignerSha256 = $signers[0].Groups[2].Value.ToLowerInvariant()
        LauncherLabels = $launcherLabels.ToArray()
        LauncherLabelsComplete = $launcherLabelsComplete
    }
} finally {
    $readLock.Dispose()
}
