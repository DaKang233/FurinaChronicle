// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages.Gacha;

public sealed partial class GachaPage
{
    private RefreshUnselectedGachaRecords? unselectedRefresh;

    private async Task RefreshWithoutAccountAsync(
        GachaReadOnlySnapshot selection, GachaRefreshSource source,
        string? manualUrl = null, string? gameFolder = null)
    {
        if (unselectedRefresh is null || importMode is null) return;
        var request = new GachaUnselectedRefreshRequest(
            source, importMode.Snapshot(), selection.ArchiveId, manualUrl, gameFolder, System: selection.System);
        bool readCache = request.Source == GachaRefreshSource.WindowsWebCache;
        if (readCache || request.ArchiveId is null || request.Mode == GachaImportMode.Full)
        {
            string archiveName = selection.Archives.FirstOrDefault(item => item.Id == selection.ArchiveId)?.Label
                ?? "新的未命名档案";
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = readCache ? "读取网页缓存并刷新" : "确认抽卡刷新",
                PrimaryButtonText = "开始刷新", CloseButtonText = "取消",
                Content = new TextBlock
                {
                    Text = $"目标档案：{archiveName}\n" +
                        (readCache ? "将从所选游戏目录的网页缓存读取抽卡链接。\n" : "") +
                        "将从抽卡接口识别角色，复用对应的账号副本，缺少副本时随记录一起创建。" +
                        "没有可保存的新记录则不创建空档案或账号。\n" +
                        "新建档案或账号的操作不能整体撤销。\n" +
                        "模式：" + new GachaImportModeOption(request.Mode).Label +
                        "。本机永久删除记录继续抑制，不静默恢复。",
                    TextWrapping = TextWrapping.Wrap,
                },
            };
            AutomationProperties.SetAutomationId(confirm, "GachaAutomaticTargetDialog");
            if (await confirm.ShowAsync() != ContentDialogResult.Primary || !entered) return;
        }
        string taskKey = source == GachaRefreshSource.ManualUrl
            ? NotificationTaskKeys.GachaRefreshManual : NotificationTaskKeys.GachaRefreshWindowsCache;
        string title = source == GachaRefreshSource.ManualUrl ? "手动链接刷新" : "网页缓存刷新";
        PublishProgress(taskKey, title, "正在识别来源角色并刷新…");
        GachaUnselectedRefreshResult outcome;
        try
        {
            outcome = await WithRefreshProgressAsync(title,
                progress => unselectedRefresh.ExecuteAsync(request, progress),
                value => (true, value.Refresh));
        }
        catch (Exception exception)
        {
            ReportFailure(taskKey, "gacha.refresh.automatic-target", title + "失败",
                "自动识别或刷新未完成；未确认任何数据被修改，请检查来源和目标后重试。", exception);
            return;
        }
        await PublishTargetRefreshResultAsync(taskKey, title, outcome.Refresh, outcome.Target);
    }

    private async Task<GachaSTokenRoleChoice?> ChooseGachaRoleAsync(
        IReadOnlyList<GachaSTokenRoleChoice> roles, string description)
    {
        if (!entered || passports is null) return null;
        var (role, error) = await passports.ChooseGachaAsync(XamlRoot, roles, description);
        if (!entered) return null;
        if (error is not null) ShowInlineValidation(error);
        return role;
    }

    private Task PublishTargetRefreshResultAsync(
        string taskKey, string title, GachaRefreshResult result, PreparedGachaRefreshTarget target,
        string? resultMessage = null)
    {
        bool created = target.AccountToCreate is not null && result.InsertedCount > 0;
        bool exists = target.AccountToCreate is null || created;
        string parents = created ? "已随记录创建并选择目标账号；本次操作包含新父对象，不能整体撤销。"
            : exists ? "已选择目标档案内的账号副本。"
            : "未产生可保存的新记录，未创建空档案或账号。";
        return PublishCommittedResultAsync(taskKey, title + "完成",
            (resultMessage ?? DescribeRefresh(result)) + " " + parents,
            exists ? target.Account.PlayerArchiveId : null,
            exists ? target.Account.Id : null);
    }
}
