// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.ViewModels;

public partial class ChroniclePageViewModel
{
    internal string[] TimelineLabels => state.TimelineOptions.Select(item => item.Value switch
    {
        ChronicleTimeline.Main => AppLanguage.Text("Main"),
        ChronicleTimeline.Character => AppLanguage.Text("Character"),
        ChronicleTimeline.Weapon => AppLanguage.Text("Weapon"),
        ChronicleTimeline.Challenge => AppLanguage.Text("Challenge"),
        _ => item.Label,
    }).ToArray();

    internal bool SupportsStateChanges =>
        state.Snapshot.Timeline is ChronicleTimeline.Character or ChronicleTimeline.Weapon;

    public bool ShowStatus => IsBusy || !(HasEmptyMessage || HasStaleMessage || HasError);

    public bool IsAppending => IsBusy && state.Snapshot.HasMore;

    public bool HasFilters => FilterCount > 0;

    public string FiltersTitle => HasFilters
        ? AppLanguage.Format($"Filters ({FilterCount})")
        : AppLanguage.Text("Filters");

    private int FilterCount =>
        (SelectedTimeRangeIndex > 0 ? 1 : 0) + (SelectedGranularityIndex > 0 ? 1 : 0) +
        (SelectedDomainIndex > 0 ? 1 : 0) + (SelectedRankIndex > 0 ? 1 : 0) +
        (SupportsStateChanges && IncludeStateChanges ? 1 : 0) + (!IncludeUndated ? 1 : 0);

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowStatus));
        OnPropertyChanged(nameof(IsAppending));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(FiltersTitle));
    }

    internal Task ApplyFiltersAsync(int timeRange = 0, int granularity = 0, int domain = 0, int rank = 0,
        bool stateChanges = false, bool undated = true)
    {
        if (SelectedTimeRangeIndex == timeRange && SelectedGranularityIndex == granularity &&
            SelectedDomainIndex == domain && SelectedRankIndex == rank &&
            IncludeStateChanges == stateChanges && IncludeUndated == undated)
            return Task.CompletedTask;

        rendering = true;
        try
        {
            SelectedTimeRangeIndex = timeRange;
            SelectedGranularityIndex = granularity;
            SelectedDomainIndex = domain;
            SelectedRankIndex = rank;
            IncludeStateChanges = stateChanges;
            IncludeUndated = undated;
        }
        finally
        {
            rendering = false;
        }

        return RenderAsync(state.ApplyFiltersAsync(
            state.GranularityOptions[granularity].Value, state.TimeRangeOptions[timeRange].Value,
            state.DomainOptions[domain].Value, state.RankOptions[rank].Value, stateChanges, undated));
    }
}
