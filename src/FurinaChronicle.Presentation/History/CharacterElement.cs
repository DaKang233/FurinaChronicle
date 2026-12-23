// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

internal sealed record CharacterElement(
    string Name, string Code, string IconKey, int DamagePropertyId, int ResistancePropertyId, int TheaterId)
{
    private static readonly CharacterElement[] Elements =
    [
        new("火", "Pyro", "fire", 40, 50, 1),
        new("雷", "Electro", "electric", 41, 51, 4),
        new("水", "Hydro", "water", 42, 52, 2),
        new("草", "Dendro", "grass", 43, 53, 3),
        new("风", "Anemo", "wind", 44, 54, 7),
        new("岩", "Geo", "rock", 45, 55, 8),
        new("冰", "Cryo", "ice", 46, 56, 5),
    ];

    public static CharacterElement? FromName(string? value) =>
        Elements.FirstOrDefault(element => element.Name == value ||
            element.Code.Equals(value, StringComparison.OrdinalIgnoreCase) ||
            element.IconKey.Equals(value, StringComparison.OrdinalIgnoreCase));

    public static string DisplayName(string value) =>
        FromName(value) is { } element ? AppLanguage.Text(element.Code) : value;

    public static string TheaterName(int id) =>
        Elements.FirstOrDefault(element => element.TheaterId == id) is { } element
            ? AppLanguage.Text(element.Code)
            : AppLanguage.Format($"Unknown element ({id})");

    public static string? PropertyName(int id)
    {
        foreach (var element in Elements)
        {
            if (id == element.DamagePropertyId) return AppLanguage.Format($"{AppLanguage.Text(element.Code)} DMG Bonus");
            if (id == element.ResistancePropertyId) return AppLanguage.Format($"{AppLanguage.Text(element.Code)} RES");
        }
        return null;
    }
}
