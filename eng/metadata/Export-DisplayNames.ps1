# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $SnapMetadata,
    [string] $Revision = '2aec6530c1ea4975df06b0034af1f674aaa6d5c7',
    [string] $OutputPath = (Join-Path $PSScriptRoot '../../src/FurinaChronicle.Infrastructure/Metadata/Assets/genshin-display-names.v1.json')
)
$ErrorActionPreference = 'Stop'
if ($Revision -notmatch '^[0-9a-f]{40}$') { throw 'Use an exact Snap.Metadata commit.' }

function Read-SnapJson([string] $Path) {
    $data = git -C $SnapMetadata show "$($Revision):$Path"
    if ($LASTEXITCODE) { throw "Cannot read $Path at $Revision" }
    $data | ConvertFrom-Json
}

$catalog = [ordered]@{ Character = @{}; Weapon = @{}; Artifact = @{}; ArtifactSet = @{} }
function Add-DisplayName([string] $Kind, [int] $Id, [string] $Name) {
    if ($Id -le 0 -or [string]::IsNullOrWhiteSpace($Name)) { throw "Missing $Kind name for $Id in $locale" }
    if ($locale -eq 'chs') { $catalog[$Kind][$Id] = [ordered]@{} }
    $names = $catalog[$Kind][$Id]
    if ($null -eq $names -or !$seen.Add("$Kind/$Id")) { throw "Unmatched or duplicate $Kind ID $Id in $locale" }
    $names[$locale] = $Name.Trim()
}

foreach ($locale in 'chs','en') {
    $seen = [Collections.Generic.HashSet[string]]::new()
    $root = "Genshin/$($locale.ToUpperInvariant())"
    $avatars = git -C $SnapMetadata ls-tree -r --name-only $Revision "$root/Avatar"
    if ($LASTEXITCODE -or !$avatars) { throw "No avatars in $root" }
    foreach ($path in $avatars) {
        $row = Read-SnapJson $path
        if ($path -cne "$root/Avatar/$($row.Id).json") { throw "Inconsistent avatar ID in $path" }
        Add-DisplayName Character $row.Id $row.Name
    }
    foreach ($row in (Read-SnapJson "$root/Weapon.json")) {
        if ($locale -eq 'en' -and $row.Id -in 12505,15504,15505 -and !$catalog.Weapon.ContainsKey([int]$row.Id)) { continue }
        Add-DisplayName Weapon $row.Id $row.Name
    }
    foreach ($row in (Read-SnapJson "$root/Reliquary.json")) {
        foreach ($id in $row.Ids) { Add-DisplayName Artifact $id $row.Name }
    }
    foreach ($row in (Read-SnapJson "$root/ReliquarySet.json")) {
        if ($row.SetId -eq 15000 -and !$row.Name) { continue }
        Add-DisplayName ArtifactSet $row.SetId $row.Name
    }
}

$lines = foreach ($kind in $catalog.Keys) {
    $entries = $catalog[$kind]
    if (!$entries.Count) { throw "Empty $kind catalog" }
    $groups = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    foreach ($id in ($entries.Keys | Sort-Object)) {
        $names = $entries[$id]
        if (!$names.chs -or !$names.en) { throw "Incomplete $kind ID $id" }
        $key = $names | ConvertTo-Json -Compress
        if (!$groups.Contains($key)) { $groups[$key] = [Collections.Generic.List[int]]::new() }
        $groups[$key].Add($id)
    }
    foreach ($ids in $groups.Values) {
        '    ' + ([ordered]@{ Kind = $kind; Ids = $ids; Names = $entries[$ids[0]] } | ConvertTo-Json -Compress -Depth 4)
    }
    Write-Host "$kind $($entries.Count)"
}
$header = @(
    '{'
    '  "Version": 1,'
    '  "Source": "Snap.Metadata/Genshin/{CHS,EN}/{Avatar/*.json,Weapon.json,Reliquary.json,ReliquarySet.json}",'
    ('  "Revision": "' + $Revision + '",')
    '  "License": "MIT",'
    '  "Entries": ['
)
$target = [IO.Path]::GetFullPath($OutputPath)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
[IO.File]::WriteAllText($target, ($header -join "`n") + "`n" + ($lines -join ",`n") + "`n  ]`n}`n",
    [Text.UTF8Encoding]::new($false))
