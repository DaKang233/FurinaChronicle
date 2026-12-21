# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.0
# Input directories are clean local checkouts of Snap.Metadata and dvaJi/genshin-data.
# After refreshing, compare the pinned revisions, counts and third-party notices.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $SnapMetadata,
    [Parameter(Mandatory)][string] $GenshinData,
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

$snap = 'Genshin/CHS'
$flags = 'src/data/chinese-simplified/achievements'
$snapRevision = Get-CatalogRevision $SnapMetadata $snap
$dataRevision = Get-CatalogRevision $GenshinData $flags
$hidden = @{}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $GenshinData $flags) -File -Filter '*.json') {
    $group = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
    foreach ($entry in $group.achievements) {
        if ($entry.hidden -isnot [bool]) { throw "Invalid hidden flag for $($entry.id)." }
        $hidden.Add($entry.id, $entry.hidden)
    }
}
if (!$hidden.Count) { throw 'No hidden flags found.' }

$groups = Get-Content -LiteralPath (Join-Path $SnapMetadata "$snap/AchievementGoal.json") -Raw | ConvertFrom-Json
$series = foreach ($group in $groups) {
    [ordered]@{
        Id = $group.Id
        Name = $group.Name
        Order = $group.Order
        Icon = $group.Icon
        RewardItemId = if ($group.FinishReward.Id) { $group.FinishReward.Id }
        RewardCount = if ($group.FinishReward.Count) { $group.FinishReward.Count }
    } | ConvertTo-Json -Compress
}

$items = Get-Content -LiteralPath (Join-Path $SnapMetadata "$snap/Achievement.json") -Raw | ConvertFrom-Json
$rows = foreach ($item in $items) {
    if ($item.FinishReward.Id -ne 201) { throw "Unexpected achievement currency for $($item.Id)." }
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
    } | ConvertTo-Json -Compress
}

$json = @"
{
  "Sources": {
    "Snap.Metadata": "https://github.com/SnapHutaoRemasteringProject/Snap.Metadata/tree/$snapRevision/$snap",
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
