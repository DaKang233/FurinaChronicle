// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Exporting;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha.Refreshing;
using System.ComponentModel;

namespace FurinaChronicle.App.UI.Pages;

public partial class GachaPage : ContentPage
{
    private const double MinimumAnalysisViewportHeight = 360;
    private const double MaximumAnalysisViewportHeight = 900;
    private const double AnalysisViewportHeightRatio = 0.65;
    // The detail table needs the record list to stay usable, so the analysis
    // host grows (and the outer page scrolls) while 明细表格 is the active tab.
    private const double DetailViewportHeightRatio = 0.88;
    private const double MinimumDetailViewportHeight = 480;

    private bool? loadedArchiveScope;
    private bool portableOperationRunning;
    private Task pageRestoreTask = Task.CompletedTask;
    private double lastPageHeight;

    private GachaPageViewModel ViewModel =>
        (GachaPageViewModel)BindingContext;

    public GachaPage(
        GachaPageViewModel viewModel,
        UserPageViewModel userPageViewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.Analysis.PropertyChanged += OnAnalysisPropertyChanged;
        LoadScopePage(viewModel.Analysis.IsArchiveMode);
        if (Shell.GetTitleView(this) is UI.Controls.PassportAvatarButton avatar)
        {
            avatar.BindingContext = userPageViewModel;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadScopePage(ViewModel.Analysis.IsArchiveMode);
        // Tracked so a user action that resumes after a modal closes can wait
        // for the page reload instead of racing it.
        pageRestoreTask = ViewModel.InitializeAsync();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height <= 0)
        {
            return;
        }

        lastPageHeight = height;
        ApplyAnalysisViewportHeight();
    }

    private void ApplyAnalysisViewportHeight()
    {
        if (lastPageHeight <= 0)
        {
            return;
        }

        bool detailMode = ViewModel.Analysis.IsDetailsVisible;
        double ratio = detailMode
            ? DetailViewportHeightRatio
            : AnalysisViewportHeightRatio;
        double minimum = detailMode
            ? MinimumDetailViewportHeight
            : MinimumAnalysisViewportHeight;
        // Never request more than the page itself plus its scrolling margin;
        // the outer ScrollView owns whatever surrounds the analysis host.
        double maximum = Math.Max(
            minimum,
            Math.Min(
                MaximumAnalysisViewportHeight,
                lastPageHeight));
        double viewportHeight = Math.Clamp(
            lastPageHeight * ratio,
            Math.Min(minimum, maximum),
            maximum);
        if (Math.Abs(GachaScopePageHost.HeightRequest - viewportHeight) >= 1)
        {
            // The fixed viewport keeps nested CollectionView controls bounded
            // while the outer ScrollView handles the whole page.
            GachaScopePageHost.HeightRequest = viewportHeight;
        }
    }

