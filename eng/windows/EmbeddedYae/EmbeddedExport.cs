// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.IO.Pipes;
using Proto;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.EmbeddedYae;
using YaeAchievement.Outputs;
using YaeAchievement.Parsers;

namespace YaeAchievement;

internal static class EmbeddedExport
{
    private static Guid run;
    private static YaeRequest request;
    public static bool InventoryRequested => request == YaeRequest.Inventory;

    public static string[]? Initialize(string[] args)
    {
        if (args is not [string mode, string id, string game] ||
            !Guid.TryParseExact(id, "N", out run) || run == Guid.Empty ||
            mode is not ("achievements" or "inventory")) return null;
        request = mode == "inventory" ? YaeRequest.Inventory : YaeRequest.Achievements;
        if (!GamePublisher.IsSupported(game)) return null;

        using var library = File.OpenRead(GlobalVars.LibFilePath);
        if (Convert.ToHexString(SHA256.HashData(library)) != EmbeddedYaeResponse.LibrarySha256) return null;
        GlobalVars.PauseOnExit = false;
        return ["--game", game, "--target", "7"];
    }

    public static void SendBag()
    {
        var store = PlayerStoreNotify.Instance;
        if (!InventoryRequested || (int)store.StoreType != 1) Environment.Exit(31);
        int count = store.ItemList.Count;
        if (count == 0) Environment.Exit(33);
        var rows = store.ItemList.Select(ToEntry).ToList();
        var supplied = rows.Select(row => row.ItemId).ToHashSet();
        PlayerPropNotify.OnFinish();
        foreach (var currency in store.ItemList.Skip(count))
        {
            if (currency.VirtualItem is { Count: > 0 } && supplied.Add(currency.ItemId))
                rows.Add(ToEntry(currency));
        }
        Send(new EmbeddedBagPayload((uint)store.StoreType, rows.Count, rows.ToArray()).Encode());
    }

    private static BagEntry ToEntry(Item item)
    {
        string? instance = item.Guid == 0 ? null : item.Guid.ToString(CultureInfo.InvariantCulture);
        uint id = item.ItemId;
        if (item.Equip?.Weapon is { } weapon)
            return new(BagEntryKind.Weapon, id, instance, 1,
                new(weapon.Level, weapon.Exp, weapon.PromoteLevel, item.Equip.IsLocked, weapon.IsArkheOusia,
                    Values(weapon.AffixMap)));
        if (item.Equip?.Reliquary is { } artifact)
            return new(BagEntryKind.Artifact, id, instance, 1, Artifact:
                new(artifact.Level, artifact.Exp, artifact.PromoteLevel, item.Equip.IsLocked, artifact.IsMarked,
                    artifact.MainPropId, artifact.AppendPropIdList.ToArray(),
                    artifact.PurchasedAppendPropIdList.ToArray(), artifact.DefiniteAppendPropIdList.ToArray()));
        if (item.Material is { } material)
            return new(BagEntryKind.Material, id, instance, Count(material.Count), Expiry: Expiration(material.DeleteInfo));
        if (item.Furniture is { } furniture)
            return new(BagEntryKind.Furniture, id, instance, Count(furniture.Count));
        if (item.Facility is { } facility)
            return new(BagEntryKind.Facility, id, instance, Count(facility.Count));
        if (item.BeyondMaterial is { } beyond)
            return new(BagEntryKind.BeyondMaterial, id, instance, Count(beyond.Count),
                Expiry: beyond.DeleteInfo is { } expiry
                    ? new(BagExpiryKind.Schedule, true, 0, 0, 0, Values(expiry.DeleteTimeNumMap)) : null);
        if (item.VirtualItem is { } value)
            return new(BagEntryKind.Virtual, id, instance, Count(value.Count));
        return new(BagEntryKind.Unknown, id, instance, null);
    }

    // Yae cannot distinguish a missing count from a scalar default.
    private static long? Count(long value) => value > 0 ? value : null;

    private static BagValue[] Values(IEnumerable<KeyValuePair<uint, uint>> map) =>
        map.Select(pair => new BagValue(pair.Key, pair.Value)).ToArray();

    private static BagExpiry? Expiration(MaterialDeleteInfo? info)
    {
        if (info is null) return null;
        bool enabled = info.HasDeleteConfig;
        if (info.CountDownDelete is { } countdown)
            return new(BagExpiryKind.Countdown, enabled, 0, 0, countdown.ConfigCountDownTime,
                Values(countdown.DeleteTimeNumMap));
        if (info.DateDelete is { } date)
            return new(BagExpiryKind.Date, enabled, date.DeleteTime, 0, 0, []);
        if (info.DelayWeekCountDownDelete is { } delay)
            return new(BagExpiryKind.Delayed, enabled, 0, delay.ConfigDelayWeek, delay.ConfigCountDownTime,
                Values(delay.DeleteTimeNumMap));
        return new(BagExpiryKind.Unspecified, enabled, 0, 0, 0, []);
    }

    public static void SendAchievements(AchievementAllDataNotify data)
    {
        if (request != YaeRequest.Achievements) Environment.Exit(34);
        Send(Encoding.UTF8.GetBytes(UIAFSerializer.Serialize(data)));
    }

    private static void Send(byte[] data)
    {
        using var channel = new NamedPipeClientStream(".", EmbeddedYaeResponse.PipeName(run), PipeDirection.Out,
            PipeOptions.None, TokenImpersonationLevel.Identification);
        channel.Connect(3000);
        EmbeddedYaeResponse.Write(channel, run, request, data);
        channel.WaitForPipeDrain();
    }
}
