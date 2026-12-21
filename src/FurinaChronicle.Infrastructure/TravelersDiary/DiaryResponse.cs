// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Infrastructure.TravelersDiary;

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    MaxDepth = 16)]
[JsonSerializable(typeof(DiaryEnvelope))]
[JsonSerializable(typeof(DiarySummary))]
[JsonSerializable(typeof(DiaryPage))]
internal sealed partial class DiaryJson : JsonSerializerContext;

internal sealed record DiaryEnvelope(int Retcode, string? Message = null, JsonElement Data = default);

// The role, account binding and available months are protocol controls. They
// must agree across the batch and are not another identity for persisted rows.
internal abstract class DiaryHeader
{
    public required long Uid { get; init; }
    public required string Region { get; init; }
    public required long AccountId { get; init; }
    public required string Nickname { get; init; }
    public required string Date { get; init; }
    public required int Month { get; init; }
    public required int[] OptionalMonth { get; init; }
    public required int DataMonth { get; init; }
}

internal sealed class DiarySummary : DiaryHeader
{
    public int? DataLastMonth { get; init; }
    public required DailyTotals DayData { get; init; }
    public required MonthlyTotals MonthData { get; init; }
    // An event UI flag, unrelated to income.
    public bool? Lantern { get; init; }
}

internal sealed record DailyTotals(
    long CurrentPrimogems, long CurrentMora, long LastPrimogems, long LastMora);

internal sealed record MonthlyTotals(
    long CurrentPrimogems, long CurrentMora, long LastPrimogems, long LastMora,
    int CurrentPrimogemsLevel, int MoraRate, DiaryGroup[] GroupBy,
    int? PrimogemsRate = null, int? PrimogemRate = null);

internal sealed record DiaryGroup(int ActionId, string Action, long Num, int Percent);

internal sealed class DiaryPage : DiaryHeader
{
    public required int Page { get; init; }
    public required DiaryAward[] List { get; init; }
}

internal sealed record DiaryAward(int ActionId, string Action, long Num, string Time);

internal sealed class DiaryWindow
{
    private readonly DiarySummary first;
    private readonly DateOnly asOf;

    public DiaryWindow(DiarySummary first, GameRoleNaturalIdentity role, string accountId)
    {
        if (first.Uid.ToString(CultureInfo.InvariantCulture) != role.Uid || first.Region != role.Server ||
            first.AccountId.ToString(CultureInfo.InvariantCulture) != accountId)
            throw new DiaryReadFailure(DiaryStatus.RoleNotBound);
        if (!DateOnly.TryParseExact(first.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out asOf) || asOf.Month != first.Month || first.DataMonth != first.Month ||
            first.OptionalMonth.Any(month => month is < 1 or > 12) ||
            first.OptionalMonth.Distinct().Count() != first.OptionalMonth.Length)
            throw new JsonException();
        if (first.OptionalMonth.Length == 0 &&
            first.MonthData.CurrentPrimogems == 0 && first.MonthData.CurrentMora == 0)
            throw new DiaryReadFailure(DiaryStatus.NoData);
        if (!first.OptionalMonth.Contains(first.DataMonth))
            throw new DiaryReadFailure(DiaryStatus.Incomplete);
        this.first = first;
    }

    private void CheckHeader(DiaryHeader header)
    {
        if (header.Uid != first.Uid || header.Region != first.Region ||
            header.AccountId != first.AccountId || header.Date != first.Date ||
            !header.OptionalMonth.SequenceEqual(first.OptionalMonth))
            throw new DiaryReadFailure(DiaryStatus.Incomplete);
    }

    public void CheckSummary(DiarySummary summary, int month)
    {
        CheckHeader(summary);
        if (summary.Month != first.Month || summary.DataMonth != month)
            throw new DiaryReadFailure(DiaryStatus.Incomplete);
        if (summary.DataLastMonth is int last && last != (month == 1 ? 12 : month - 1))
            throw new JsonException();

        MonthlyTotals totals = summary.MonthData;
        DailyTotals day = summary.DayData;
        if (totals.CurrentPrimogems < 0 || totals.CurrentMora < 0 ||
            totals.LastPrimogems < 0 || totals.LastMora < 0 ||
            day.CurrentPrimogems < 0 || day.CurrentMora < 0 ||
            day.LastPrimogems < 0 || day.LastMora < 0 ||
            totals.PrimogemsRate is null && totals.PrimogemRate is null ||
            totals.PrimogemsRate is int plural && totals.PrimogemRate is int singular && plural != singular ||
            totals.GroupBy.Any(g => g is null || !ValidAction(g.ActionId, g.Action) ||
                g.Num < 0 || g.Percent is < 0 or > 100))
            throw new JsonException();

        if (totals.GroupBy.Sum(g => g.Num) != totals.CurrentPrimogems)
            throw new DiaryReadFailure(DiaryStatus.Incomplete);
    }

    public void CheckPage(DiaryPage page, int month, int requestedPage, bool overseas)
    {
        CheckHeader(page);
        // The mainland detail endpoint reverses month and data_month relative
        // to the summary. HoYoLAB clients also report the summary convention.
        bool matches = page.Month == month && page.DataMonth == first.Month ||
            overseas && page.Month == first.Month && page.DataMonth == month;
        if (!matches || page.Page != requestedPage || page.List.Length > HoYoTravelersDiarySource.PageSize)
            throw new DiaryReadFailure(DiaryStatus.Incomplete);
    }

    private static bool ValidAction(int id, string name) =>
        id >= 0 && !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && !name.Any(char.IsControl);

    // Time is an official local wall clock, never converted through the host's timezone.
    private int YearOf(int month) => month > asOf.Month ? asOf.Year - 1 : asOf.Year;

    public DiaryEntry MapEntry(DiaryAward item, DiaryCurrency currency, int month)
    {
        if (item is null || !ValidAction(item.ActionId, item.Action) || item.Num <= 0 ||
            !DateTime.TryParseExact(item.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime time) ||
            time.Year != YearOf(month) || time.Month != month || DateOnly.FromDateTime(time) > asOf)
            throw new JsonException();
        return new DiaryEntry(currency, item.ActionId, item.Action, item.Num, time);
    }

    public DiaryMonth MapMonth(DiarySummary summary, List<DiaryEntry> entries, DateTimeOffset fetchedAt)
    {
        MonthlyTotals totals = summary.MonthData;
        DailyTotals day = summary.DayData;
        return new DiaryMonth(YearOf(summary.DataMonth), summary.DataMonth, asOf,
            new DiaryAmounts(totals.CurrentPrimogems, totals.CurrentMora),
            new DiaryAmounts(totals.LastPrimogems, totals.LastMora),
            new DiaryAmounts(day.CurrentPrimogems, day.CurrentMora),
            new DiaryAmounts(day.LastPrimogems, day.LastMora),
            totals.CurrentPrimogemsLevel, totals.PrimogemsRate ?? totals.PrimogemRate!.Value,
            totals.MoraRate,
            totals.GroupBy.Select(g => new DiarySource(g.ActionId, g.Action, g.Num, g.Percent)).ToArray(),
            entries.ToArray(), fetchedAt);
    }
}
