// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

namespace FurinaChronicle.Infrastructure.Gacha.Refreshing;

public sealed partial class MiHoYoGachaLogClient
{
    private static GachaRemotePage ParseOdePage(JsonElement root, string pool, string host, string? endId)
    {
        CheckFields(root, ["retcode", "message", "data"]);
        if (root.GetProperty("message").ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Invalid Ode response status.");
        var data = root.GetProperty("data");
        CheckFields(data, ["total", "list"]);
        // The provider returns a zero total even for non-empty pages. Use only the cursor and page size.
        _ = ReadNumber(data, "total");
        var list = data.GetProperty("list");
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > OdePageSize)
            throw new InvalidDataException("Invalid Ode page size.");

        var records = new List<GachaRemoteRecord>(list.GetArrayLength());
        string? uid = null;
        string game = host == "public-operation-hk4e.mihoyo.com"
            ? GenshinGameRoleIdentity.MainlandGameBiz : GenshinGameRoleIdentity.GlobalGameBiz;
        foreach (var item in list.EnumerateArray())
        {
            CheckFields(item, ["uid", "region", "id", "op_gacha_type", "schedule_id", "item_type",
                "item_id", "item_name", "rank_type", "is_up", "time"]);
            string owner = ReadNumber(item, "uid");
            uid ??= owner;
            if (owner != uid || !GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var natural) ||
                natural.GameBiz != game || natural.Server != ReadText(item, "region"))
                throw new InvalidDataException("Ode UID, server and account do not match.");

            string id = ReadNumber(item, "id");
            if (!ulong.TryParse(id, out var sequence) || sequence == 0 ||
                endId is not (null or "0") && (!ulong.TryParse(endId, out var previous) || sequence >= previous))
                throw new InvalidDataException("Invalid Ode record cursor.");
            endId = id;
            string type = ReadNumber(item, "op_gacha_type");
            var rank = ParseInt(ReadNumber(item, "rank_type"));
            var isUp = ParseInt(ReadNumber(item, "is_up"));
            if (GachaSystems.NormalizeType(type) != pool || !GachaSystems.ValidRank(type, rank) ||
                isUp is not (0 or 1))
                throw new InvalidDataException("Invalid Ode pool, rank or rate-up marker.");

            records.Add(new(uid, id, ReadText(item, "item_name"), ReadNumber(item, "item_id"),
                ReadText(item, "item_type"), rank, type, ParseTime(ReadText(item, "time"), uid),
                ScheduleId: ReadNumber(item, "schedule_id"), IsUp: isUp));
        }

        return new(records, records.Count == OdePageSize ? records[^1].ExternalRecordId : null);
    }

    private static void CheckFields(JsonElement obj, ReadOnlySpan<string> required)
    {
        if (obj.ValueKind != JsonValueKind.Object || obj.GetPropertyCount() != required.Length)
            throw new InvalidDataException("Unexpected Ode response fields.");
        foreach (string field in required)
        {
            if (!obj.TryGetProperty(field, out _))
                throw new InvalidDataException($"Missing Ode field {field}.");
        }
    }

    private static string ReadNumber(JsonElement obj, string field)
    {
        var value = obj.GetProperty(field);
        if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) ||
            value.ToString() is not { } number || !GachaSystems.IsNumber(number))
            throw new InvalidDataException($"Invalid numeric Ode field {field}.");
        return number;
    }

    private static string ReadText(JsonElement obj, string field)
    {
        var value = obj.GetProperty(field);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"Invalid Ode field {field}.");
        return value.GetString()!;
    }
}