    private void OnAnalysisPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsArchiveMode))
        {
            LoadScopePage(ViewModel.Analysis.IsArchiveMode);
        }

        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsDetailsVisible))
        {
            ApplyAnalysisViewportHeight();
            if (ViewModel.Analysis.IsDetailsVisible)
            {
                _ = BringAnalysisHostIntoViewAsync();
            }
        }
    }

    private async Task BringAnalysisHostIntoViewAsync()
    {
        try
        {
            // The record table is the primary content of its section. Bringing
            // the analysis host to the top of the page keeps the record list
            // and the record actions reachable on narrow screens (D3).
            await Task.Yield();
            await MainThread.InvokeOnMainThreadAsync(() =>
                PageScroll.ScrollToAsync(
                    GachaScopePageHost,
                    ScrollToPosition.Start,
                    animated: true));
        }
        catch (Exception)
        {
            // Scrolling is best effort and must never break navigation.
        }
    }

    private void LoadScopePage(bool archiveMode)
    {
        if (loadedArchiveScope == archiveMode &&
            GachaScopePageHost.Content is not null)
        {
            return;
        }

        ReleaseScopePage();
        ContentView page = archiveMode
            ? new ArchiveGachaView()
            : new AccountGachaView();
        page.BindingContext = ViewModel.Analysis;
        GachaScopePageHost.Content = page;
        loadedArchiveScope = archiveMode;
    }

    private void ReleaseScopePage()
    {
        if (GachaScopePageHost.Content is not ContentView oldPage)
        {
            return;
        }

        oldPage.BindingContext = null;
        GachaScopePageHost.Content = null;
        loadedArchiveScope = null;
    }

    private async void OnArchiveSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectArchiveAsync(
            picker.SelectedItem as PlayerArchive);
    }

    private async void OnSystemSelectionChanged(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaPageViewModel model ||
            sender is not Picker picker || picker.SelectedIndex is not (0 or 1) ||
            picker.SelectedIndex == model.Analysis.SystemIndex) return;

        await model.SelectSystemAsync(picker.SelectedIndex == 1 ? GachaSystem.Ode : GachaSystem.Prayer);
        if (picker.SelectedIndex != model.Analysis.SystemIndex)
            picker.SelectedIndex = model.Analysis.SystemIndex;
    }

    private async void OnAccountSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectAccountAsync(
            picker.SelectedItem as GameAccount);
    }

    private async Task RefreshFromPassportAsync()
    {
        await RunRefreshWithProgressAsync(() =>
            ViewModel.RefreshGachaAsync(GachaRefreshSource.SToken));
    }

    private async Task RefreshFromWebCacheAsync()
    {
        string? path = await DisplayPromptAsync(
            "网页缓存刷新",
            "请输入原神安装目录或 YuanShen.exe 路径。此功能仅 Windows 可用。",
            "刷新",
            "取消",
            placeholder: @"C:\Games\Genshin Impact game");
        if (!string.IsNullOrWhiteSpace(path))
        {
            await RunRefreshWithProgressAsync(() =>
                ViewModel.RefreshGachaAsync(
                    GachaRefreshSource.WindowsWebCache,
                    gameInstallationPath: path));
        }
    }

    private async Task RefreshFromLinkAsync()
    {
        string? url = await DisplayPromptAsync(
            "输入抽卡记录 URL",
            ViewModel.Analysis.IsOde
                ? "请输入颂愿记录页面或 getBeyondGachaLog 链接。"
                : "请输入祈愿记录页面或 getGachaLog 链接。",
            "刷新",
            "取消",
            placeholder: "https://...");
        if (!string.IsNullOrWhiteSpace(url))
        {
            await RunRefreshWithProgressAsync(() =>
                ViewModel.RefreshGachaAsync(
                    GachaRefreshSource.ManualUrl,
                    manualUrl: url));
        }
    }

    private async Task RunRefreshWithProgressAsync(Func<Task> refresh)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        if (OperatingSystem.IsAndroid())
        {
            var progressPage = new GachaRefreshProgressPage(ViewModel);
            await Navigation.PushModalAsync(progressPage, animated: true);
            try
            {
                await refresh();
                // A failed refresh keeps the progress page (and its failure
                // reason) visible until the user dismisses it (D1). Successful
                // refreshes keep closing the progress page as before.
                if (ViewModel.IsRefreshFailed)
                {
                    await progressPage.WaitForCloseAsync();
                }
            }
            finally
            {
                if (Navigation.ModalStack.Contains(progressPage))
                {
                    await Navigation.PopModalAsync(animated: true);
                }
            }
            return;
        }

        Shell? shell = Shell.Current;
        FlyoutBehavior? previousBehavior = shell?.FlyoutBehavior;
        try
        {
            RefreshProgressOverlay.IsVisible = true;
            if (shell is not null)
            {
                shell.FlyoutBehavior = FlyoutBehavior.Disabled;
            }
            await refresh();
        }
        finally
        {
            RefreshProgressOverlay.IsVisible = false;
            if (shell is not null && previousBehavior is FlyoutBehavior behavior)
            {
                shell.FlyoutBehavior = behavior;
            }
        }
    }

    private async Task ImportPortableAsync()
    {
        if (portableOperationRunning || ViewModel.IsBusy)
        {
            return;
        }
        portableOperationRunning = true;
        Shell? shell = Shell.Current;
        FlyoutBehavior? previousBehavior = shell?.FlyoutBehavior;
        BeginPortableImportUi(
            "正在选择 Portable 文件",
            "请在系统文件选择器中选择要导入的 Furina Gacha Portable ZIP。");
        if (shell is not null)
        {
            shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        }
        try
        {
            FileResult? file = await FilePicker.Default.PickAsync(
                new PickOptions
                {
                    PickerTitle = "选择 Furina Gacha Portable ZIP"
                });
            if (file is null)
            {
                return;
            }

            SetPortableProgress(
                "正在选择导入目标",
                "文件已选择。请确认档案匹配方式；本页其他操作会保持暂停。");

            const string automatic = "按档案名称自动匹配";
            const string selected = "导入到当前所选档案";
            const string create = "按来源名称新建档案";
            string[] choices = ViewModel.SelectedArchive is null
                ? [automatic, create]
                : [automatic, selected, create];
            string? targetMode = await DisplayActionSheetAsync(
                "选择 Portable 导入目标",
                "取消",
                destruction: null,
                choices);
            if (targetMode is null or "取消")
            {
                return;
            }
            Guid? targetArchiveId = targetMode == selected
                ? ViewModel.SelectedArchive?.Id
                : null;
            bool createNew = targetMode == create;
            SetPortableProgress(
                "正在读取并验证 Portable 数据",
                "正在建立私有磁盘索引、校验数据并生成导入预览。大型档案可能需要一些时间。");
            await using Stream source = await file.OpenReadAsync();
            await using GachaPortableImportSession session =
                await ViewModel.PreparePortableImportAsync(
                    source,
                    targetArchiveId,
                    createNew);

            if (session.Plan.Archive.Kind ==
                GachaPortableArchivePlanKind.RequiresSelection)
            {
                string candidateSummary = session.Plan.Archive.Candidates.Count == 0
                    ? "没有精确或相似名称候选。"
                    : string.Join(
                        "\n",
                        session.Plan.Archive.Candidates.Take(8).Select(
                            candidate =>
                                $"• {candidate.Name}" +
                                (candidate.IsExactMatch ? "（精确同名）" : "（名称相似）")));
                string[] mappingChoices = ViewModel.SelectedArchive is null
                    ? [create]
                    : [selected, create];
                SetPortableProgress(
                    "需要确认档案映射",
                    "检测到档案名称需要人工确认。选择后会重新计算导入预览。");
                string? mapping = await DisplayActionSheetAsync(
                    $"来源档案：{session.Package.SourceArchive.Name}\n{candidateSummary}",
                    "取消",
                    destruction: null,
                    mappingChoices);
                if (mapping is null or "取消")
                {
                    return;
                }
                SetPortableProgress(
                    "正在重新计算导入预览",
                    "正在按新的档案映射重新检查账号、冲突和已有记录。");
                await ViewModel.ReplanPortableImportAsync(
                    session,
                    mapping == selected ? ViewModel.SelectedArchive?.Id : null,
                    mapping == create);
            }

            if (!session.Plan.CanApply)
            {
                string conflicts = string.Join(
                    "\n",
                    session.Plan.Accounts
                        .SelectMany(account => account.Conflicts)
                        .Take(12)
                        .Select(conflict =>
                            $"{(GachaSystems.IsOdeId(conflict.ExternalRecordId) ? "颂愿" : "祈愿")} " +
                            $"{GachaSystems.SourceId(conflict.ExternalRecordId)} · " +
                            string.Join("、", conflict.DifferentFields)));
                await DisplayAlertAsync(
                    "Portable 无法应用",
                    session.Plan.Preview.ConflictCount > 0
                        ? session.Plan.Mode == GachaPortableApplyMode.AddOnly
                            ? $"发现 {session.Plan.Preview.ConflictCount} 条不同的非空事实；仅补充模式不会覆盖。\n{conflicts}"
                            : $"发现 {session.Plan.Preview.ConflictCount} 条无法安全覆盖的冲突。\n{conflicts}"
                        : "档案或共享身份映射仍存在冲突，请更换目标后重新预览。",
                    "确定");
                return;
            }

            bool infrastructureChanges =
                session.Plan.Archive.Kind ==
                    GachaPortableArchivePlanKind.CreateNew ||
                session.Plan.Preview.AccountCreateCount > 0 ||
                session.Plan.Preview.AliasCount > 0;
            string undoNotice = infrastructureChanges
                ? "本次会创建档案、账号或身份别名，因此整个导入不承诺可撤销。"
                : "本次仅变更已有账号事实，可按当前撤销保留策略撤销。";
            string overwriteNotice = session.Plan.Mode ==
                GachaPortableApplyMode.ReplaceExisting
                    ? "全量导入模式会覆盖预览中列出的相同记录，但不会删除来源中缺失的本地记录。"
                    : "当前为仅补充模式，不会覆盖不同的既有事实。";
            SetPortableProgress(
                "等待确认 Portable 导入",
                "请核对系统确认框中的新增、覆盖、保留和撤销说明。");
            bool confirmed = await DisplayAlertAsync(
                "确认 Portable 导入",
                $"{ViewModel.PortableSummary}\n{overwriteNotice}\n{undoNotice}\n来源事实 provenance 会原样保留，本机接收信息另存为 Receipt。",
                "应用",
                "取消");
            if (!confirmed)
            {
                return;
            }

            IReadOnlyList<TombstoneReintroductionConfirmation>? reintroductions = null;
            Guid? cleanupConfirmation = null;
            SetPortableProgress(
                "正在应用 Portable 数据",
                $"正在以单一事务写入 {session.Plan.Preview.AddCount} 条新增记录、" +
                $"{session.Plan.Preview.ReplaceCount} 条覆盖记录；完成前不会提交部分结果。");
            GachaPortableApplyResult result =
                await ViewModel.ApplyPortableImportAsync(session);
            if (result.Status == ChangeExecutionStatus.Suppressed)
            {
                IReadOnlyList<TombstoneReintroductionWarning> warnings =
                    result.ReintroductionWarnings ??
                    (result.ReintroductionWarning is null
                        ? []
                        : [result.ReintroductionWarning]);
                SetPortableProgress(
                    "检测到永久删除标记",
                    "必须由你明确确认是否重新引入；取消不会改变数据库。");
                bool restoreConfirmed = await DisplayAlertAsync(
                    "将重新引入永久删除的记录",
                    $"此包命中 {warnings.Count} 条当前档案的本地永久删除标记。只有本次明确确认才会重新引入；以后自动刷新仍不会获得通用恢复授权。是否继续？",
                    "明确重新引入",
                    "取消");
                if (!restoreConfirmed)
                {
                    return;
                }
                reintroductions = warnings.Select(warning =>
                    new TombstoneReintroductionConfirmation(
                        warning.TombstoneKey,
                        warning.TombstoneVersion,
                        warning.Reference)).ToArray();
                SetPortableProgress(
                    "正在重新引入已确认记录",
                    "正在按精确 Tombstone 版本重新验证并原子提交。");
                result = await ViewModel.ApplyPortableImportAsync(
                    session,
                    reintroductions);
            }
            if (result.Status == ChangeExecutionStatus.NeedsConfirmation &&
                result.CleanupPlan is not null)
            {
                HistoryCleanupPlan plan = result.CleanupPlan;
                SetPortableProgress(
                    "存储空间需要人工确认",
                    "可清理较早撤销材料，但不会删除 Revision 或业务事实。");
                bool cleanupConfirmed = await DisplayAlertAsync(
                    "需要清理较早撤销材料",
                    $"继续需要清理 {plan.Candidates.Count} 份较早撤销材料（约 {plan.ReclaimableBytes} 字节）；不会删除 Revision。",
                    "清理并继续",
                    "取消");
                if (!cleanupConfirmed)
                {
                    return;
                }
                cleanupConfirmation = plan.ConfirmationId;
                SetPortableProgress(
                    "正在清理并继续导入",
                    "正在同一事务中重新验证空间、清理已确认的撤销材料并应用 Portable 数据。");
                result = await ViewModel.ApplyPortableImportAsync(
                    session,
                    reintroductions,
                    cleanupConfirmation);
            }

            string resultMessage = result.Status switch
            {
                ChangeExecutionStatus.Applied =>
                    $"已导入 {result.InsertedRecordCount} 条，覆盖校正 {result.UpdatedRecordCount} 条，保留 {result.SkippedRecordCount} 条。",
                ChangeExecutionStatus.NoOp =>
                    "目标已经包含相同事实，未写入新内容。",
                ChangeExecutionStatus.AlreadyCommitted =>
                    "此操作此前已经提交，未重复写入。",
                ChangeExecutionStatus.Conflict =>
                    result.ConflictReason ?? "预览后目标状态已变化，请重新选择文件并预览。",
                _ => result.ConflictReason ?? result.Status.ToString()
            };
            await DisplayAlertAsync("Portable 导入结果", resultMessage, "确定");
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                EndPortableImportUi();
                await ViewModel.InitializeAsync();
            }
        }
        catch (OperationCanceledException)
        {
            ViewModel.PortableSummary = "Portable 操作已取消，未开始新的提交。";
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync("Portable 导入失败", exception.Message, "确定");
        }
        finally
        {
            EndPortableImportUi();
            if (shell is not null && previousBehavior is FlyoutBehavior behavior)
            {
                shell.FlyoutBehavior = behavior;
            }
            portableOperationRunning = false;
        }
    }

    protected override bool OnBackButtonPressed()
    {
        return ViewModel.IsPortableImportRunning ||
            base.OnBackButtonPressed();
    }

    private void BeginPortableImportUi(string title, string detail)
    {
        ViewModel.PortableProgressTitle = title;
        ViewModel.PortableProgressDetail = detail;
        ViewModel.IsBusy = true;
        ViewModel.IsPortableImportRunning = true;
    }

    private void SetPortableProgress(string title, string detail)
    {
        ViewModel.PortableProgressTitle = title;
        ViewModel.PortableProgressDetail = detail;
    }

    private void EndPortableImportUi()
    {
        ViewModel.IsPortableImportRunning = false;
        ViewModel.IsBusy = false;
    }

    private async Task ExportPortableAsync()
    {
        if (portableOperationRunning || !await CanBeginExportAsync())
        {
            return;
        }
        portableOperationRunning = true;
        GachaPortableExportArtifact? artifact = null;
        try
        {
            artifact = await ViewModel.CreatePortableArchiveExportAsync();
            await using var source = new FileStream(
                artifact.TemporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            ExportSaveResult saved =
                await PlatformExportFileSaver.Default.SaveAsync(
                    $"furina-gacha-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.zip",
                    source);
            if (saved.IsCanceled)
            {
                ViewModel.PortableSummary = "已取消选择保存位置；未报告导出成功。";
                return;
            }
            if (!saved.IsSuccessful)
            {
                throw saved.Exception ?? new IOException("无法保存 Portable 文件。");
            }
            ViewModel.PortableSummary =
                $"Portable 已保存：{artifact.Result.AccountCount} 个账号、" +
                $"{artifact.Result.RecordCount} 条记录；位置 {saved.FilePath ?? "由系统文档提供器管理"}。";
            await DisplayAlertAsync(
                "Portable 导出完成",
                ViewModel.PortableSummary,
                "确定");
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync("Portable 导出失败", exception.Message, "确定");
        }
        finally
        {
            if (artifact is not null && File.Exists(artifact.TemporaryPath))
            {
                File.Delete(artifact.TemporaryPath);
            }
            portableOperationRunning = false;
        }
    }

    private async Task ImportFromTeyvatHelperAsync()
    {
        const string automaticOption = "使用当前通行证角色自动导入（国服）";
        const string manualOption = "手动输入 UID 和抽卡链接";
        string? option = await DisplayActionSheetAsync(
            "从提瓦特小助手导入",
            "取消",
            destruction: null,
            automaticOption,
            manualOption);

        if (option == automaticOption)
        {
            if (!ViewModel.CanAutomaticallyImportFromTeyvatHelper)
            {
                await DisplayAlertAsync(
                    "无法自动导入",
                    "自动导入要求已登录米哈游通行证、选择国服原神角色，并且账号同时具有 SToken 和 MID。你仍可使用手动方式输入 UID 和抽卡链接。",
                    "确定");
                return;
            }

            bool confirmed = await DisplayAlertAsync(
                "隐私提示",
                $"将为角色 {ViewModel.SelectedPassportRoleUid} 立即生成新的临时抽卡链接，并把 UID 和该链接发送给第三方网站 lelaer.com。是否继续？",
                "继续",
                "取消");
            if (confirmed)
            {
                if (await ConfirmFullImportAsync("提瓦特小助手数据"))
                {
                    await ViewModel.ImportFromTeyvatHelperAutomaticallyAsync();
                }
            }

            return;
        }

        if (option != manualOption)
        {
            return;
        }

        string? uid = await DisplayPromptAsync(
            title: "手动从提瓦特小助手导入",
            message: "请输入要导入的原神 UID。",
            accept: "下一步",
            cancel: "取消",
            placeholder: "原神 UID",
            maxLength: 10,
            keyboard: Keyboard.Numeric,
            initialValue: ViewModel.SelectedPassportRoleUid ?? string.Empty);
        if (string.IsNullOrWhiteSpace(uid))
        {
            return;
        }

        string? gachaUrl = await DisplayPromptAsync(
            title: "手动从提瓦特小助手导入",
            message: "请输入包含 authkey 的有效抽卡记录链接。",
            accept: "下一步",
            cancel: "取消",
            placeholder: "https://...");
        if (string.IsNullOrWhiteSpace(gachaUrl))
        {
            return;
        }

        bool manualConfirmed = await DisplayAlertAsync(
            "隐私提示",
            "将把输入的 UID 和抽卡链接发送给第三方网站 lelaer.com。是否继续？",
            "导入",
            "取消");
        if (manualConfirmed)
        {
            if (await ConfirmFullImportAsync("提瓦特小助手数据"))
            {
                await ViewModel.ImportFromTeyvatHelperManuallyAsync(
                    uid,
                    gachaUrl);
            }
        }
    }

    private async Task ImportIntoArchiveAsync()
    {
        try
        {
            await PickAndImportUigfAsync(
                importIntoSelectedAccount: false);
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                "无法打开文件",
                exception.Message,
                "确定");
        }
    }

    private async Task ImportIntoSelectedAccountAsync()
    {
        if (ViewModel.SelectedArchive is null ||
            ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                "无法导入",
                "请先选择档案和游戏账号。",
                "确定");
            return;
        }

        try
        {
            await PickAndImportUigfAsync(
                importIntoSelectedAccount: true);
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                "无法打开文件",
                exception.Message,
                "确定");
        }
    }

    private async Task PickAndImportUigfAsync(
        bool importIntoSelectedAccount)
    {
        var jsonFileTypes = new FilePickerFileType(
            new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = [".json"],
                [DevicePlatform.Android] =
                    ["application/json", "text/json", "application/octet-stream"]
            });

        FileResult? file = await FilePicker.Default.PickAsync(
            new PickOptions
            {
                PickerTitle = "选择 UIGF JSON 文件",
                FileTypes = jsonFileTypes
            });

        if (file is null)
        {
            return;
        }

        if (!await ConfirmFullImportAsync("UIGF 文件"))
        {
            return;
        }

        await using Stream stream = await file.OpenReadAsync();
        if (importIntoSelectedAccount)
        {
            await ViewModel.ImportUigfIntoSelectedAccountAsync(
                stream,
                file.FileName);
        }
        else
        {
            await ViewModel.ImportUigfIntoArchiveAsync(
                stream,
                file.FileName);
        }
    }

    private async Task<bool> ConfirmFullImportAsync(string sourceName)
    {
        if (!ViewModel.IsFullImportMode)
        {
            return true;
        }

        return await DisplayAlertAsync(
            "确认全量导入",
            $"全量导入模式会使用{sourceName}覆盖相同账号、相同记录 ID 的已有事实，并保留 Revision；不会删除来源中缺失的本地记录。是否继续？",
            "覆盖并导入",
            "取消");
    }

    private async Task ExportArchiveUigfAsync()
    {
        await ExportUigfAsync(lockedAccountId: null);
    }

    private async Task ExportAccountUigfAsync()
    {
        if (ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                "无法导出",
                "请先选择账号。",
                "确定");
            return;
        }

        await ExportUigfAsync(ViewModel.SelectedAccount?.Id);
    }

    private async Task ExportArchiveTableAsync()
    {
        await ExportTableAsync(lockedAccountId: null);
    }

    private async Task ExportAccountTableAsync()
    {
        if (ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                "无法导出",
                "请先选择账号。",
                "确定");
            return;
        }

        await ExportTableAsync(ViewModel.SelectedAccount?.Id);
    }

    private async Task ExportUigfAsync(Guid? lockedAccountId)
    {
        if (!await CanBeginExportAsync())
        {
            return;
        }

        try
        {
            var optionsPage = new UigfExportOptionsPage(
                ViewModel.Accounts.ToArray(),
                lockedAccountId);
            await Navigation.PushModalAsync(
                new NavigationPage(optionsPage));
            UigfExportDialogResult? selection =
                await optionsPage.WaitForResultAsync();
            if (selection is null)
            {
                return;
            }

            // Closing the options modal made the page reload; queue the export
            // behind that reload instead of racing it (D4).
            await pageRestoreTask;
            using GachaExportFile? file =
                await ViewModel.CreateUigfExportAsync(
                    selection.GameAccountIds,
                    selection.Options);
            if (file is null)
            {
                await ShowExportNotProducedAsync();
                return;
            }

            await SaveExportFileAsync(file);
        }
        catch (OperationCanceledException)
        {
            // The user canceled the system save picker.
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                "导出失败",
                exception.Message,
                "确定");
        }
    }

    private async Task ExportTableAsync(Guid? lockedAccountId)
    {
        if (!await CanBeginExportAsync())
        {
            return;
        }

        try
        {
            var optionsPage = new TableExportOptionsPage(
                ViewModel.Accounts.ToArray(),
                lockedAccountId);
            await Navigation.PushModalAsync(
                new NavigationPage(optionsPage));
            TableExportDialogResult? selection =
                await optionsPage.WaitForResultAsync();
            if (selection is null)
            {
                return;
            }

            // Closing the options modal made the page reload; queue the export
            // behind that reload instead of racing it (D4).
            await pageRestoreTask;
            using GachaExportFile? file =
                await ViewModel.CreateTableExportAsync(
                    selection.GameAccountIds,
                    selection.Options);
            if (file is null)
            {
                await ShowExportNotProducedAsync();
                return;
            }

            await SaveExportFileAsync(file);
        }
        catch (OperationCanceledException)
        {
            // The user canceled the system save picker.
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                "导出失败",
                exception.Message,
                "确定");
        }
    }

    private async Task<bool> CanBeginExportAsync()
    {
        if (ViewModel.SelectedArchive is null)
        {
            await DisplayAlertAsync(
                "无法导出",
                "请先选择档案。",
                "确定");
            return false;
        }

        if (ViewModel.Accounts.Count == 0)
        {
            await DisplayAlertAsync(
                "无法导出",
                "当前档案没有可导出的账号。",
                "确定");
            return false;
        }

        return true;
    }

    private Task ShowExportNotProducedAsync() =>
        DisplayAlertAsync(
            "导出失败",
            "导出文件未能生成，未写入任何文件。请重试；如果问题持续，请先点“重新加载”。",
            "确定");

    private async Task SaveExportFileAsync(GachaExportFile file)
    {
        ExportSaveResult result =
            await PlatformExportFileSaver.Default.SaveAsync(
                file.FileName,
                file.Content);
        if (result.IsCanceled)
        {
            return;
        }
        if (!result.IsSuccessful)
        {
            throw result.Exception ??
                new IOException("无法保存导出文件。");
        }

        ViewModel.NotifyExportSaved(result.FilePath);
        await DisplayAlertAsync(
            "导出完成",
            $"已导出 {file.Result.AccountCount} 个账号、" +
            $"{file.Result.RecordCount} 条记录。\n" +
            $"位置：{result.FilePath ?? "由系统文档提供器管理"}",
            "确定");
    }
}
