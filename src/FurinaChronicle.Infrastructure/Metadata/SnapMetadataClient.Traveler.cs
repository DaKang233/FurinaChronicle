// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;

namespace FurinaChronicle.Infrastructure.Metadata;

public sealed partial class SnapMetadataClient
{
    private const int TravelerMaleId = 10000005;
    private const int TravelerFemaleId = 10000007;
    private const int MaxTravelerResponseBytes = 512 * 1024;
    private static readonly TimeSpan TravelerRequestTimeout = TimeSpan.FromSeconds(6);
    private static readonly Uri TravelerCatalog = new("https://gi.yatta.moe/api/v2/");

    // See Project Amber's avatar routes and EnkaNetwork/API-docs store/characters.json.
    // Compare game IDs from this observation. Traveler avatar IDs alone are shared by all kits.
    private static readonly TravelerKit[] TravelerKits =
    [
        new("anemo", "Wind",     100543, 100553, 10067, 10068,  71, [721, 722, 751]),
        new("geo", "Rock",       100545, 100555, 10077, 10078,  91, [921, 922, 951]),
        new("electro", "Electric", 100546, 100556, 10602, 10605, 101, [1021, 1022, 1051]),
        new("dendro", "Grass",   100547, 100557, 10117, 10118, 111, [1121, 1122, 1151]),
        new("hydro", "Water",    100542, 100552, 10087, 10088,  61, [621, 622, 651]),
        new("pyro", "Fire",      100541, 100551, 10097, 10098,  51, [521, 522, 551]),
        new("cryo", "Ice",       100544, 100554, 10127, 10128,  81, [821, 822, 823, 851]),
    ];

