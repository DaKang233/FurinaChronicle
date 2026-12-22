# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Requires an interactive Windows session, PowerShell 7.4 and .NET 10 SDK.
# Only the preview process is automated. PrintWindow never captures other desktop windows.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [string] $ScreenshotDirectory,
    [ValidateSet('Light', 'Dark', 'FollowSystem')][string] $Theme = 'FollowSystem',
    [ValidateRange(1000, 2200)][int] $Width = 1600
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CharacterLayoutWindow
{
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
}
'@

function Wait-CharacterControl([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        if ($app.HasExited) { throw "Exited while waiting for $Description ($($app.ExitCode))" }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # WinUI rebuilds the tree after loading metadata and during flyout transitions.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Get-CharacterControl([string] $Key, [switch] $Id, [switch] $Popup, [AutomationElement] $Under = $window) {
    $property = if ($Id) { [AutomationElement]::AutomationIdProperty } else { [AutomationElement]::NameProperty }
    $condition = [PropertyCondition]::new($property, $Key)
    Wait-CharacterControl $Key {
        $control = $Under.FindFirst([TreeScope]::Descendants, $condition)
        if (!$control -and $Popup) {
            $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
            foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
                $control = $top.FindFirst([TreeScope]::Descendants, $condition)
                if ($control) { break }
            }
        }
        if ($control -and $control.Current.ProcessId -eq $app.Id) { $control }
    }
}

