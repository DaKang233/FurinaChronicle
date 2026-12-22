# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.0
# Read all locales from one Git object, independently of the current working tree.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $SnapMetadata,
    [string] $Revision = '2aec6530c1ea4975df06b0034af1f674aaa6d5c7',
    [string] $OutputPath = (Join-Path $PSScriptRoot '../../src/FurinaChronicle.Infrastructure/Gacha/Metadata/Assets/genshin-ode-items.v1.json')
)
$ErrorActionPreference = 'Stop'
if ($Revision -notmatch '^[0-9a-f]{40}$') { throw 'Use an exact Snap.Metadata commit.' }

$items = [ordered]@{}
foreach ($locale in 'CHS','CHT','DE','EN','ES','FR','ID','IT','JP','KR','PT','RU','TH','TR','VI') {
    $data = git -C $SnapMetadata show "$($Revision):Genshin/$locale/BeyondItem.json"
    if ($LASTEXITCODE) { throw "Missing $locale/BeyondItem.json" }
    $seen = [Collections.Generic.HashSet[int]]::new()
    foreach ($row in ($data | ConvertFrom-Json)) {
        if (!$seen.Add($row.Id)) { throw "Duplicate item $($row.Id) in $locale" }
        if ([string]::IsNullOrWhiteSpace($row.Name) -or $row.RankLevel -lt 2) { continue }
        $key = [string]$row.Id
        if ($locale -eq 'CHS') {
            if ($row.RankLevel -gt 5 -or $key -notmatch '^[0-9]{6}$' -or
                $row.Icon -notmatch '^[A-Za-z0-9_]+$') { throw "Malformed item $key" }
            $items[$key] = [ordered]@{
                Id = $row.Id; Type = $row.Type; RankLevel = $row.RankLevel
                Icon = $row.Icon; Names = [ordered]@{}
            }
        }
        if ($items.Contains($key)) {
            $item = $items[$key]
            if ($item.RankLevel -ne $row.RankLevel -or $item.Type -ne $row.Type) {
                throw "Inconsistent item $key in $locale"
            }
            $item.Names[$locale.ToLowerInvariant()] = $row.Name.Trim()
        }
    }
}

$lines = foreach ($item in $items.Values | Sort-Object { $_.Id }) { '    ' + ($item | ConvertTo-Json -Compress -Depth 4) }
$header = @(
    '{'
    '  "Version": 1,'
    '  "Source": "Snap.Metadata/Genshin/*/BeyondItem.json",'
    "  `"Revision`": `"$Revision`","
    '  "License": "MIT",'
    "  `"Count`": $($items.Count),"
    '  "Items": ['
)
[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath),
    ($header -join "`n") + "`n" + ($lines -join ",`n") + "`n  ]`n}`n",
    [Text.UTF8Encoding]::new($false))
Write-Output "Exported $($items.Count) Miliastra items from $Revision."
