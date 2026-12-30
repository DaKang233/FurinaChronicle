// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

// Lightweight local aggregation for the Android overview destination. It reuses the existing
// archive/account and paged gacha queries, builds no Chronicle projection and writes nothing.
public sealed record OverviewArchiveCard(
    Guid ArchiveId,
    string Name,
    int AccountCount,
    int RecordCount,
    string LastActivity)
{
    public string Summary => AppLanguage.Format($"Accounts {AccountCount} · Gacha records {RecordCount}");
}

public sealed record OverviewActivityCard(
    string ItemName,
    string Context,
    string Time,
    int? Rarity)
{
    public Color RarityColor => Color.FromArgb(Rarity switch
    {
        5 => "#DB9739",
        4 => "#9973D5",
        3 => "#5B9BC9",
        _ => "#918EA4"
    });
}

public partial class OverviewPageViewModel(
    GetPlayerArchives getPlayerArchives,
    GetGameAccounts getGameAccounts,
    GetUnresolvedGameAccounts getUnresolvedGameAccounts,
    GetGachaRecordPage getGachaRecordPage)
    : ObservableObject
{
    private CancellationTokenSource? activeLoad;

    public ObservableCollection<OverviewArchiveCard> Archives { get; } = [];

    public ObservableCollection<OverviewActivityCard> RecentActivities { get; } = [];

    public ObservableCollection<string> CoverageNotes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = AppLanguage.Text("Local archives have not been loaded yet.");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(HasArchives))]
    public partial int ArchiveCount { get; set; }

    public bool HasArchives => ArchiveCount > 0;

    public bool IsEmpty => !IsBusy && !HasError && ArchiveCount == 0;

    [ObservableProperty]
    public partial int AccountCount { get; set; }

    [ObservableProperty]
    public partial int TotalGachaRecords { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIdentityPending))]
    public partial string? IdentityPendingNote { get; set; }

    public bool HasIdentityPending => !string.IsNullOrWhiteSpace(IdentityPendingNote);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentActivities))]
    public partial string RecentActivityEmptyText { get; set; } =
        AppLanguage.Text("Recent activity has not been loaded yet.");

    public bool HasRecentActivities => RecentActivities.Count > 0;

    public bool HasNoRecentActivities => RecentActivities.Count == 0;

    public Task InitializeAsync() => ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task ReloadAsync()
    {
        activeLoad?.Cancel();
        activeLoad?.Dispose();
        var cancellation = new CancellationTokenSource();
        activeLoad = cancellation;
        CancellationToken token = cancellation.Token;

        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = AppLanguage.Text("Loading local archives and records…");
        try
        {
            Archives.Clear();
            RecentActivities.Clear();
            CoverageNotes.Clear();

            IReadOnlyList<PlayerArchive> archives =
                await getPlayerArchives.ExecuteAsync(token);
            IReadOnlyList<UnresolvedGameAccountDiagnostic> unresolved =
                await getUnresolvedGameAccounts.ExecuteAsync(token);
            var activities = new List<(OverviewActivityCard Card, DateTimeOffset OccurredAt)>();
            int accountCount = 0;
            int totalRecords = 0;
            foreach (PlayerArchive archive in archives)
            {
                token.ThrowIfCancellationRequested();
                IReadOnlyList<GameAccount> accounts =
                    await getGameAccounts.ExecuteAsync(archive.Id, token);
                accountCount += accounts.Count;
                int recordCount = 0;
                string lastActivity = accounts.Count == 0
                    ? AppLanguage.Text("No game accounts yet")
                    : AppLanguage.Text("No local gacha records yet");
                if (accounts.Count > 0)
                {
                    Dictionary<Guid, string> labels = accounts.ToDictionary(
                        account => account.Id,
                        ManagementTexts.AccountLabel);
                    GachaRecordPage page = await getGachaRecordPage.ExecuteAsync(
                        new GachaRecordQuery(
                            accounts.Select(account => account.Id).ToArray(),
                            Limit: 3),
                        1,
                        3,
                        token);
                    recordCount = page.TotalCount;
                    totalRecords += recordCount;
                    if (page.Records.Count > 0)
                    {
                        GachaRecord latest = page.Records[0];
                        lastActivity =
                            $"{latest.ItemName ?? AppLanguage.Text("Unknown item")} · " +
                            $"{latest.Time:yyyy-MM-dd HH:mm}";
                        activities.AddRange(page.Records.Select(
                            record => (
                                new OverviewActivityCard(
                                    record.ItemName ?? AppLanguage.Text("Unknown item"),
                                    $"{archive.Name} · " +
                                        labels.GetValueOrDefault(
                                            record.GameAccountId,
                                            AppLanguage.Text("Game account")) +
                                        " · " +
                                        (record.RankType is int rank
                                            ? AppLanguage.Format($"{rank} stars")
                                            : AppLanguage.Text("Unknown rarity")),
                                    record.Time.ToString("yyyy-MM-dd HH:mm"), record.RankType),
                                record.Time)));
                    }
                }

                Archives.Add(new OverviewArchiveCard(
                    archive.Id,
                    archive.Name,
                    accounts.Count,
                    recordCount,
                    lastActivity));
            }

            foreach ((OverviewActivityCard card, DateTimeOffset occurredAt) in activities
                .OrderByDescending(item => item.OccurredAt)
                .Take(5))
            {
                RecentActivities.Add(card);
            }

            OnPropertyChanged(nameof(HasRecentActivities));
            OnPropertyChanged(nameof(HasNoRecentActivities));
            ArchiveCount = archives.Count;
            AccountCount = accountCount;
            TotalGachaRecords = totalRecords;
            IdentityPendingNote = unresolved.Count switch
            {
                0 => null,
                1 => AppLanguage.Text("One account needs identity review. Open Archives to review it."),
                _ => AppLanguage.Format($"{unresolved.Count} accounts need identity review. Open Archives to review them.")
            };
            RecentActivityEmptyText = archives.Count == 0
                ? AppLanguage.Text("Create or import an archive to see recent activity.")
                : AppLanguage.Text("The archives contain no gacha records to show.");

            CoverageNotes.Add(
                AppLanguage.Format($"Local gacha records {totalRecords}"));
            CoverageNotes.Add(
                AppLanguage.Format($"Archives {archives.Count} · Account copies {accountCount}"));
            CoverageNotes.Add(
                AppLanguage.Text("Open Chronicle to review events in order."));
            CoverageNotes.Add(
                AppLanguage.Text("Open Data for characters, weapons, challenges, achievements, bag history, and Traveler’s Diary."));

            StatusMessage = archives.Count == 0
                ? AppLanguage.Text("Open Archives to create or import an archive.")
                : AppLanguage.Text("Local overview loaded.");
        }
        catch (OperationCanceledException)
        {
            // A newer load replaced this one.
        }
        catch (Exception exception)
        {
            ErrorMessage = ManagementTexts.DescribeOperationFailure(exception);
            StatusMessage = AppLanguage.Text("Could not load the overview.");
        }
        finally
        {
            if (ReferenceEquals(activeLoad, cancellation))
            {
                IsBusy = false;
            }
        }
    }

    public void CancelActiveLoad()
    {
        activeLoad?.Cancel();
    }

    private bool CanRun() => !IsBusy;
}
