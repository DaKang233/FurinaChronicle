// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Diagnostics;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.EmbeddedYae;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Tests.Presentation;

public sealed class EmbeddedYaeResponseTests
{
    private static byte[] Inventory(params BagEntry[] items) =>
        new EmbeddedBagPayload(1, items.Length, items).Encode();

    private static BagEntry Weapon(string instance) =>
        new(BagEntryKind.Weapon, 11501, instance, 1, new(90, 32, 6, true, false, [new(111, 4)]));

    private static byte[] Frame(Guid run, YaeRequest kind, byte[] payload)
    {
        using var buffer = new MemoryStream();
        EmbeddedYaeResponse.Write(buffer, run, kind, payload);
        return buffer.ToArray();
    }

    [Fact]
    public void PackagedHelperRequestsElevationAndReceivesNoArchiveOrAccount()
    {
        var folder = Directory.CreateTempSubdirectory("FC Yae ");
        try
        {
            string game = Path.Combine(folder.FullName, "YuanShen.exe");
            File.WriteAllText(game, "path fixture");
            foreach (var kind in new[] { YaeRequest.Achievements, YaeRequest.Inventory })
            {
                Guid run = Guid.NewGuid();
                var request = WindowsYaeCollector.CreateRequest(game, run, kind);
                Assert.Equal(Path.Combine(AppContext.BaseDirectory, "EmbeddedYae"), request.WorkingDirectory);
                Assert.Equal(Path.Combine(request.WorkingDirectory, "FurinaChronicle.Yae.exe"), request.FileName);
                Assert.Equal("runas", request.Verb);
                Assert.True(request.UseShellExecute);
                Assert.Equal(ProcessWindowStyle.Hidden, request.WindowStyle);
                string mode = kind == YaeRequest.Inventory ? "inventory" : "achievements";
                Assert.Equal(new[] { mode, run.ToString("N"), game }, request.ArgumentList.ToArray());
                Assert.Empty(request.Arguments);
            }
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task FullInventoryKeepsSameModelInstancesAndUnknownEntries()
    {
        var run = Guid.NewGuid();
        byte[] payload = Inventory(new(BagEntryKind.Material, 104001, null, uint.MaxValue),
            Weapon("18446744073709551615"), Weapon("2"), new(BagEntryKind.Unknown, 9, null, null),
            new(BagEntryKind.Virtual, 202, null, 10000000000));
        var frame = Frame(run, YaeRequest.Inventory, payload);
        var bytes = await EmbeddedYaeResponse.ReadAsync(new MemoryStream(frame), run, YaeRequest.Inventory, default);
        var all = WindowsYaeCollector.DecodeInventory(bytes);
        Assert.Equal(5, all.Entries.Count);
        Assert.Equal(DataCompleteness.Partial, all.Coverage);
        Assert.Null(all.Entries[0].Quantity);
        Assert.Equal(uint.MaxValue, all.Entries[1].Quantity);
        Assert.Equal("18446744073709551615", all.Entries[2].InstanceId);
        Assert.Equal(4u, Assert.Single(all.Entries[2].Weapon!.Affixes).Value);
        Assert.Equal(10000000000, all.Entries[^1].Quantity);
    }

    [Fact]
    public void UniqueSpecialWeaponsNeedBothRecognizedItemAndConcreteInstance()
    {
        var raw = new BagEntry(BagEntryKind.Unknown, 224001, "77", null);
        var collection = WindowsYaeCollector.DecodeInventory(Inventory(raw, raw with { ItemId = 224102, InstanceId = "78" }));
        Assert.Equal(DataCompleteness.Complete, collection.Coverage);
        Assert.All(collection.Entries, item =>
        {
            Assert.Equal(BagEntryKind.SpecialWeapon, item.Kind);
            Assert.Equal(1, item.Quantity);
            Assert.Null(item.Weapon);
        });
        var unknown = WindowsYaeCollector.DecodeInventory(Inventory(raw with { InstanceId = null }, raw with { ItemId = 224009 }));
        Assert.Equal(DataCompleteness.Partial, unknown.Coverage);
        Assert.All(unknown.Entries, item => Assert.Null(item.Quantity));
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.DecodeInventory(
            Inventory(raw, raw with { InstanceId = "88" })));
        Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.DecodeInventory(Inventory(raw, Weapon("77"))));
    }

