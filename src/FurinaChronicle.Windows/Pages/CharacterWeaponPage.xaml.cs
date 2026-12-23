// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class CharacterWeaponPage : UserControl
{
    private readonly IDiagnosticService diagnostics;
    private readonly CharacterWeaponHistoryState state;
    private readonly WindowsHistoryCollection collection;
    private readonly IDomainMetadataService characterMetadata;
    private readonly IDeveloperModeSettings developerMode;
    private bool rendering;
    private string? lastReportedFailure;
    private CancellationTokenSource? activeCollection;

    internal bool IsCollecting => activeCollection is not null;

    public CharacterWeaponPage(
        CharacterWeaponHistoryState state,
        WindowsHistoryCollection collection,
        IDiagnosticService diagnostics,
        IDomainMetadataService characterMetadata,
        IDeveloperModeSettings developerMode)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.collection = collection;
        this.characterMetadata = characterMetadata;
        this.developerMode = developerMode;
        this.diagnostics = diagnostics ??
            throw new ArgumentNullException(nameof(diagnostics));
        InitializeComponent();
        KindPicker.ItemsSource = new[] { AppLanguage.Text("Characters"), AppLanguage.Text("Weapons") };
        ArchivePicker.SelectionChanged += OnArchiveSelectionChanged;
        AccountPicker.SelectionChanged += OnAccountSelectionChanged;
        KindPicker.SelectionChanged += OnKindSelectionChanged;
        ObservationList.SelectionChanged += OnObservationSelectionChanged;
        AutomationProperties.SetName(this, AppLanguage.Text("Characters and weapons"));
    }

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        SetLoading(true);
        try
        {
            await state.EnterAsync(cancellationToken);
            await SelectDefaultAsync(cancellationToken);
        }
        finally
        {
            SetLoading(false);
            Render();
        }
    }

    public void Leave()
    {
        activeCollection?.Cancel();
        CancelCharacterMetadata();
        state.Cancel();
    }

    private async void OnCollect(object sender, RoutedEventArgs e)
    {
        if (activeCollection is not null || state.Snapshot.IsBusy ||
            ArchivePicker.SelectedItem is not HistoryChoice { Id: var archive } ||
            state.Snapshot.SelectedArchiveId != archive)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        activeCollection = cancellation;
        CollectButton.IsEnabled = false;
        SetLoading(true);
        try
        {
            Guid? target = await collection.RunAsync(
                XamlRoot,
                archive,
                null,
                cancellation.Token);
            if (target is Guid selected)
            {
                if (selected != state.Snapshot.SelectedAccountId)
                    await state.SelectAccountAsync(selected, cancellation.Token);
                else await state.ReloadAsync(cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // User cancelled the confirmation or the page went away.
        }
        catch (Exception exception)
        {
            SafeReport(new DiagnosticEvent(
                NotificationCategory.Collection,
                AppLanguage.Text("Fetch latest records"),
                AppLanguage.Text("Could not fetch characters and weapons"),
                AppLanguage.Text("Collection did not complete. Check your sign-in and connection, then try again."),
                DiagnosticSeverity.Error,
                exception));
        }
        finally
        {
            activeCollection = null;
            SetLoading(false);
            Render();
        }
    }

    private async Task SelectDefaultAsync(CancellationToken token = default)
    {
        if (!state.Snapshot.IsBusy && state.Snapshot.SelectedArchiveId is Guid archive &&
            await collection.DefaultTargetAsync(archive, token) is Guid target &&
            !state.Snapshot.IsBusy && state.Snapshot.SelectedArchiveId == archive &&
            target != state.Snapshot.SelectedAccountId)
            await state.SelectAccountAsync(target, token);
    }

    private void Render()
    {
        CharacterWeaponHistorySnapshot snapshot = state.Snapshot;
        rendering = true;
        try
        {
            if (ArchivePicker.ItemsSource is not IReadOnlyList<HistoryChoice> oldArchives || !oldArchives.SequenceEqual(snapshot.Archives))
                ArchivePicker.ItemsSource = snapshot.Archives;
            ArchivePicker.SelectedIndex = IndexOf(
                snapshot.Archives,
                snapshot.SelectedArchiveId);
            if (AccountPicker.ItemsSource is not IReadOnlyList<HistoryChoice> oldAccounts || !oldAccounts.SequenceEqual(snapshot.Accounts))
                AccountPicker.ItemsSource = snapshot.Accounts;
            AccountPicker.SelectedIndex = IndexOf(
                snapshot.Accounts,
                snapshot.SelectedAccountId);
            KindPicker.SelectedIndex =
                snapshot.Kind == InventoryItemKind.Weapon ? 1 : 0;
            ObservationList.ItemsSource = snapshot.Observations;
            ObservationList.SelectedItem = snapshot.SelectedObservation;
            EmptyText.Text = snapshot.SelectedArchiveId is not null && snapshot.SelectedAccountId is null
                ? AppLanguage.Text("This archive has no game account yet. Saving the first records adds an account for the selected role.")
                : snapshot.EmptyMessage;
            EmptyText.Visibility = string.IsNullOrWhiteSpace(snapshot.Error) &&
                !string.IsNullOrWhiteSpace(snapshot.EmptyMessage)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            PreviousButton.IsEnabled = snapshot.HasPrevious && !snapshot.IsBusy;
            NextButton.IsEnabled = snapshot.HasNext && !snapshot.IsBusy;
            ReloadButton.IsEnabled = !snapshot.IsBusy;
            CollectButton.IsEnabled = !snapshot.IsBusy &&
                activeCollection is null &&
                snapshot.SelectedArchiveId is not null;
            PageText.Text = snapshot.PageText;
            ReportFailureState(snapshot);
            RenderDetail();
        }
        finally
        {
            rendering = false;
        }
    }

    private void ReportFailureState(CharacterWeaponHistorySnapshot snapshot)
    {
        if (snapshot.IsBusy)
        {
            return;
        }
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            if (!string.Equals(lastReportedFailure, snapshot.Error, StringComparison.Ordinal))
            {
                lastReportedFailure = snapshot.Error;
                SafeReport(new DiagnosticEvent(
                    NotificationCategory.Collection,
                    AppLanguage.Text("Load character and weapon snapshots"),
                    AppLanguage.Text("Could not load characters and weapons"),
                    AppLanguage.Text("The snapshot list may be incomplete. Try refreshing later."),
                    DiagnosticSeverity.Error));
            }
            return;
        }
        lastReportedFailure = null;
    }

    private void SafeReport(DiagnosticEvent diagnostic)
    {
        try
        {
            diagnostics.Report(diagnostic);
        }
        catch (Exception)
        {
            // A failing notification/log path must never break the page.
        }
    }

    private void RenderDetail()
    {
        CharacterWeaponObservationView? view = state.Snapshot.SelectedObservation;
        DetailTitleText.Text = view?.Title ?? AppLanguage.Text("Select a snapshot to view its details");
        DetailBodyText.Text = view?.DetailText ?? string.Empty;
        AutomationProperties.SetName(
            DetailBodyText,
            view is null ? AppLanguage.Text("Snapshot details") : AppLanguage.Format($"Snapshot details: {view.Title}"));
        RenderCharacterChoices(view?.Observation);
    }

    private async Task RunAsync(Func<Task> operation)
    {
        SetLoading(true);
        try
        {
            await operation();
        }
        finally
        {
            SetLoading(false);
            Render();
        }
    }

    private void SetLoading(bool loading)
    {
        ArchivePicker.IsEnabled = AccountPicker.IsEnabled = KindPicker.IsEnabled =
            ObservationList.IsEnabled = activeCollection is null;
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.IsEnabled = !loading;
        PreviousButton.IsEnabled = !loading && state.Snapshot.HasPrevious;
        NextButton.IsEnabled = !loading && state.Snapshot.HasNext;
        CollectButton.IsEnabled = !loading &&
            activeCollection is null &&
            state.Snapshot.SelectedArchiveId is not null;
    }

    private async void OnArchiveSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        int index = ArchivePicker.SelectedIndex;
        if (index < 0 || index >= state.Snapshot.Archives.Count)
        {
            return;
        }
        await RunAsync(async () =>
        {
            await state.SelectArchiveAsync(state.Snapshot.Archives[index].Id);
            await SelectDefaultAsync();
        });
    }

    private async void OnAccountSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        int index = AccountPicker.SelectedIndex;
        if (index < 0 || index >= state.Snapshot.Accounts.Count)
        {
            return;
        }
        await RunAsync(() => state.SelectAccountAsync(
            state.Snapshot.Accounts[index].Id));
    }

    private async void OnKindSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        await RunAsync(() => state.SetKindAsync(
            KindPicker.SelectedIndex == 1
                ? InventoryItemKind.Weapon
                : InventoryItemKind.Character));
    }

    private void OnObservationSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        state.SelectObservation(
            (ObservationList.SelectedItem as CharacterWeaponObservationView)?
                .ObservationId);
        RenderDetail();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.ReloadAsync());
    }

    private async void OnPrevious(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.PreviousPageAsync());
    }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.NextPageAsync());
    }

    private static int IndexOf(
        IReadOnlyList<HistoryChoice> choices,
        Guid? id)
    {
        if (id is not Guid wanted)
        {
            return -1;
        }
        for (int index = 0; index < choices.Count; index++)
        {
            if (choices[index].Id == wanted)
            {
                return index;
            }
        }
        return -1;
    }
}
