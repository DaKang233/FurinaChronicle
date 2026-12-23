// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Windows.Composition;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace FurinaChronicle.Windows.Importing;

public sealed partial class ThirdPartyImportWindow : Window
{
    private readonly IServiceProvider services;
    private readonly ThirdPartyImporter importer;
    private IReadOnlyList<ThirdPartyFile> detected = [];
    private IReadOnlyList<GameAccount> accounts = [];
    private ThirdPartyScan? scan;
    private CancellationTokenSource? active;
    private bool loaded;
    private bool updating;
    private bool committing;
    internal bool Changed { get; private set; }

    internal ThirdPartyImportWindow(IServiceProvider services, ElementTheme theme)
    {
        this.services = services;
        var host = services.GetRequiredService<WindowsHostEnvironment>();
        importer = new(host.Database, host.Changes);
        InitializeComponent();
        Root.RequestedTheme = theme;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "FurinaChronicle.ico"));
        AppWindow.Closing += OnClosing;
    }

    private ThirdPartySource SourceKind => (ThirdPartySource)Source.SelectedIndex;
    private ThirdPartyFile? FileChoice => (Files.SelectedItem as ComboBoxItem)?.Tag as ThirdPartyFile;
    private PlayerArchive? Target => (Archives.SelectedItem as ComboBoxItem)?.Tag as PlayerArchive;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        double scale = Root.XamlRoot.RasterizationScale;
        int width = Math.Min((int)(1010 * scale), area.Width);
        int height = Math.Min((int)(768 * scale), area.Height);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(750 * scale), width);
            presenter.PreferredMinimumHeight = Math.Min((int)(480 * scale), height);
        }
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height));
        await RunAsync(AppLanguage.Text("Looking for databases in common locations…"), async token =>
        {
            detected = await Task.Run(ThirdPartyDatabase.Detect, token);
            Source.ItemsSource = Enum.GetValues<ThirdPartySource>().Select(ThirdPartyDatabase.Name).ToArray();
            Source.SelectedIndex = 0;
            await LoadArchivesAsync(null, token);
            Status.Text = AppLanguage.Format($"Found {detected.Count} candidate files. Select a source and file, then choose Read records.");
        });
    }

    private async void OnDetect(object sender, RoutedEventArgs e) =>
        await RunAsync(AppLanguage.Text("Checking common locations…"), async token =>
        {
            detected = await Task.Run(ThirdPartyDatabase.Detect, token);
            ShowFiles();
            Status.Text = AppLanguage.Format($"Found {detected.Count} candidate files. You can browse for a different file.");
        });

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Source.SelectedIndex >= 0) ShowFiles();
    }

    private void ShowFiles()
    {
        Files.Items.Clear();
        foreach (var file in detected.Where(f => f.Source == SourceKind)) AddFile(file);
        if (Files.Items.Count == 1) Files.SelectedIndex = 0;
        Files.PlaceholderText = Files.Items.Count == 0 ? AppLanguage.Text("No database found. Browse to select a file.") : AppLanguage.Text("Select a database");
        SourceHint.Text = SourceKind switch
        {
            ThirdPartySource.Hutao => AppLanguage.Text("Snap Hutao · Select Userdata.db. Import Genshin Impact gacha records, achievements and three challenge modes. Assign achievement profiles manually."),
            ThirdPartySource.Starward => AppLanguage.Text("Starward · Select StarwardDatabase.db. Import Genshin Impact gacha records, three challenge modes and diary records."),
            _ => AppLanguage.Text("FufuLauncher · Use metadata.db for gacha records, achievements.db or a profile in archives for achievements, and cycle_challenge.db for challenges. Import one file at a time.")
        };
        ResetScan();
    }

    private void AddFile(ThirdPartyFile file)
    {
        var item = new ComboBoxItem
        {
            Content = $"{Path.GetFileName(file.Path)}   ·   {Path.GetDirectoryName(file.Path)}",
            Tag = file
        };
        AutomationProperties.SetName(item, file.Path);
        ToolTipService.SetToolTip(item, file.Path);
        Files.Items.Add(item);
    }

    private void OnFileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loaded) ResetScan();
    }

    private void ResetScan()
    {
        scan = null;
        Read.IsEnabled = FileChoice is not null;
        Notice.IsOpen = false;
        RenderMappings();
        Status.Text = FileChoice is not null ? AppLanguage.Text("Choose Read records to inspect the selected database.") : AppLanguage.Text("Select a source database.");
    }

    private async void OnBrowse(object sender, RoutedEventArgs e) =>
        await RunAsync(AppLanguage.Text("Select a source database…"), async token =>
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
            foreach (string extension in new[] { ".db", ".db3", ".sqlite", ".sqlite3", "*" })
                picker.FileTypeFilter.Add(extension);
            var result = await picker.PickSingleFileAsync();
            if (string.IsNullOrEmpty(result?.Path)) { Status.Text = AppLanguage.Text("File selection canceled."); return; }
            var choice = new ThirdPartyFile(SourceKind, Path.GetFullPath(result.Path));
            var existing = Files.Items.OfType<ComboBoxItem>().FirstOrDefault(c =>
                string.Equals((c.Tag as ThirdPartyFile)?.Path, choice.Path, StringComparison.OrdinalIgnoreCase));
            if (existing is null) AddFile(choice);
            Files.SelectedItem = existing ?? Files.Items[Files.Items.Count - 1];
            ResetScan();
        });

    private async void OnRead(object sender, RoutedEventArgs e)
    {
        if (FileChoice is not { } file) return;
        ResetScan();
        await RunAsync(AppLanguage.Text("Reading a separate copy and validating records…"), async token =>
        {
            scan = await ThirdPartyDatabase.ScanAsync(file, token);
            var messages = scan.Skipped.Select(item => $"{item.Key}（{item.Value:N0}）").ToArray();
            Notice.Title = AppLanguage.Text("Records excluded from import");
            Notice.Message = string.Join("\n", messages);
            Notice.Severity = InfoBarSeverity.Informational;
            Notice.IsOpen = messages.Length > 0;
            RenderMappings();
        });
    }

    private async Task LoadArchivesAsync(Guid? select, CancellationToken token)
    {
        var list = await services.GetRequiredService<GetPlayerArchives>().ExecuteAsync(token);
        updating = true;
        try
        {
            Archives.Items.Clear();
            foreach (var archive in list)
            {
                var item = new ComboBoxItem { Content = HistoryLabels.ArchiveChoice(archive), Tag = archive };
                Archives.Items.Add(item);
                if (archive.Id == select || list.Count == 1) Archives.SelectedItem = item;
            }
        }
        finally { updating = false; }
        await LoadAccountsAsync(token);
    }

    private Task LoadAccountsAsync(CancellationToken token) => LoadAccountsAsync(token, preserveSelection: false);

    private async Task LoadAccountsAsync(CancellationToken token, bool preserveSelection)
    {
        AddAccount.IsEnabled = Target is not null;
        if (!preserveSelection)
        {
            accounts = [];
            RenderMappings();
        }
        if (Target is not { } archive) return;
        var copies = await services.GetRequiredService<GetGameAccounts>().ExecuteAsync(archive.Id, token);
        accounts = copies.Where(a => a.RoleIdentity is not null).ToArray();
        RenderMappings(preserveSelection);
    }

    private async void OnArchiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || !loaded) return;
        await RunAsync(AppLanguage.Text("Loading target accounts…"), LoadAccountsAsync);
    }

    private async void OnAddArchive(object sender, RoutedEventArgs e) =>
        await RunAsync(AppLanguage.Text("New archive"), async token =>
        {
            var input = new TextBox { Header = AppLanguage.Text("Archive name"), MaxLength = 50 };
            var dialog = Dialog(AppLanguage.Text("New target archive"), input, AppLanguage.Text("Create archive"));
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) { UpdateStatus(); return; }
            if (string.IsNullOrWhiteSpace(input.Text)) throw new InvalidDataException(AppLanguage.Text("Enter an archive name."));
            var created = await services.GetRequiredService<CreatePlayerArchive>().ExecuteAsync(input.Text.Trim(), token);
            Changed = true;
            await LoadArchivesAsync(created.Id, token);
        });

    private async void OnAddAccount(object sender, RoutedEventArgs e)
    {
        if (Target is not { } archive) return;
        await RunAsync(AppLanguage.Text("Add target account"), async token =>
        {
            var input = new TextBox { Header = AppLanguage.Text("Genshin Impact UID"), MaxLength = 10, PlaceholderText = AppLanguage.Text("9 or 10 digits") };
            var missing = scan?.Groups.Select(g => g.Uid).Where(uid => uid is not null && !accounts.Any(a => a.Uid == uid))
                .Distinct().ToArray() ?? [];
            if (missing.Length == 1) input.Text = missing[0]!;
            var dialog = Dialog(AppLanguage.Format($"Add an account to {archive.Name}"), input, AppLanguage.Text("Add account"));
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) { UpdateStatus(); return; }
            string uid = input.Text.Trim();
            if (!GameUidValidation.IsValidUid(uid)) throw new InvalidDataException(AppLanguage.Text("Enter a Genshin Impact UID with a recognizable server prefix."));
            if (accounts.Any(a => a.Uid == uid)) throw new InvalidDataException(AppLanguage.Text("An account with this UID already exists in this archive. Select that account."));
            await services.GetRequiredService<AddGameAccount>().ExecuteAsync(archive.Id, uid,
                GameServerRegionResolver.Resolve(uid), null, token);
            Changed = true;
            await LoadAccountsAsync(token, preserveSelection: true);
        });
    }

    private ContentDialog Dialog(string title, object content, string primary) => new()
    {
        XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = title, Content = content,
        PrimaryButtonText = primary, CloseButtonText = AppLanguage.Text("Cancel"), DefaultButton = ContentDialogButton.Close
    };

    private async Task RunAsync(string pending, Func<CancellationToken, Task> work)
    {
        if (active is not null) return;
        using var request = new CancellationTokenSource();
        active = request;
        Body.IsEnabled = false;
        Preview.IsEnabled = false;
        Spinner.IsActive = true;
        Spinner.Visibility = Visibility.Visible;
        CloseButton.Content = AppLanguage.Text("Cancel");
        Status.Text = pending;
        try { await work(request.Token); }
        catch (OperationCanceledException) { Status.Text = AppLanguage.Text("Canceled."); }
        catch (InvalidDataException error) { Status.Text = error.Message; }
        catch (Exception)
        {
            Status.Text = AppLanguage.Text("Could not finish the operation. Check the source file, target archive and available storage.");
        }
        finally
        {
            active = null;
            committing = false;
            Body.IsEnabled = true;
            Spinner.IsActive = false;
            Spinner.Visibility = Visibility.Collapsed;
            CloseButton.Content = AppLanguage.Text("Close");
            CloseButton.IsEnabled = true;
            Preview.IsEnabled = Selected().Count > 0;
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (active is null) return;
        args.Cancel = true;
        if (!committing) active.Cancel();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (active is null) Close();
        else if (!committing) active.Cancel();
    }
}
