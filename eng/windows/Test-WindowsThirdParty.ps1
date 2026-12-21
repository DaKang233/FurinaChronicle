# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Interactive Windows desktop, Python 3 with sqlite3, and both executables in one folder.
# Never click Read before verifying the unique synthetic file in the import window.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class ThirdPartyPicker
{
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public int left, top, right, bottom;
    }

    delegate bool Visit(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visit callback, IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, string value);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, StringBuilder value);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);

    // NavigationViewItem with SelectsOnInvoked=false may expose selection only.
    // Send Enter only to this preview's focused child HWND.
    public static void ActivateNavigation(IntPtr window, int pid)
    {
        var info = new GuiThreadInfo { size = Marshal.SizeOf<GuiThreadInfo>() };
        uint thread = GetWindowThreadProcessId(window, out int actual);
        if (thread == 0 || actual != pid || !GetGUIThreadInfo(thread, ref info) ||
            (info.active != window && info.active != info.focus) ||
            GetWindowThreadProcessId(info.focus, out actual) != thread || actual != pid ||
            !PostMessageW(info.focus, 0x100, (IntPtr)13, (IntPtr)0x1C0001) ||
            !PostMessageW(info.focus, 0x101, (IntPtr)13, (IntPtr)unchecked((int)0xC01C0001)))
            throw new InvalidOperationException("Could not invoke isolated sidebar item.");
    }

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
        SendMessage(field, 0xC, IntPtr.Zero, path);
        var actual = new StringBuilder(1024);
        SendMessage(field, 0xD, (IntPtr)actual.Capacity, actual);
        if (actual.ToString() != path || !Matches(dialog, pid, "#32770") ||
            !PostMessageW(dialog, 0x111, (IntPtr)1, IntPtr.Zero))
            throw new InvalidOperationException("Could not confirm isolated source path.");
        return true;
    }
}
'@

$exe = (Resolve-Path -LiteralPath $Executable).Path
$directory = Split-Path -Parent $exe
$importer = (Resolve-Path -LiteralPath (Join-Path $directory 'FurinaChronicle.Importer.exe')).Path
$python = (Get-Command python -CommandType Application | Select-Object -First 1).Source
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaThirdParty-').FullName
$database = Join-Path $sandbox 'UI1/WinUI/ui1-preview.db3'
$fileName = "fixture-$([guid]::NewGuid().ToString('N')).db"
$file = Join-Path $sandbox $fileName
$launch = @{
    WorkingDirectory = $directory
    Environment = @{ FURINA_UI1_DIRECTORY = $sandbox }
    WindowStyle = 'Hidden'
    PassThru = $true
}

