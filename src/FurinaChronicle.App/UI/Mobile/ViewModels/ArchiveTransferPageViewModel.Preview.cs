// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.App.ViewModels;

public sealed record RestorePreviewRow(string Title, string Detail);

public sealed record MobileRestorePreview(
    string Overview,
    IReadOnlyList<RestorePreviewRow> Datasets,
    string Removals,
    string Resources,
    IReadOnlyList<RestorePreviewRow> Mappings,
    IReadOnlyList<RestorePreviewRow> Settings)
{
    public bool HasSettings => Settings.Count > 0;
}

public partial class ArchiveTransferPageViewModel
{
    [ObservableProperty]
    public partial MobileRestorePreview? MobilePreview { get; private set; }

    partial void OnCurrentPlanChanged(ArchiveRestorePlan? value)
    {
        if (value is null) MobilePreview = null;
    }

    private void UpdateMobilePreview(ArchiveRestorePlan plan, string overview, string removals, string resources)
    {
        var datasets = plan.Preview.Datasets.Select(item => new RestorePreviewRow(
            FactKindName(item.Kind), ArchiveDomainPresentation.DescribeDatasetChanges(item))).ToArray();
        var mappings = plan.Archives.Select(item => new RestorePreviewRow(
                AppLanguage.Format($"Archive · {item.SourceName}"), ArchiveMappingName(item)))
            .Concat(plan.Accounts.Select(item => new RestorePreviewRow(
                AppLanguage.Format($"Account · {SourceAccountLabel(item.SourceAccountReference)}"), AccountMappingName(item))))
            .ToArray();
        var settings = plan.Settings.Differences.Select(item =>
        {
            string title = item.Setting switch
            {
                "RequireUniqueArchiveNames" => AppLanguage.Text("Require unique archive names"),
                "UndoLimit" => AppLanguage.Text("Undo limit"),
                _ => item.Setting
            };
            if (item.SourceArchiveReference is Guid id)
            {
                string name = plan.Archives.FirstOrDefault(archive => archive.SourceArchiveReference == id)?.SourceName
                    ?? id.ToString("D");
                title += $" · {name}";
            }
            return new RestorePreviewRow(title, ArchiveDomainPresentation.DescribeSettingChange(item));
        }).ToArray();
        MobilePreview = new(overview, datasets, removals, resources, mappings, settings);
    }

    private static void AddNoticeGroup(List<string> diagnostics, string title, IEnumerable<string> messages)
    {
        var lines = messages.Select(message => $"• {AppLanguage.Text(message)}").ToArray();
        if (lines.Length == 0) return;
        if (diagnostics.Count > 0) diagnostics.Add(string.Empty);
        diagnostics.Add(title);
        diagnostics.AddRange(lines);
    }
}
