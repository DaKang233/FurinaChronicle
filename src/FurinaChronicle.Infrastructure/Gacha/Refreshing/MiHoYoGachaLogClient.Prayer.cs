// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

namespace FurinaChronicle.Infrastructure.Gacha.Refreshing;

public sealed partial class MiHoYoGachaLogClient
{
    private static GachaRemotePage ParsePrayerPage(
        JsonElement root, string requestedPool, Uri requestUrl, string? endId, int requestedPage)
    {
        RequirePrayerFields(root, "response", ["retcode", "message", "data"]);
        _ = ReadPrayerText(root, "message", allowEmpty: true);
        JsonElement data = root.GetProperty("data");
        RequirePrayerFields(data, "data", ["page", "size", "total", "region", "list"]);

        ulong page = ReadPrayerNumber(data, "page");
        ulong size = ReadPrayerNumber(data, "size");
        // The known protocol sends zero even on non-empty pages.
        if (ReadPrayerNumber(data, "total") != 0)
            throw new InvalidDataException("Unsupported Prayer total field.");
        var list = data.GetProperty("list");
        if (page != (ulong)requestedPage || size != PrayerPageSize ||
            list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > PrayerPageSize)
            throw new InvalidDataException("Prayer response does not match the requested page or size.");

        var query = GachaRefreshUrl.ParseQuery(requestUrl.Query);
        string region = ReadPrayerText(data, "region");
        GameServerRegion server = GenshinServer.FromCode(region)?.Region ?? GameServerRegion.Unknown;
        bool regionMatchesHost = requestUrl.Host == "public-operation-hk4e.mihoyo.com"
            ? server is GameServerRegion.ChinaOfficial or GameServerRegion.ChinaBilibili
            : server is GameServerRegion.America or GameServerRegion.Europe or
                GameServerRegion.Asia or GameServerRegion.TaiwanHongKongMacao;
        if (!regionMatchesHost ||
            (query.TryGetValue("region", out string? requestedRegion) &&
             requestedRegion.Length != 0 && !region.Equals(requestedRegion, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Prayer response region does not match the request.");

        string pool = GachaSystems.NormalizeType(requestedPool);
        if (GachaPoolGroupResolver.Definition(GachaPoolGroupResolver.FromType(pool))?.System != GachaSystem.Prayer)
            throw new InvalidDataException("Unknown Prayer request pool.");
        string requestedLanguage = query["lang"];
        ulong previousId = endId is null ? 0 : ulong.Parse(endId, CultureInfo.InvariantCulture);
        string? pageUid = null;
        var records = new List<GachaRemoteRecord>(list.GetArrayLength());
        foreach (JsonElement item in list.EnumerateArray())
        {
            RequirePrayerFields(item, "record",
                ["uid", "gacha_type", "item_id", "count", "time", "name", "lang", "item_type", "rank_type", "id"],
                optional: ["op_gacha_type"]);

            string uid = ReadPrayerDecimal(item, "uid");
            pageUid ??= uid;
            if (uid != pageUid ||
                !GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var identity) ||
                identity.Server != region)
                throw new InvalidDataException("Prayer records do not match the response UID and region.");

            string id = ReadPrayerDecimal(item, "id");
            ulong sequence = ulong.Parse(id, CultureInfo.InvariantCulture);
            if (sequence == 0 || (previousId != 0 && sequence >= previousId))
                throw new InvalidDataException("Prayer record IDs do not advance the page cursor.");
            previousId = sequence;

            string type = ReadPrayerDecimal(item, "gacha_type");
            if (GachaPoolGroupResolver.Definition(GachaPoolGroupResolver.FromType(type))?.System != GachaSystem.Prayer ||
                GachaSystems.NormalizeType(type) != pool)
                throw new InvalidDataException("Prayer record does not belong to the requested pool.");
            if (item.TryGetProperty("op_gacha_type", out _))
            {
                string operationPool = ReadPrayerDecimal(item, "op_gacha_type");
                // The second character event banner can report raw 400 and operation pool 301.
                if (operationPool != type && operationPool != pool)
                    throw new InvalidDataException("Prayer record pool fields disagree.");
            }

            ulong rank = ReadPrayerNumber(item, "rank_type");
            ulong count = ReadPrayerNumber(item, "count");
            if (rank is < 3 or > 5 || count is 0 or > int.MaxValue)
                throw new InvalidDataException("Unsupported Prayer record rank or count.");

            string language = ReadPrayerText(item, "lang");
            if (!MatchesPrayerLanguage(language, requestedLanguage))
                throw new InvalidDataException("Prayer record language does not match the request.");

            // Older responses deliberately leave item_id blank. Keep the official name and type.
            string itemId = ReadPrayerDecimal(item, "item_id", allowEmpty: true);
            if (itemId == "0")
                throw new InvalidDataException("Invalid Prayer item ID.");

            records.Add(new(uid, id, ReadPrayerText(item, "name"), itemId.Length == 0 ? null : itemId,
                ReadPrayerText(item, "item_type"), (int)rank, type,
                ParseTime(ReadPrayerText(item, "time"), uid), (int)count, ReportedLanguage: language));
        }

        return new(records, records.Count == PrayerPageSize ? records[^1].ExternalRecordId : null, server);
    }

    private static void RequirePrayerFields(JsonElement obj, string location, ReadOnlySpan<string> fields,
        ReadOnlySpan<string> optional = default)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Invalid Prayer {location} object.");
        foreach (string field in fields)
        {
            if (!obj.TryGetProperty(field, out _))
                throw new InvalidDataException($"Missing Prayer {location} field {field}.");
        }
        if (obj.GetPropertyCount() == fields.Length)
            return;

        foreach (var property in obj.EnumerateObject())
        {
            if (!fields.Contains(property.Name) && !optional.Contains(property.Name))
                throw new InvalidDataException($"Unexpected Prayer {location} fields.");
        }
    }

    private static string ReadPrayerText(JsonElement obj, string field, bool allowEmpty = false)
    {
        string? value = obj.GetProperty(field) is { ValueKind: JsonValueKind.String } element
            ? element.GetString()
            : null;
        return value is not null && (allowEmpty || !string.IsNullOrWhiteSpace(value))
            ? value
            : throw new InvalidDataException($"Invalid text in Prayer field {field}.");
    }

    private static string ReadPrayerDecimal(JsonElement obj, string field, bool allowEmpty = false)
    {
        JsonElement element = obj.GetProperty(field);
        string? value = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            _ => null
        };
        if ((allowEmpty && value == "") || TryReadUnsignedDecimal(value, out _))
            return value!;
        throw new InvalidDataException($"Invalid decimal in Prayer field {field}.");
    }

    private static ulong ReadPrayerNumber(JsonElement obj, string field) =>
        ulong.Parse(ReadPrayerDecimal(obj, field), CultureInfo.InvariantCulture);

    private static bool TryReadUnsignedDecimal(string? value, out ulong number)
    {
        number = 0;
        return GachaSystems.IsNumber(value) && (value!.Length == 1 || value[0] != '0') &&
            ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static bool MatchesPrayerLanguage(string actual, string requested)
    {
        string[] subtags = actual.Split('-');
        if (subtags.Length > 2 || subtags.Any(tag => tag.Length is < 2 or > 3 || !tag.All(char.IsAsciiLetter)))
            return false;
        if (actual.Equals(requested, StringComparison.OrdinalIgnoreCase))
            return true;

        // The official endpoint also accepts short language codes such as en and returns en-us.
        if (requested.Equals("zh", StringComparison.OrdinalIgnoreCase))
            return actual.Equals("zh-cn", StringComparison.OrdinalIgnoreCase);
        return subtags[0].Equals(requested, StringComparison.OrdinalIgnoreCase);
    }
}
