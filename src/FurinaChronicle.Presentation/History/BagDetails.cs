// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Inventory;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

public sealed record BagDetailLine(string Label, string Earlier, string Value, bool Changed, bool Accent);

public sealed partial record BagDetails(string Subtitle, string Period, IReadOnlyList<BagDetailLine> Lines,
    string Description, string Effects, string Identifiers, string Note, bool Comparing)
{
    internal static BagDetails Create(IBagCatalog catalog, BagItemCard card, BagSnapshot current, BagSnapshot? earlier,
        string comparisonNote)
    {
        var row = card.Row;
        var item = row.Item;
        var definition = card.Definition;
        var before = Describe(row.Earlier);
        var after = Describe(row.Later);
        var lines = after.Keys.Union(before.Keys).Select(key =>
        {
            var previous = before.GetValueOrDefault(key);
            var next = after.GetValueOrDefault(key);
            return new BagDetailLine(key, previous?.Value ?? "—", next?.Value ?? "—",
                earlier is not null && previous?.Value != next?.Value, next?.Accent ?? previous?.Accent ?? false);
        }).ToArray();
        string text = Clean(definition?.Description);
        string effects = string.Join("\n\n", catalog.Effects(item, Culture.Name).Select(effect =>
            (effect.Pieces > 0 ? Format($"{effect.Pieces}-Piece Set") : effect.Name) + "\n" + Clean(effect.Description)));
        string period = HistoryLabels.Timestamp(current.ObservedAt);
        if (earlier is not null) period = HistoryLabels.Timestamp(earlier.ObservedAt) + " → " + period;
        string note = earlier is null ? "" : comparisonNote;
        if (row.Later is { Quantity: null } || row.Earlier is { Quantity: null })
            note = (note + " " + Text("No quantity was reported for this item.")).Trim();
        var identifiers = new StringBuilder();
        if (item.Kind == BagEntryKind.SpecialWeapon)
            note = (note + " " + Text("One instance was observed. Level and enhancement details were not provided.")).Trim();
        if (item.InstanceId is { } id && item.Kind is BagEntryKind.Weapon or BagEntryKind.Artifact or BagEntryKind.SpecialWeapon or BagEntryKind.Unknown)
            identifiers.AppendLine(Format($"Instance ID · {id}"));
        if (earlier is not null) AppendSource(row.Earlier, Text("Earlier"));
        AppendSource(row.Later, Text("Selected"));
        return new(string.Join(" · ", new[] { card.TypeName, definition?.SetName }.Where(s => !string.IsNullOrWhiteSpace(s))),
            period, lines, text, effects, identifiers.ToString().Trim(), note, earlier is not null);

        void AppendSource(BagListing? listing, string heading)
        {
            if (listing is null) return;
            string raw = listing.Item switch
            {
                { Weapon: { Affixes.Count: > 0 } w } => string.Join(", ", w.Affixes.Select(p => $"{p.Id} = {p.Value}")),
                { Artifact: { } a } => string.Join(" · ", new[] { a.MainProperty.ToString(), string.Join(", ", a.Rolls),
                    a.Definite.Count == 0 ? "" : Text("Inactive") + " " + string.Join(", ", a.Definite),
                    a.Purchased.Count == 0 ? "" : Text("Selected affixes") + " " + string.Join(", ", a.Purchased) }
                    .Where(s => s.Length > 0)),
                _ => "",
            };
            if (raw.Length > 0)
                identifiers.AppendLine((earlier is null ? "" : heading + " · ") + Text("Affix IDs") + " · " + raw);
        }

        Dictionary<string, Field> Describe(BagListing? listing)
        {
            var values = new Dictionary<string, Field>();
            if (listing is null) return values;
            var data = listing.Item;
            void Add(string key, object value, bool accent = false)
            {
                string label = key;
                for (int i = 2; values.ContainsKey(label); ++i) label = $"{key} ({i})";
                values.Add(label, new(value.ToString()!, accent));
            }
            if (data.Weapon is { } weapon)
            {
                Add(Text("Level"), weapon.Level, true);
                Add(Text("Refinement Rank"), weapon.RefinementRank(), true);
                Add(Text("Ascension"), weapon.Promotion);
                Add(Text("EXP"), weapon.Experience.ToString("N0"));
                Add(Text("Locked"), Flag(weapon.Locked));
                if (weapon.Ousia || row.Earlier?.Item.Weapon?.Ousia == true || row.Later?.Item.Weapon?.Ousia == true)
                    Add(Text("Arkhe · Ousia"), Flag(weapon.Ousia));
            }
            else if (data.Artifact is { } artifact)
            {
                Add(Text("Level"), artifact.Level > 0 ? $"+{artifact.Level - 1}" : Text("Unknown"), true);
                Add(Text("EXP"), artifact.Experience.ToString("N0"));
                Add(Text("Locked"), Flag(artifact.Locked));
                Add(Text("Marked"), Flag(artifact.Marked));
                if (artifact.Promotion > 0) Add(Text("Ascension"), artifact.Promotion);
            }
            else
            {
                Add(Text("Quantity"), listing.Quantity?.ToString("N0") ?? Text("Unknown"), true);
                if (definition?.Comfort is > 0) Add(Text("Adeptal Energy"), definition.Comfort);
                foreach (var source in listing.Sources)
                {
                    if (listing.Sources.Count > 1) Add(Text("Stack"), source.Quantity?.ToString("N0") ?? Text("Unknown"));
                    if (source.Expiry is not { } expiry) continue;
                    if (expiry.Date > 0) Add(Text("Expires"), Expiration(expiry.Date));
                    if (expiry.Countdown > 0) Add(Text("Countdown"), expiry.Countdown);
                    if (expiry.DelayWeeks > 0) Add(Text("Delay (weeks)"), expiry.DelayWeeks);
                    foreach (var deadline in expiry.Schedule)
                        Add(Text("Expires"), $"{Expiration(deadline.Id)} × {deadline.Value:N0}");
                }
            }
            foreach (var stat in catalog.Attributes(data))
            {
                string name = stat.Property == 0 ? Format($"Affix {stat.SourceId}") : CharacterLabels.Stat(stat.Property, null);
                if (stat.Kind == BagAttributeKind.Purchased && stat.Value is null)
                {
                    Add(Text("Selected affixes"), name, true);
                    continue;
                }
                string prefix = stat.Kind switch
                {
                    BagAttributeKind.Inactive => Text("Inactive"),
                    BagAttributeKind.Purchased => Text("Selected affixes"),
                    BagAttributeKind.Main when data.Artifact is not null => Text("Main stat"),
                    _ => "",
                };
                bool percentage = stat.Property is not (1 or 2 or 4 or 5 or 7 or 8 or 28);
                string value = stat.Value is not { } n ? Text("Unknown") :
                    percentage ? (100 * n).ToString("0.0", CultureInfo.CurrentCulture) + "%" :
                    Math.Round(n, MidpointRounding.AwayFromZero).ToString("N0");
                if (stat.Enhancements > 0) value += $"  ↑{stat.Enhancements}";
                Add(prefix == "" ? name : $"{prefix} · {name}", value,
                    stat.Kind == BagAttributeKind.Main || stat.Enhancements > 0);
            }
            return values;
        }
    }

    private sealed record Field(string Value, bool Accent);
    private static string Flag(bool value) => value ? Text("Yes") : Text("No");
    private static string Expiration(uint seconds) =>
        HistoryLabels.Timestamp(DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime());

    private static string Clean(string? text) =>
        Markup().Replace(text ?? "", "").Replace("\\n", "\n", StringComparison.Ordinal).Trim();

    [GeneratedRegex(@"</?(?:color(?:=#[0-9A-Fa-f]+)?|i|b|u)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Markup();
}
