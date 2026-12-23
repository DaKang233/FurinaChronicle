// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Presentation.Notifications;
using Microsoft.UI.Xaml;

namespace FurinaChronicle.Windows.Composition;

public sealed class WindowsHistoryCollection(
    WindowsCollectionPassport passports,
    CollectCharacterWeapon characterWeapon,
    CollectSpiralAbyss abyss,
    CollectChallengeMode challenge,
    INotificationCenter notifications)
{
    public Task<Guid?> DefaultTargetAsync(Guid archiveId, CancellationToken token = default) =>
        passports.DefaultTargetAsync(archiveId, token);

    public async Task<Guid?> RunAsync(
        XamlRoot root, Guid archiveId, ChallengeMode? mode, CancellationToken token)
    {
        var (selected, target, error) = await passports.ChooseAsync(
            root, archiveId,
            mode is null ? "将获取角色与武器记录" : "将检查本期和上期的官方记录", token);
        if (selected is null || target is null)
        {
            if (error is not null) notifications.Publish(new(NotificationSeverity.Warning,
                NotificationCategory.Collection, "无法开始采集", error));
            return null;
        }
        Guid accountId = target.Account.Id;
        string subject = mode switch
        {
            null => "角色与武器",
            ChallengeMode.SpiralAbyss => "深境螺旋",
            ChallengeMode.ImaginariumTheater => "幻想真境剧诗",
            _ => "幽境危战",
        };
        string taskKey = mode switch
        {
            null => NotificationTaskKeys.HistoryCollectCharacter,
            ChallengeMode.SpiralAbyss => NotificationTaskKeys.HistoryCollectAbyss,
            _ => NotificationTaskKeys.HistoryCollectChallenge,
        };
        notifications.Publish(new(
            NotificationSeverity.Information,
            NotificationCategory.Collection,
            $"{subject}采集",
            "正在采集…")
        {
            TaskKey = taskKey,
            IsInProgress = true,
        });
        try
        {
            GameRecordVerificationPrompt verificationPrompt = new WindowsPassportVerification(root).VerifyGeetestAsync;
            if (mode is null)
            {
                CharacterWeaponCollectionResult result =
                    await characterWeapon.ExecuteAsync(archiveId, accountId, selected, token, target, verificationPrompt);
                return Finish(result.Commit, result.Status.ToString(), result.ProviderCode, result.HttpStatus);
            }
            if (mode == ChallengeMode.SpiralAbyss)
            {
                SpiralAbyssCollectionResult result = await abyss.ExecuteRecentAsync(
                    archiveId,
                    accountId,
                    selected,
                    token,
                    verificationPrompt: verificationPrompt, target: target);
                return Finish(result.Commit, result.Status.ToString(), result.ProviderCode, result.HttpStatus);
            }
            ChallengeModeCollectionResult other =
                await challenge.ExecuteAsync(archiveId, accountId, selected, mode.Value, token, target, verificationPrompt);
            return Finish(other.Commit, other.Status.ToString(), other.ProviderCode, other.HttpStatus);
        }
        catch (Exception)
        {
            ClearProgress(taskKey);
            throw;
        }

        Guid? Finish(ArchiveOperationResult? commit, string status, int? code, int? httpStatus)
        {
            bool created = target.CreateAccount && commit?.Status == ChangeExecutionStatus.Applied;
            Report(commit, status, subject, taskKey, created, code, httpStatus);
            return created || !target.CreateAccount && commit?.Status is ChangeExecutionStatus.Applied or ChangeExecutionStatus.NoOp
                ? accountId : null;
        }
    }

    private void ClearProgress(string taskKey)
    {
        if (notifications.FindByTask(taskKey) is { } running)
        {
            notifications.Remove(running.Id);
        }
    }

    private void Report(
        ArchiveOperationResult? commit,
        string status,
        string subject,
        string taskKey,
        bool created,
        int? providerCode = null,
        int? httpStatus = null)
    {
        string message = Describe(commit, status);
        if (created) message += " 已在当前档案中新建游戏账号，本次操作无法整体撤销。";
        if (commit is null)
        {
            if (providerCode is int code) message += $"（业务码 {code}）";
            if (httpStatus is int http) message += $"（HTTP {http}）";
        }
        NotificationSeverity severity = commit?.Status switch
        {
            ChangeExecutionStatus.Applied => NotificationSeverity.Success,
            ChangeExecutionStatus.NoOp => NotificationSeverity.Information,
            _ => NotificationSeverity.Warning,
        };
        notifications.Publish(new(
            severity,
            NotificationCategory.Collection,
            $"{subject}采集",
            message)
        {
            TaskKey = taskKey,
        });
    }

    private static string Describe(ArchiveOperationResult? commit, string status) => commit?.Status switch
    {
        ChangeExecutionStatus.Applied => $"采集完成，写入 {commit.AffectedRecordCount} 项。",
        ChangeExecutionStatus.NoOp => "采集完成，当前观察没有变化。",
        ChangeExecutionStatus.NeedsConfirmation => "撤销材料空间不足，本次采集未保存。",
        ChangeExecutionStatus.Conflict => "保存期间档案已变化，请重新载入后重试。",
        _ => status switch
        {
            "AuthenticationRequired" => "登录已过期，请重新登录。",
            "TargetUnavailable" => "所选档案或账号已变化，请重新载入后重试。",
            "RoleNotBound" or "ResponseRoleMismatch" => "所选通行证与当前档案角色不匹配。",
            "AccessDenied" => "官方服务限制了此角色的数据访问。",
            "VerificationRequired" => "官方服务要求额外安全验证，请完成验证后重试。",
            "VerificationCanceled" => Presentation.Localization.AppLanguage.Text("Miyoushe verification canceled"),
            "VerificationFailed" => Presentation.Localization.AppLanguage.Text("Miyoushe verification failed. Try again."),
            "IncompleteSeason" => "本期或上期战绩明细不足，本次未保存，请稍后重新采集。",
            "InvalidResponse" => "官方响应无法解析；本次未保存，请更新应用或查看诊断。",
            "RateLimited" => "请求过于频繁，请稍后重试。",
            "Empty" or "NotUnlocked" => "当前没有可采集的记录。",
            _ => "采集未完成，请检查登录和网络后重试。"
        }
    };
}