    private async Task<CharacterMechanicsMetadata?> ResolveTravelerMechanicsAsync(
        int avatarId, IReadOnlyList<CharacterTalent> observed, CancellationToken cancellationToken)
    {
        var matches = TravelerKits.Where(kit => observed.Any(skill => kit.Contains(skill.Id))).ToArray();
        if (matches.Length != 1) return null;
        var kit = matches[0];
        int otherNormal = kit.NormalFor(avatarId == TravelerMaleId ? TravelerFemaleId : TravelerMaleId);
        if (observed.Any(skill => skill.Id == otherNormal || skill.Id is 100540 or 100550)) return null;

        var payload = await ReadTravelerCatalogAsync(avatarId, kit, cancellationToken);
        if (payload is null) return await FallbackAsync();

        var levels = observed.GroupBy(skill => skill.Id)
            .ToDictionary(group => group.Key, group => group.FirstOrDefault(skill => skill.Level is not null)?.Level);
        var skills = payload.Talent!.Values.OfType<TravelerTalent>()
            .Where(item => item.Type is 0 or 1 or 2 && item.SkillId != otherNormal && kit.Contains(item.SkillId))
            .DistinctBy(item => item.SkillId)
            .Select(item =>
            {
                string level = levels.GetValueOrDefault(item.SkillId)?.ToString(CultureInfo.InvariantCulture) ?? "";
                var factors = item.Promote?.GetValueOrDefault(level);
                return new CharacterTalent(item.SkillId,
                    item.Type == 2 ? CharacterTalent.InherentType : CharacterTalent.CombatType, null,
                    NonEmpty(item.Name), null, null, NonEmpty(item.Description),
                    ReadSkillValues(factors?.Description, factors?.Params));
            }).ToArray();
        var constellations = payload.Constellation?.Values.OfType<TravelerConstellation>()
            .Where(item => item.TalentId >= kit.FirstConstellation && item.TalentId < kit.FirstConstellation + 6)
            .DistinctBy(item => item.TalentId)
            .OrderBy(item => item.TalentId)
            .Select(item => new CharacterConstellation(item.TalentId, item.TalentId - kit.FirstConstellation + 1,
                NonEmpty(item.Name), null, null, NonEmpty(item.Description))).ToArray() ?? [];
        bool missing = skills.Any(item => item.Name is null || item.Description is null) ||
            constellations.Length < 6 || constellations.Any(item => item.Name is null || item.Description is null) ||
            observed.Any(item => kit.Contains(item.Id) && !skills.Any(skill => skill.Id == item.Id));
        return new(skills, constellations, options.Language)
        {
            Fallback = missing ? await FallbackAsync() : null,
        };

        Task<CharacterMechanicsMetadata?> FallbackAsync() => chinese is null
            ? Task.FromResult<CharacterMechanicsMetadata?>(null)
            : chinese.ResolveTravelerMechanicsAsync(avatarId, observed, cancellationToken);

        static string? NonEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private async Task<TravelerCatalogPayload?> ReadTravelerCatalogAsync(
        int avatarId, TravelerKit kit, CancellationToken cancellationToken)
    {
        string id = $"{avatarId.ToString(CultureInfo.InvariantCulture)}-{kit.Name}";
        string locale = options.Language == "en" ? "en" : "chs";
        string directory = Path.Combine(options.CacheDirectory, "ProjectAmber", locale);
        string cacheFile = Path.Combine(directory, $"{id}.json");
        TravelerCatalogPayload? cached = null;
        try
        {
            var file = new FileInfo(cacheFile);
            if (file.Exists && file.Length <= MaxTravelerResponseBytes)
            {
                cached = Parse(await File.ReadAllBytesAsync(cacheFile, cancellationToken));
                if (cached is not null && timeProvider.GetUtcNow() - file.LastWriteTimeUtc < options.ManifestCheckInterval)
                    return cached;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TravelerRequestTimeout);
        try
        {
            using var response = await httpClient.GetAsync(new Uri(TravelerCatalog, $"{locale}/avatar/{id}"),
                HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaxTravelerResponseBytes)
                return cached;
            await response.Content.LoadIntoBufferAsync(MaxTravelerResponseBytes, deadline.Token);
            byte[] data = await response.Content.ReadAsByteArrayAsync(deadline.Token);
            if (Parse(data) is not { } parsed) return cached;
            await TryCacheTravelerAsync(directory, cacheFile, data, cancellationToken);
            return parsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return cached;
        }

        TravelerCatalogPayload? Parse(byte[] data)
        {
            if (data.Length > MaxTravelerResponseBytes) return null;
            try
            {
                var catalog = JsonSerializer.Deserialize(data, TravelerJson.Default.TravelerCatalogEnvelope)?.Data;
                if (catalog is null || catalog.Id != id || catalog.Element != kit.ApiElement || catalog.Talent is null) return null;
                var ids = catalog.Talent.Values.OfType<TravelerTalent>()
                    .Where(item => item.Type is 0 or 1 or 2).Select(item => item.SkillId).ToArray();
                return ids.Distinct().Count() == ids.Length && ids.Contains(kit.NormalFor(avatarId)) &&
                    ids.Contains(kit.Skill) && ids.Contains(kit.Burst) ? catalog : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    private static async Task TryCacheTravelerAsync(string directory, string path, byte[] data, CancellationToken cancellationToken)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(temp, data, cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private sealed record TravelerKit(string Name, string ApiElement, int MaleNormal, int FemaleNormal,
        int Skill, int Burst, int FirstConstellation, int[] Passives)
    {
        public int NormalFor(int travelerId) => travelerId == TravelerMaleId ? MaleNormal : FemaleNormal;

        public bool Contains(int id) => id == MaleNormal || id == FemaleNormal || id == Skill || id == Burst || Passives.Contains(id);
    }

    private sealed record TravelerCatalogEnvelope(TravelerCatalogPayload? Data);
    private sealed record TravelerCatalogPayload(string? Id, string? Element, Dictionary<string, TravelerTalent?>? Talent,
        Dictionary<string, TravelerConstellation?>? Constellation);
    private sealed record TravelerTalent(int SkillId, int? Type, string? Name, string? Description, Dictionary<string, TravelerFactor?>? Promote);
    private sealed record TravelerFactor(string[]? Description, decimal[]? Params);
    private sealed record TravelerConstellation(int TalentId, string? Name, string? Description);

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, MaxDepth = 32)]
    [JsonSerializable(typeof(TravelerCatalogEnvelope))]
    private sealed partial class TravelerJson : JsonSerializerContext;
}
