# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Run in an interactive Windows session. Uses only WindowsHostEnvironment's
# isolated synthetic seed. No collection, login, import or export is triggered.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [string] $ScreenshotDirectory = (Join-Path $PSScriptRoot '../../artifacts/gacha-miliastra/ui'),
    [ValidateSet('Light', 'Dark', 'FollowSystem')][string] $Theme = 'FollowSystem',
    [ValidateRange(1024, 2200)][int[]] $Widths = @(1400, 1024)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class GachaPreviewWindow
{
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
}
'@

function Wait-GachaCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        if ($app.HasExited) { throw "Preview exited while waiting for $Description ($($app.ExitCode))" }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # WinUI regenerates controls when the selected system changes.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Get-GachaControl([string] $Key, [switch] $Name, [AutomationElement] $Under = $window) {
    $property = if ($Name) { [AutomationElement]::NameProperty } else { [AutomationElement]::AutomationIdProperty }
    $condition = [PropertyCondition]::new($property, $Key)
    Wait-GachaCondition $Key {
        $element = $Under.FindFirst([TreeScope]::Descendants, $condition)
        if ($element -and $element.Current.ProcessId -eq $app.Id -and $element.Current.IsEnabled -and
            !$element.Current.IsOffscreen) { $element }
    }
}

function Select-GachaControl([AutomationElement] $Control) {
    $pattern = $null
    if ($Control.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        $Control.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
}

function Get-GachaSelection([AutomationElement] $Combo) {
    $items = $Combo.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection()
    if ($items.Count -eq 1) { $items[0].Current.Name }
}

function Select-GachaSystem([string] $Label) {
    $combo = Get-GachaControl 'GachaSystem'
    $expand = $combo.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
    $condition = [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, $Label),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::ListItem))
    $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
    $null = Wait-GachaCondition "select $Label" {
        if ($expand.Current.ExpandCollapseState -ne [ExpandCollapseState]::Expanded) { $expand.Expand() }
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
            $item = $top.FindFirst([TreeScope]::Descendants, $condition)
            if ($item -and $item.Current.IsEnabled -and !$item.Current.IsOffscreen) {
                Select-GachaControl $item
                return $true
            }
        }
    }
    if ($expand.Current.ExpandCollapseState -eq [ExpandCollapseState]::Expanded) { $expand.Collapse() }
    $null = Wait-GachaCondition "$Label selected" { (Get-GachaSelection $combo) -eq $Label }
}

function Assert-GachaAccount {
    $account = Get-GachaControl 'Ui1Account'
    $label = Wait-GachaCondition 'account' { Get-GachaSelection $account }
    if ([regex]::Matches($label, '100000001').Count -ne 1 -or $label -notmatch 'UID 100000001.*原神.*天空岛') {
        throw "Expected one UID with game and server, got $label"
    }
}

function Assert-GachaTabs {
    $tabs = Get-GachaControl 'GachaView'
    $right = (Get-GachaControl 'GachaSystem').Current.BoundingRectangle.Right
    foreach ($label in @('概览', '明细', '历史', '日历', '物品')) {
        $tab = Get-GachaControl $label -Name -Under $tabs
        $b = $tab.Current.BoundingRectangle
        if ($b.Width -le 0 -or $b.Left -lt $right -or $b.Right -gt $window.Current.BoundingRectangle.Right) {
            throw "$label is clipped or overlapping ($b)."
        }
        $right = $b.Right
    }
}

