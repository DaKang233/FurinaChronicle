// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Windows.FileFlowValidation;

namespace FurinaChronicle.Tests.Presentation;

public sealed class WinUiFileFlowValidationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"furina-winui-test-{Guid.NewGuid():N}");
    private static readonly ArchiveGeneratorInfo Generator =
        new("FurinaChronicle synthetic", "0.11.2.490", "8C.6", "synthetic", "WinUI");

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("../production")]
    [InlineData("0ada9b1c2a084ed5ac63fe27d628e9ba")]
    public void RunMustBeANonemptyCanonicalGuid(string? input)
    {
        Assert.Throws<InvalidOperationException>(() => new ValidationPaths(root, input));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void ExchangeIsPerRunAndRejectsOutsideNestedAndNonRegularFiles()
    {
        ValidationPaths first = CreateRun();
        ValidationPaths second = CreateRun();
        Assert.NotEqual(first.Database, second.Database);
        Assert.NotEqual(first.Exchange, second.Exchange);
        string proper = Path.Combine(first.Exchange, "Mixed-0128_A.FCA");
        Assert.Equal(proper, first.ValidateExchangePath(proper, mustExist: false));
        Assert.Throws<FileNotFoundException>(() => first.ValidateExchangePath(proper, mustExist: true));
        File.WriteAllText(proper, "synthetic input");
        Assert.Equal(proper, first.ValidateExchangePath(proper, mustExist: true));

        string wrongType = Path.Combine(first.Exchange, "directory.fca");
        Directory.CreateDirectory(wrongType);
        foreach (string invalid in new[]
        {
            proper + ":alternate", Path.Combine(first.Exchange, "CON.copy.fca"),
            Path.Combine(first.Exchange, "not-fca.zip"), Path.Combine(first.Exchange, "has space.fca"),
            Path.Combine(first.Exchange, "outside", "x.fca"), Path.Combine(first.Exchange, "..", "x.fca"),
            Path.Combine(second.Exchange, "x.fca"), Path.Combine(root, "x.fca"), wrongType,
        })
        {
            Assert.Throws<IOException>(() => first.ValidateExchangePath(invalid, mustExist: false));
        }
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => first.ValidateExchangePath(proper.Replace('\\', '/'), mustExist: true));
        }
        Assert.Equal("synthetic input", File.ReadAllText(proper));
    }

    [Fact]
    public void WindowsHardLinksAreRejectedForInputSaveAndRuntime()
    {
        if (!OperatingSystem.IsWindows()) return;
        ValidationPaths paths = CreateRun();
        string outside = Path.Combine(root, "outside.fca");
        File.WriteAllText(outside, "keep this synthetic sentinel");
        string linked = Path.Combine(paths.Exchange, "link.fca");
        Assert.True(CreateHardLink(linked, outside, IntPtr.Zero));
        Assert.Throws<IOException>(() => paths.ValidateExchangePath(linked, mustExist: true));
        Assert.Throws<IOException>(() => paths.ValidateExchangePath(linked, mustExist: false));
        Assert.True(CreateHardLink(paths.Database, outside, IntPtr.Zero));
        Assert.Throws<IOException>(paths.Prepare);
        Assert.Equal("keep this synthetic sentinel", File.ReadAllText(outside));
    }

    [Fact]
    public void RejectsDirectoryInDatabaseSidecarPosition()
    {
        ValidationPaths paths = CreateRun();
        Directory.CreateDirectory(paths.Database + "-wal");
        Assert.Throws<IOException>(paths.Prepare);
        Assert.False(File.Exists(paths.Database));
    }

    [Fact]
    public async Task SameRunCannotOpenTwoSessionsButCanReopenAfterDisposal()
    {
        ValidationPaths paths = CreateRun();
        await using (ValidationArchiveSession first = await ValidationArchiveSession.OpenAsync(paths))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => ValidationArchiveSession.OpenAsync(paths));
            Assert.Empty(await first.Source.GetArchivesAsync());
        }
        await using ValidationArchiveSession reopened = await ValidationArchiveSession.OpenAsync(paths);
        Assert.Empty(await reopened.Source.GetArchivesAsync());
    }

    [Fact]
    public async Task ExportWorkspaceKeepsExistingTargetIfCancelledOrSelectionRejected()
    {
        ValidationPaths paths = CreateRun();
        ValidationPaths peer = CreateRun();
        var workspace = new ValidationArchiveWorkspace(paths);
        string staged = Path.Combine(paths.Scratch, "staged.fca");
        string target = Path.Combine(paths.Exchange, "existing.fca");
        string outside = Path.Combine(peer.Exchange, "peer.fca");
        File.WriteAllText(staged, "new");
        File.WriteAllText(target, "old");
        File.WriteAllText(outside, "other run");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => workspace.PublishAsync(staged, target, new CancellationToken(canceled: true)));
        await Assert.ThrowsAsync<IOException>(() => workspace.PublishAsync(staged, outside));
        workspace.DeleteTemporary(outside);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal("other run", File.ReadAllText(outside));
        Assert.Equal("new", File.ReadAllText(staged));
        await workspace.PublishAsync(staged, target);
        Assert.Equal("new", File.ReadAllText(target));
        Assert.False(File.Exists(staged));
    }

    [Fact]
    public async Task ValidationCompositionRestoresFromBlankAndFindsOriginalReceiptAfterColdReopen()
    {
        ValidationPaths paths = CreateRun();
        ValidationPaths peer = CreateRun();
        string input = await WriteSyntheticInputAsync(paths);
        string exported = Path.Combine(paths.Exchange, "roundtrip.fca");
        ArchiveRestoreReceipt receipt;
        await using (ValidationArchiveSession session = await ValidationArchiveSession.OpenAsync(paths))
        {
            await session.State.EnterAsync();
            Assert.Empty(session.State.Snapshot.Archives);
            Assert.False(Directory.Exists(paths.RestoreScratch));
            Assert.True((await session.State.OpenPackageAsync(paths.ValidateExchangePath(input, true))).Succeeded);
            var confirmation = await session.State.AcceptPendingConfirmationsAsync();
            Assert.True(confirmation.Succeeded, confirmation.Message);
            var outcome = await session.State.ApplyAsync();
            Assert.True(outcome.Succeeded, outcome.Message);
            Assert.False(session.State.Snapshot.IsBusy);
            receipt = Assert.IsType<ArchiveRestoreReceipt>(outcome.Result?.Receipt);
            Assert.Equal(ChangeExecutionStatus.Applied, receipt.Status);
            Assert.NotEmpty(receipt.Archives);
            Assert.NotEmpty(receipt.Accounts);
            // This is only created by transaction-state verification (not staging or planning).
            Assert.Empty(Directory.EnumerateFileSystemEntries(paths.RestoreScratch));
            Assert.True((await session.State.ExportAsync(exported, Generator)).Succeeded);
        }
        Assert.True(File.Exists(exported));
        await using (ValidationArchiveSession other = await ValidationArchiveSession.OpenAsync(peer))
        {
            Assert.Empty(await other.Source.GetArchivesAsync());
            Assert.Null(await other.Source.FindReceiptAsync(receipt.OperationId));
        }
        await using (ValidationArchiveSession reopened = await ValidationArchiveSession.OpenAsync(paths))
        {
            ArchiveRestoreReceipt found = Assert.IsType<ArchiveRestoreReceipt>(
                await reopened.Source.FindReceiptAsync(receipt.OperationId));
            Assert.Equal(receipt.ReceiptId, found.ReceiptId);
            Assert.Equal(receipt.OperationId, found.OperationId);
            Assert.Equal(receipt.Status, found.Status);
            Assert.Equal(receipt.PackageFingerprint, found.PackageFingerprint);
            Assert.Equal(receipt.PlanFingerprint, found.PlanFingerprint);
            Assert.Equal(receipt.Archives.ToArray(), found.Archives.ToArray());
            Assert.Equal(receipt.Accounts.ToArray(), found.Accounts.ToArray());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostCommitRefreshFailureDoesNotHideThePersistedReceipt(bool cancelled)
    {
        ValidationPaths paths = CreateRun();
        string input = await WriteSyntheticInputAsync(paths);
        await using ValidationArchiveSession session = await ValidationArchiveSession.OpenAsync(paths);
        using var cancellation = new CancellationTokenSource();
        Exception failure = cancelled ? new OperationCanceledException() : new IOException("synthetic refresh failure");
        var source = new FailingPostCommitRefreshSource(session.Source, cancellation, failure);
        var state = new ArchiveTransferState(source, new ValidationArchiveWorkspace(paths), TimeProvider.System);
        Assert.True((await state.OpenPackageAsync(input)).Succeeded);
        Assert.True((await state.AcceptPendingConfirmationsAsync()).Succeeded);

        var outcome = await state.ApplyAsync(cancellationToken: cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.True(source.RefreshAttempted);
        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.False(state.Snapshot.IsBusy);
        Assert.False(state.Snapshot.HasPackage);
        Assert.NotNull(state.Snapshot.Error);
        Assert.Equal(outcome.Message, state.Snapshot.Status);
        ArchiveRestoreReceipt receipt = Assert.IsType<ArchiveRestoreReceipt>(outcome.Receipt);
        Assert.Equal(ChangeExecutionStatus.Applied, receipt.Status);
        Assert.Equal(receipt.ReceiptId, (await session.Source.FindReceiptAsync(receipt.OperationId))!.ReceiptId);
    }

    [Fact]
    public async Task BlockedTransactionScratchDoesNotWriteOriginalDatabaseOrReceiptAndCanRetry()
    {
        ValidationPaths paths = CreateRun();
        string input = await WriteSyntheticInputAsync(paths);
        await using ValidationArchiveSession session = await ValidationArchiveSession.OpenAsync(paths);
        await using var stream = File.OpenRead(input);
        await using IArchiveRestoreStagedPackage staged = await session.Source.StageAsync(stream);
        ArchiveRestorePlan plan = await session.Source.PlanAsync(new(staged));
        ArchiveRestoreConfirmation[] confirmations = plan.Confirmations
            .Where(item => !item.Satisfied)
            .Select(item => new ArchiveRestoreConfirmation(
                item.Kind, item.Reference, item.MarkerKey, item.MarkerVersion))
            .ToArray();
        plan = await session.Source.PlanAsync(new(staged, Confirmations: confirmations));
        Assert.True(plan.CanApply);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var request = new ArchiveRestoreApplyRequest(staged, plan, new OperationId(Guid.NewGuid()), now, now);
        File.WriteAllText(paths.RestoreScratch, "synthetic non-directory");
        await Assert.ThrowsAnyAsync<IOException>(() => session.Source.ApplyAsync(request));
        Assert.True((await session.Source.CheckFreshnessAsync(plan)).IsCurrent);
        Assert.Null(await session.Source.FindReceiptAsync(request.OperationId));
        Assert.Null(await session.Source.FindCurrentRecoveryPointAsync());
        Assert.Empty(await session.Source.GetArchivesAsync());
        Assert.Equal("synthetic non-directory", File.ReadAllText(paths.RestoreScratch));
        File.Delete(paths.RestoreScratch);
        var retry = await session.Source.ApplyAsync(request);
        Assert.Equal(ChangeExecutionStatus.Applied, retry.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(paths.RestoreScratch));
        var replay = await session.Source.ApplyAsync(request);
        Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, replay.Status);
        Assert.Equal(retry.Receipt!.ReceiptId, replay.Receipt!.ReceiptId);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private ValidationPaths CreateRun()
    {
        var paths = new ValidationPaths(root, Guid.NewGuid().ToString("D"));
        paths.Prepare();
        return paths;
    }

    private static async Task<string> WriteSyntheticInputAsync(ValidationPaths paths)
    {
        string input = Path.Combine(paths.Exchange, "synthetic-mixed.fca");
        await using SyntheticArchiveSnapshot synthetic = SyntheticArchiveSnapshot.Create("android");
        await using var destination = File.Create(input);
        await new ArchivePackageWriter().WriteAsync(destination, synthetic, Generator);
        return input;
    }

    private sealed class FailingPostCommitRefreshSource(
        IArchiveTransferSource inner, CancellationTokenSource cancellation, Exception failure) : IArchiveTransferSource
    {
        private bool committed;
        public bool RefreshAttempted { get; private set; }

        public Task<IReadOnlyList<PlayerArchive>> GetArchivesAsync(CancellationToken cancellationToken = default)
        {
            if (!committed) return inner.GetArchivesAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            RefreshAttempted = true;
            return Task.FromException<IReadOnlyList<PlayerArchive>>(failure);
        }

        public Task<IReadOnlyList<GameAccount>> GetAccountsAsync(Guid archiveId, CancellationToken cancellationToken = default) =>
            inner.GetAccountsAsync(archiveId, cancellationToken);

        public Task<ArchiveWriteResult> ExportAsync(Stream destination, ArchiveExportScope scope,
            ArchiveGeneratorInfo generator, CancellationToken cancellationToken = default) =>
            inner.ExportAsync(destination, scope, generator, cancellationToken);

        public Task<IArchiveRestoreStagedPackage> StageAsync(Stream source, CancellationToken cancellationToken = default) =>
            inner.StageAsync(source, cancellationToken);

        public Task<ArchiveRestorePlan> PlanAsync(ArchiveRestorePlanRequest request, CancellationToken cancellationToken = default) =>
            inner.PlanAsync(request, cancellationToken);

        public Task<ArchiveRestorePlanFreshness> CheckFreshnessAsync(ArchiveRestorePlan plan, CancellationToken cancellationToken = default) =>
            inner.CheckFreshnessAsync(plan, cancellationToken);

        public async Task<ArchiveRestoreApplyResult> ApplyAsync(ArchiveRestoreApplyRequest request, CancellationToken cancellationToken = default)
        {
            var outcome = await inner.ApplyAsync(request, cancellationToken);
            committed = outcome.Status == ChangeExecutionStatus.Applied;
            if (committed) cancellation.Cancel();
            return outcome;
        }

        public Task<ArchiveRestoreReceipt?> FindReceiptAsync(OperationId operation, CancellationToken cancellationToken = default) =>
            inner.FindReceiptAsync(operation, cancellationToken);

        public Task<ArchiveReplaceRecoveryPoint?> FindCurrentRecoveryPointAsync(CancellationToken cancellationToken = default) =>
            inner.FindCurrentRecoveryPointAsync(cancellationToken);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string linkName, string existingName, IntPtr reserved);
}
