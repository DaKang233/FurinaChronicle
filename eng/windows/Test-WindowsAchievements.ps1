# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Run on an interactive Windows desktop. Exercise only file import and export.
# Each run gets a fresh synthetic database and a private directory for both exports.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class AchievementPicker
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

    public static bool Submit(IntPtr owner, int pid, string path, bool save)
    {
        var dialog = GetLastActivePopup(owner);
        if (GetWindow(dialog, 4) != owner || !Matches(dialog, pid, "#32770")) return false;
        var field = IntPtr.Zero;
        EnumChildWindows(dialog, (child, _) => {
            if (GetDlgCtrlID(child) == (save ? 1001 : 1148) && Matches(child, pid, "Edit")) field = child;
            return field == IntPtr.Zero;
        }, IntPtr.Zero);
        if (field == IntPtr.Zero) return false;
        if (save)
        {
            var suggested = new StringBuilder(128);
            SendMessage(field, 0xD, (IntPtr)suggested.Capacity, suggested);
            if (!suggested.ToString().StartsWith("furina-achievements", StringComparison.Ordinal)) return false;
        }
        SendMessage(field, 0xC, IntPtr.Zero, path); // WM_SETTEXT
        var actual = new StringBuilder(1024);
        SendMessage(field, 0xD, (IntPtr)actual.Capacity, actual); // WM_GETTEXT
        if (actual.ToString() != path || !Matches(dialog, pid, "#32770") ||
            !PostMessageW(dialog, 0x111, (IntPtr)1, IntPtr.Zero)) // WM_COMMAND, IDOK
            throw new InvalidOperationException("Could not confirm the isolated picker destination.");
        return true;
    }
}
'@

$exe = (Resolve-Path -LiteralPath $Executable).Path
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaAchievements-').FullName
$launch = @{
    FilePath = $exe
    WorkingDirectory = Split-Path -Parent $exe
    Environment = @{ FURINA_UI1_DIRECTORY = $sandbox }
    WindowStyle = 'Hidden'
    PassThru = $true
}
$file = Join-Path $sandbox 'input.json'
$uiaf = Join-Path $sandbox 'export.json'
$markdown = Join-Path $sandbox 'report.md'
$sample = @'
{"info":{"export_app":"SyntheticFixture","export_app_version":"1.0","uiaf_version":"v1.1","export_timestamp":1762500000},
 "list":[{"id":80001,"current":1,"status":3,"timestamp":1700000000},
         {"id":80008,"current":7,"status":1,"timestamp":0},
         {"id":80091,"current":1,"status":2,"timestamp":253402271999},
         {"id":9999999,"current":0,"status":0,"timestamp":0}]}
'@
[IO.File]::WriteAllText($file, $sample)

