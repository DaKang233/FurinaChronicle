// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Localization;
using Microsoft.Maui.Controls.Shapes;

namespace FurinaChronicle.App.UI.Gacha;

public partial class CalendarView : ContentView
{
    private GachaAnalysisViewModel? model;
    private bool loaded;
    private bool changingYear;
    private bool renderPending;
    private int? year;
    private readonly List<Border> cells = [];
    private GachaCalendarHeatmap? displayed;
    private int selectedIndex = -1;
    private Application? application;

    public CalendarView()
    {
        InitializeComponent();
        for (int row = 0; row < GachaCalendarCell.Weekdays.Count; row++)
            Weekdays.Add(new Label
            {
                Text = GachaCalendarCell.Weekdays[row], FontSize = 10,
                VerticalTextAlignment = TextAlignment.Center, Opacity = 0.8
            }, 0, row);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (loaded) AttachModel();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        loaded = true;
        application = Application.Current;
        if (application is not null) application.RequestedThemeChanged += OnThemeChanged;
        AttachModel();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        loaded = false;
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = null;
        if (application is not null) application.RequestedThemeChanged -= OnThemeChanged;
        application = null;
        ClearGrid();
    }

    private void AttachModel()
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = BindingContext as GachaAnalysisViewModel;
        if (model is not null) model.PropertyChanged += OnModelChanged;
        year = null;
        ClearSelection();
        QueueRender();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.CalendarDays))
        {
            year = null;
            ClearSelection();
            QueueRender();
        }
        else if (e.PropertyName == nameof(GachaAnalysisViewModel.IsBusy) && model is { IsBusy: false })
        {
            QueueRender();
        }
    }

    private void QueueRender()
    {
        if (renderPending || model is not { IsBusy: false }) return;
        renderPending = true;
        Dispatcher.Dispatch(() =>
        {
            renderPending = false;
            if (loaded && model is { IsBusy: false }) Render();
        });
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => ApplyPalette();

    private void OnPreviousYear(object? sender, EventArgs e)
    {
        if (year is > 1) { year--; Render(); }
    }

    private void OnNextYear(object? sender, EventArgs e)
    {
        if (year is < 9998) { year++; Render(); }
    }

    private void OnYearChanged(object? sender, EventArgs e)
    {
        if (changingYear || YearPicker.SelectedItem is not int value || year == value) return;
        year = value;
        Render();
    }

    private void ClearGrid()
    {
        ClearSelection();
        HeatmapGrid.Children.Clear();
        HeatmapGrid.ColumnDefinitions.Clear();
        cells.Clear();
        displayed = null;
    }

    private void Render()
    {
        if (!loaded || model is null) return;
        var days = model.CalendarDays;
        year ??= days.Count == 0 ? DateTime.Today.Year : days.Max(day => day.Date.Year);
        var map = GachaCalendarHeatmap.FromDailyCounts(year.Value, days);
        changingYear = true;
        YearPicker.ItemsSource = days.Select(day => day.Date.Year).Append(year.Value)
            .Distinct().OrderDescending().ToArray();
        YearPicker.SelectedItem = year.Value;
        changingYear = false;
        PreviousYear.IsEnabled = year > 1;
        NextYear.IsEnabled = year < 9998;
        YearPulls.Text = map.TotalPulls.ToString();
        ActiveDays.Text = map.ActiveDays.ToString();

        if (displayed?.Year != map.Year) BuildGrid(map);
        displayed = map;
        for (int i = 0; i < map.Days.Count; i++)
        {
            var day = map.Days[i];
            SemanticProperties.SetDescription(cells[i], $"{day.Label} · {day.HighRanks}");
        }
        ApplyPalette();
    }

    private void BuildGrid(GachaCalendarHeatmap map)
    {
        ClearGrid();
        for (int week = 0; week < map.Weeks; week++)
            HeatmapGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(18)));
        foreach (var day in map.Days)
        {
            var cell = new Border
            {
                WidthRequest = 18, HeightRequest = 18, Padding = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 3 }, StrokeThickness = 0,
                AutomationId = $"GachaCalendarDay{day.Date:yyyyMMdd}",
            };
            int index = cells.Count;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectDay(index);
            cell.GestureRecognizers.Add(tap);
            cells.Add(cell);
            HeatmapGrid.Add(cell, day.Week, day.Column);
            if (day.Date.Day != 1) continue;
            var label = new Label
            {
                Text = AppLanguage.Culture.DateTimeFormat.GetAbbreviatedMonthName(day.Date.Month),
                FontSize = 11, Margin = new Thickness(0, 4, 0, 0)
            };
            HeatmapGrid.Add(label, day.Week, 7);
            Grid.SetColumnSpan(label, Math.Min(4, map.Weeks - day.Week));
        }
    }

    private void ClearSelection()
    {
        if (selectedIndex >= 0) cells[selectedIndex].StrokeThickness = 0;
        selectedIndex = -1;
        DaySelection.IsVisible = false;
    }

    private void SelectDay(int index)
    {
        if (displayed is null || index < 0 || index >= displayed.Days.Count) return;
        if (selectedIndex >= 0) cells[selectedIndex].StrokeThickness = 0;
        selectedIndex = index;
        var day = displayed.Days[index];
        cells[index].Stroke = application?.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Black;
        cells[index].StrokeThickness = 2;
        SelectedDay.Text = day.Label;
        SelectedRanks.Text = day.HighRanks;
        PreviousDay.IsEnabled = index > 0;
        NextDay.IsEnabled = index + 1 < cells.Count;
        DaySelection.IsVisible = true;
    }

    private async void OnPreviousDay(object? sender, EventArgs e) => await StepDayAsync(-1);
    private async void OnNextDay(object? sender, EventArgs e) => await StepDayAsync(1);

    private async Task StepDayAsync(int step)
    {
        if (selectedIndex < 0) return;
        SelectDay(selectedIndex + step);
        await Weeks.ScrollToAsync(cells[selectedIndex], ScrollToPosition.MakeVisible, true);
    }

    private void ApplyPalette()
    {
        if (displayed is null) return;
        bool dark = application?.RequestedTheme == AppTheme.Dark;
        var palette = Enumerable.Range(0, 6)
            .Select(level => Color.FromArgb(GachaCalendarHeatmap.ColorHex(level, dark))).ToArray();
        for (int i = 0; i < cells.Count; i++)
            cells[i].BackgroundColor = palette[displayed.Days[i].IntensityLevel];
        if (selectedIndex >= 0) cells[selectedIndex].Stroke = dark ? Colors.White : Colors.Black;
        Legend.Children.Clear();
        Legend.Children.Add(new Label { Text = AppLanguage.Text("Less"), FontSize = 11 });
        foreach (var color in palette)
            Legend.Children.Add(new Border
            {
                WidthRequest = 12, HeightRequest = 12, BackgroundColor = color, StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 2 }, VerticalOptions = LayoutOptions.Center,
            });
        Legend.Children.Add(new Label { Text = AppLanguage.Text("More"), FontSize = 11 });
    }
}
