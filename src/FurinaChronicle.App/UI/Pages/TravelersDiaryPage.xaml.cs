// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Text;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.UI.Pages;

public sealed record DiarySourceRow(string Name, string Amount, string Percentage, double Share, Color Accent);
public sealed record DiaryEntryRow(string Action, string Time, string Amount);

public partial class TravelersDiaryPage : ContentPage
{
    private enum Section { Sources, Details, Calendar }

    private readonly TravelersDiaryState state;
    private readonly IPassportAccountStore passports;
    private CancellationTokenSource? operation;
    private bool rendering;
    private Section section;
    private bool reloadRequested;
    private bool saving;

    public TravelersDiaryPage(TravelersDiaryState state, IPassportAccountStore passports)
    {
        this.state = state;
        this.passports = passports;
        InitializeComponent();
        ArchivePicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        AccountPicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        CurrencyPicker.ItemsSource = new[] { AppLanguage.Text("All"), AppLanguage.Text("Primogems"), AppLanguage.Text("Mora") };
        ShowSection();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (operation is not null)
        {
            reloadRequested = operation.IsCancellationRequested;
            return;
        }
        await EnterAsync();
    }

    private Task EnterAsync() => ReadAsync(state.EnterAsync);

    private Task ReadAsync(Func<CancellationToken, Task> read)
    {
        DiaryContent.IsVisible = Paging.IsVisible = ExportButton.IsEnabled = false;
        return RunAsync(AppLanguage.Text("Reading saved diary entries…"), AppLanguage.Text("Could not read the saved diary."), async ct =>
        {
            await read(ct);
            return null;
        });
    }

    protected override void OnDisappearing()
    {
        reloadRequested = false;
        if (!saving) operation?.Cancel();
        base.OnDisappearing();
    }

    private async void OnArchiveChanged(object? sender, EventArgs e)
    {
        if (rendering || operation is not null || ArchivePicker.SelectedItem is not HistoryChoice choice
            || choice.Id == state.Snapshot.SelectedArchiveId) return;
        await ReadAsync(ct => state.SelectArchiveAsync(choice.Id, ct));
    }

    private async void OnAccountChanged(object? sender, EventArgs e)
    {
        if (rendering || operation is not null || AccountPicker.SelectedItem is not HistoryChoice choice
            || choice.Id == state.Snapshot.SelectedAccountId) return;
        await ReadAsync(ct => state.SelectAccountAsync(choice.Id, ct));
    }

    private void OnMonthChanged(object? sender, EventArgs e)
    {
        if (rendering || operation is not null || MonthPicker.SelectedIndex < 0) return;
        int month = state.Snapshot.Months[MonthPicker.SelectedIndex];
        if (month == state.Snapshot.SelectedMonth) return;
        state.SelectMonth(month);
        Render();
    }

    private void OnYearChanged(object? sender, EventArgs e)
    {
        if (rendering || operation is not null || YearPicker.SelectedIndex < 0) return;
        int year = state.Snapshot.CalendarYears[YearPicker.SelectedIndex];
        if (year == state.Snapshot.Calendar?.Year) return;
        state.SelectCalendarYear(year);
        Render();
    }

    private async void OnCollectClicked(object? sender, EventArgs e)
    {
        var current = state.Snapshot;
        if (current.Realm is not PassportRealm realm || current.SelectedAccountId is not Guid accountId) return;
        await RunAsync(AppLanguage.Text("Checking your signed-in accounts…"), AppLanguage.Text("Collection did not complete. Check your sign-in and connection, then try again."), async ct =>
        {
            var available = (await passports.GetAllAsync(ct))
                .Where(p => p.Realm == realm && (p.Credentials.LToken is not null || p.Credentials.CookieToken is not null))
                .ToArray();
            ct.ThrowIfCancellationRequested();
            string provider = realm == PassportRealm.Oversea ? "HoYoLAB" : AppLanguage.Text("Miyoushe");
            if (available.Length == 0)
            {
                if (await DisplayAlertAsync(AppLanguage.Text("Sign-in required"), AppLanguage.Format($"Sign in to the {provider} account linked to this character."), AppLanguage.Text("Sign in"), AppLanguage.Text("Cancel"))
                    && Shell.Current is AppShell shell)
                {
                    await shell.ShowUserPageAsync();
                }
                return null;
            }

            // Number the options so equal display names still select distinct local accounts.
            string[] choices = available.Select((p, index) =>
                $"{index + 1}. {p.DisplayName ?? provider} · {p.Aid}").ToArray();
            string target = current.Accounts.First(x => x.Id == accountId).Label;
            string? answer = await DisplayActionSheetAsync(AppLanguage.Format($"Select a {provider} account to collect available months for {target}"), AppLanguage.Text("Cancel"), null, choices);
            ct.ThrowIfCancellationRequested();
            int choice = Array.IndexOf(choices, answer);
            if (choice < 0) return null;

            StatusLabel.Text = AppLanguage.Text("Collecting summaries and transactions for the available months…");
            CancelButton.IsVisible = true;
            return await state.CollectAsync(available[choice], ct);
        });
    }