function Wait-AchievementCondition([string] $Description, [scriptblock] $Check) {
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

function Get-AchievementControl([string] $Id, [switch] $Popup) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    Wait-AchievementCondition $Id {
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

function Invoke-AchievementPicker([string] $Menu, [string] $Command, [string] $Path) {
    $button = Get-AchievementControl $Menu
    $pattern = $null
    if ($button.TryGetCurrentPattern([ExpandCollapsePattern]::Pattern, [ref]$pattern)) {
        $pattern.Expand()
    } else {
        $button.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
    $item = Get-AchievementControl $Command -Popup
    $item.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $null = Wait-AchievementCondition "$Command file picker" {
        [AchievementPicker]::Submit($hwnd, $app.Id, $Path, $Menu -eq 'AchievementExport')
    }
}

function Assert-AchievementValue([string] $Id, [string] $Pattern) {
    $control = Get-AchievementControl $Id
    $null = Wait-AchievementCondition "$Id matching $Pattern" {
        ($control.Current.Name -replace '[,\s]', '') -match $Pattern
    }
    Write-Output "PASS  $Id $($control.Current.Name)"
}

function Assert-AchievementDetails([int] $Progress = 7) {
    Assert-AchievementValue 'AchievementRecorded' '^4$'
    Assert-AchievementValue 'AchievementCompleted' "^2/$total$"
    Assert-AchievementValue 'AchievementRewardTaken' '^1$'
    Assert-AchievementValue 'AchievementCount' "^${total}项$"
    $search = (Get-AchievementControl 'AchievementSearch').GetCurrentPattern([ValuePattern]::Pattern)
    $search.SetValue('80008')
    Assert-AchievementValue 'AchievementCount' '^\D*1\D*$'
    $list = Get-AchievementControl 'AchievementRecords'
    $null = Wait-AchievementCondition 'filtered achievement name and progress' {
        $text = foreach ($child in $list.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition)) {
            $child.Current.Name
        }
        $joined = $text -join ' '
        $joined.Contains('生存专家') -and $joined -match "$Progress\s*/\s*10" -and
            ($Progress -ne 9 -or $joined.Contains('用户录入'))
    }
    Write-Output "PASS  Achievement 80008, 生存专家, $Progress / 10"
}

function Invoke-AchievementDialogButton([string] $Id, [string] $Action) {
    $dialog = Get-AchievementControl $Id -Popup
    $button = Wait-AchievementCondition "$Id $Action" {
        $dialog.FindFirst([TreeScope]::Descendants, [AndCondition]::new(
            [PropertyCondition]::new([AutomationElement]::NameProperty, $Action),
            [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Button)))
    }
    $button.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}

function Assert-AchievementHistory {
    (Get-AchievementControl 'AchievementHistory').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    $dialog = Get-AchievementControl 'AchievementHistoryDialog' -Popup
    $entry = Wait-AchievementCondition 'correction history entry' {
        $dialog.FindFirst([TreeScope]::Descendants,
            [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, 'AchievementHistoryEntry0'))
    }
    $ids = @($dialog.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition) |
        Where-Object { $_.Current.AutomationId -match '^AchievementHistoryEntry\d+$' } |
        ForEach-Object { $_.Current.AutomationId })
    if ($ids.Count -ne 1) { throw "Expected one correction history entry, found: $($ids -join ', ')" }
    $text = ($entry.FindAll([TreeScope]::Descendants, [Condition]::TrueCondition) |
        ForEach-Object { $_.Current.Name }) -join ' '
    foreach ($expected in '人工纠正', '更正前', '更正后', '未完成', '7 / 10', '9 / 10', '外部导入', '用户录入') {
        if (!$text.Contains($expected)) { throw "Correction history is missing '$expected': $text" }
    }
    Write-Output 'PASS  Local correction history shows before and after values'
    Invoke-AchievementDialogButton 'AchievementHistoryDialog' '关闭'
}

Write-Output "Isolated preview directory $sandbox"
foreach ($scenario in 'Import', 'Reopen', 'AfterEdit') {
    $app = Start-Process @launch
    try {
        $hwnd = Wait-AchievementCondition 'main window' {
            $app.Refresh()
            if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
        }
        $window = [AutomationElement]::FromHandle($hwnd)
        if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
        $nav = Get-AchievementControl 'NavigationAchievements'
        $pattern = $null
        if ($nav.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
            $pattern.Select()
        } else {
            $nav.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
        }
        $null = Get-AchievementControl 'AchievementAccountPicker'
        if ($scenario -eq 'Import') {
            Assert-AchievementValue 'AchievementRecorded' '^0$'
            $initial = (Get-AchievementControl 'AchievementCompleted').Current.Name -replace '[,\s]', ''
            if ($initial -notmatch '^0/(\d+)$') { throw 'Expected an empty account and a loaded catalog.' }
            $total = [int]$Matches[1] + 1 # One fixture ID is outside the embedded catalog.
            Invoke-AchievementPicker 'AchievementImport' 'AchievementImportFile' $file
            $preview = Get-AchievementControl 'AchievementPreview' -Popup
            $confirm = Wait-AchievementCondition 'confirm UIAF import' {
                $preview.FindFirst([TreeScope]::Descendants,
                    [PropertyCondition]::new([AutomationElement]::NameProperty, '确认导入'))
            }
            $confirm.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
        }

        if ($scenario -eq 'AfterEdit') { Assert-AchievementDetails 9 }
        else { Assert-AchievementDetails }
        if ($scenario -eq 'Reopen') {
            # Export while filtered to a single result. Both files must still contain all records.
            Invoke-AchievementPicker 'AchievementExport' 'AchievementExportUiaf' $uiaf
            $null = Wait-AchievementCondition 'UIAF output' {
                [IO.File]::Exists($uiaf) -and [IO.FileInfo]::new($uiaf).Length -gt 0
            }
            Invoke-AchievementPicker 'AchievementExport' 'AchievementExportMarkdown' $markdown
            $null = Wait-AchievementCondition 'Markdown output' {
                [IO.File]::Exists($markdown) -and [IO.FileInfo]::new($markdown).Length -gt 0
            }
            $null = Get-AchievementControl 'AchievementReload'
            (Get-AchievementControl 'AchievementEdit').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
            $inputField = (Get-AchievementControl 'AchievementEditCurrent' -Popup).GetCurrentPattern([ValuePattern]::Pattern)
            if ($inputField.Current.Value -ne '7') { throw 'Incorrect original progress.' }
            $inputField.SetValue('9')
            Invoke-AchievementDialogButton 'AchievementEditor' '保存'
            $null = Get-AchievementControl 'AchievementReload'
        }
        if ($scenario -eq 'AfterEdit') {
            Assert-AchievementHistory
            (Get-AchievementControl 'AchievementCollectYae').GetCurrentPattern([InvokePattern]::Pattern).Invoke()
            Invoke-AchievementDialogButton 'AchievementYaeConsent' '取消'
            Write-Output 'PASS  Cancelled Yae before selecting a game'
        }
        $null = Get-AchievementControl 'AchievementReload'
        # A WinUI flyout can still be closing after its command completed.
        $app.Refresh()
        if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
        if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
        if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) {
            throw 'The preview did not exit cleanly.'
        }
        if (Test-Path -LiteralPath (Join-Path $sandbox 'UI1/WinUI/session.lock')) { throw 'Session lock retained.' }
        Write-Output "PASS  $scenario and clean shutdown"
    } finally {
        if (!$app.HasExited) { $app.Kill() }
        $app.Dispose()
    }
}

$actual = Get-Content -LiteralPath $uiaf -Raw | ConvertFrom-Json
$expected = $sample | ConvertFrom-Json
if ($actual.info.uiaf_version -ne 'v1.1' -or $actual.list.Count -ne 4) { throw 'Unexpected UIAF export.' }
$report = Get-Content -LiteralPath $markdown -Raw
for ($i = 0; $i -lt $expected.list.Count; $i++) {
    foreach ($field in 'id', 'current', 'status', 'timestamp') {
        if ($actual.list[$i].$field -ne $expected.list[$i].$field) { throw "UIAF mismatch at $i ($field)" }
    }
    if (!$report.Contains("| $($expected.list[$i].id) |")) { throw "Markdown row $i missing." }
}
foreach ($label in '生存专家', '完成时间未知', '2023-11-15 06:13:20', '外部导入') {
    if (!$report.Contains($label)) { throw "Missing Markdown text $label" }
}
Write-Output 'PASS  Full UIAF and Markdown exports while filtered'
