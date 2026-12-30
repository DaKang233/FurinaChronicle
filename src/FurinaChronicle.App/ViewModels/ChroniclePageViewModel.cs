// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Chronicle;

namespace FurinaChronicle.App.ViewModels;

public sealed record ChronicleTimelineRow(ChronicleEntryDisplay Entry, bool StartsMonth);

public partial class ChroniclePageViewModel : ObservableObject
{
    private readonly ChronicleWorkspaceState state;
    private IReadOnlyList<HistoryChoice> archives = [];
    private IReadOnlyList<HistoryChoice> accounts = [];
    private bool rendering;
    private int loadVersion;

    public ChroniclePageViewModel(
        IChronicleQueryService chronicleQueryService,
        GetPlayerArchives getPlayerArchives,
        GetGameAccounts getGameAccounts,
        IDomainMetadataService metadata, AchievementCatalog achievements)
    {
        state = new ChronicleWorkspaceState(chronicleQueryService, getPlayerArchives, getGameAccounts, metadata, achievements)
        {
            SelectAllAccountsByDefault = true,
        };
        TimelineNames = state.TimelineOptions.Select(item => item.Label).ToArray();
        GranularityNames = state.GranularityOptions.Select(item => item.Label).ToArray();
        TimeRangeNames = state.TimeRangeOptions.Select(item => item.Label).ToArray();
        DomainNames = state.DomainOptions.Select(item => item.Label).ToArray();
        RankNames = state.RankOptions.Select(item => item.Label).ToArray();
    }

    [ObservableProperty]
    public partial string[] ArchiveNames { get; set; } = [];

    [ObservableProperty]
    public partial string[] AccountNames { get; set; } = [];

    public ObservableCollection<ChronicleTimelineRow> Entries { get; } = [];

    public IReadOnlyList<string> TimelineNames { get; }

    public IReadOnlyList<string> GranularityNames { get; }

    public IReadOnlyList<string> TimeRangeNames { get; }

    public IReadOnlyList<string> DomainNames { get; }

    public IReadOnlyList<string> RankNames { get; }

    [ObservableProperty]
    public partial int SelectedArchiveIndex { get; set; } = -1;

    [ObservableProperty]
    public partial int SelectedAccountIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedTimelineIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedGranularityIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedTimeRangeIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedDomainIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedRankIndex { get; set; }

    [ObservableProperty]
    public partial bool IncludeStateChanges { get; set; }

    [ObservableProperty]
    public partial bool IncludeUndated { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStaleMessage))]
    public partial string? StaleMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmptyMessage))]
    public partial string? EmptyMessage { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = AppLanguage.Text("Loading timeline…");

    public bool CanLoadMore => !IsBusy && state.Snapshot.HasMore;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasStaleMessage => !string.IsNullOrWhiteSpace(StaleMessage);

    public bool HasEmptyMessage => !string.IsNullOrWhiteSpace(EmptyMessage);

    public Task InitializeAsync() => ReloadAsync();

    [RelayCommand]
    public Task ReloadAsync() => RenderAsync(state.ReloadAsync());

    [RelayCommand]
    public Task LoadMoreAsync() => CanLoadMore
        ? RenderAsync(state.LoadMoreAsync(), append: true)
        : Task.CompletedTask;

    public void CancelActiveLoad()
    {
        loadVersion++;
        state.Cancel();
        IsBusy = false;
    }

    partial void OnSelectedArchiveIndexChanged(int value)
    {
        if (!rendering && value >= 0 && value < archives.Count)
            _ = RenderAsync(state.SelectArchiveAsync(archives[value].Id));
    }

    partial void OnSelectedAccountIndexChanged(int value)
    {
        if (!rendering && value >= 0 && value < accounts.Count)
            _ = RenderAsync(state.SelectAccountAsync(accounts[value].Id));
    }

    partial void OnSelectedTimelineIndexChanged(int value) =>
        Select(value, state.TimelineOptions, state.SetTimelineAsync);

    partial void OnSelectedGranularityIndexChanged(int value) =>
        Select(value, state.GranularityOptions, state.SetGranularityAsync);

    partial void OnSelectedTimeRangeIndexChanged(int value) =>
        Select(value, state.TimeRangeOptions, state.SetTimeRangeAsync);

    partial void OnSelectedDomainIndexChanged(int value) =>
        Select(value, state.DomainOptions, state.SetDomainAsync);

    partial void OnSelectedRankIndexChanged(int value) =>
        Select(value, state.RankOptions, state.SetRankAsync);

    partial void OnIncludeStateChangesChanged(bool value)
    {
        if (!rendering) _ = RenderAsync(state.SetIncludeStateChangesAsync(value));
    }

    partial void OnIncludeUndatedChanged(bool value)
    {
        if (!rendering) _ = RenderAsync(state.SetIncludeUndatedAsync(value));
    }

    private void Select<T>(int index, IReadOnlyList<HistoryOption<T>> options, Func<T, CancellationToken, Task> select)
    {
        if (!rendering && index >= 0 && index < options.Count)
            _ = RenderAsync(select(options[index].Value, default));
    }

    private async Task RenderAsync(Task loading, bool append = false)
    {
        int version = ++loadVersion;
        IsBusy = true;
        ErrorMessage = StaleMessage = EmptyMessage = null;
        StatusMessage = state.Snapshot.Status;
        if (!append) Entries.Clear();
        await loading;
        if (version != loadVersion) return;

        rendering = true;
        try
        {
            ChronicleWorkspaceSnapshot snapshot = state.Snapshot;
            if (!archives.SequenceEqual(snapshot.Archives))
            {
                archives = snapshot.Archives;
                ArchiveNames = archives.Select(item => item.Label).ToArray();
            }
            if (!accounts.SequenceEqual(snapshot.AccountChoices))
            {
                accounts = snapshot.AccountChoices;
                AccountNames = accounts.Select(item => item.Label).ToArray();
            }
            SelectedArchiveIndex = IndexOf(archives, snapshot.SelectedArchiveId);
            SelectedAccountIndex = IndexOf(accounts, snapshot.SelectedAccountId ?? Guid.Empty);

            if (snapshot.Entries.Count < Entries.Count) Entries.Clear();
            foreach (ChronicleEntryDisplay item in snapshot.Entries.Skip(Entries.Count))
            {
                bool startsMonth = Entries.Count == 0 || Entries[^1].Entry.MonthKey != item.MonthKey;
                Entries.Add(new ChronicleTimelineRow(item, startsMonth));
            }
            StatusMessage = snapshot.Status;
            ErrorMessage = snapshot.Error;
            StaleMessage = snapshot.StaleMessage;
            EmptyMessage = snapshot.EmptyMessage;
        }
        finally
        {
            rendering = false;
            IsBusy = false;
        }
    }

    private static int IndexOf(IReadOnlyList<HistoryChoice> choices, Guid? id)
    {
        for (int index = 0; index < choices.Count; index++)
        {
            if (choices[index].Id == id) return index;
        }
        return -1;
    }
}
