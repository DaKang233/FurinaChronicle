# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Run in an interactive Windows session. Both logins are synthetic. Open the
# collection dialog only after verifying the prompt is on, then always cancel.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [string] $ScreenshotDirectory = (Join-Path $PSScriptRoot '../../artifacts/passport-selection/ui'),
    [ValidateSet('Light', 'Dark', 'FollowSystem')][string] $Theme = 'FollowSystem',
    [ValidateRange(1000, 2200)][int] $Width = 1400
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing.Common, System.Security.Cryptography.ProtectedData
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PassportPreviewWindow
{
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
}
'@

function New-PassportFixture {
    $credentials = [IO.Directory]::CreateDirectory((Join-Path $sandbox 'UI4/WinUI/credentials'))
    $settings = [IO.Directory]::CreateDirectory((Join-Path $sandbox 'UI4/WinUI/settings'))
    [IO.File]::WriteAllText((Join-Path $settings.FullName 'ui-preferences.json'), (@{ Theme = $Theme } | ConvertTo-Json -Compress))
    $date = [DateTimeOffset]::UtcNow
    $logins = @(
        @{
            Id = [Guid]::NewGuid(); Aid = '1001'; DeviceId = [Guid]::NewGuid().ToString()
            Nickname = '海风'; Realm = 2; LoginMethod = 1; LToken = [Guid]::NewGuid().ToString()
            CreatedAt = $date; UpdatedAt = $date; IsUsable = $true
            Roles = @(
                @{ GameBiz = 'hk4e_global'; Region = 'os_asia'; Uid = '800000009'; Nickname = '飞鸟'; Level = 52; RegionName = '亚洲服' }
            )
        }
        @{
            Id = [Guid]::NewGuid(); Aid = '1002'; DeviceId = [Guid]::NewGuid().ToString()
            Nickname = '潮声'; Realm = 1; LoginMethod = 2; LToken = [Guid]::NewGuid().ToString()
            CreatedAt = $date.AddMinutes(-1); UpdatedAt = $date.AddMinutes(-1); IsUsable = $true
            Roles = @(
                @{ GameBiz = 'hk4e_cn'; Region = 'cn_gf01'; Uid = '100000008'; Nickname = '晨曦'; Level = 56; RegionName = '天空岛' }
                @{ GameBiz = 'hk4e_cn'; Region = 'cn_gf01'; Uid = '100000009'; Nickname = '晚星'; Level = 60; RegionName = '天空岛' }
            )
        }
    )
    foreach ($login in $logins) { $login.RoleUids = @($login.Roles.Uid) }
    $payload = @{ Version = 1; Entries = $logins } | ConvertTo-Json -Depth 6 -Compress
    $bytes = [Security.Cryptography.ProtectedData]::Protect(
        [Text.Encoding]::UTF8.GetBytes($payload),
        [Text.Encoding]::UTF8.GetBytes('FurinaChronicle.UI4.WinUI.Credentials.v1'),
        [Security.Cryptography.DataProtectionScope]::CurrentUser)
    [IO.File]::WriteAllBytes((Join-Path $credentials.FullName 'credentials.bin'), $bytes)
}

function Wait-PassportCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        if ($app.HasExited) { throw "Preview exited while waiting for $Description ($($app.ExitCode))" }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # WinUI rebuilds the role list after selecting a passport.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Get-PassportControl([string] $Key, [switch] $Name, [switch] $Popup, [AutomationElement] $Under = $window) {
    $property = if ($Name) { [AutomationElement]::NameProperty } else { [AutomationElement]::AutomationIdProperty }
    $condition = [PropertyCondition]::new($property, $Key)
    Wait-PassportCondition $Key {
        $control = $Under.FindFirst([TreeScope]::Descendants, $condition)
        if (!$control -and $Popup) {
            $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
            foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
                $control = $top.FindFirst([TreeScope]::Descendants, $condition)
                if ($control) { break }
            }
        }
        if ($control -and $control.Current.ProcessId -eq $app.Id -and $control.Current.IsEnabled) { $control }
    }
}