function Save-GachaWindow([string] $Name) {
    if (!$ScreenshotDirectory) { return }
    Start-Sleep -Milliseconds 350
    $bounds = $window.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $dc = $graphics.GetHdc()
        try {
            if (![GachaPreviewWindow]::PrintWindow($hwnd, $dc, 2)) { throw "Failed to capture $Name" }
        } finally {
            $graphics.ReleaseHdc($dc)
            $graphics.Dispose()
        }
        $bitmap.Save((Join-Path $ScreenshotDirectory "$width-$Theme-$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

function Assert-GachaOverview {
    $event = (Get-GachaControl '活动颂愿' -Name).Current.BoundingRectangle.Left
    $standard = (Get-GachaControl '常驻颂愿' -Name).Current.BoundingRectangle.Left
    $null = Get-GachaControl '首段从首条记录起算，未计入间隔统计。' -Name
    $five = (Get-GachaControl '5 抽' -Name).Current.BoundingRectangle.Left
    $three = (Get-GachaControl '3 抽' -Name).Current.BoundingRectangle.Left
    if ([Math]::Abs($event - $five) -ge [Math]::Abs($standard - $five) -or
        [Math]::Abs($standard - $three) -ge [Math]::Abs($event - $three)) {
        throw 'Expected an initial 5 pulls in the event pool and 3 in the standard pool.'
    }
    $text = $window.FindAll([TreeScope]::Descendants,
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Text))
    $labels = ($text | ForEach-Object { $_.Current.Name }) -join '|'
    foreach ($needle in @('总抽数 7 · 四星平均 2', '总抽数 8 · 五星平均 2',
            '四星已垫 2 抽 · 至多再 68 抽', '五星已垫 1 抽 · 至多再 69 抽',
            '三星及以上已垫 2 抽 · 至多再 3 抽', '四星及以上已垫 1 抽 · 至多再 9 抽')) {
        if (!$labels.Contains($needle)) { throw "Missing Ode statistic $needle" }
    }
}

$exe = (Resolve-Path -LiteralPath $Executable).Path
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaGacha-').FullName
$app = $null
$window = $null
try {
    $settings = [IO.Directory]::CreateDirectory((Join-Path $sandbox 'UI4/WinUI/settings'))
    [IO.File]::WriteAllText((Join-Path $settings.FullName 'ui-preferences.json'), (@{ Theme = $Theme } | ConvertTo-Json -Compress))
    [IO.File]::WriteAllText((Join-Path $settings.FullName 'app-language.txt'), 'zh-Hans')
    if ($ScreenshotDirectory) { $null = [IO.Directory]::CreateDirectory($ScreenshotDirectory) }
    $app = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -WindowStyle Hidden -PassThru -Environment @{
        FURINA_UI1_DIRECTORY = $sandbox
        FURINA_UI1_GACHA_SCENARIO = 'ode'
        FURINA_UI6_PRODUCTION_DIRECTORY = $null
        HTTP_PROXY = 'http://127.0.0.1:1'; HTTPS_PROXY = 'http://127.0.0.1:1'; NO_PROXY = ''
    }
    $hwnd = Wait-GachaCondition 'main window' {
        $app.Refresh()
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
    }
    $window = [AutomationElement]::FromHandle($hwnd)
    if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
    $scale = [GachaPreviewWindow]::GetDpiForWindow($hwnd) / 96.0
    Select-GachaControl (Get-GachaControl 'Ui1Navigation')
    foreach ($width in $Widths) {
        if (![GachaPreviewWindow]::SetWindowPos($hwnd, [IntPtr]::Zero, 0, 0, $width * $scale, 1024 * $scale, 20)) {
            throw 'Failed to resize preview window.'
        }
        Start-Sleep -Milliseconds 500
        $actual = [Math]::Round($window.Current.BoundingRectangle.Width / $scale)
        if ([Math]::Abs($actual - $width) -gt 1) { throw "Requested $width DIP but measured $actual DIP." }
        Assert-GachaAccount
        Assert-GachaTabs
        $system = Get-GachaControl 'GachaSystem'
        $null = Wait-GachaCondition 'Prayer' { (Get-GachaSelection $system) -eq '原神·祈愿' }
        Save-GachaWindow 'prayer'
        Select-GachaSystem '原神·颂愿'
        Assert-GachaAccount
        Assert-GachaOverview
        Save-GachaWindow 'ode'
        foreach ($case in @(
            @{ Name = '明细'; Id = 'Ui1Records'; Summary = '本地记录 15 条' }
            @{ Name = '历史'; Id = 'GachaHistoryList' }
            @{ Name = '日历'; Id = 'CalendarSummaryText' }
            @{ Name = '物品'; Id = 'GachaItemGrid'; Summary = '分析条目 15 条' }
        )) {
            Select-GachaControl (Get-GachaControl $case.Name -Name -Under (Get-GachaControl 'GachaView'))
            $panel = Get-GachaControl $case.Id
            if ($case.Id -eq 'CalendarSummaryText' -and !$panel.Current.Name.Contains('共 15 抽')) {
                throw 'Expected the calendar to include only the selected 15 Ode records.'
            }
            if ($case.Summary) {
                $summary = Get-GachaControl 'Ui1Summary'
                $null = Wait-GachaCondition "$($case.Summary) in $($case.Name)" {
                    $summary.Current.Name.StartsWith($case.Summary, [StringComparison]::Ordinal)
                }
            }
            Save-GachaWindow $case.Id
        }
        Select-GachaControl (Get-GachaControl '概览' -Name -Under (Get-GachaControl 'GachaView'))
        Assert-GachaOverview
        Select-GachaSystem '原神·祈愿'
        $null = Get-GachaControl '角色活动祈愿' -Name
        Write-Output "PASS  $width DIP at scale $scale, account label, both systems, five tabs, two Ode pools and first intervals"
    }
    $app.Refresh()
    if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
    if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
    if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'Preview did not exit cleanly.' }
} catch {
    if ($app -and !$app.HasExited -and $window) {
        Save-GachaWindow 'failure'
    }
    throw
} finally {
    if ($app) {
        if (!$app.HasExited) { $app.Kill(); $app.WaitForExit() }
        $app.Dispose()
    }
    $target = (Resolve-Path -LiteralPath $sandbox).Path
    if ([IO.Path]::GetDirectoryName($target) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($target) -like 'FurinaGacha-*') {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
