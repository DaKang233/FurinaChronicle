// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using static FurinaChronicle.Windows.Interop.TrayNative;

namespace FurinaChronicle.Windows.Shell;

internal enum TrayCommand : uint
{
    Show = 1, Hide, Gacha, Challenges, Achievements, Diary, Settings, Exit, Bag
}

// The main HWND receives both the version 4 notification callbacks and Explorer's
// TaskbarCreated broadcast. No secondary window, polling loop or extra app lifetime.
internal sealed class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private readonly uint taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly SubclassProc callback;
    private readonly DispatcherQueue dispatcher;
    private readonly Action<TrayCommand> execute;
    private readonly Func<bool> canHide;
    private NotifyIconData data;
    private bool attached;
    private bool menuOpen;

    internal TrayIcon(nint window, string iconPath, DispatcherQueue dispatcher,
        Func<bool> canHide, Action<TrayCommand> execute)
    {
        this.dispatcher = dispatcher;
        this.canHide = canHide;
        this.execute = execute;
        callback = OnMessage; // Keep the delegate rooted for as long as the subclass exists.
        int size = GetSystemMetricsForDpi(49 /* SM_CXSMICON */, GetDpiForWindow(window));
        data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = window,
            Id = IconId,
            Flags = NifMessage | NifIcon | NifTip | NifShowTip,
            Callback = CallbackMessage,
            Icon = LoadImageW(0, iconPath, ImageIcon, size, size, LoadFromFile),
            Tip = "FurinaChronicle",
            Version = 4,
        };
        attached = data.Icon != 0 && taskbarCreated != 0 && SetWindowSubclass(window, callback, IconId, 0);
    }

    // Re-check the icon before hiding. Explorer can disappear between startup and a close.
    internal bool EnsureVisible()
    {
        if (!attached) return false;
        if (!Shell_NotifyIconW(NimModify, ref data) && !Shell_NotifyIconW(NimAdd, ref data)) return false;
        if (Shell_NotifyIconW(NimSetVersion, ref data)) return true;
        Shell_NotifyIconW(NimDelete, ref data);
        return false;
    }

    private nint OnMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint context)
    {
        // Leave the native window callback before touching XAML, entering a menu loop or closing.
        if (message == taskbarCreated)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (attached && !EnsureVisible()) execute(TrayCommand.Show);
            });
        }
        else if (message == CallbackMessage && (ushort)(lParam >> 16) == IconId)
        {
            switch ((ushort)lParam)
            {
                case NinSelect:
                case NinKeySelect:
                    dispatcher.TryEnqueue(() => { if (attached) execute(TrayCommand.Show); });
                    break;
                case WmContextMenu:
                    int x = (short)wParam;
                    int y = (short)(wParam >> 16);
                    dispatcher.TryEnqueue(() => ShowMenu(x, y));
                    break;
            }
            return 0;
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        if (!attached || menuOpen) return;
        // Some Shell versions omit the anchor for keyboard-invoked context menus.
        if (((x == -1 && y == -1) || (x == 0 && y == 0)) && GetCursorPos(out Point point))
        {
            x = point.X;
            y = point.Y;
        }
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        menuOpen = true;
        uint selected;
        try
        {
            if (canHide()) AppendMenuW(menu, 0, (nuint)TrayCommand.Hide, AppLanguage.Text("Hide main window"));
            else AppendMenuW(menu, 0, (nuint)TrayCommand.Show, AppLanguage.Text("Show main window"));
            AppendMenuW(menu, MenuSeparator, 0, null);
            AppendMenuW(menu, 0, (nuint)TrayCommand.Gacha, AppLanguage.Text("Gacha records"));
            AppendMenuW(menu, 0, (nuint)TrayCommand.Challenges, AppLanguage.Text("Challenges"));
            AppendMenuW(menu, 0, (nuint)TrayCommand.Achievements, AppLanguage.Text("Achievements"));
            AppendMenuW(menu, 0, (nuint)TrayCommand.Bag, AppLanguage.Text("Bag history"));
            AppendMenuW(menu, 0, (nuint)TrayCommand.Diary, AppLanguage.Text("Travelers Diary"));
            AppendMenuW(menu, 0, (nuint)TrayCommand.Settings, AppLanguage.Text("Settings"));
            AppendMenuW(menu, MenuSeparator, 0, null);
            AppendMenuW(menu, 0, (nuint)TrayCommand.Exit, AppLanguage.Text("Exit"));
            SetForegroundWindow(data.Window);
            selected = TrackPopupMenuEx(menu, TrackRightButton | TrackReturnCommand | TrackNoNotify,
                x, y, data.Window, 0);
        }
        finally
        {
            // Complete the menu activation so the next right-click works on a hidden window.
            PostMessageW(data.Window, 0, 0, 0);
            DestroyMenu(menu);
            menuOpen = false;
        }
        if (attached && selected != 0) execute((TrayCommand)selected);
    }

    public void Dispose()
    {
        if (attached)
        {
            attached = false;
            Shell_NotifyIconW(NimDelete, ref data);
            RemoveWindowSubclass(data.Window, callback, IconId);
        }
        if (data.Icon != 0)
        {
            DestroyIcon(data.Icon);
            data.Icon = 0;
        }
    }
}
