// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
        await RunAsync("正在检测常见数据库位置…", async token =>
        {
            detected = await Task.Run(ThirdPartyDatabase.Detect, token);
            Source.ItemsSource = Enum.GetValues<ThirdPartySource>().Select(ThirdPartyDatabase.Name).ToArray();
            Source.SelectedIndex = 0;
            await LoadArchivesAsync(null, token);
            Status.Text = $"发现 {detected.Count} 个候选文件。请选择来源和文件，再读取记录。";
        });
    }

    private async void OnDetect(object sender, RoutedEventArgs e) =>
        await RunAsync("正在检测常见位置…", async token =>
        {
            detected = await Task.Run(ThirdPartyDatabase.Detect, token);
            ShowFiles();
            Status.Text = $"已检测到 {detected.Count} 个候选文件。可手动选择其他位置。";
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
        Files.PlaceholderText = Files.Items.Count == 0 ? "未找到数据库，请手动浏览" : "选择要读取的数据库";
        SourceHint.Text = SourceKind switch
        {
            ThirdPartySource.Hutao => "胡桃 · 选择 Userdata.db。支持原神抽卡、成就及三类挑战。成就档案需手动分配，未保存札记。",
            ThirdPartySource.Starward => "Starward · 选择 StarwardDatabase.db。支持原神抽卡、三类挑战及旅行者札记，未发现独立成就记录。",
            _ => "FufuLauncher · 抽卡选 metadata.db，成就选 achievements.db 或 archives 下的档案，挑战选 cycle_challenge.db。分库逐次导入，未保存札记。"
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
        Status.Text = FileChoice is not null ? "点击「读取记录」查看所选数据库。" : "请选择来源数据库。";
    }

    private async void OnBrowse(object sender, RoutedEventArgs e) =>
        await RunAsync("请选择来源数据库…", async token =>
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id);
            foreach (string extension in new[] { ".db", ".db3", ".sqlite", ".sqlite3", "*" })
                picker.FileTypeFilter.Add(extension);
            var result = await picker.PickSingleFileAsync();
            if (string.IsNullOrEmpty(result?.Path)) { Status.Text = "已取消选择文件。"; return; }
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
        await RunAsync("正在读取独立副本并校验记录…", async token =>
        {
            scan = await ThirdPartyDatabase.ScanAsync(file, token);
            var messages = scan.Skipped.Select(item => $"{item.Key}（{item.Value:N0}）").ToArray();
            Notice.Title = "未纳入导入的记录";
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
        await RunAsync("正在读取目标账号…", LoadAccountsAsync);
    }

    private async void OnAddArchive(object sender, RoutedEventArgs e) =>
        await RunAsync("新建档案", async token =>
        {
            var input = new TextBox { Header = "档案名称", MaxLength = 50 };
            var dialog = Dialog("新建目标档案", input, "创建档案");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) { UpdateStatus(); return; }
            if (string.IsNullOrWhiteSpace(input.Text)) throw new InvalidDataException("请输入档案名称。");
            var created = await services.GetRequiredService<CreatePlayerArchive>().ExecuteAsync(input.Text.Trim(), token);
            Changed = true;
            await LoadArchivesAsync(created.Id, token);
        });

    private async void OnAddAccount(object sender, RoutedEventArgs e)
    {
        if (Target is not { } archive) return;
        await RunAsync("添加目标账号", async token =>
        {
            var input = new TextBox { Header = "原神 UID", MaxLength = 10, PlaceholderText = "9 或 10 位数字" };
            var missing = scan?.Groups.Select(g => g.Uid).Where(uid => uid is not null && !accounts.Any(a => a.Uid == uid))
                .Distinct().ToArray() ?? [];
            if (missing.Length == 1) input.Text = missing[0]!;
            var dialog = Dialog($"添加账号到「{archive.Name}」", input, "添加账号");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) { UpdateStatus(); return; }
            string uid = input.Text.Trim();
            if (!GameUidValidation.IsValidUid(uid)) throw new InvalidDataException("请输入服务器可识别的原神 UID。");
            if (accounts.Any(a => a.Uid == uid)) throw new InvalidDataException("此档案已有该 UID，请直接选择该账号。");
            await services.GetRequiredService<AddGameAccount>().ExecuteAsync(archive.Id, uid,
                GameServerRegionResolver.Resolve(uid), null, token);
            Changed = true;
            await LoadAccountsAsync(token, preserveSelection: true);
        });
    }

    private ContentDialog Dialog(string title, object content, string primary) => new()
    {
        XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = title, Content = content,
        PrimaryButtonText = primary, CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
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
        CloseButton.Content = "取消";
        Status.Text = pending;
        try { await work(request.Token); }
        catch (OperationCanceledException) { Status.Text = "已取消。"; }
        catch (InvalidDataException error) { Status.Text = error.Message; }
        catch (Exception)
        {
            Status.Text = "无法完成操作，请检查来源文件、目标档案和可用空间。";
        }
        finally
        {
            active = null;
            committing = false;
            Body.IsEnabled = true;
            Spinner.IsActive = false;
            Spinner.Visibility = Visibility.Collapsed;
            CloseButton.Content = "关闭";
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