function Open-PassportPreviewPage([string] $Id) {
    $nav = Get-PassportControl $Id
    $pattern = $null
    if ($nav.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        $nav.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
}

function Select-EmptyArchive([string] $Id) {
    Write-Output "Checking empty archive with $Id"
    $combo = Get-PassportControl $Id
    $account = Get-PassportControl ($Id.Replace('ArchivePicker', 'AccountPicker'))
    $null = Wait-PassportCondition "initial read on $Id" {
        $account.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection().Count -eq 1
    }
    $expand = $combo.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
    $condition = [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, '03 空档案'),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::ListItem))
    $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
    $null = Wait-PassportCondition "select 03 空档案 in $Id" {
        if ($expand.Current.ExpandCollapseState -ne [ExpandCollapseState]::Expanded) { $expand.Expand() }
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
            $empty = $top.FindFirst([TreeScope]::Descendants, $condition)
            if ($empty -and $empty.Current.IsEnabled -and !$empty.Current.IsOffscreen) {
                $empty.GetCurrentPattern([SelectionItemPattern]::Pattern).Select()
                return $true
            }
        }
    }
    if ($expand.Current.ExpandCollapseState -eq [ExpandCollapseState]::Expanded) { $expand.Collapse() }
    $null = Wait-PassportCondition "empty archive in $Id" {
        $selection = $combo.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection()
        $selection.Count -eq 1 -and $selection[0].Current.Name -eq '03 空档案' -and
            $account.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection().Count -eq 0
    }
}

function Assert-PassportRow([string] $List, [string] $Label, [switch] $Select) {
    $rows = Get-PassportControl $List -Popup
    $item = Get-PassportControl $Label -Under $rows -Name
    $selection = $item.GetCurrentPattern([SelectionItemPattern]::Pattern)
    if ($Select) { $selection.Select() }
    $null = Wait-PassportCondition "selected $Label in $List" { $selection.Current.IsSelected }
}

function Assert-PassportFooter([string] $Nickname, [string] $Uid) {
    $footer = Get-PassportControl 'Ui4NavigationPassport'
    $null = Wait-PassportCondition "footer $Nickname $Uid" {
        $footer.Current.Name.Contains($Nickname) -and $footer.Current.Name.Contains($Uid)
    }
    $null = Wait-PassportCondition '36 DIP passport portrait' {
        $image = Get-PassportControl 'Ui4NavigationPassportAvatar' -Under $footer
        $bounds = $image.Current.BoundingRectangle
        $expected = 36 * [PassportPreviewWindow]::GetDpiForWindow($hwnd) / 96.0
        !$image.Current.IsOffscreen -and [Math]::Abs($bounds.Width - $expected) -le 1 -and
            [Math]::Abs($bounds.Height - $expected) -le 1
    }
}

