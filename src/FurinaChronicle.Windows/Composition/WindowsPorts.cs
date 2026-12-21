// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FurinaChronicle.Windows.Composition;

// Window-associated system file dialogs. Every page uses this port instead of re-implementing
// picker initialization; the owner window is set once by MainWindow.
public interface IFilePickerService
{
    void SetOwner(Window owner);

    Task<StorageFile?> PickOpenFileAsync(string extension);

    Task<StorageFile?> PickSaveFileAsync(string suggestedName, string typeLabel, string extension);

    Task<StorageFolder?> PickFolderAsync();
}

public sealed class WindowsFilePickerService : IFilePickerService
{
    private Window? owner;

    public void SetOwner(Window window) => owner = window;

    public async Task<StorageFile?> PickOpenFileAsync(string extension)
    {
        if (owner is null) return null;
        // Keep both file pickers usable when the desktop host is elevated.
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(owner.AppWindow.Id)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            ViewMode = Microsoft.Windows.Storage.Pickers.PickerViewMode.List
        };
        picker.FileTypeFilter.Add(extension);
        var result = await picker.PickSingleFileAsync();
        if (string.IsNullOrEmpty(result?.Path)) return null;
        return await StorageFile.GetFileFromPathAsync(result.Path);
    }

    public async Task<StorageFile?> PickSaveFileAsync(
        string suggestedName,
        string typeLabel,
        string extension)
    {
        if (owner is null) return null;
        // The Windows App SDK picker also works when the desktop host is elevated.
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(owner.AppWindow.Id)
        {
            SuggestedFileName = suggestedName,
            DefaultFileExtension = extension,
            ShowOverwritePrompt = true
        };
        picker.FileTypeChoices.Add(typeLabel, new List<string> { extension });
        var result = await picker.PickSaveFileAsync();
        if (string.IsNullOrEmpty(result?.Path)) return null;
        // This picker only supplies a destination path. Leave any existing contents
        // intact until the caller is ready to write its completed export.
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(result.Path)!);
        return await folder.CreateFileAsync(Path.GetFileName(result.Path), CreationCollisionOption.OpenIfExists);
    }

    public async Task<StorageFolder?> PickFolderAsync()
    {
        if (owner is null) return null;
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(owner));
        return await picker.PickSingleFolderAsync();
    }
}