function Save-CharacterWindow([string] $Name) {
    if (!$ScreenshotDirectory) { return }
    Start-Sleep -Milliseconds 250
    $bounds = $window.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $dc = $graphics.GetHdc()
        try {
            if (![CharacterLayoutWindow]::PrintWindow($hwnd, $dc, 2)) { throw "Failed to capture $Name" }
        } finally {
            $graphics.ReleaseHdc($dc)
            $graphics.Dispose()
        }
        $prefix = if ($Theme -eq 'FollowSystem') { "$Width" } else { "$Width-$Theme" }
        $bitmap.Save((Join-Path $ScreenshotDirectory "$prefix-$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

function Get-CharacterBounds([string] $Key, [AutomationElement] $Under = $detail, [switch] $Id) {
    $bounds = (Get-CharacterControl $Key -Under $Under -Id:$Id).Current.BoundingRectangle
    if ($bounds.IsEmpty) { throw "Offscreen element $Key" }
    return $bounds
}

function Assert-CharacterEdge([AutomationElement] $Under, [string] $Edge, [string[]] $Keys) {
    $positions = foreach ($key in $Keys) { (Get-CharacterBounds $key $Under).$Edge }
    $range = $positions | Measure-Object -Minimum -Maximum
    if ($range.Maximum - $range.Minimum -gt 1) {
        throw "$Edge edges do not match for $Keys ($positions)."
    }
}

function Assert-CharacterStats([AutomationElement] $Under) {
    Assert-CharacterEdge $Under Left @('生命值上限', '攻击力', '防御力', '元素精通', '水元素伤害加成')
    Assert-CharacterEdge $Under Left @('暴击率', '暴击伤害', '元素充能效率')
    Assert-CharacterEdge $Under Right @('15307', '823', '699')
    Assert-CharacterEdge $Under Left @('+24180', '+450', '+81')
    Assert-CharacterEdge $Under Right @('39487', '1273', '780', '58')
    $label = Get-CharacterBounds '生命值上限' $Under
    $hydro = Get-CharacterBounds '水元素伤害加成' $Under
    if ($hydro.Height -gt (Get-CharacterBounds '元素精通' $Under).Height + 1) {
        throw "The unsplit Hydro damage label wrapped ($hydro)."
    }
    $base = Get-CharacterBounds '15307' $Under
    $bonus = Get-CharacterBounds '+24180' $Under
    $total = Get-CharacterBounds '39487' $Under
    if ($label.Right -gt $base.Left -or $base.Right -gt $bonus.Left -or $bonus.Right -ge $total.Left -or
        $total.Left - $bonus.Right -gt 22 * $scale) {
        throw 'Overlapping or excessively spaced base, bonus and total columns.'
    }
    Write-Output "PASS  Stat labels x=$($label.Left), plus signs x=$($bonus.Left), totals ending at x=$($total.Right)"
}

$exe = (Resolve-Path -LiteralPath $Executable).Path
$sandbox = (dotnet run --file (Join-Path $PSScriptRoot 'CharacterLayoutFixture.cs') --configuration Release | Select-Object -Last 1)
if ($LASTEXITCODE -ne 0 -or !$sandbox -or !(Test-Path -LiteralPath (Join-Path $sandbox 'UI1/WinUI/ui1-preview.db3'))) {
    throw 'Failed to create a character fixture.'
}
$fixtureRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../artifacts/character-layout/fixture'))
if ([IO.Path]::GetDirectoryName($sandbox) -ne $fixtureRoot -or [IO.Path]::GetFileName($sandbox) -notmatch '^[a-f0-9]{32}$') {
    throw 'Unexpected character fixture path.'
}
Write-Output "Isolated preview directory $sandbox ($Theme)"
$settings = [IO.Directory]::CreateDirectory((Join-Path $sandbox 'UI4/WinUI/settings'))
[IO.File]::WriteAllText((Join-Path $settings.FullName 'ui-preferences.json'), (@{ Theme = $Theme } | ConvertTo-Json -Compress))
if ($ScreenshotDirectory) { $null = [IO.Directory]::CreateDirectory($ScreenshotDirectory) }
$app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -WindowStyle Hidden -PassThru `
    -Environment @{ FURINA_UI1_DIRECTORY = $sandbox }
try {
    $hwnd = Wait-CharacterControl 'main window' {
        $app.Refresh()
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
    }
    $window = [AutomationElement]::FromHandle($hwnd)
    if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
    $nav = Get-CharacterControl 'Ui4NavigationCharacters' -Id
    $scale = [CharacterLayoutWindow]::GetDpiForWindow($hwnd) / 96.0
    if (![CharacterLayoutWindow]::SetWindowPos($hwnd, [IntPtr]::Zero, 0, 0, $Width * $scale, 1024 * $scale, 20)) {
        throw 'Failed to resize preview window.'
    }
    $pattern = $null
    if ($nav.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        $nav.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
    $null = Get-CharacterControl '复制当前角色'
    Start-Sleep -Milliseconds 750
    $detail = Get-CharacterControl 'CharacterDetailScroll' -Id
    $scroll = $detail.GetCurrentPattern([ScrollPattern]::Pattern)
    Save-CharacterWindow 'header'
    $portrait = Get-CharacterBounds 'CharacterPortrait' -Id
    foreach ($text in '芙宁娜  Lv. 90', '★★★★★', '✦✦✦✦✦✦', '好感度 10', '复制当前角色', '复制此快照全部角色') {
        $item = Get-CharacterBounds $text
        if ($item.Left -le $portrait.Right -or $item.Top -lt $portrait.Top - 1 -or $item.Bottom -gt $portrait.Bottom + 1) {
            throw "Header '$text' ($item) does not fit beside portrait ($portrait)."
        }
    }
    Write-Output "PASS  Portrait column ($portrait)"
    foreach ($id in 101, 102) {
        $button = Get-CharacterBounds "CharacterTalent$id" -Id
        $badge = Get-CharacterBounds "CharacterTalentLevel$id" -Id
        if ($badge.Right -gt $button.Right -or $badge.Bottom -gt $button.Bottom -or
            $button.Right - $badge.Right -gt 10 * $scale -or $button.Bottom - $badge.Bottom -gt 8 * $scale) {
            throw "Talent level ($badge) is not in the bottom right corner of $id ($button)."
        }
    }
    if ($detail.FindFirst([TreeScope]::Descendants, [PropertyCondition]::new(
        [AutomationElement]::AutomationIdProperty, 'CharacterTalent103'))) {
        throw 'Unlevelled talent is visible in default mode.'
    }
    Write-Output 'PASS  Talent badges, including Lv. 1 with missing artwork'

    $all = Get-CharacterControl '全部属性'
    $show = $all.GetCurrentPattern([ScrollItemPattern]::Pattern)
    $expand = $all.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
    $show.ScrollIntoView()
    Start-Sleep -Milliseconds 500
    Save-CharacterWindow 'overview'
    Assert-CharacterStats $detail
    $expand.Expand()
    Start-Sleep -Milliseconds 500
    $show.ScrollIntoView()
    Start-Sleep -Milliseconds 500
    Save-CharacterWindow 'expanded'
    Assert-CharacterStats $all
    $expand.Collapse()
    Start-Sleep -Milliseconds 500
    $scroll.SetScrollPercent(-1, 100)
    Start-Sleep -Milliseconds 500
    Save-CharacterWindow 'artifacts'
    $weapon = Get-CharacterBounds 'CharacterWeaponIcon' -Id
    # The character and weapon have the same ascension. Only inspect visible text in this viewport.
    $texts = $detail.FindAll([TreeScope]::Descendants, [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::ClassNameProperty, 'TextBlock'),
        [PropertyCondition]::new([AutomationElement]::IsOffscreenProperty, $false)))
    foreach ($text in '风鹰剑', 'Lv. 90  ·  精炼 1', '✦✦✦✦✦✦', '基础攻击力', '物理伤害加成', '674', '41.3%') {
        $fields = @($texts | Where-Object { $_.Current.Name -eq $text })
        if ($fields.Count -ne 1) { throw "Expected one visible weapon field '$text'." }
        $item = $fields[0].Current.BoundingRectangle
        if ($item.Left -le $weapon.Right -or $item.Top -lt $weapon.Top - 1 -or $item.Bottom -gt $weapon.Bottom + 1) {
            throw "Weapon field '$text' ($item) does not fit beside icon ($weapon)."
        }
    }
    Assert-CharacterEdge $detail Left @('基础攻击力', '物理伤害加成')
    Assert-CharacterEdge $detail Right @('674', '41.3%')
    Write-Output "PASS  Weapon icon column ($weapon) and main/secondary stats"

    $flower = Get-CharacterBounds 'CharacterArtifactIcon1' -Id
    foreach ($text in '黄金乐团的奖赏', '黄金剧团 · 生之花', '+20') {
        $item = Get-CharacterBounds $text
        if ($item.Right -gt $flower.Left -or $item.Top -gt $flower.Bottom -or $item.Bottom -lt $flower.Top) {
            throw "Artifact header '$text' ($item) is not beside icon ($flower)."
        }
    }
    $main = Get-CharacterBounds '4780'
    $sub = Get-CharacterBounds '10.5%'
    if ($main.Top -le $flower.Bottom -or $sub.Top -le $main.Bottom -or (Get-CharacterBounds '×3').Right -ge $sub.Left) {
        throw 'Artifact title, main stat or substat crossed its row or column.'
    }
    Assert-CharacterEdge $detail Right @('4780', '10.5%', '7.8%', '11.7%')
    Assert-CharacterEdge $detail Right @('258', '18.6%', '3.5%')
    Write-Output "PASS  Artifact headers and right-aligned values ending at x=$($main.Right)"

    $scroll.SetScrollPercent(-1, 0)
    Start-Sleep -Milliseconds 500
    (Get-CharacterControl 'CharacterTalent101' -Id).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $attributes = Get-CharacterControl '详细属性' -Popup
    $attributes.GetCurrentPattern([ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 500
    Save-CharacterWindow 'talent'
    Assert-CharacterEdge $attributes Left @('技能伤害', '持续时间', '冷却时间')
    Assert-CharacterEdge $attributes Right @('124.5%', '30秒', '20秒')
    if ((Get-CharacterBounds '技能伤害' $attributes).Right -ge (Get-CharacterBounds '124.5%' $attributes).Left) {
        throw 'Talent label and value columns overlap.'
    }
    Write-Output 'PASS  Separate talent label and value columns'

    $app.Refresh()
    if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
    if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
    if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'The preview did not exit cleanly.' }
    Write-Output 'PASS  Clean shutdown'
} finally {
    if (!$app.HasExited) { $app.Kill() }
    $app.Dispose()
}