function Save-PassportWindow([string] $Name) {
    if (!$ScreenshotDirectory) { return }
    Start-Sleep -Milliseconds 300
    $bounds = $window.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $dc = $graphics.GetHdc()
        try {
            if (![PassportPreviewWindow]::PrintWindow($hwnd, $dc, 2)) { throw "Failed to capture $Name" }
        } finally {
            $graphics.ReleaseHdc($dc)
            $graphics.Dispose()
        }
        $bitmap.Save((Join-Path $ScreenshotDirectory "$Width-$Theme-$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

$exe = (Resolve-Path -LiteralPath $Executable).Path
$cn = '潮声，米哈游通行证'
$os = '海风，HoYoverse通行证'
$first = '晨曦，UID 100000008 | 原神 | 天空岛 | Lv. 56'
$second = '晚星，UID 100000009 | 原神 | 天空岛 | Lv. 60'
$asia = '飞鸟，UID 800000009 | 原神 | 亚洲服 | Lv. 52'
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaPassport-').FullName
$launch = @{
    FilePath = $exe
    WorkingDirectory = Split-Path -Parent $exe
    Environment = @{
        FURINA_UI1_DIRECTORY = $sandbox
        HTTP_PROXY = 'http://127.0.0.1:1'; HTTPS_PROXY = 'http://127.0.0.1:1'; NO_PROXY = ''
    }
    WindowStyle = 'Hidden'
    PassThru = $true
}
try {
    New-PassportFixture
    if ($ScreenshotDirectory) { $null = [IO.Directory]::CreateDirectory($ScreenshotDirectory) }
    foreach ($round in 1, 2) {
        $app = Start-Process @launch
        try {
            $hwnd = Wait-PassportCondition 'main window' {
                $app.Refresh()
                if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
            }
            $window = [AutomationElement]::FromHandle($hwnd)
            if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
            $scale = [PassportPreviewWindow]::GetDpiForWindow($hwnd) / 96.0
            if (![PassportPreviewWindow]::SetWindowPos($hwnd, [IntPtr]::Zero, 0, 0, $Width * $scale, 1024 * $scale, 20)) {
                throw 'Failed to resize preview window.'
            }
            if ($round -eq 1) {
                Assert-PassportFooter '海风' '800000009'
                Open-PassportPreviewPage 'Ui4NavigationPassport'
                Assert-PassportRow 'Ui4PassportCredentialList' $os
                Assert-PassportRow 'Ui4PassportRoleList' $asia
                Assert-PassportRow 'Ui4PassportCredentialList' $cn -Select
                Assert-PassportRow 'Ui4PassportRoleList' $first
                Assert-PassportRow 'Ui4PassportRoleList' $second -Select
                Assert-PassportFooter '潮声' '100000009'
                Save-PassportWindow 'accounts'
                Write-Output "PASS  Both passport types, role details and a 36 DIP footer portrait at scale $scale"

                Open-PassportPreviewPage 'Ui4NavigationSettings'
                $toggle = (Get-PassportControl 'SettingsAlwaysAskPassport').GetCurrentPattern([TogglePattern]::Pattern)
                if ($toggle.Current.ToggleState -ne [ToggleState]::Off) { throw 'Prompt should be disabled by default.' }
                $toggle.Toggle()
                $null = Wait-PassportCondition 'prompt enabled' { $toggle.Current.ToggleState -eq [ToggleState]::On }
                Save-PassportWindow 'setting'
            } else {
                Assert-PassportFooter '潮声' '100000009'
                Open-PassportPreviewPage 'Ui4NavigationSettings'
                $toggle = (Get-PassportControl 'SettingsAlwaysAskPassport').GetCurrentPattern([TogglePattern]::Pattern)
                $null = Wait-PassportCondition 'persisted prompt' { $toggle.Current.ToggleState -eq [ToggleState]::On }
                Write-Output 'PASS  Selected passport, role and prompt preference restored after restart'

                Open-PassportPreviewPage 'Ui4NavigationCharacters'
                Select-EmptyArchive 'Ui5CharacterWeaponArchivePicker'
                (Get-PassportControl 'CharacterWeaponPageCollect').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
                Assert-PassportRow 'CollectionPassportList' $cn
                Assert-PassportRow 'CollectionRoleList' $second
                Save-PassportWindow 'prompt'
                Assert-PassportRow 'CollectionPassportList' $os -Select
                Assert-PassportRow 'CollectionRoleList' $asia
                Save-PassportWindow 'temporary'
                Assert-PassportRow 'CollectionPassportList' $cn -Select
                Assert-PassportRow 'CollectionRoleList' $second
                Assert-PassportRow 'CollectionRoleList' $first -Select
                (Get-PassportControl '取消' -Name -Popup).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
                $null = Get-PassportControl 'CharacterWeaponPageCollect'
                Assert-PassportFooter '潮声' '100000009'
                foreach ($entry in @(
                    @('Ui4NavigationChallenges', 'Ui5ChallengeArchivePicker', 'ChallengePageCollect'),
                    @('NavigationTravelersDiary', 'DiaryArchivePicker', 'DiaryCollect')
                )) {
                    Open-PassportPreviewPage $entry[0]
                    Select-EmptyArchive $entry[1]
                    (Get-PassportControl $entry[2]).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
                    Assert-PassportRow 'CollectionPassportList' $cn
                    Assert-PassportRow 'CollectionRoleList' $second
                    (Get-PassportControl '取消' -Name -Popup).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
                    $null = Get-PassportControl $entry[2]
                }
                Write-Output 'PASS  Empty archive enables character, challenge and diary collection'
                Open-PassportPreviewPage 'Ui4NavigationPassport'
                Assert-PassportRow 'Ui4PassportCredentialList' $cn
                Assert-PassportRow 'Ui4PassportRoleList' $second
                Write-Output 'PASS  Temporary passport choice refreshed roles, cancellation preserved both defaults'
            }
            $app.Refresh()
            if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
            if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
            if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'Preview did not exit cleanly.' }
        } catch {
            if (!$app.HasExited -and $window) { Save-PassportWindow 'failure' }
            throw
        } finally {
            if (!$app.HasExited) { $app.Kill(); $app.WaitForExit() }
            $app.Dispose()
        }
    }
} finally {
    $target = (Resolve-Path -LiteralPath $sandbox).Path
    if ([IO.Path]::GetDirectoryName($target) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($target) -like 'FurinaPassport-*') {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
