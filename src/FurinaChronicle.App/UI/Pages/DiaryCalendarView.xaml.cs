// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.App.UI.Pages;

public partial class DiaryCalendarView : ContentView, IDrawable
{
    private const int Cell = 30;
    private readonly Color[] colors = new Color[7];
    private Application? application;
    private DiaryCalendarHeatmap? map;
    private int focusWeek;

    public event EventHandler<DiaryCalendarDay>? DayRequested;

    public DiaryCalendarView()
    {
        InitializeComponent();
        Chart.Drawable = this;
        Chart.HeightRequest = 7 * Cell + 24;
        foreach (char weekday in "一二三四五六日")
            Weekdays.Add(new Label
            {
                Text = weekday.ToString(), FontSize = 12, HeightRequest = Cell,
                VerticalTextAlignment = TextAlignment.Center
            });
        for (int i = 0; i < 5; i++)
            ColorScale.Add(new BoxView { WidthRequest = 13, HeightRequest = 13, CornerRadius = 2 });
        DatePicker.ItemDisplayBinding = Binding.Create(static (DiaryCalendarDay day) => day.Label);
        Loaded += (_, _) =>
        {
            application = Application.Current;
            if (application is not null) application.RequestedThemeChanged += OnThemeChanged;
            RefreshColors();
        };
        Unloaded += (_, _) =>
        {
            if (application is not null) application.RequestedThemeChanged -= OnThemeChanged;
            application = null;
        };
    }

    public void Show(DiaryCalendarHeatmap heatmap, int weeks, int month, DateOnly? selected)
    {
        map = heatmap;
        bool primogem = map.Currency == DiaryCurrency.Primogems;
        Icon.Source = primogem ? "item_primogem.png" : "item_mora.png";
        Icon.WidthRequest = Icon.HeightRequest = primogem ? 28 : 20;
        Total.Text = $"{map.CurrencyName}  {map.TotalAmount:N0}";
        Summary.Text = $"收入 {map.ActiveDays} 天 · {map.TotalEntries:N0} 笔 · 单日最高 {map.PeakAmount:N0}";
        Chart.WidthRequest = weeks * Cell;
        SemanticProperties.SetDescription(Chart, $"{Total.Text}，{Summary.Text}");
        // The date list also provides full-size, screen-reader-accessible targets for each income day.
        DatePicker.ItemsSource = map.Days.Where(d => d.Count > 0).Reverse().ToArray();
        DatePicker.IsVisible = map.ActiveDays > 0;
        SemanticProperties.SetHint(DatePicker, $"按日期查看{map.CurrencyName}明细");
        focusWeek = selected is { } date
            ? map.Days[date.DayOfYear - 1].Week
            : map.Days.Last(d => d.Date.Month == month && d.IsCovered).Week;
        RefreshColors();
        ScrollToMonth();
    }

    private void OnChartRowResized(object? sender, EventArgs e)
    {
        // Fit whole weeks so a clipped two-digit date cannot be mistaken for a different day.
        double extra = Math.Max(0, ChartRow.Width - Weekdays.WidthRequest) % Cell;
        Viewport.Margin = new Thickness(0, 0, extra, 0);
    }

    private void OnResized(object? sender, EventArgs e) => ScrollToMonth();

    private void ScrollToMonth()
    {
        if (map is null || Viewport.Width <= 0 || Chart.Width <= 0) return;
        int visibleWeeks = Math.Max(1, (int)Math.Round(Viewport.Width / Cell));
        int startWeek = Math.Max(0, focusWeek - Math.Max(0, visibleWeeks - 2));
        _ = Viewport.ScrollToAsync(startWeek * Cell, 0, false);
    }

    private void OnDateChanged(object? sender, EventArgs e)
    {
        if (DatePicker.SelectedItem is not DiaryCalendarDay day) return;
        DatePicker.SelectedIndex = -1;
        DayRequested?.Invoke(this, day);
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (map is null || e.GetPosition(Chart) is not { X: >= 0, Y: >= 0 } point) return;
        int week = (int)(point.X / Cell);
        int weekday = (int)(point.Y / Cell);
        var day = map.Days.FirstOrDefault(d => d.Week == week && d.Weekday == weekday);
        if (day is { Count: > 0 }) DayRequested?.Invoke(this, day);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => RefreshColors();

    private void RefreshColors()
    {
        if (map is null) return;
        bool dark = application?.RequestedTheme == AppTheme.Dark;
        for (int i = 0; i < colors.Length; i++)
            colors[i] = Color.FromArgb(map.ColorHex(i - 1, dark));
        Total.TextColor = colors[^1];
        Unknown.Color = colors[0];
        Zero.Color = colors[1];
        for (int i = 0; i < ColorScale.Count; i++) ((BoxView)ColorScale[i]).Color = colors[i + 2];
        Chart.Invalidate();
    }

    // One surface per currency keeps 730+ native views and tap handlers out of the page layout.
    void IDrawable.Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (map is null) return;
        canvas.FontSize = 12;
        foreach (var day in map.Days)
        {
            int x = day.Week * Cell, y = day.Weekday * Cell;
            var color = colors[day.IntensityLevel + 1];
            canvas.FillColor = color;
            canvas.FillRoundedRectangle(x + 1, y + 1, Cell - 2, Cell - 2, 4);
            if (day.IsCovered)
            {
                canvas.FontColor = 0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue > 0.46
                    ? Colors.Black : Colors.White;
                canvas.DrawString(day.Date.Day.ToString(), x, y, Cell, Cell,
                    HorizontalAlignment.Center, VerticalAlignment.Center);
            }
            if (day.Date.Day != 1) continue;
            canvas.FontColor = application?.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Black;
            canvas.DrawString($"{day.Date.Month}月", x, 7 * Cell, Cell * 2, 24,
                HorizontalAlignment.Left, VerticalAlignment.Center);
        }
    }
}
