// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.Windows.FileFlowValidation;

internal sealed class ValidationArchiveWorkspace(ValidationPaths paths) : IArchiveTransferWorkspace
{
    public string TemporaryDirectory => paths.Scratch;

    public Task PublishAsync(string temporaryPath, string destinationPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string source = paths.ValidateStagedExport(temporaryPath, mustExist: true);
        string target = paths.ValidateExchangePath(destinationPath, mustExist: false);
        // Both directories are in the same validation root. Do not fall back to an in-place copy.
        File.Move(source, target, overwrite: true);
        return Task.CompletedTask;
    }

    public void DeleteTemporary(string path)
    {
        try { File.Delete(paths.ValidateStagedExport(path, mustExist: false)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
