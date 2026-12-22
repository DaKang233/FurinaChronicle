# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Only the preview host is launched. The game files are empty and the only Yae dialog action is Cancel.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class GamePathPicker
{
    delegate bool Visit(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visit callback, IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, string value);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, StringBuilder value);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);

    static bool Matches(IntPtr window, int pid, string className)
    {
        var buffer = new StringBuilder(80);
        return IsWindowVisible(window) && GetWindowThreadProcessId(window, out int actual) != 0 &&
            actual == pid && GetClassName(window, buffer, buffer.Capacity) != 0 && buffer.ToString() == className;
    }

    public static bool Submit(IntPtr owner, int pid, string path)
    {
        var dialog = GetLastActivePopup(owner);
        if (GetWindow(dialog, 4) != owner || !Matches(dialog, pid, "#32770")) return false;
        var field = IntPtr.Zero;
        EnumChildWindows(dialog, (child, _) => {
            if (GetDlgCtrlID(child) == 1148 && Matches(child, pid, "Edit")) field = child;
            return field == IntPtr.Zero;
        }, IntPtr.Zero);
        if (field == IntPtr.Zero) return false;
        SendMessage(field, 0xC, IntPtr.Zero, path); // WM_SETTEXT
        var actual = new StringBuilder(1024);
        SendMessage(field, 0xD, (IntPtr)actual.Capacity, actual); // WM_GETTEXT
        if (actual.ToString() != path || !Matches(dialog, pid, "#32770") ||
            !PostMessageW(dialog, 0x111, (IntPtr)1, IntPtr.Zero)) // WM_COMMAND, IDOK
            throw new InvalidOperationException("Could not confirm the isolated game path.");
        return true;
    }
}
'@

$exe = (Resolve-Path -LiteralPath $Executable).Path
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaGamePaths-').FullName
$launch = @{
    FilePath = $exe
    WorkingDirectory = Split-Path -Parent $exe
    Environment = @{ FURINA_UI1_DIRECTORY = $sandbox }
    WindowStyle = 'Hidden'
    PassThru = $true
}

$settings = Join-Path $sandbox 'UI4/WinUI/settings/game-paths.json'
$cn = Join-Path $sandbox 'YuanShen.exe'
$globalClient = Join-Path $sandbox 'GenshinImpact.exe'
foreach ($file in $cn, $globalClient) { [IO.File]::WriteAllBytes($file, @()) }

function Wait-GamePathCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(35)
    do {
        if ($app.HasExited) { throw "Exited while waiting for $Description ($($app.ExitCode))" }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # WinUI can replace the popup tree while a flyout opens.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Get-GamePathControl([string] $Id, [switch] $Popup) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    Wait-GamePathCondition $Id {
        $control = $window.FindFirst([TreeScope]::Descendants, $condition)
        if (!$control -and $Popup) {
            $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
            foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
                $control = $top.FindFirst([TreeScope]::Descendants, $condition)
                if ($control) { break }
            }
        }
        if ($control -and $control.Current.ProcessId -eq $app.Id -and
            $control.Current.IsEnabled -and !$control.Current.IsOffscreen) { $control }
    }
}

