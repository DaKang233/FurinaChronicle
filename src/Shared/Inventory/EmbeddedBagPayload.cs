// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Inventory;

namespace FurinaChronicle.EmbeddedYae;

internal sealed record EmbeddedBagPayload(uint StoreType, int Count, BagEntry[] Entries)
{
    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, EmbeddedBagJson.Default.EmbeddedBagPayload);

    public static EmbeddedBagPayload Decode(ReadOnlySpan<byte> bytes) =>
        JsonSerializer.Deserialize(bytes, EmbeddedBagJson.Default.EmbeddedBagPayload) ??
            throw new JsonException("Missing inventory.");
}

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false)]
[JsonSerializable(typeof(EmbeddedBagPayload))]
internal sealed partial class EmbeddedBagJson : JsonSerializerContext;
