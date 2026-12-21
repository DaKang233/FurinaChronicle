// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Buffers;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Infrastructure.ThirdParty;

/// <summary>Reads one saved period. Never combines summaries or borrows details from another period.</summary>
public static class ThirdPartyChallengeReader
{
    private const int MaxBytes = 2 * 1024 * 1024;

    private sealed class ObservationClock(DateTimeOffset time) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => time.ToUniversalTime();
    }

    public static async Task ReadAsync(ThirdPartyBuffer output, string uid, ChallengeMode mode,
        string seasonId, string json, DateTimeOffset? observedAt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string? title = mode switch
        {
            ChallengeMode.SpiralAbyss => "深境螺旋",
            ChallengeMode.ImaginariumTheater => "幻想真境剧诗",
            ChallengeMode.StygianOnslaught => "幽境危战",
            _ => null
        };
        if (title is null || string.IsNullOrEmpty(seasonId) || !seasonId.All(char.IsAsciiDigit) ||
            !GameUidValidation.IsValidUid(uid) ||
            !GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var role))
        {
            output.Skip("挑战类型、账号或期次标识无效");
            return;
        }

        if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            output.Skip($"{title}缺少当期明细或超出大小限制");
            return;
        }

        var clock = new ObservationClock(observedAt ?? output.ImportedAt);
        SpiralAbyssCollectionStatus status;
        SpiralAbyssSnapshot? abyss = null;
        ChallengeModeSnapshot? other = null;
        try
        {
            if (mode == ChallengeMode.ImaginariumTheater)
                json = ThirdPartyTheaterCompatibility.Normalize(json);
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var period = document.RootElement;
            if (period.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            if (period.TryGetProperty("uid", out var owner) &&
                (owner.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) || owner.ToString() != uid))
            {
                output.Skip($"{title}明细中的 UID 与所属账号不一致");
                return;
            }

            // Only the transport envelope is reconstructed. The existing readers enforce the
            // complete mode-specific shape and reject unknown fields, empty or partial periods.
            using var response = Wrap(period, mode);
            if (mode == ChallengeMode.SpiralAbyss)
            {
                var result = await new MiYouSheSpiralAbyssResponseReader(clock).ReadAsync(response, role, token);
                status = result.Status;
                abyss = result.Snapshot;
            }
            else
            {
                var result = mode == ChallengeMode.ImaginariumTheater
                    ? await new MiYouSheRoleCombatResponseReader(clock).ReadAsync(response, token)
                    : await new MiYouSheHardChallengeResponseReader(clock).ReadAsync(response, token);
                status = result.Status;
                other = result.Snapshot;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException
            or InvalidOperationException or OverflowException)
        {
            output.Skip($"{title}当期明细格式无效");
            return;
        }

        token.ThrowIfCancellationRequested();
        if (status != SpiralAbyssCollectionStatus.Received)
        {
            output.Skip(title + (status switch
            {
                SpiralAbyssCollectionStatus.Empty or SpiralAbyssCollectionStatus.NotUnlocked => "当期无战绩",
                SpiralAbyssCollectionStatus.IncompleteSeason => "当期战绩不完整",
                SpiralAbyssCollectionStatus.ResponseRoleMismatch => "明细中的 UID 与所属账号不一致",
                _ => "当期明细格式无效或版本不受支持"
            }));
        }
        else if (abyss is not null && abyss.SeasonId == seasonId)
            output.Abyss(uid, abyss, observedAt);
        else if (other is not null && other.Mode == mode && other.SeasonId == seasonId)
            output.Challenge(uid, other, observedAt);
        else
            output.Skip($"{title}战绩与期次标识不一致");
    }

    private static HttpResponseMessage Wrap(JsonElement period, ChallengeMode mode)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("retcode", 0);
            writer.WritePropertyName("data");
            if (mode == ChallengeMode.SpiralAbyss)
                period.WriteTo(writer);
            else
            {
                // Both modes store only data.data[i]. A complete run proves access. No
                // summary, schedule, participant or other observation value is synthesized.
                writer.WriteStartObject();
                writer.WriteBoolean("is_unlock", true);
                writer.WriteStartArray("data");
                writer.WriteStartObject();
                foreach (var field in period.EnumerateObject())
                    if (!field.NameEquals("uid")) field.WriteTo(writer);
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return new HttpResponseMessage { Content = new ReadOnlyMemoryContent(buffer.WrittenMemory) };
    }
}
