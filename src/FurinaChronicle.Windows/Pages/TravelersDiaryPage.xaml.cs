// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class TravelersDiaryPage : UserControl
{
    private readonly TravelersDiaryState state;
    private readonly WindowsCollectionPassport passports;
    private readonly IFilePickerService files;
    private readonly INotificationCenter notifications;
    private readonly IDiagnosticService diagnostics;
    private readonly bool isolated;
    private CancellationTokenSource? active;
    private bool rendering = true;
    private bool collecting;
    private DiaryMonth? displayedMonth;
    private IReadOnlyList<int> displayedMonths = [];

    internal bool IsCollecting => collecting;

    public TravelersDiaryPage(
        TravelersDiaryState state, WindowsCollectionPassport passports, IFilePickerService files,
        INotificationCenter notifications, IDiagnosticService diagnostics, WindowsPaths paths)
    {
        this.state = state;
        this.passports = passports;
        this.files = files;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        isolated = paths.IsIsolated;
        InitializeComponent();
        ViewPicker.SelectedItem = DetailsTab;
        ViewPicker.SelectionChanged += (_, _) =>
        {
            if (rendering) return;
            if (ViewPicker.SelectedItem == DistributionTab) state.ClearCalendarDay();
            RenderView();
        };
        ActualThemeChanged += (_, _) => RefreshCalendarTheme();
        rendering = false;
    }

    public Task EnterAsync() => ReadAsync(async token =>
    {
        await state.EnterAsync(token);
        await SelectDefaultAsync(token);
    });

    private async Task SelectDefaultAsync(CancellationToken token)
    {
        if (state.Snapshot.SelectedArchiveId is Guid archive &&
            await passports.DefaultTargetAsync(archive, token) is Guid target &&
            target != state.Snapshot.SelectedAccountId)
            await state.SelectAccountAsync(target, token);
    }

    public void Leave()
    {
        active?.Cancel();
        active = null;
        if (collecting) ClearProgress();
        collecting = false;
        displayedMonth = null;
        DiaryPanel.Visibility = Visibility.Collapsed;
        EntryList.ItemsSource = null;
        PrimogemsChart.Children.Clear();
        MoraChart.Children.Clear();
        ClearCalendar();
    }

    private async Task ReadAsync(Func<CancellationToken, Task> read)
    {
        if (collecting) return;
        active?.Cancel();
        using var request = new CancellationTokenSource();
        active = request;
        SetBusy(true);
        DiaryPanel.Visibility = EmptyPanel.Visibility = OriginText.Visibility = Visibility.Collapsed;
        try
        {
            await read(request.Token);
            if (!request.IsCancellationRequested)
            {
                Render();
                if (state.Snapshot.Error is { } message)
                    ReportProblem("札记读取失败", message);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                ReportProblem("札记读取失败", "请重新载入本地札记。");
        }
        finally
        {
            if (ReferenceEquals(active, request))
            {
                active = null;
                SetBusy(false);
            }
        }
    }

    private async void OnCollect(object sender, RoutedEventArgs e)
    {
        if (active is not null || ArchivePicker.SelectedItem is not HistoryChoice { Id: var archive } ||
            state.Snapshot.SelectedArchiveId != archive) return;

        using var request = new CancellationTokenSource();
        active = request;
        collecting = true;
        SetBusy(true);
        const string key = NotificationTaskKeys.HistoryCollectDiary;
        try
        {
            var (passport, target, error) = await passports.ChooseAsync(
                XamlRoot, archive, "将获取官方可查月份的原石和摩拉汇总及全部收入明细",
                request.Token, acceptsCookieToken: true);
            if (passport is null || target is null)
            {
                if (error is not null) ReportProblem("无法开始采集", error, key);
                return;
            }
            request.Token.ThrowIfCancellationRequested();
            if (state.Snapshot.SelectedArchiveId != archive || target.Account.PlayerArchiveId != archive)
            {
                ReportProblem("无法开始采集", "档案或游戏账号已变化，请重新载入。", key);
                return;
            }
            notifications.Publish(new(NotificationSeverity.Information, NotificationCategory.Collection,
                "旅行者札记", "正在读取各月汇总和收入明细…") { TaskKey = key, IsInProgress = true });
            string message = await state.CollectAsync(passport, request.Token, target);
            if (!ReferenceEquals(active, request)) return;
            if (state.Snapshot.Error is { } problem)
                ReportProblem("札记采集未完成", problem, key);
            else
                ReportSuccess("旅行者札记", message, key, NotificationCategory.Collection);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                ReportProblem("札记采集未完成", "请检查登录与网络，或重新载入查看保存结果。", key);
        }
        finally
        {
            if (ReferenceEquals(active, request))
            {
                active = null;
                collecting = false;
                SetBusy(false);
                try { Render(); }
                catch (Exception)
                {
                    ReportProblem("札记显示失败", "请重新载入本地札记查看采集结果。");
                }
            }
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        active?.Cancel();
    }

    private void ClearProgress()
    {
        if (notifications.FindByTask(NotificationTaskKeys.HistoryCollectDiary) is { IsInProgress: true } progress)
            notifications.Remove(progress.Id);
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (active is not null || state.Snapshot.Current is not { } month) return;
        using var request = new CancellationTokenSource();
        active = request;
        SetBusy(true);
        try
        {
            string report = state.ExportMarkdown();
            StorageFile? file = await files.PickSaveFileAsync(
                $"furina-travelers-diary-{month.YearMonth}", "Markdown", ".md");
            if (file is null) return;
            await FileIO.WriteTextAsync(file, report);
            ReportSuccess("札记导出完成", $"已保存 {month.Year} 年 {month.Month} 月的全部明细和汇总。",
                NotificationTaskKeys.DomainMarkdownExport, NotificationCategory.Archive);
        }
        catch (Exception)
        {
            ReportProblem("札记导出失败", "请检查保存位置和可用空间后重试。",
                NotificationTaskKeys.DomainMarkdownExport, NotificationCategory.Archive);
        }
        finally
        {
            if (ReferenceEquals(active, request))
            {
                active = null;
                SetBusy(false);
            }
        }
    }

    private void ReportSuccess(string title, string message, string key, NotificationCategory category)
    {
        try { notifications.Publish(new(NotificationSeverity.Success, category, title, message) { TaskKey = key }); }
        catch (Exception)
        {
            // A notification failure cannot change the outcome of an already committed save.
        }
    }

    private void ReportProblem(string title, string message, string? key = null,
        NotificationCategory category = NotificationCategory.Collection)
    {
        try
        {
            diagnostics.Report(new DiagnosticEvent(category, "旅行者札记", title, message,
                DiagnosticSeverity.Warning, TaskKey: key));
        }
        catch (Exception)
        {
            // Diagnostics must not interrupt a completed save.
        }
    }

    private void SetBusy(bool busy)
    {
        BusyRing.IsActive = busy;
        BusyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CollectButton.Visibility = collecting ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = collecting ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = collecting;
        if (!busy) ClearProgress();
        // Keep native scope pickers open across cancellable reads.
        ArchivePicker.IsEnabled = AccountPicker.IsEnabled = !collecting;
        DiaryPanel.IsHitTestVisible = !collecting;
        ViewPicker.IsEnabled = ClearDayButton.IsEnabled = CurrencyPicker.IsEnabled = SearchBox.IsEnabled = !busy;
        ReloadButton.IsEnabled = !busy;
        YearPicker.IsEnabled = MonthPicker.IsEnabled = ExportButton.IsEnabled = !busy && state.Snapshot.Current is not null;
        CollectButton.IsEnabled = !busy && state.Snapshot.SelectedArchiveId is not null;
    }

    private void Render(bool openDetails = false)
    {
        TravelersDiarySnapshot snapshot = state.Snapshot;
        rendering = true;
        try
        {
            SelectChoice(ArchivePicker, snapshot.Archives, snapshot.SelectedArchiveId);
            SelectChoice(AccountPicker, snapshot.Accounts, snapshot.SelectedAccountId);
            if (!displayedMonths.SequenceEqual(snapshot.Months))
            {
                displayedMonths = snapshot.Months;
                MonthPicker.ItemsSource = displayedMonths.Select(id => $"{id / 100} 年 {id % 100} 月").ToArray();
            }
            MonthPicker.SelectedIndex = snapshot.SelectedMonth is int id
                ? snapshot.Months.ToList().IndexOf(id) : -1;
            UpdateYearPicker(snapshot);
            DiaryMonth? month = snapshot.Current;
            DiaryPanel.Visibility = month is null ? Visibility.Collapsed : Visibility.Visible;
            EmptyPanel.Visibility = month is null ? Visibility.Visible : Visibility.Collapsed;
            OriginText.Visibility = DiaryPanel.Visibility;
            if (month is null)
            {
                EmptyText.Text = snapshot.Error ?? (snapshot.SelectedArchiveId is null
                    ? "请先创建或选择档案。"
                    : snapshot.SelectedAccountId is null
                        ? "点击「采集札记」，采集成功后会在此档案中添加所选角色的游戏账号。"
                        : snapshot.Status);
                EmptyHint.Visibility = snapshot.SelectedArchiveId is not null && snapshot.Error is null
                    ? Visibility.Visible : Visibility.Collapsed;
                displayedMonth = null;
                EntryList.ItemsSource = null;
                ClearCalendar();
                return;
            }
            if (openDetails) ViewPicker.SelectedItem = DetailsTab;
            PrimogemsTotal.Text = $"{month.Total.Primogems:N0}";
            MoraTotal.Text = $"{month.Total.Mora:N0}";
            bool imported = month.StarwardImportedAt.HasValue;
            PrimogemsSourceHeading.Text = imported ? "原石来源 · Starward 保存的分类" : "原石来源 · 官方统计";
            PrimogemsComparison.Text = Comparison(month.Total.Primogems, month.Previous.Primogems, month.PrimogemsRate, imported);
            MoraComparison.Text = Comparison(month.Total.Mora, month.Previous.Mora, month.MoraRate, imported);
            if (month.IsCurrentMonth && month.Today is { } today && month.Yesterday is { } yesterday)
            {
                PrimogemsDay.Visibility = MoraDay.Visibility = Visibility.Visible;
                PrimogemsToday.Text = $"当日 {month.AsOf:MM-dd}   +{today.Primogems:N0}";
                PrimogemsYesterday.Text = $"前日 {month.AsOf.AddDays(-1):MM-dd}   +{yesterday.Primogems:N0}";
                MoraToday.Text = $"当日 {month.AsOf:MM-dd}   +{today.Mora:N0}";
                MoraYesterday.Text = $"前日 {month.AsOf.AddDays(-1):MM-dd}   +{yesterday.Mora:N0}";
            }
            else PrimogemsDay.Visibility = MoraDay.Visibility = Visibility.Collapsed;
            if (!ReferenceEquals(displayedMonth, month))
            {
                displayedMonth = month;
                DrawSources(PrimogemsChart, DiaryCurrency.Primogems, snapshot.PrimogemSources, month.Entries);
                DrawSources(MoraChart, DiaryCurrency.Mora, snapshot.MoraSources, month.Entries);
            }
            CurrencyPicker.SelectedIndex = (int?)snapshot.Currency ?? 0;
            SearchBox.Text = snapshot.Search;
        }
        finally
        {
            rendering = false;
        }
        RenderView();
    }

    private static void SelectChoice(ComboBox picker, IReadOnlyList<HistoryChoice> choices, Guid? id)
    {
        if (picker.ItemsSource is not IReadOnlyList<HistoryChoice> old || !old.SequenceEqual(choices))
            picker.ItemsSource = choices;
        picker.SelectedIndex = choices.ToList().FindIndex(choice => choice.Id == id);
    }

    private static string Comparison(long total, long previous, int rate, bool imported) =>
        $"上月 {previous:N0}   ·   {total - previous:+#,0;-#,0;0}   ·   {(imported ? "环比" : "官方环比")} {rate:+0;-0;0}%";

    private void RenderView()
    {
        TravelersDiarySnapshot snapshot = state.Snapshot;
        if (rendering || snapshot.Current is not { } month) return;
        bool calendar = ViewPicker.SelectedItem == CalendarTab;
        bool distribution = ViewPicker.SelectedItem == DistributionTab;
        bool details = !calendar && !distribution;
        string provider = isolated ? "隔离预览" : snapshot.Realm == PassportRealm.Oversea ? "HoYoLAB" : "米游社";
        OriginText.Text = calendar
            ? snapshot.Calendar is { IncludesStarward: true } year
                ? year.CoverageText + " 点击有收入的日期查看明细。"
                : $"{provider}   ·   按官方当地日期汇总   ·   已覆盖 {snapshot.Calendar?.CoveredDays} 天   ·   点击有收入的日期查看明细"
            : month.StarwardImportedAt is { } imported
                ? $"Starward   ·   统计日未知   ·   导入于 {imported.ToLocalTime():yyyy-MM-dd HH:mm}"
                : $"{provider}   ·   数据日期 {month.AsOf:yyyy-MM-dd}   ·   采集于 {month.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
        ExportButton.Content = calendar ? $"导出 {month.Month} 月 Markdown" : "导出 Markdown";
        YearPicker.Visibility = CalendarPanel.Visibility = calendar ? Visibility.Visible : Visibility.Collapsed;
        MonthPicker.Visibility = MonthlySummary.Visibility = CurrencyPicker.Visibility =
            calendar ? Visibility.Collapsed : Visibility.Visible;
        DetailPanel.Visibility = SearchBox.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        DistributionPanel.Visibility = distribution ? Visibility.Visible : Visibility.Collapsed;
        ClearDayButton.Visibility = details && snapshot.SelectedDay.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (calendar)
        {
            RenderCalendar(snapshot.Calendar);
            return;
        }
        if (details)
        {
            if (snapshot.SelectedDay is { } day)
            {
                DayFilterText.Text = $"{day:M 月 d 日}";
                AutomationProperties.SetName(ClearDayButton, $"清除 {day:yyyy-MM-dd} 日期筛选");
            }
            RenderEntries();
            return;
        }
        bool showPrimogems = state.Snapshot.Currency != DiaryCurrency.Mora;
        bool showMora = state.Snapshot.Currency != DiaryCurrency.Primogems;
        PrimogemsPanel.Visibility = showPrimogems ? Visibility.Visible : Visibility.Collapsed;
        MoraPanel.Visibility = showMora ? Visibility.Visible : Visibility.Collapsed;
        PrimogemsColumn.Width = new GridLength(showPrimogems ? 1 : 0, GridUnitType.Star);
        MoraColumn.Width = new GridLength(showMora ? 1 : 0, GridUnitType.Star);
    }

    private void RenderEntries()
    {
        TravelersDiarySnapshot snapshot = state.Snapshot;
        var rows = snapshot.Entries.Select(item => new DiaryEntryRow(
            item.Time.ToString("yyyy-MM-dd HH:mm:ss"),
            item.Currency == DiaryCurrency.Primogems ? "原石" : "摩拉",
            item.Action, $"+{item.Amount:N0}")).ToArray();
        EntryList.ItemsSource = rows;
        if (rows.Length > 0) EntryList.ScrollIntoView(rows[0]);
        NoEntries.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageText.Text = snapshot.PageText;
        PreviousButton.IsEnabled = snapshot.HasPrevious;
        NextButton.IsEnabled = snapshot.HasNext;
    }

    private async void OnArchiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!rendering && ArchivePicker.SelectedItem is HistoryChoice choice)
            await ReadAsync(async token =>
            {
                await state.SelectArchiveAsync(choice.Id, token);
                await SelectDefaultAsync(token);
            });
    }

    private async void OnAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!rendering && AccountPicker.SelectedItem is HistoryChoice choice)
            await ReadAsync(token => state.SelectAccountAsync(choice.Id, token));
    }

    private void OnMonthChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = MonthPicker.SelectedIndex;
        if (rendering || index < 0 || index >= state.Snapshot.Months.Count) return;
        state.SelectMonth(state.Snapshot.Months[index]);
        Render();
    }

    private void OnCurrencyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || CurrencyPicker.SelectedIndex < 0) return;
        state.SetFilter(CurrencyPicker.SelectedIndex == 0 ? null : (DiaryCurrency)CurrencyPicker.SelectedIndex, SearchBox.Text);
        RenderView();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (rendering) return;
        state.SetFilter(state.Snapshot.Currency, SearchBox.Text);
        RenderEntries();
    }

    private async void OnReload(object sender, RoutedEventArgs e) => await ReadAsync(token => state.ReloadAsync(token));

    private void OnPrevious(object sender, RoutedEventArgs e)
    {
        state.PreviousPage();
        RenderEntries();
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        state.NextPage();
        RenderEntries();
    }
}

public sealed record DiaryEntryRow(string Time, string Resource, string Source, string Amount);
