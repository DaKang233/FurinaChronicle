// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Services.Abstractions;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed partial record ChallengeObservationCard
{
    private static async Task AddStygianDetailsAsync(
        List<ChallengeDetailSection> sections, ChallengeObservation observation, IDomainMetadataService metadata,
        Dictionary<string, DomainItemMetadata?> names, CancellationToken cancellationToken)
    {
        StygianStatistics? statistics = observation.StygianStatistics;
        AddStygianSummary(sections, StygianRunKind.Solo, statistics?.SinglePlayer);
        await AddStygianStagesAsync(sections, StygianRunKind.Solo, observation.Stages, metadata, names, cancellationToken);
        AddStygianSummary(sections, StygianRunKind.CoOp, statistics?.Multiplayer);
        await AddStygianStagesAsync(sections, StygianRunKind.CoOp, observation.MultiplayerStages, metadata, names, cancellationToken);
        if (statistics?.BlingAvatars is not { Count: > 0 } blings) return;
        var groups = await BuildPortraitGroupsAsync(
            blings.Select(item => item.Participant).ToArray(), [], metadata, names, cancellationToken);
        var portraits = groups[0].Portraits.Select((portrait, index) => portrait with
        {
            Label = portrait.Label + (blings[index].IsPlus switch
            {
                true => AppLanguage.Text(" · Radiant ranking"), false => AppLanguage.Text(" · Unranked"), _ => AppLanguage.Text(" · Ranking unknown"),
            }) + (blings[index].Element is { } element ? $" · {CharacterElement.DisplayName(element)}" : ""),
        }).ToArray();
        sections.Add(new(AppLanguage.Text("Radiant characters"), [AppLanguage.Text("Shows season challenge data only. It does not indicate character ownership.")],
            [new ChallengeCombatDetail("", [], [new ChallengePortraitGroup("", portraits)])]));
    }

    private static string RunTitle(StygianRunKind run) => run == StygianRunKind.CoOp
        ? AppLanguage.Text("Co-op challenge") : AppLanguage.Text("Solo challenge");

    private static void AddStygianSummary(List<ChallengeDetailSection> sections, StygianRunKind run, StygianRunSummary? summary)
    {
        if (summary is null) return;
        string title = RunTitle(run);
        var lines = new List<string>();
        if (!summary.HasData) lines.Add(AppLanguage.Text("No official records yet."));
        else
        {
            lines.Add(AppLanguage.Format($"Best difficulty: {StygianDifficultyName(summary.Difficulty)}"));
            lines.Add(AppLanguage.Format($"Total time: {summary.Seconds?.ToString(CultureInfo.InvariantCulture) ?? AppLanguage.Text("Unknown")} sec"));
            lines.Add(AppLanguage.Text("Event time unknown. Results are ordered by collection time."));
        }
        sections.Add(new(title, lines, [])
        {
            Kind = ChallengeSectionKind.StygianSummary, Run = title, StygianRun = run,
            Metrics = summary.HasData ? [new(AppLanguage.Text("Challenge difficulty"), StygianDifficultyName(summary.Difficulty)),
                new(AppLanguage.Text("Best time"), summary.Seconds is int seconds ? AppLanguage.Format($"{seconds} sec") : AppLanguage.Text("Unknown"))] : [],
            HeaderArtwork = summary.HasData ? StygianDifficultyArtwork.FromSource(summary.IconUrl,
                $"{title} · {StygianDifficultyName(summary.Difficulty)}") : null,
        });
    }

    private static async Task AddStygianStagesAsync(
        List<ChallengeDetailSection> sections, StygianRunKind run, IReadOnlyList<ChallengeStageResult> stages,
        IDomainMetadataService metadata, Dictionary<string, DomainItemMetadata?> names, CancellationToken cancellationToken)
    {
        string runName = run == StygianRunKind.CoOp ? AppLanguage.Text("Co-op") : AppLanguage.Text("Solo");
        foreach (var stage in stages)
        {
            var lines = DescribeStageFields(stage, ChallengeMode.StygianOnslaught, includeCombatants: false).ToList();
            var summaryLines = lines.ToArray();
            var richLines = lines.ToList();
            var metrics = new List<ChallengeMetric>();
            var groups = (await BuildPortraitGroupsAsync(stage.Participants, stage.Enemies,
                metadata, names, cancellationToken)).ToList();
            if (stage.StygianDetails is { } details)
            {
                richLines.AddRange(details.MonsterDescriptions.Select(description => AppLanguage.Text("Enemy description: ") + description));
                richLines.AddRange(details.MonsterTags.Select(tag => AppLanguage.Text("Enemy tag: ") + (tag.Description ?? AppLanguage.Format($"Unknown tag type ({tag.Type})"))));
                lines.AddRange(details.MonsterDescriptions.Select(description => AppLanguage.Text("Enemy description: ") + HoYoDescriptionText.Plain(description)));
                lines.AddRange(details.MonsterTags.Select(tag => AppLanguage.Text("Enemy tag: ") + HoYoDescriptionText.Plain(tag.Description ??
                    AppLanguage.Format($"Unknown tag type ({tag.Type})"))));
                if (details.BestAvatars.Count > 0)
                {
                    var performance = await BuildPortraitGroupsAsync(
                        details.BestAvatars.Select(item => item.Participant).ToArray(), [], metadata, names, cancellationToken);
                    metrics.AddRange(details.BestAvatars.Select((item, index) => new ChallengeMetric(
                        StygianPerformanceLabel(item.Type), item.Value?.ToString(CultureInfo.InvariantCulture) ?? AppLanguage.Text("Unknown"),
                        performance[0].Portraits[index] with { IsSidePortrait = true })
                        { StygianMetricType = item.Type }));
                    groups.Add(new(AppLanguage.Text("Top characters"), performance[0].Portraits.Select((portrait, index) => portrait with
                    {
                        IsSidePortrait = true,
                        Label = AppLanguage.Format($"{portrait.Label} · {StygianPerformanceLabel(details.BestAvatars[index].Type)}: {details.BestAvatars[index].Value?.ToString(CultureInfo.InvariantCulture) ?? AppLanguage.Text("Unknown")}"),
                    }).ToArray()));
                }
            }
            sections.Add(new(AppLanguage.Format($"{runName} · {stage.StygianDetails?.StageName ?? stage.StageId}"), lines,
                groups.Count > 0 ? [new ChallengeCombatDetail(AppLanguage.Text("Battle details"), [], groups)] : [])
            {
                Kind = ChallengeSectionKind.StygianStage, Run = RunTitle(run), StygianRun = run,
                Heading = stage.Enemies.FirstOrDefault()?.Name ?? stage.StageId,
                RichLines = richLines, Metrics = metrics,
                StygianText = new(summaryLines,
                    (stage.StygianDetails?.MonsterDescriptions ?? []).Where(text => !string.IsNullOrWhiteSpace(text)).ToArray(),
                    (stage.StygianDetails?.MonsterTags ?? [])
                        .Where(tag => tag.Description is null || !string.IsNullOrWhiteSpace(tag.Description))
                        .Select(tag => tag.Description ?? AppLanguage.Format($"Unknown tag type ({tag.Type})")).ToArray()),
                TimeText = stage.Score is int seconds ? AppLanguage.Format($"{seconds} sec") : AppLanguage.Text("Unknown time"),
            });
        }
    }

    internal static string StygianPerformanceLabel(int? type) => type switch
    {
        1 => AppLanguage.Text("Strongest single strike"), 2 => AppLanguage.Text("Highest total damage"), null or 0 => AppLanguage.Text("Unknown metric"), _ => AppLanguage.Format($"Unknown metric ({type})"),
    };

    internal static string StygianDifficultySummary(StygianStatistics statistics) =>
        AppLanguage.Format($"Solo difficulty: {RunDifficulty(statistics.SinglePlayer)} · Co-op difficulty: {RunDifficulty(statistics.Multiplayer)}");

    internal static string StygianSecondsSummary(StygianStatistics statistics) =>
        AppLanguage.Format($"Solo total time: {RunSeconds(statistics.SinglePlayer)} · Co-op total time: {RunSeconds(statistics.Multiplayer)}");

    private static string RunDifficulty(StygianRunSummary? run) => run is { HasData: false } ? AppLanguage.Text("No record") :
        StygianDifficultyName(run?.Difficulty);

    private static string RunSeconds(StygianRunSummary? run) => run is { HasData: false } ? AppLanguage.Text("No record") :
        run?.Seconds is int seconds ? AppLanguage.Format($"{seconds} sec") : AppLanguage.Text("Unknown");

    private static string StygianDifficultyName(int? difficulty) => difficulty is int level
        ? AppLanguage.Format($"{StygianDifficultyLabel(level)} ({level})") : AppLanguage.Text("Unknown");

    internal static string StygianDifficultyLabel(int difficulty) => difficulty switch
    {
        1 => AppLanguage.Text("Normal"), 2 => AppLanguage.Text("Advancing"), 3 => AppLanguage.Text("Hard"),
        4 => AppLanguage.Text("Menacing"), 5 => AppLanguage.Text("Fearless"), 6 => AppLanguage.Text("Dire"),
        0 => AppLanguage.Text("Unranked"), _ => AppLanguage.Text("Unknown difficulty"),
    };
}
