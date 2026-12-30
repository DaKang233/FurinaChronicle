// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class ChroniclePage
{
    private double minimumTabWidth;

    private void ConfigureTimeline()
    {
        string[] labels = viewModel.TimelineLabels;
        minimumTabWidth = labels.Length * (18 + Math.Max(44, labels.Max(label => label.Length) * 7));
        TimelineTabs.Configure(index => viewModel.SelectedTimelineIndex = index, labels);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.SelectedTimelineIndex))
                TimelineTabs.Choose(viewModel.SelectedTimelineIndex, notify: false);
        };
    }

    private void OnScopeSizeChanged(object? sender, EventArgs e)
    {
        if (ScopeLayout.Width <= 0) return;
        bool wide = ScopeLayout.Width >= 550;
        if (wide != ScopeLayout.ColumnDefinitions[1].Width.IsStar)
        {
            ScopeLayout.ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
            ScopeLayout.ColumnSpacing = wide ? 10 : 0;
            ScopeLayout.RowSpacing = wide ? 0 : 10;
            Grid.SetColumn(TimelineChoice, wide ? 1 : 0);
            Grid.SetRow(TimelineChoice, wide ? 0 : 1);
        }

        double available = wide ? (ScopeLayout.Width - ScopeLayout.ColumnSpacing) / 2 : ScopeLayout.Width;
        bool compact = available < minimumTabWidth * MobileActionGrid.MobileFontScale;
        TimelineTabs.IsVisible = !compact;
        CompactTimeline.IsVisible = compact;
    }

    private async void OnToggleFiltersClicked(object? sender, EventArgs e)
    {
        var form = new VerticalStackLayout { Spacing = 3 };
        var time = Pick(AppLanguage.Text("Date range"), "ChronicleTimeRangePicker",
            viewModel.TimeRangeNames, viewModel.SelectedTimeRangeIndex);
        var domain = Pick(AppLanguage.Text("Category"), "ChronicleDomainPicker",
            viewModel.DomainNames, viewModel.SelectedDomainIndex);
        var rank = Pick(AppLanguage.Text("Rarity"), "ChronicleRankPicker",
            viewModel.RankNames, viewModel.SelectedRankIndex);
        var granularity = Pick(AppLanguage.Text("Level of detail"), "ChronicleGranularityPicker",
            viewModel.GranularityNames, viewModel.SelectedGranularityIndex);
        var changes = Toggle(AppLanguage.Text("Include state changes"), "ChronicleStateChangesSwitch",
            viewModel.IncludeStateChanges, viewModel.SupportsStateChanges);
        var undated = Toggle(AppLanguage.Text("Include undated entries"), "ChronicleUndatedSwitch", viewModel.IncludeUndated);
        string apply = AppLanguage.Text("Apply filters");
        string clear = AppLanguage.Text("Clear filters");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Filters"), form, [apply, clear],
            closeAutomationId: "ChronicleCancelFilters");
        if (choice == clear) await viewModel.ApplyFiltersAsync();
        else if (choice == apply)
            await viewModel.ApplyFiltersAsync(time.SelectedIndex, granularity.SelectedIndex, domain.SelectedIndex,
                rank.SelectedIndex, changes.IsToggled, undated.IsToggled);

        MobilePicker Pick(string title, string id, IReadOnlyList<string> options, int selected)
        {
            var picker = new MobilePicker
            {
                AutomationId = id,
                Title = title,
                Style = (Style)Application.Current!.Resources["MobileSelector"],
                ItemsSource = options.ToArray(),
                SelectedIndex = selected,
            };
            form.Add(FilterRow(title, picker, new GridLength(1.6, GridUnitType.Star)));
            return picker;
        }

        Switch Toggle(string title, string id, bool value, bool visible = true)
        {
            var toggle = new Switch { AutomationId = id, IsToggled = value, MinimumHeightRequest = 48 };
            SemanticProperties.SetDescription(toggle, title);
            if (visible) form.Add(FilterRow(title, toggle, GridLength.Auto));
            return toggle;
        }
    }

    private static Grid FilterRow(string title, View field, GridLength fieldWidth)
    {
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(fieldWidth) },
            ColumnSpacing = 10,
            MinimumHeightRequest = 48,
        };
        row.Add(new Label { Text = title, FontSize = 14, VerticalTextAlignment = TextAlignment.Center });
        row.Add(field, 1);
        return row;
    }

    private async void OnClearFiltersClicked(object? sender, EventArgs e) => await viewModel.ApplyFiltersAsync();

    private Task ShowEventAsync(ChronicleEntryDisplay entry)
    {
        var details = new VerticalStackLayout { Spacing = 9 };
        details.Add(new Label { Text = entry.Time.PrimaryText, FontSize = 16, FontAttributes = FontAttributes.Bold });
        foreach (string line in entry.Details)
            details.Add(new Label { Text = line, FontSize = 14, LineBreakMode = LineBreakMode.WordWrap });
        return MobileSheet.ShowAsync(this, entry.Title, details, closeAutomationId: "ChronicleCloseDetails");
    }
}
