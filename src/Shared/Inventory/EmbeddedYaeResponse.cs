// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;

namespace FurinaChronicle.EmbeddedYae;

internal enum YaeRequest : byte { Achievements = 1, Inventory = 3 }

internal static class EmbeddedYaeResponse
{
    internal const int HeaderBytes = 25;
    internal const string LibrarySha256 = "F8D2B54206B67B874B7A45D2DEEB699551D57C7057E26D437A01CDC861EBB635";
    internal static string PipeName(Guid run) => "FurinaChronicle.EmbeddedYae." + run.ToString("N");

    internal static void Write(Stream stream, Guid run, YaeRequest kind, ReadOnlySpan<byte> payload)
    {
        CheckSize(kind, payload.Length);
        Span<byte> header = stackalloc byte[HeaderBytes];
        "FCY1"u8.CopyTo(header);
        run.TryWriteBytes(header[4..20]);
        header[20] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(header[21..], payload.Length);
        stream.Write(header);
        stream.Write(payload);
        stream.Flush();
    }

    internal static async Task<byte[]> ReadAsync(Stream stream, Guid expectedRun, YaeRequest expectedKind,
        CancellationToken token)
    {
        var header = new byte[HeaderBytes];
        await stream.ReadExactlyAsync(header, token);
        if (!header.AsSpan(0, 4).SequenceEqual("FCY1"u8) || expectedRun == Guid.Empty ||
            new Guid(header.AsSpan(4, 16)) != expectedRun || header[20] != (byte)expectedKind)
            throw new InvalidDataException("The Yae response belongs to another request.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(21));
        CheckSize(expectedKind, length);
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token);
        if (await stream.ReadAsync(header.AsMemory(0, 1), token) != 0)
            throw new InvalidDataException("Extra data followed the Yae response.");
        return payload;
    }

    private static void CheckSize(YaeRequest kind, int length)
    {
        int limit = kind switch { YaeRequest.Achievements => 4 * 1024 * 1024, YaeRequest.Inventory => 32 * 1024 * 1024, _ => 0 };
        if (length <= 0 || length > limit) throw new InvalidDataException("Invalid Yae response size.");
    }
}
