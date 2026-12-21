# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
using namespace System.Windows.Automation

# Run on an interactive Windows desktop with Explorer. Only the test window receives
# messages. TaskbarCreated is simulated without touching Explorer or other apps.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Executable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TrayProbe
{
    [StructLayout(LayoutKind.Sequential)]
    struct IconId { public int size; public IntPtr window; public uint id; public Guid guid; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconDataV1
    {
        public int size;
        public IntPtr window;
        public uint id, flags, callback;
        public IntPtr icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string tip;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public Rect caretRect;
    }

    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref IconId icon, out Rect rect);
    [DllImport("shell32.dll")] static extern bool Shell_NotifyIconW(uint action, ref IconDataV1 icon);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string cls, string name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] static extern int GetMenuState(IntPtr menu, int index, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetMenuString(IntPtr menu, int index, System.Text.StringBuilder text, int size, uint flags);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);

    public static bool HasIcon(IntPtr window)
    {
        var icon = new IconId { size = Marshal.SizeOf<IconId>(), window = window, id = 1 };
        return Shell_NotifyIconGetRect(ref icon, out _) >= 0;
    }

    // Process.MainWindowHandle omits invisible windows.
    public static IntPtr FindTrayWindow(int pid)
    {
        IntPtr window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, null, null)) != IntPtr.Zero)
        {
            if (GetWindowThreadProcessId(window, out int owner) != 0 && owner == pid && HasIcon(window))
                return window;
        }
        return IntPtr.Zero;
    }

    public static void RemoveTestIcon(IntPtr window, int pid)
    {
        var icon = new IconDataV1 { size = Marshal.SizeOf<IconDataV1>(), window = window, id = 1 };
        if (GetWindowThreadProcessId(window, out int actual) == 0 || actual != pid ||
            !Shell_NotifyIconW(2, ref icon))
            throw new InvalidOperationException("Failed to remove the isolated test icon.");
    }

    public static IntPtr Menu(IntPtr window, int pid)
    {
        var info = new GuiThreadInfo { size = Marshal.SizeOf<GuiThreadInfo>() };
        uint thread = GetWindowThreadProcessId(window, out int actual);
        if (thread == 0 || actual != pid || !GetGUIThreadInfo(thread, ref info) || info.menuOwner != window)
            return IntPtr.Zero;
        IntPtr popup = IntPtr.Zero;
        while ((popup = FindWindowEx(IntPtr.Zero, popup, "#32768", null)) != IntPtr.Zero)
        {
            if (GetWindowThreadProcessId(popup, out int owner) == thread && owner == pid)
                return SendMessageW(popup, 0x1E1, IntPtr.Zero, IntPtr.Zero); // MN_GETHMENU
        }
        return IntPtr.Zero;
    }

    public static string Highlight(IntPtr menu)
    {
        for (int i = 0; i < GetMenuItemCount(menu); i++)
        {
            if ((GetMenuState(menu, i, 0x400) & 0x80) == 0) continue; // MF_BYPOSITION, MF_HILITE
            var text = new System.Text.StringBuilder(80);
            GetMenuString(menu, i, text, text.Capacity, 0x400);
            return text.ToString();
        }
        return "";
    }

    public static void Post(IntPtr window, int pid, uint message, int w, int l)
    {
        if (GetWindowThreadProcessId(window, out int actual) == 0 || actual != pid ||
            message == 0 || !PostMessageW(window, message, (IntPtr)w, (IntPtr)l))
            throw new InvalidOperationException("Failed to post to the isolated test window.");
    }
}
'@

$exe = (Resolve-Path -LiteralPath $Executable).Path
$sandbox = [IO.Directory]::CreateTempSubdirectory('FurinaTray-').FullName
$lockFile = Join-Path $sandbox 'UI1/WinUI/session.lock'
$launch = @{
    FilePath = $exe
    WorkingDirectory = Split-Path -Parent $exe
    Environment = @{ FURINA_UI1_DIRECTORY = $sandbox }
    PassThru = $true
    WindowStyle = 'Hidden'
}

function Wait-TrayCondition([string] $Description, [scriptblock] $Check) {
    $deadline = [DateTime]::UtcNow.AddSeconds(35)
    do {
        if ($app.HasExited) { throw "Exited while waiting for $Description ($($app.ExitCode))" }
        $result = & $Check
        if ($result) { return $result }
        Start-Sleep -Milliseconds 50
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $Description"
}

function Get-TrayControl([string] $Id) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id)
    Wait-TrayCondition $Id {
        $control = $window.FindFirst([TreeScope]::Descendants, $condition)
        if ($control -and $control.Current.IsEnabled -and !$control.Current.IsOffscreen) { $control }
    }
}