function Open-GamePathPage([string] $Id) {
    $nav = Get-GamePathControl $Id
    $pattern = $null
    if ($nav.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        $nav.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
}

function Assert-GamePathSettings([string[]] $Paths, [string] $Selected) {
    $null = Wait-GamePathCondition 'persisted game path list and selection' {
        if (![IO.File]::Exists($settings)) { return $false }
        $data = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
        $data.Paths.Count -eq $Paths.Count -and ($data.Paths -join '|') -ceq ($Paths -join '|') -and
            [string]$data.Selected -ceq $Selected
    }
}

function Assert-GamePathSelection([AutomationElement] $Combo, [string] $Name) {
    $null = Wait-GamePathCondition 'visible selected client' {
        $selection = $Combo.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection()
        $selection.Count -eq 1 -and $selection[0].Current.Name -ceq $Name
    }
}

function Add-GamePathFixture([string] $Path) {
    (Get-GamePathControl 'SettingsGameAdd').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $null = Wait-GamePathCondition 'game file picker' {
        [GamePathPicker]::Submit($hwnd, $app.Id, $Path)
    }
    $null = Get-GamePathControl 'SettingsGameAdd'
}

function Select-MainlandFixture {
    $combo = Get-GamePathControl 'SettingsGameTarget'
    $expand = $combo.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    $condition = [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, "国服 · $cn"),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::ListItem))
    $item = Wait-GamePathCondition 'mainland fixture in target dropdown' {
        $process = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $process)) {
            $candidate = $top.FindFirst([TreeScope]::Descendants, $condition)
            if ($candidate -and !$candidate.Current.IsOffscreen) { return $candidate }
        }
    }
    try { $item.GetCurrentPattern([SelectionItemPattern]::Pattern).Select() }
    catch {
        # The popup may disappear during Select. Verify both the UI and the stored value below.
    }
    if ($expand.Current.ExpandCollapseState -eq [ExpandCollapseState]::Expanded) { $expand.Collapse() }
    Assert-GamePathSelection $combo "国服 · $cn"
    Assert-GamePathSettings @($cn, $globalClient) $cn
}

function Test-GamePathConsent {
    Open-GamePathPage 'NavigationAchievements'
    (Get-GamePathControl 'AchievementCollectYae').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $dialog = Get-GamePathControl 'AchievementYaeConsent' -Popup
    Assert-GamePathSelection (Get-GamePathControl 'AchievementYaeTarget' -Popup) $cn
    # Never invoke the primary action or use simulated keystrokes in this dialog.
    $cancel = $dialog.FindFirst([TreeScope]::Descendants, [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, '取消'),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Button)))
    if (!$cancel -or $cancel.Current.ProcessId -ne $app.Id) { throw 'Cancel button not found.' }
    $cancel.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $null = Get-GamePathControl 'AchievementReload'
    Write-Output 'PASS  Yae preview selected the mainland fixture and was cancelled'
}

foreach ($scenario in 'Add', 'Reopen') {
    $app = Start-Process @launch
    try {
        $hwnd = Wait-GamePathCondition 'main window' {
            $app.Refresh()
            if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
        }
        $window = [AutomationElement]::FromHandle($hwnd)
        if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
        Open-GamePathPage 'Ui4NavigationSettings'
        $null = Get-GamePathControl 'SettingsGameAdd'
        if (!(Test-Path -LiteralPath (Join-Path $sandbox 'UI1/WinUI/ui1-preview.db3'))) {
            throw 'Isolated preview database missing.'
        }
        if ($scenario -eq 'Add') {
            Add-GamePathFixture $cn
            Assert-GamePathSettings @($cn) $cn
            Add-GamePathFixture $globalClient
            Assert-GamePathSettings @($cn, $globalClient) $globalClient
            Assert-GamePathSelection (Get-GamePathControl 'SettingsGameTarget') "国际服 · $globalClient"
            Select-MainlandFixture
            Write-Output 'PASS  Added both clients and switched the target from global to mainland'
        } else {
            Assert-GamePathSettings @($cn, $globalClient) $cn
            Assert-GamePathSelection (Get-GamePathControl 'SettingsGameTarget') "国服 · $cn"
            Write-Output 'PASS  Both clients and the selected target survived restart'
            Test-GamePathConsent
            Open-GamePathPage 'Ui4NavigationSettings'
            (Get-GamePathControl 'SettingsGameRemove').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
            Assert-GamePathSettings @($globalClient) ''
            foreach ($file in $cn, $globalClient) {
                if ((Get-Item -LiteralPath $file).Length -ne 0) { throw 'A fixture changed.' }
            }
            Write-Output 'PASS  Removed the selected path without deleting or changing either file'
        }
        $app.Refresh()
        if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
        if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
        if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'Preview did not exit cleanly.' }
    } finally {
        if (!$app.HasExited) { $app.Kill() }
        $app.Dispose()
    }
}