    [Fact]
    public async Task AchievementsStillUseTheVersionedUiafPath()
    {
        byte[] uiaf = """
            {"info":{"export_app":"YaeAchievement","export_app_version":"5.9.3","export_timestamp":1700000001,"uiaf_version":"v1.1"},
             "list":[{"id":80001,"current":1,"status":3,"timestamp":1700000000}]}
            """u8.ToArray();
        Guid run = Guid.NewGuid();
        using var pipe = new MemoryStream(Frame(run, YaeRequest.Achievements, uiaf));
        byte[] received = await EmbeddedYaeResponse.ReadAsync(pipe, run, YaeRequest.Achievements, default);
        var capture = new AchievementCapture(received, WindowsYaeCollector.Version, "7.3.0");
        var time = DateTimeOffset.FromUnixTimeSeconds(1700000100);
        var record = Assert.Single(UiafCodec.Read(received, "100000001", time, capture));
        Assert.Equal(DataOrigin.LocalCollector, record.Origin);
        Assert.Throws<InvalidDataException>(() => UiafCodec.Read(received, "100000001", time,
            capture with { CollectorVersion = "0.0.0" }));
    }

    [Fact]
    public async Task RejectsStaleForeignTruncatedAndExtraFrames()
    {
        Guid run = Guid.NewGuid();
        var valid = Frame(run, YaeRequest.Inventory, Inventory(Weapon("7")));
        Task<byte[]> Read(byte[] frame) => EmbeddedYaeResponse.ReadAsync(new MemoryStream(frame), run, YaeRequest.Inventory, default);
        Assert.NotEqual(EmbeddedYaeResponse.PipeName(run), EmbeddedYaeResponse.PipeName(Guid.NewGuid()));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(Frame(Guid.NewGuid(), YaeRequest.Inventory, [1])));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(Frame(run, YaeRequest.Achievements, [1])));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read([.. valid, .. valid]));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Read(valid[..10]));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Read(valid[..^1]));
        foreach (int length in new[] { -1, 0, 32 * 1024 * 1024 + 1, int.MaxValue })
        {
            byte[] modified = valid.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(modified.AsSpan(21), length);
            await Assert.ThrowsAsync<InvalidDataException>(() => Read(modified));
        }
        valid[0] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(valid));
    }

    [Fact]
    public void InvalidStorageTypesDuplicateInstancesAndTruncatedRowsAreRejected()
    {
        var record = Inventory(Weapon("1"));
        foreach (var bad in new[]
        {
            Inventory(), record[..^1], record.Concat(new byte[] { 1 }).ToArray(),
            Inventory(new BagEntry(BagEntryKind.Material, 104001, null, 0)),
            Inventory(Weapon("1"), Weapon("1")), Inventory(Weapon("0")),
            new EmbeddedBagPayload(2, 1, [Weapon("3")]).Encode(),
            new EmbeddedBagPayload(1, 2, [Weapon("3")]).Encode(),
            new EmbeddedBagPayload(1, 1, [null!]).Encode(),
        })
            Assert.Throws<InvalidDataException>(() => WindowsYaeCollector.DecodeInventory(bad));
    }

    [Fact]
    public async Task CancellationDoesNotYieldPartialOutput()
    {
        var run = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var input = new MemoryStream(Frame(run, YaeRequest.Inventory, Inventory(Weapon("1"))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            EmbeddedYaeResponse.ReadAsync(input, run, YaeRequest.Inventory, cancellation.Token));
        Assert.Throws<InvalidDataException>(() => Frame(run, YaeRequest.Achievements, new byte[UiafCodec.MaxBytes + 1]));
    }
}
