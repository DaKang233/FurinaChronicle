// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public sealed record OverviewArchiveSummary(
    Guid ArchiveId,
    string Name,
    int AccountCount,
    int RecordCount,
    string LastActivity);

public sealed record OverviewRecentActivity(
    string ArchiveName,
    string AccountLabel,
    string ItemName,
    string Rank,
    string Time,
    DateTimeOffset OccurredAt);

public sealed record OverviewSnapshot
{
    public IReadOnlyList<OverviewArchiveSummary> Archives { get; init; } = [];
    public IReadOnlyList<OverviewRecentActivity> RecentActivities { get; init; } = [];
    public IReadOnlyList<string> CoverageNotes { get; init; } = [];
    public int ArchiveCount { get; init; }
    public int AccountCount { get; init; }
    public int UnresolvedCount { get; init; }
    public int TotalGachaRecords { get; init; }
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Not loaded");
    public string? Error { get; init; }
    public string ContinueTargetLabel { get; init; } = AppLanguage.Text("Open Data · Gacha");
}

public interface IOverviewSource
{
    Task<OverviewSnapshot> LoadAsync(CancellationToken cancellationToken = default);
}

// Lightweight local aggregation for the overview page. It reuses the existing archive/account and
// paged gacha queries; it does not build a Chronicle projection or duplicate any domain logic.
public sealed class ServiceOverviewSource(
    GetPlayerArchives getArchives,
    GetGameAccounts getAccounts,
    GetUnresolvedGameAccounts getUnresolved,
    GetGachaRecordPage getGachaPage) : IOverviewSource
{
    public async Task<OverviewSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PlayerArchive> archives = await getArchives.ExecuteAsync(cancellationToken);
        IReadOnlyList<UnresolvedGameAccountDiagnostic> unresolved =
            await getUnresolved.ExecuteAsync(cancellationToken);
        var archiveSummaries = new List<OverviewArchiveSummary>(archives.Count);
        var activities = new List<OverviewRecentActivity>();
        int accountCount = 0;
        int totalRecords = 0;
        foreach (PlayerArchive archive in archives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<GameAccount> accounts =
                await getAccounts.ExecuteAsync(archive.Id, cancellationToken);
            accountCount += accounts.Count;
            int recordCount = 0;
            string lastActivity = accounts.Count == 0 ? AppLanguage.Text("No game accounts") : AppLanguage.Text("No local gacha records");
            if (accounts.Count > 0)
            {
                var labels = accounts.ToDictionary(
                    account => account.Id,
                    account => ManagementTexts.AccountLabel(account));
                GachaRecordPage page = await getGachaPage.ExecuteAsync(
                    new GachaRecordQuery(accounts.Select(account => account.Id).ToArray(), Limit: 3),
                    1,
                    3,
                    cancellationToken);
                recordCount = page.TotalCount;
                totalRecords += recordCount;
                if (page.Records.Count > 0)
                {
                    GachaRecord latest = page.Records[0];
                    lastActivity = $"{latest.ItemName ?? AppLanguage.Text("Unknown item")} · " +
                        $"{latest.Time:yyyy-MM-dd HH:mm}";
                    activities.AddRange(page.Records.Select(record => new OverviewRecentActivity(
                        archive.Name,
                        labels.GetValueOrDefault(record.GameAccountId, AppLanguage.Text("Game account")),
                        record.ItemName ?? AppLanguage.Text("Unknown item"),
                        record.RankType is int rank ? AppLanguage.Format($"{rank}-star") : AppLanguage.Text("Unknown rarity"),
                        record.Time.ToString("yyyy-MM-dd HH:mm"),
                        record.Time)));
                }
            }

            archiveSummaries.Add(new OverviewArchiveSummary(
                archive.Id,
                archive.Name,
                accounts.Count,
                recordCount,
                lastActivity));
        }

        IReadOnlyList<OverviewRecentActivity> recent = activities
            .OrderByDescending(activity => activity.OccurredAt)
            .Take(5)
            .ToArray();
        var notes = new List<string>
        {
            AppLanguage.Format($"Gacha records: {totalRecords} (isolated test data)"),
            AppLanguage.Format($"Archives and accounts: {archives.Count} archives and {accountCount} account copies"),
            unresolved.Count == 0
                ? AppLanguage.Text("All game account identities are confirmed")
                : AppLanguage.Format($"{unresolved.Count} account identities need review in Archives & Accounts"),
            AppLanguage.Text("Chronicle, Characters & Weapons, and Challenges are available. " +
                "The isolated sample only contains gacha records.")
        };
        string status = archives.Count == 0
            ? AppLanguage.Text("Create an archive under Archives & Accounts.")
            : AppLanguage.Text("Local summary loaded.");
        return new OverviewSnapshot
        {
            Archives = archiveSummaries,
            RecentActivities = recent,
            CoverageNotes = notes,
            ArchiveCount = archives.Count,
            AccountCount = accountCount,
            UnresolvedCount = unresolved.Count,
            TotalGachaRecords = totalRecords,
            Status = status,
            ContinueTargetLabel = recent.Count > 0
                ? AppLanguage.Format($"Continue viewing: {recent[0].ArchiveName} · {recent[0].AccountLabel}")
                : AppLanguage.Text("Open Data · Gacha")
        };
    }
}

public sealed class OverviewState(IOverviewSource source)
{
    public OverviewSnapshot Snapshot { get; private set; } = new();

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        Snapshot = Snapshot with { IsBusy = true, Status = AppLanguage.Text("Loading the local summary…"), Error = null };
        try
        {
            Snapshot = await source.LoadAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            Snapshot = Snapshot with
            {
                IsBusy = false,
                Status = AppLanguage.Text("Couldn't load the overview."),
                Error = AppLanguage.Text("Couldn't load the local summary. Try again.")
            };
        }
    }
}