$fixture = @'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    db.executescript("""
        CREATE TABLE gacha_archives (InnerId TEXT PRIMARY KEY, Uid TEXT);
        CREATE TABLE gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time);
        INSERT INTO gacha_archives VALUES ('synthetic', '100000001');
        INSERT INTO gacha_items VALUES
            ('synthetic', 400, 301, 900000000000000001, 10000089, '2025-01-01 03:04:05+08:00'),
            ('synthetic', 301, 301, 900000000000000002, 11301, '2025-01-01 03:04:05+08:00');
        CREATE TABLE achievement_archives (InnerId TEXT PRIMARY KEY, Name TEXT);
        CREATE TABLE achievements (ArchiveId, Id, Current, Status, Time);
        INSERT INTO achievement_archives VALUES ('50348cb2-068e-4614-a961-4943d8085120', '独立成就档案');
        INSERT INTO achievements VALUES ('50348cb2-068e-4614-a961-4943d8085120', 80008, 7, 1, '1970-01-01 08:00:00+08:00');
    """)
'@
& $python -I -c $fixture $file
if ($LASTEXITCODE -ne 0) { throw 'Could not create the synthetic Hutao database.' }
$original = Get-FileHash -LiteralPath $file

function Assert-ThirdPartyRows([int] $Expected, [int] $Achievements = 0) {
    # Query only the isolated preview target. Require exact UID, item ids, source and original time zone.
    $check = @'
import pathlib, sqlite3, sys
uri = pathlib.Path(sys.argv[1]).as_uri() + '?mode=ro'
with sqlite3.connect(uri, uri=True) as db:
    rows = db.execute("""
        SELECT p.Name, a.Uid, g.ExternalRecordId, g.ItemId, g.SourceProvider, g.TimeOffsetMinutes
        FROM GachaRecords g JOIN GameAccounts a ON a.Id = g.GameAccountId
        JOIN PlayerArchives p ON p.Id = a.PlayerArchiveId
        WHERE g.ExternalRecordId IN ('900000000000000001', '900000000000000002')
        ORDER BY g.ExternalRecordId
    """).fetchall()
    expected = [('01 合成档案', '100000001', '900000000000000001', '10000089', 'hutao', 480),
                ('01 合成档案', '100000001', '900000000000000002', '11301', 'hutao', 480)]
    if rows != expected[:int(sys.argv[2])]:
        sys.exit('Unexpected fixture rows in isolated target.')
    achievements = db.execute("""
        SELECT p.Name, a.Uid FROM AchievementRecords r JOIN GameAccounts a ON a.Id = r.GameAccountId
        JOIN PlayerArchives p ON p.Id = a.PlayerArchiveId WHERE r.AchievementId = 80008
    """).fetchall()
    if achievements != [('01 合成档案', '100000002')][:int(sys.argv[3])]:
        sys.exit('Unassigned or incorrectly assigned achievement in isolated target.')
'@
    & $python -I -c $check $database $Expected $Achievements
    if ($LASTEXITCODE -ne 0) { throw "Expected $Expected synthetic pulls." }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $original.Hash) { throw 'Source database changed.' }
    foreach ($suffix in '-wal', '-shm', '-journal') {
        if (Test-Path -LiteralPath "$file$suffix") { throw 'Unexpected source database sidecar.' }
    }
}

function Wait-ThirdPartyCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(35)
    do {
        if ($app.HasExited) { throw "Preview exited while waiting for $Description ($($app.ExitCode))" }
        try {
            $result = & $Check
            if ($result) { return $result }
        } catch [ElementNotAvailableException] {
            # The popup tree can be replaced while the confirmation opens or closes.
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Find-ThirdPartyElement([AutomationElement] $Root, [string] $Id) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    $control = $Root.FindFirst([TreeScope]::Descendants, $condition)
    if ($control -and $control.Current.ProcessId -eq $app.Id -and !$control.Current.IsOffscreen) { $control }
}

function Get-ThirdPartyControl([string] $Id, [switch] $Popup) {
    Wait-ThirdPartyCondition $Id {
        $control = Find-ThirdPartyElement $window $Id
        if (!$control -and $Popup) {
            foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $processFilter)) {
                $control = Find-ThirdPartyElement $top $Id
                if ($control) { break }
            }
        }
        if ($control -and $control.Current.IsEnabled) { $control }
    }
}

function Invoke-ThirdPartyButton([string] $Id) {
    (Get-ThirdPartyControl $Id).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}

function Get-ThirdPartyWindow {
    Wait-ThirdPartyCondition 'separate import window in the original process' {
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $processFilter)) {
            if (!$top.Current.NativeWindowHandle -or $top.Current.NativeWindowHandle -eq $mainHandle.ToInt64()) { continue }
            if ((Find-ThirdPartyElement $top 'ThirdPartyWindow') -or (Find-ThirdPartyElement $top 'ThirdPartyBrowse')) {
                return $top
            }
        }
    }
}

function Select-ThirdPartyItem([string] $Id, [string] $Name) {
    # The isolated Windows host seeds three archives, including two copies of the same UID.
    $combo = Get-ThirdPartyControl $Id
    $expand = $combo.GetCurrentPattern([ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Start-Sleep -Milliseconds 400
    $condition = [AndCondition]::new(
        [PropertyCondition]::new([AutomationElement]::NameProperty, $Name),
        [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::ListItem))
    $item = Wait-ThirdPartyCondition 'target archive in importer' {
        $candidate = $combo.FindFirst([TreeScope]::Descendants, $condition)
        if ($candidate -and !$candidate.Current.IsOffscreen) { return $candidate }
        foreach ($top in [AutomationElement]::RootElement.FindAll([TreeScope]::Children, $processFilter)) {
            if ($top.Current.NativeWindowHandle -eq $mainHandle.ToInt64()) { continue }
            $candidate = $top.FindFirst([TreeScope]::Descendants, $condition)
            if ($candidate -and !$candidate.Current.IsOffscreen) { return $candidate }
        }
    }
    try { $item.GetCurrentPattern([SelectionItemPattern]::Pattern).Select() }
    catch {
        # A selection can synchronously close the popup and invalidate its item peer.
        # Require the exact new selection below even if UIA wrapped this as a COM error.
    }
    $null = Wait-ThirdPartyCondition "selected item in $Id" {
        $selected = $combo.GetCurrentPattern([SelectionPattern]::Pattern).Current.GetSelection()
        $selected.Count -eq 1 -and $selected[0].Current.Name -eq $Name
    }
    if ($expand.Current.ExpandCollapseState -eq [ExpandCollapseState]::Expanded) { $expand.Collapse() }
}

function Read-ThirdPartyFixture {
    $owner = [IntPtr]$window.Current.NativeWindowHandle
    Invoke-ThirdPartyButton 'ThirdPartyBrowse'
    $null = Wait-ThirdPartyCondition 'importer file picker' {
        [ThirdPartyPicker]::Submit($owner, $app.Id, $file)
    }
    $files = Get-ThirdPartyControl 'ThirdPartyFiles'
    $null = Wait-ThirdPartyCondition 'verified synthetic source selection' {
        $pattern = $null
        if ($files.TryGetCurrentPattern([SelectionPattern]::Pattern, [ref]$pattern)) {
            $selected = $pattern.Current.GetSelection()
            if ($selected.Count -eq 1) { return $selected[0].Current.Name -eq $file }
        }
        if ($files.TryGetCurrentPattern([ValuePattern]::Pattern, [ref]$pattern)) {
            return $pattern.Current.Value -eq $file
        }
        return $false
    }
    Invoke-ThirdPartyButton 'ThirdPartyRead'
    Select-ThirdPartyItem 'ThirdPartyArchives' '01 合成档案'
    $null = Get-ThirdPartyControl 'ThirdPartyPreview'
}

function Invoke-ThirdPartyConfirmation([string] $Action, [switch] $Duplicates) {
    Invoke-ThirdPartyButton 'ThirdPartyPreview'
    $dialog = Get-ThirdPartyControl 'ThirdPartyConfirm' -Popup
    if ($Duplicates) {
        $null = Wait-ThirdPartyCondition 'confirmation reporting two duplicates' {
            $text = foreach ($node in $dialog.FindAll([TreeScope]::Subtree, [Condition]::TrueCondition)) {
                $node.Current.Name
            }
            ($text -join ' ') -match '重复\s*2\s*条'
        }
    }
    $button = Wait-ThirdPartyCondition "confirmation $Action" {
        $dialog.FindFirst([TreeScope]::Descendants, [AndCondition]::new(
            [PropertyCondition]::new([AutomationElement]::NameProperty, $Action),
            [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Button)))
    }
    $button.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}

function Close-ThirdPartyWindow {
    $null = Wait-ThirdPartyCondition 'idle import window' {
        $close = Find-ThirdPartyElement $window 'ThirdPartyClose'
        $close -and $close.Current.IsEnabled -and $close.Current.Name -eq '关闭'
    }
    Invoke-ThirdPartyButton 'ThirdPartyClose'
    $null = Wait-ThirdPartyCondition 'original window re-enabled' {
        $entry = Find-ThirdPartyElement $main 'ThirdPartyImport'
        $entry -and $entry.Current.IsEnabled
    }
}

$app = Start-Process -FilePath $exe @launch
try {
    $processFilter = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
    $mainHandle = Wait-ThirdPartyCondition 'main window' {
        $app.Refresh()
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
    }
    $main = $window = [AutomationElement]::FromHandle($mainHandle)
    if ($main.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
    $nav = Get-ThirdPartyControl 'ThirdPartyImport'
    $pattern = $null
    if ($nav.TryGetCurrentPattern([InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } else {
        $nav.SetFocus()
        $null = Wait-ThirdPartyCondition 'sidebar focus' { $nav.Current.HasKeyboardFocus }
        [ThirdPartyPicker]::ActivateNavigation($mainHandle, $app.Id)
    }
    $window = Get-ThirdPartyWindow
    Read-ThirdPartyFixture
    Assert-ThirdPartyRows 0
    Invoke-ThirdPartyConfirmation '取消'
    $null = Get-ThirdPartyControl 'ThirdPartyPreview'
    Assert-ThirdPartyRows 0
    Write-Output 'PASS  Sidebar, synthetic source, preview and cancel without writing'

    Invoke-ThirdPartyConfirmation '确认导入'
    $null = Wait-ThirdPartyCondition 'two imported pulls' {
        $status = Find-ThirdPartyElement $window 'ThirdPartyStatus'
        $status -and $status.Current.Name -match '已写入\s*2\s*条'
    }
    Assert-ThirdPartyRows 2
    Close-ThirdPartyWindow
    Write-Output 'PASS  Two pulls imported to one archive only, source unchanged'

    $redirect = Start-Process -FilePath $importer @launch
    try {
        if (!$redirect.WaitForExit(15000) -or $redirect.ExitCode -ne 0) {
            throw 'The standalone importer did not redirect and exit cleanly.'
        }
    } finally {
        if (!$redirect.HasExited) { $redirect.Kill() }
        $redirect.Dispose()
    }
    $window = Get-ThirdPartyWindow
    Read-ThirdPartyFixture
    Invoke-ThirdPartyConfirmation '关闭' -Duplicates
    Close-ThirdPartyWindow
    Assert-ThirdPartyRows 2
    Write-Output 'PASS  Standalone importer redirected to the original process, two duplicates skipped'

    $app.Refresh()
    if (!$app.CloseMainWindow()) { throw 'Preview window is unavailable.' }
    if (!$app.WaitForExit(1200)) { $null = $app.CloseMainWindow() }
    if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'The preview did not exit cleanly.' }
    if (Test-Path -LiteralPath (Join-Path $sandbox 'UI1/WinUI/session.lock')) { throw 'Session lock retained.' }
    Assert-ThirdPartyRows 2
    Write-Output 'PASS  Clean shutdown and persisted rows'

    $app.Dispose()
    $mainHandle = [IntPtr]::Zero
    $app = Start-Process -FilePath $importer @launch
    $processFilter = [PropertyCondition]::new([AutomationElement]::ProcessIdProperty, [int]$app.Id)
    $window = Get-ThirdPartyWindow
    Read-ThirdPartyFixture
    Select-ThirdPartyItem 'ThirdPartyMapping1' 'UID 100000002 · 天空岛（官服）'
    Invoke-ThirdPartyConfirmation '确认导入'
    $null = Wait-ThirdPartyCondition 'one manually assigned achievement' {
        $status = Find-ThirdPartyElement $window 'ThirdPartyStatus'
        $status -and $status.Current.Name -match '已写入\s*1\s*条'
    }
    Invoke-ThirdPartyButton 'ThirdPartyClose'
    if (!$app.WaitForExit(15000) -or $app.ExitCode -ne 0) { throw 'Cold-start importer did not exit cleanly.' }
    Assert-ThirdPartyRows 2 1
    Write-Output 'PASS  Cold start, explicit assignment of an unbound achievement to a different UID and shutdown'
} finally {
    if (!$app.HasExited) { $app.Kill() }
    $app.Dispose()
}
