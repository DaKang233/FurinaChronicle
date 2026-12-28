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

    async Task<string?> PickOpenArchivePathAsync() => (await PickOpenFileAsync(".fca"))?.Path;

    async Task<string?> PickSaveArchivePathAsync(string suggestedName, string typeLabel) =>
        (await PickSaveFileAsync(suggestedName, typeLabel, ".fca"))?.Path;
}

public sealed class WindowsFilePickerService : IFilePickerService
{
    private readonly Func<string, bool, string>? validateArchivePath;
    private Window? owner;

    public WindowsFilePickerService() { }

    internal WindowsFilePickerService(Func<string, bool, string> validateArchivePath) =>
        this.validateArchivePath = validateArchivePath;

    public void SetOwner(Window window) => owner = window;

    public async Task<StorageFile?> PickOpenFileAsync(string extension)
    {
        if (validateArchivePath is not null) throw new NotSupportedException();
        string? path = await PickOpenPathAsync(extension);
        return path is null ? null : await StorageFile.GetFileFromPathAsync(path);
    }

    public async Task<string?> PickOpenArchivePathAsync()
    {
        if (validateArchivePath is null) return (await PickOpenFileAsync(".fca"))?.Path;
        string? path = await PickOpenPathAsync(".fca");
        return path is null ? null : validateArchivePath(path, true);
    }

    private async Task<string?> PickOpenPathAsync(string extension)
    {
        if (owner is null) return null;
        // Keep both file pickers usable when the desktop host is elevated.
        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(owner.AppWindow.Id)
        {
            SuggestedStartLocation = validateArchivePath is null
                ? Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
                : Microsoft.Windows.Storage.Pickers.PickerLocationId.ComputerFolder,
            ViewMode = Microsoft.Windows.Storage.Pickers.PickerViewMode.List
        };
        picker.FileTypeFilter.Add(extension);
        // Earlier Android providers saved full archives as .fca.zip. The reader still validates the entire package.
        if (validateArchivePath is null && extension == ".fca") picker.FileTypeFilter.Add(".zip");
        var result = await picker.PickSingleFileAsync();
        return string.IsNullOrEmpty(result?.Path) ? null : result.Path;
    }

    public async Task<StorageFile?> PickSaveFileAsync(
        string suggestedName,
        string typeLabel,
        string extension)
    {
        if (validateArchivePath is not null) throw new NotSupportedException();
        string? path = await PickSavePathAsync(suggestedName, typeLabel, extension);
        if (path is null) return null;
        // Leave any existing contents intact until the caller has a completed export.
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
        return await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.OpenIfExists);
    }

    public async Task<string?> PickSaveArchivePathAsync(string suggestedName, string typeLabel)
    {
        if (validateArchivePath is null) return (await PickSaveFileAsync(suggestedName, typeLabel, ".fca"))?.Path;
        string? path = await PickSavePathAsync(suggestedName, typeLabel, ".fca");
        return path is null ? null : validateArchivePath(path, false);
    }

    private async Task<string?> PickSavePathAsync(string suggestedName, string typeLabel, string extension)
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
        return string.IsNullOrEmpty(result?.Path) ? null : result.Path;
    }

    public async Task<StorageFolder?> PickFolderAsync()
    {
        if (validateArchivePath is not null) throw new NotSupportedException();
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