    private async void OnExportClicked(object? sender, EventArgs e)
    {
        if (state.Snapshot.SelectedMonth is not int month) return;
        await RunAsync(AppLanguage.Text("Exporting all transactions for the selected month…"), AppLanguage.Text("Export did not complete. Check the save location."), async ct =>
        {
            await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(state.ExportMarkdown()));
            saving = true;
            try
            {
                ExportSaveResult result = await PlatformExportFileSaver.Default.SaveAsync(
                    $"furina-travelers-diary-{month}.md", stream, ct);
                return result.IsSuccessful ? AppLanguage.Text("Saved the Markdown diary and all transactions for the selected month.")
                    : result.IsCanceled ? AppLanguage.Text("Export canceled.") : AppLanguage.Text("Could not save the export. Check the save location.");
            }
            finally
            {
                saving = false;
            }
        });
    }

    private void OnCancelClicked(object? sender, EventArgs e) => operation?.Cancel();

    private async Task RunAsync(string pending, string failure, Func<CancellationToken, Task<string?>> action)
    {
        if (operation is not null) return;
        using var request = new CancellationTokenSource();
        operation = request;
        Selectors.IsEnabled = DiaryContent.IsEnabled = Paging.IsEnabled = false;
        Busy.IsVisible = Busy.IsRunning = true;
        StatusLabel.Text = pending;
        ErrorLabel.IsVisible = false;
        try
        {
            string? message = await action(request.Token);
            request.Token.ThrowIfCancellationRequested();
            Render(message);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            StatusLabel.Text = AppLanguage.Text("Operation canceled.");
        }
        catch (Exception)
        {
            StatusLabel.Text = string.Empty;
            ErrorLabel.Text = failure;
            ErrorLabel.IsVisible = true;
        }
        finally
        {
            operation = null;
            Busy.IsRunning = Busy.IsVisible = CancelButton.IsVisible = false;
            Selectors.IsEnabled = DiaryContent.IsEnabled = Paging.IsEnabled = true;
        }
        if (reloadRequested)
        {
            reloadRequested = false;
            await EnterAsync();
        }
    }

    private void Render(string? message = null)
    {
        rendering = true;
        try
        {
            var snapshot = state.Snapshot;
            SetChoices(ArchivePicker, snapshot.Archives, snapshot.SelectedArchiveId);
            SetChoices(AccountPicker, snapshot.Accounts, snapshot.SelectedAccountId);
            StatusLabel.Text = message is not null && message != snapshot.Error ? message : snapshot.Status;
            ErrorLabel.Text = snapshot.Error;
            ErrorLabel.IsVisible = !string.IsNullOrWhiteSpace(snapshot.Error);
            CollectButton.IsEnabled = snapshot.Realm is not null && snapshot.SelectedAccountId is not null;
            ExportButton.IsEnabled = DiaryContent.IsVisible = snapshot.Current is not null;
            MonthPicker.ItemsSource = snapshot.Months.Select(m => AppLanguage.Format($"{m / 100}-{m % 100:00}")).ToArray();
            MonthPicker.SelectedIndex = snapshot.SelectedMonth is int selected
                ? snapshot.Months.ToList().IndexOf(selected) : -1;
            YearPicker.ItemsSource = snapshot.CalendarYears.Select(year => AppLanguage.Format($"{year}")).ToArray();
            YearPicker.SelectedIndex = snapshot.Calendar is { } calendar
                ? snapshot.CalendarYears.ToList().IndexOf(calendar.Year) : -1;
            CurrencyPicker.SelectedIndex = (int?)snapshot.Currency ?? 0;
            Search.Text = snapshot.Search;
            ShowSection();
            if (snapshot.Current is not { } month) return;

            Timestamp.Text = month.StarwardImportedAt is { } imported
                ? AppLanguage.Format($"Starward · Unknown summary date\nImported {imported.ToLocalTime():yyyy-MM-dd HH:mm}")
                : AppLanguage.Format($"Official diary · {month.AsOf:yyyy-MM-dd}\nCollected {month.FetchedAt.ToLocalTime():MM-dd HH:mm}");
            PrimogemsSourceHeading.Text = month.StarwardImportedAt.HasValue ? AppLanguage.Text("Categories saved by Starward") : AppLanguage.Text("Official monthly summary");
            Primogems.Text = month.Total.Primogems.ToString("N0");
            Mora.Text = month.Total.Mora.ToString("N0");
            PreviousPrimogems.Text = Comparison(month.Total.Primogems, month.Previous.Primogems, month.PrimogemsRate);
            PreviousMora.Text = Comparison(month.Total.Mora, month.Previous.Mora, month.MoraRate);
            if (month.IsCurrentMonth && month.Today is { } today && month.Yesterday is { } yesterday)
            {
                DailyPrimogems.IsVisible = DailyMora.IsVisible = true;
                DailyPrimogems.Text = DailyText(month.AsOf, today.Primogems, yesterday.Primogems);
                DailyMora.Text = DailyText(month.AsOf, today.Mora, yesterday.Mora);
            }
            else DailyPrimogems.IsVisible = DailyMora.IsVisible = false;

            BindSources(PrimogemSources, NoPrimogemSources, snapshot.PrimogemSources, month.Total.Primogems, "#4688D5");
            BindSources(MoraSources, NoMoraSources, snapshot.MoraSources, month.Total.Mora, "#C48926");
            RenderEntries();
        }
        finally
        {
            rendering = false;
        }
    }

    private static void SetChoices(Picker picker, IReadOnlyList<HistoryChoice> choices, Guid? selectedId)
    {
        picker.ItemsSource = choices.ToList();
        picker.SelectedItem = choices.FirstOrDefault(c => c.Id == selectedId);
    }

    private static string Comparison(long total, long previous, int rate) =>
        AppLanguage.Format($"Last month {previous:N0}\nChange {rate:+0;-0;0}% ({total - previous:+#,0;-#,0;0})");

    private static string DailyText(DateOnly asOf, long today, long yesterday) =>
        $"{asOf:MM-dd}  +{today:N0}\n{asOf.AddDays(-1):MM-dd}  +{yesterday:N0}";

    private static void BindSources(VerticalStackLayout layout, Label empty,
        IReadOnlyList<DiarySource> sources, long total, string color)
    {
        Color accent = Color.FromArgb(color);
        BindableLayout.SetItemsSource(layout, sources.Select(source =>
            new DiarySourceRow(source.Action, source.Amount.ToString("N0"), $"{source.Percent}%",
                total > 0 ? (double)source.Amount / total : 0, accent)).ToArray());
        empty.IsVisible = sources.Count == 0;
    }

    private void OnSourcesClicked(object? sender, EventArgs e)
    {
        section = Section.Sources;
        state.ClearCalendarDay();
        ShowSection();
        RenderEntries();
    }

    private async void OnDetailsClicked(object? sender, EventArgs e)
    {
        section = Section.Details;
        ShowSection();
        await PageScroll.ScrollToAsync(Tabs, ScrollToPosition.Start, true);
    }

    private async void OnCalendarClicked(object? sender, EventArgs e)
    {
        section = Section.Calendar;
        ShowSection();
        await PageScroll.ScrollToAsync(Tabs, ScrollToPosition.Start, true);
    }

    private async void OnCalendarDayRequested(object? sender, DiaryCalendarDay day)
    {
        if (operation is not null || !state.OpenCalendarDay(day.Date, day.Currency)) return;
        section = Section.Details;
        Render();
        await PageScroll.ScrollToAsync(Tabs, ScrollToPosition.Start, false);
    }

    private void OnClearDayClicked(object? sender, EventArgs e)
    {
        state.ClearCalendarDay();
        RenderEntries();
    }

    private void ShowSection()
    {
        var snapshot = state.Snapshot;
        Distribution.IsVisible = section == Section.Sources;
        Details.IsVisible = section == Section.Details;
        Paging.IsVisible = Details.IsVisible && snapshot.Current is not null;
        EntryFilters.IsVisible = section != Section.Calendar;
        DayFilter.IsVisible = Details.IsVisible && snapshot.SelectedDay is not null;
        GemDistribution.IsVisible = snapshot.Currency != DiaryCurrency.Mora;
        MoraDistribution.IsVisible = snapshot.Currency != DiaryCurrency.Primogems;
        CalendarSection.IsVisible = section == Section.Calendar && snapshot.Calendar is not null;
        if (CalendarSection.IsVisible && snapshot.Calendar is { } year && snapshot.Current is { } month)
        {
            Coverage.Text = year.IncludesStarward ? year.CoverageText : AppLanguage.Format($"Saved diary covers {year.CoveredDays} days");
            GemCalendar.Show(year.Primogems, year.Weeks, month.Month, snapshot.SelectedDay);
            MoraCalendar.Show(year.Mora, year.Weeks, month.Month, snapshot.SelectedDay);
        }
        Highlight(SourcesButton, Distribution.IsVisible);
        Highlight(DetailsButton, Details.IsVisible);
        Highlight(CalendarButton, CalendarSection.IsVisible);
    }

    private static void Highlight(Button button, bool selected)
    {
        Color primary = Color.FromArgb("#512BD4");
        Color dark = Color.FromArgb("#AC99EA");
        button.SetAppThemeColor(BackgroundColorProperty, selected ? primary : Colors.Transparent, selected ? dark : Colors.Transparent);
        button.SetAppThemeColor(Button.TextColorProperty, selected ? Colors.White : primary, selected ? Colors.Black : dark);
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        if (rendering || operation is not null || CurrencyPicker.SelectedIndex < 0) return;
        ApplyFilter();
        ShowSection();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (!rendering && operation is null) ApplyFilter();
    }

    private void ApplyFilter()
    {
        DiaryCurrency? currency = CurrencyPicker.SelectedIndex switch
        {
            1 => DiaryCurrency.Primogems,
            2 => DiaryCurrency.Mora,
            _ => null
        };
        state.SetFilter(currency, Search.Text ?? string.Empty);
        RenderEntries();
    }

    private async void OnPreviousClicked(object? sender, EventArgs e)
    {
        state.PreviousPage();
        RenderEntries();
        await PageScroll.ScrollToAsync(Tabs, ScrollToPosition.Start, false);
    }

    private async void OnNextClicked(object? sender, EventArgs e)
    {
        state.NextPage();
        RenderEntries();
        await PageScroll.ScrollToAsync(Tabs, ScrollToPosition.Start, false);
    }

    private void RenderEntries()
    {
        var snapshot = state.Snapshot;
        DayFilter.IsVisible = Details.IsVisible && snapshot.SelectedDay is not null;
        DayFilter.Text = AppLanguage.Format($"{snapshot.SelectedDay:yyyy-MM-dd} · Clear");
        BindableLayout.SetItemsSource(Entries, snapshot.Entries.Select(row => new DiaryEntryRow(
            row.Action, row.Time.ToString("MM-dd HH:mm:ss"),
            $"+{row.Amount:N0} {(row.Currency == DiaryCurrency.Primogems ? AppLanguage.Text("Primogems") : AppLanguage.Text("Mora"))}")).ToArray());
        NoEntries.IsVisible = snapshot.Entries.Count == 0;
        PageText.Text = snapshot.PageText;
        PreviousPage.IsEnabled = snapshot.HasPrevious;
        NextPage.IsEnabled = snapshot.HasNext;
    }
}
