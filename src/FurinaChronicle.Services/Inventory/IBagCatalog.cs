// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;

namespace FurinaChronicle.Services.Inventory;

public sealed record BagDefinition(string Name, string Description, string TypeName, int TypeId, int Rarity,
    string? Icon, string SetName, int Comfort);

public enum BagAttributeKind { Main, Secondary, Inactive, Purchased }

public sealed record BagAttribute(BagAttributeKind Kind, int Property, double? Value, uint SourceId,
    int Enhancements = 0);

public sealed record BagEffect(int Pieces, string Name, string Description);

public interface IBagCatalog
{
    BagDefinition? Lookup(BagEntry entry, string locale);
    IReadOnlyList<BagEffect> Effects(BagEntry entry, string locale);
    IReadOnlyList<BagAttribute> Attributes(BagEntry entry);
    Stream? OpenIcon(string icon);
}
