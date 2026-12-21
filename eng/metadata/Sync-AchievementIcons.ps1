# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param([switch] $FetchMissing)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '../../src'
$catalog = Join-Path $root 'FurinaChronicle.Infrastructure/Achievements/Assets/achievement-catalog.json'
$directory = Join-Path $root 'FurinaChronicle.App/Resources/Images/AchievementSeries'
$series = (Get-Content -LiteralPath $catalog -Raw | ConvertFrom-Json).Series
if (!$series.Count) { throw 'Empty achievement series.' }

function Test-IconData([byte[]] $Bytes) {
    $Bytes.Length -ge 24 -and $Bytes.Length -le 524288 -and
        [BitConverter]::ToString($Bytes, 0, 8) -eq '89-50-4E-47-0D-0A-1A-0A'
}

if ($FetchMissing) { [void][IO.Directory]::CreateDirectory($directory) }
foreach ($key in $series.Icon | Sort-Object -Unique) {
    if ($key -cnotmatch '^UI_AchievementIcon_[A-Za-z0-9_]+$') { throw "Invalid icon key $key" }
    $path = Join-Path $directory ($key.ToLowerInvariant() + '.png')
    if (![IO.File]::Exists($path)) {
        if (!$FetchMissing) { throw "Missing $key. Use -FetchMissing to download new assets." }
        $reply = Invoke-WebRequest "https://static.snaphutaorp.org/static/raw/AchievementIcon/$key.png" -TimeoutSec 30
        if (!(Test-IconData $reply.Content)) { throw "Invalid download for $key" }
        [IO.File]::WriteAllBytes($path, $reply.Content)
    }
    if (!(Test-IconData ([IO.File]::ReadAllBytes($path)))) { throw "Invalid image $path" }
}
Write-Output "Validated icons for $($series.Count) achievement series."
