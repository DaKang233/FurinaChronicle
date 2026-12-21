// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Drawing;
using System.Runtime.InteropServices;

namespace FurinaChronicle.Windows.Interop;

internal static class TrayNative
{
    internal const uint CallbackMessage = 0x8000 + 0x321; // WM_APP + private offset
    internal const ushort WmContextMenu = 0x007B;
    internal const ushort NinSelect = 0x0400;
    internal const ushort NinKeySelect = 0x0401;
    internal const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    internal const uint NifMessage = 1, NifIcon = 2, NifTip = 4, NifShowTip = 0x80;
    internal const uint ImageIcon = 1, LoadFromFile = 0x10;
    internal const uint MenuSeparator = 0x800;
    internal const uint TrackRightButton = 2, TrackReturnCommand = 0x100, TrackNoNotify = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct NotifyIconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, Callback;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string? Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string? InfoTitle;
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    internal delegate nint SubclassProc(nint window, uint message, nuint wParam,
        nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    internal static extern bool SetWindowSubclass(nint window, SubclassProc callback, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    internal static extern bool RemoveWindowSubclass(nint window, SubclassProc callback, nuint id);

    [DllImport("comctl32.dll")]
    internal static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern bool Shell_NotifyIconW(uint action, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll")]
    internal static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    internal static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowEnabled(nint window);

    [DllImport("user32.dll")]
    internal static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern bool AppendMenuW(nint menu, uint flags, nuint command, string? text);

    [DllImport("user32.dll")]
    internal static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);

    [DllImport("user32.dll")]
    internal static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    internal static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);
}