function Select-TrayDestination([string] $Id) {
    $control = Get-TrayControl $Id
    $pattern = $null
    if ($control.TryGetCurrentPattern([SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
    } else {
        $control.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    }
}

function Send-TrayMessage([uint32] $Message, [int] $W = 0, [int] $L = 0) {
    [TrayProbe]::Post($hwnd, $app.Id, $Message, $W, $L)
}

function Invoke-TrayMenu([string] $Label) {
    # Only send keys to our own HWND while its native menu is open.
    Send-TrayMessage 0x8321 0x640064 0x1007B
    $menu = Wait-TrayCondition 'tray context menu' {
        $handle = [TrayProbe]::Menu($hwnd, $app.Id)
        if ($handle -ne [IntPtr]::Zero) { $handle }
    }
    for ($i = 0; $i -lt 10; $i++) {
        if ([TrayProbe]::Menu($hwnd, $app.Id) -ne $menu) { throw 'Menu closed before selection.' }
        $current = [TrayProbe]::Highlight($menu)
        if ($current -eq $Label) {
            Send-TrayMessage 0x100 0x0D # VK_RETURN
            return
        }
        Send-TrayMessage 0x100 0x28 # VK_DOWN
        $null = Wait-TrayCondition 'new highlighted command' {
            if ([TrayProbe]::Menu($hwnd, $app.Id) -ne $menu) { throw 'Menu was dismissed.' }
            [TrayProbe]::Highlight($menu) -ne $current
        }
    }
    throw "Menu item not found: $Label"
}

function Hide-TrayWindow([switch] $FromMenu) {
    if ($FromMenu) { Invoke-TrayMenu '隐藏主窗口' }
    else { Send-TrayMessage 0x10 } # WM_CLOSE
    $null = Wait-TrayCondition 'hidden window with tray icon' {
        ![TrayProbe]::IsWindowVisible($hwnd) -and [TrayProbe]::HasIcon($hwnd)
    }
    if ((Get-Content -LiteralPath $lockFile -Raw | ConvertFrom-Json).processId -ne $app.Id) {
        throw 'Session lock lost while hidden.'
    }
}

function Assert-TrayExit {
    if (!$app.WaitForExit(20000)) { throw 'Timed out waiting for exit.' }
    if ($app.ExitCode -ne 0) { throw "Unexpected exit code $($app.ExitCode)" }
    if ([TrayProbe]::HasIcon($hwnd)) { throw 'Tray icon remains after exit.' }
    if (Test-Path -LiteralPath $lockFile) { throw 'Session lock file remains after exit.' }
}

function Restore-TrayByLaunchingAgain {
    $second = Start-Process @launch
    try {
        if (!$second.WaitForExit(15000) -or $second.ExitCode -ne 0) { throw 'Second instance did not exit.' }
    } finally {
        if (!$second.HasExited) { $second.Kill() }
        $second.Dispose()
    }
    $null = Wait-TrayCondition 'second launch restore' { [TrayProbe]::IsWindowVisible($hwnd) }
}

Write-Output "Isolated preview directory $sandbox"
foreach ($scenario in 'Default', 'Enable', 'Reopen', 'TrayLaunch', 'Recovery') {
    if ($scenario -eq 'Recovery') {
        # A stale session lock must surface the startup warning even with StartToTray enabled.
        Set-Content -LiteralPath $lockFile -Encoding utf8 -Value (
            @{ processId=2147483647; startedUtc='2000-01-01T00:00:00Z'; machineName='Test'; version='0'; hostKind='WinUI' } |
                ConvertTo-Json -Compress)
    }
    $app = Start-Process @launch
    try {
        if ($scenario -eq 'TrayLaunch') {
            $hwnd = Wait-TrayCondition 'hidden startup with live session' {
                $handle = [TrayProbe]::FindTrayWindow($app.Id)
                if ($handle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $lockFile)) { $handle }
            }
            if ([TrayProbe]::IsWindowVisible($hwnd)) { throw 'Startup should be hidden.' }
            Restore-TrayByLaunchingAgain
        } else {
            $hwnd = Wait-TrayCondition 'main window' {
                $app.Refresh()
                if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle }
            }
        }
        $window = [AutomationElement]::FromHandle($hwnd)
        if ($window.Current.ProcessId -ne $app.Id) { throw 'Unexpected UIA process.' }
        $null = Wait-TrayCondition 'Explorer tray registration' { [TrayProbe]::HasIcon($hwnd) }

        if ($scenario -eq 'Default') {
            Select-TrayDestination 'Ui1Navigation'
            $null = Get-TrayControl 'Ui1Archive'
            Send-TrayMessage 0x10
            Send-TrayMessage 0x10
            Assert-TrayExit
            Write-Output 'PASS  Gacha page, default close and session cleanup'
            continue
        }

        Select-TrayDestination 'Ui4NavigationSettings'
        $logon = (Get-TrayControl 'SettingsStartAtLogon').GetCurrentPattern([TogglePattern]::Pattern)
        $startup = (Get-TrayControl 'SettingsStartToTray').GetCurrentPattern([TogglePattern]::Pattern)
        $toggle = (Get-TrayControl 'SettingsCloseToTray').GetCurrentPattern([TogglePattern]::Pattern)
        if ($scenario -eq 'Enable') {
            foreach ($switch in $logon, $startup, $toggle) {
                if ($switch.Current.ToggleState -ne [ToggleState]::Off) { throw 'Unexpected default setting.' }
            }
            $logon.Toggle()
            $null = Wait-TrayCondition 'simulated login registration' {
                $logon.Current.ToggleState -eq [ToggleState]::On -and
                    (Test-Path -LiteralPath (Join-Path $sandbox 'UI4/WinUI/settings/preview-start-at-logon.json'))
            }
            $toggle.Toggle()
        } elseif ($scenario -eq 'Reopen') {
            if ($logon.Current.ToggleState -ne [ToggleState]::On -or $startup.Current.ToggleState -ne [ToggleState]::Off) {
                throw 'Login launch must be independent of hidden startup.'
            }
            $logon.Toggle()
            $startup.Toggle()
            $null = Wait-TrayCondition 'start hidden without login registration' {
                $logon.Current.ToggleState -eq [ToggleState]::Off -and $startup.Current.ToggleState -eq [ToggleState]::On
            }
        } else {
            if ($logon.Current.ToggleState -ne [ToggleState]::Off -or $startup.Current.ToggleState -ne [ToggleState]::On) {
                throw 'Unexpected persisted startup settings.'
            }
            if ($scenario -eq 'Recovery') {
                $startup.Toggle()
                $toggle.Toggle()
                $null = Wait-TrayCondition 'normal close' { $toggle.Current.ToggleState -eq [ToggleState]::Off }
                Send-TrayMessage 0x10
                Assert-TrayExit
                Write-Output 'PASS  Visible recovery after stale lock with hidden startup enabled'
                continue
            }
            Write-Output 'PASS  Independent settings, hidden startup and second launch restore'
        }
        $null = Wait-TrayCondition 'close to tray enabled' { $toggle.Current.ToggleState -eq [ToggleState]::On }
        Hide-TrayWindow

        if ($scenario -eq 'Enable') {
            [TrayProbe]::RemoveTestIcon($hwnd, $app.Id)
            $null = Wait-TrayCondition 'missing test icon' { ![TrayProbe]::HasIcon($hwnd) }
            Send-TrayMessage ([TrayProbe]::RegisterWindowMessage('TaskbarCreated'))
            $null = Wait-TrayCondition 'restored test icon' { [TrayProbe]::HasIcon($hwnd) }
            foreach ($notification in 0x400, 0x401) { # NIN_SELECT, NIN_KEYSELECT
                Send-TrayMessage 0x8321 0 (0x10000 -bor $notification)
                $null = Wait-TrayCondition 'tray restore' { [TrayProbe]::IsWindowVisible($hwnd) }
                $window = [AutomationElement]::FromHandle($hwnd)
                $null = Get-TrayControl 'SettingsCloseToTray'
                Hide-TrayWindow
            }
            Restore-TrayByLaunchingAgain
            Send-TrayMessage 0x112 0xF020 # WM_SYSCOMMAND, SC_MINIMIZE
            $null = Wait-TrayCondition 'minimized window' { [TrayProbe]::IsIconic($hwnd) }
            Send-TrayMessage 0x8321 0 0x10400
            $null = Wait-TrayCondition 'restore from minimized' { ![TrayProbe]::IsIconic($hwnd) }
            Hide-TrayWindow
            Write-Output 'PASS  Hide, icon re-registration, mouse and keyboard callbacks, second launch and minimize'
        } elseif ($scenario -eq 'Reopen') {
            $pages = [ordered]@{
                '抽卡记录' = 'Ui1Archive'
                '周期挑战' = 'Ui5ChallengeModePicker'
                '旅行者札记' = 'DiaryArchivePicker'
                '成就记录' = 'AchievementAccountPicker'
                '设置' = 'SettingsCloseToTray'
            }
            foreach ($page in $pages.GetEnumerator()) {
                Invoke-TrayMenu $page.Key
                $null = Wait-TrayCondition 'menu restore' { [TrayProbe]::IsWindowVisible($hwnd) }
                $window = [AutomationElement]::FromHandle($hwnd)
                $null = Get-TrayControl $page.Value
                Write-Output "PASS  $($page.Key)"
                Hide-TrayWindow -FromMenu
            }
        }

        Invoke-TrayMenu '退出'
        Assert-TrayExit
        Write-Output "PASS  $scenario, exit from tray, session cleanup"
    } finally {
        if (!$app.HasExited) { $app.Kill() }
        $app.Dispose()
    }
}
