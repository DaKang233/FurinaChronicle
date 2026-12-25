# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = $env:GITHUB_REPOSITORY
$commit = $env:GITHUB_SHA
$tag = 'android-dev'
$title = 'FurinaChronicle Android 开发版'
$apk = 'FurinaChronicle-Android-Dev.apk'
$assetNames = @($apk, 'SHA256SUMS.txt', 'BUILD-INFO.json')

function Rename-ReleaseAsset([long] $AssetId, [string] $Name) {
    & gh api --silent --method PATCH "repos/$repo/releases/assets/$AssetId" -f "name=$Name"
}

function Read-DevelopmentTag {
    & gh api "repos/$repo/git/matching-refs/tags/$tag" |
        ConvertFrom-Json | Where-Object ref -CEQ "refs/tags/$tag"
}

function Update-DevelopmentTag {
    $currentTag = Read-DevelopmentTag
    if (!$currentTag -or $currentTag.object.type -cne 'commit') {
        throw 'Expected the Android development release to have a lightweight Git tag.'
    }
    if ($currentTag.object.sha -cne $commit) {
        & gh api --silent --method PATCH "repos/$repo/git/refs/tags/$tag" -f "sha=$commit" -F force=true
    }
}

$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
$info = Get-Content -LiteralPath (Join-Path $package 'BUILD-INFO.json') -Raw | ConvertFrom-Json
$digest = (Get-FileHash -LiteralPath (Join-Path $package $apk) -Algorithm SHA256).Hash.ToLowerInvariant()
$checksum = (Get-Content -LiteralPath (Join-Path $package 'SHA256SUMS.txt') -Raw).Trim()
if ($info.channel -cne 'development' -or $info.commit -cne $commit -or !$commit -or
    $info.package_name -cne 'com.dakang233.furinachronicle.dev' -or $info.abi -cne 'arm64-v8a' -or
    $info.sha256 -cne $digest -or $checksum -cne "$digest  $apk") {
    throw 'The downloaded artifact does not match the Android development build.'
}

$branch = (& gh api "repos/$repo" --jq .default_branch).Trim()
$head = (& gh api "repos/$repo/git/ref/heads/$branch" --jq .object.sha).Trim()
if ($commit -cne $head) {
    Write-Output 'A newer default-branch commit is available. The current development release stays in place.'
    return
}

$run = "$env:GITHUB_SERVER_URL/$repo/actions/runs/$env:GITHUB_RUN_ID"
$minimum = if ($info.min_sdk -eq 21) { 'Android 5.0' } else { "API $($info.min_sdk)" }
$notes = @"
[下载 $apk](https://github.com/$repo/releases/download/$tag/$apk)

版本 **$($info.version_name)** · 版本代码 $($info.version_code) · ARM64 · 最低 $minimum

开发版使用专用包名 com.dakang233.furinachronicle.dev，可与正式包同时安装。相同包名与签名的后续版本可覆盖安装。使用旧包名的用户请先在旧应用导出档案备份，再安装新版并恢复，核对档案后再卸载旧应用。

- [SHA-256 校验文件](https://github.com/$repo/releases/download/$tag/SHA256SUMS.txt)
- [构建信息](https://github.com/$repo/releases/download/$tag/BUILD-INFO.json)
- [源码提交](https://github.com/$repo/commit/$commit)
- [CI 构建记录]($run)

需要构建对应源码时，请使用上面的提交链接。
"@
$workspace = [IO.Directory]::CreateTempSubdirectory('fc-dev-release-')

try {
    $notesPath = Join-Path $workspace.FullName 'notes.md'
    $notes | Set-Content -LiteralPath $notesPath -Encoding utf8NoBOM
    $releaseId = & gh api --paginate "repos/$repo/releases?per_page=100" --jq ".[] | select(.tag_name == `"$tag`") | .id"
    $paths = $assetNames | ForEach-Object { Join-Path $package $_ }
    if (!$releaseId) {
        if (Read-DevelopmentTag) { throw 'The Android development tag exists without its managed release.' }
        & gh release create $tag @paths --repo $repo --title $title --prerelease --latest=false --target $commit --notes-file $notesPath
        Update-DevelopmentTag
        return
    }

    $release = & gh api "repos/$repo/releases/$releaseId" | ConvertFrom-Json
    if ($release.author.login -cne 'github-actions[bot]' -or !$release.prerelease -or $release.immutable) {
        throw 'The Android development channel requires a mutable prerelease owned by GitHub Actions.'
    }
    if ($release.draft) {
        # GitHub CLI may leave a draft if creation stopped before publishing.
        & gh release upload $tag @paths --repo $repo --clobber
        & gh release edit $tag --repo $repo --title $title --draft=false --prerelease --latest=false --target $commit --notes-file $notesPath
        Update-DevelopmentTag
        return
    }
    if ((Read-DevelopmentTag).object.type -cne 'commit') {
        throw 'Expected the Android development release to have a lightweight Git tag.'
    }
    if ($release.assets | Where-Object name -CEQ 'BUILD-INFO.json') {
        & gh release download $tag --repo $repo --pattern 'BUILD-INFO.json' --dir $workspace.FullName
        $previous = Get-Content -LiteralPath (Join-Path $workspace.FullName 'BUILD-INFO.json') -Raw | ConvertFrom-Json
        if ($previous.signer_sha256 -cne $info.signer_sha256 -or $previous.version_code -gt $info.version_code) {
            throw 'The published APK uses another signer or has a newer version code.'
        }
    }

    # Upload and verify the replacement files before changing the download names.
    $suffix = "$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
    $assets = foreach ($name in $assetNames) {
        $stage = "pending-$suffix-$name"
        $path = Join-Path $workspace.FullName $stage
        Copy-Item -LiteralPath (Join-Path $package $name) -Destination $path
        [pscustomobject]@{
            Name = $name
            Stage = $stage
            Path = $path
            Digest = 'sha256:' + (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $paths = $assets.Path
    & gh release upload $tag @paths --repo $repo
    $current = & gh api "repos/$repo/releases/$releaseId" | ConvertFrom-Json
    $replacement = @{}
    foreach ($asset in $assets) {
        $uploaded = $current.assets | Where-Object name -CEQ $asset.Stage
        if ($uploaded.state -cne 'uploaded' -or $uploaded.digest -cne $asset.Digest) {
            throw "Release asset integrity check failed for $($asset.Name)."
        }
        $replacement[$asset.Name] = $uploaded.id
    }

    $archived = @{}
    $activated = @{}
    try {
        foreach ($asset in $assets) {
            $old = $release.assets | Where-Object name -CEQ $asset.Name
            if ($old) {
                Rename-ReleaseAsset $old.id "previous-$suffix-$($asset.Name)"
                $archived[$asset.Name] = $old.id
            }
            Rename-ReleaseAsset $replacement[$asset.Name] $asset.Name
            $activated[$asset.Name] = $asset
        }
        & gh release edit $tag --repo $repo --title $title --prerelease --latest=false --notes-file $notesPath
    } catch {
        foreach ($asset in $activated.Values) {
            Rename-ReleaseAsset $replacement[$asset.Name] $asset.Stage
        }
        foreach ($name in $archived.Keys) {
            Rename-ReleaseAsset $archived[$name] $name
        }
        throw
    }

    foreach ($id in $archived.Values) {
        & gh api --silent --method DELETE "repos/$repo/releases/assets/$id"
    }
    Update-DevelopmentTag
} finally {
    $workspace.Delete($true)
}
