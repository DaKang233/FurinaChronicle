# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.0
# Input directories are clean local checkouts of Snap.Metadata and dvaJi/genshin-data.
# After refreshing, compare the pinned revisions, counts and third-party notices.
[CmdletBinding(DefaultParameterSetName = 'Full')]
param(
    [Parameter(Mandatory)][string] $SnapMetadata,
    [Parameter(Mandatory, ParameterSetName = 'Full')][string] $GenshinData,
    [Parameter(Mandatory, ParameterSetName = 'Pinned')][switch] $RefreshTranslations,
    [Parameter(Mandatory)][string] $OutputPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-CatalogRevision([string] $Root, [string] $Path) {
    $revision = git -C $Root rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot identify revision of $Root." }
    $changes = git -C $Root status --porcelain -- $Path
    if ($LASTEXITCODE -ne 0 -or $changes) { throw "Cannot verify clean source in $Root/$Path." }
    return $revision
}

function Read-SnapRows([string] $Path) {
    $json = git -C $SnapMetadata show "$($snapRevision):$Path"
    if ($LASTEXITCODE -ne 0) { throw "Cannot read $Path at $snapRevision." }
    $json | ConvertFrom-Json
}

function Get-EnglishIndex([string] $File) {
    $index = @{}
    foreach ($row in Read-SnapRows "Genshin/EN/$File") {
        $index.Add($row.Id, $row)
    }
    return $index
}

$snap = 'Genshin/CHS'
$flags = 'src/data/chinese-simplified/achievements'
$hidden = @{}
if ($RefreshTranslations) {
    $previous = Get-Content -LiteralPath $OutputPath -Raw | ConvertFrom-Json
    if ($previous.Sources.'Snap.Metadata' -notmatch '/tree/([a-f0-9]{40})/Genshin/CHS$') {
        throw 'Missing pinned Snap.Metadata revision.'
    }
    $snapRevision = $Matches[1]
    if ($previous.Sources.'Genshin Data (hidden flags by ID)' -notmatch '/tree/([a-f0-9]{40})/src/data/chinese-simplified/achievements$') {
        throw 'Missing pinned Genshin Data revision.'
    }
    $dataRevision = $Matches[1]
    foreach ($entry in $previous.Achievements) { $hidden.Add($entry.Id, $entry.IsHidden) }
} else {
    $snapRevision = Get-CatalogRevision $SnapMetadata $snap
    $dataRevision = Get-CatalogRevision $GenshinData $flags
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $GenshinData $flags) -File -Filter '*.json') {
        $group = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
        foreach ($entry in $group.achievements) {
            if ($entry.hidden -isnot [bool]) { throw "Invalid hidden flag for $($entry.id)." }
            $hidden.Add($entry.id, $entry.hidden)
        }
    }
}
if (!$hidden.Count) { throw 'No hidden flags found.' }

$groups = Read-SnapRows "$snap/AchievementGoal.json"
$englishGroups = Get-EnglishIndex 'AchievementGoal.json'
$series = foreach ($group in $groups) {
    $translation = $englishGroups[$group.Id]
    if (!$translation -or [string]::IsNullOrWhiteSpace($translation.Name) -or [string]::IsNullOrWhiteSpace($group.Name)) {
        throw "Missing series title for $($group.Id)."
    }
    $englishGroups.Remove($group.Id)
    [ordered]@{
        Id = $group.Id
        Name = $group.Name
        Order = $group.Order
        Icon = $group.Icon
        RewardItemId = if ($group.FinishReward.Id) { $group.FinishReward.Id }
        RewardCount = if ($group.FinishReward.Count) { $group.FinishReward.Count }
        LocalizedNames = @{ en = $translation.Name }
    } | ConvertTo-Json -Compress
}

$items = Read-SnapRows "$snap/Achievement.json"
$englishItems = Get-EnglishIndex 'Achievement.json'
$rows = foreach ($item in $items) {
    if ($item.FinishReward.Id -ne 201) { throw "Unexpected achievement currency for $($item.Id)." }
    if ($RefreshTranslations -and !$hidden.ContainsKey($item.Id)) { throw "Missing pinned achievement $($item.Id)." }
    $translation = $englishItems[$item.Id]
    if (!$translation -or $translation.Goal -ne $item.Goal -or
        [string]::IsNullOrWhiteSpace($item.Title) -or [string]::IsNullOrWhiteSpace($item.Description) -or
        [string]::IsNullOrWhiteSpace($translation.Title) -or [string]::IsNullOrWhiteSpace($translation.Description)) {
        throw "Missing or inconsistent achievement translation for $($item.Id)."
    }
    $englishItems.Remove($item.Id)
    # A missing flag remains null. Group 0 and the watcher's lifecycle cannot imply visibility.
    [ordered]@{
        Id = $item.Id
        SeriesId = $item.Goal
        Order = $item.Order
        Name = $item.Title
        Description = $item.Description
        Target = $item.Progress
        Primogems = $item.FinishReward.Count
        IsHidden = $hidden[$item.Id]
        PreviousId = if ($item.PreviousId) { $item.PreviousId }
        Version = $item.Version
        IsDailyQuest = $item.IsDailyQuest
        LocalizedNames = @{ en = $translation.Title }
        LocalizedDescriptions = @{ en = $translation.Description }
    } | ConvertTo-Json -Compress
}
if ($englishGroups.Count -or $englishItems.Count) {
    throw 'English achievement catalog contains unmatched IDs.'
}
if ($RefreshTranslations -and ($previous.Series.Count -ne $series.Count -or $hidden.Count -ne $rows.Count)) {
    throw 'Pinned revision does not match the existing catalog.'
}

$json = @"
{
  "Sources": {
    "Snap.Metadata": "https://github.com/SnapHutaoRemasteringProject/Snap.Metadata/tree/$snapRevision/$snap",
    "Snap.Metadata (en)": "https://github.com/SnapHutaoRemasteringProject/Snap.Metadata/tree/$snapRevision/Genshin/EN",
    "Genshin Data (hidden flags by ID)": "https://github.com/dvaJi/genshin-data/tree/$dataRevision/$flags"
  },
  "Series": [
    $($series -join ",`n    ")
  ],
  "Achievements": [
    $($rows -join ",`n    ")
  ]
}
"@
[IO.File]::WriteAllText($OutputPath, "$json`n")
