// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Transient read model. It never saves facts, credentials, URLs or account identifiers.
public sealed class GachaRefreshDisplayState : INotifyPropertyChanged
{
    private readonly ObservableCollection<GachaRefreshDisplayItem> items = [];
    private readonly Dictionary<string, GachaRefreshDisplayItem> byItem = new(StringComparer.Ordinal);
    private readonly HashSet<string> seenRecords = new(StringComparer.Ordinal);
    private readonly Func<string?, string?> cachedIconPath;
    private readonly GachaDisplayNames? names;
    private int anonymousRecord;
    private int fetchedRecords;
    private long itemCount;

    public GachaRefreshDisplayState(string title, Func<string?, string?>? cachedIconPath = null,
        GachaDisplayNames? names = null)
    {
        Title = title;
        this.names = names;
        this.cachedIconPath = cachedIconPath ?? (_ => null);
        Items = new(items);
    }

    public string Title { get; private set; }
    public string CurrentPool { get; private set; } = AppLanguage.Text("Preparing");
    public string Detail { get; private set; } = AppLanguage.Text("Checking the account and refresh source…");
    public bool IsRunning { get; private set; } = true;
    public bool Succeeded { get; private set; }
    public int FetchedRecords => fetchedRecords;
    public long ItemCount => itemCount;
    public string Totals => AppLanguage.Format($"Fetched {fetchedRecords} records · {itemCount} items · {items.Count} unique");
    public ReadOnlyObservableCollection<GachaRefreshDisplayItem> Items { get; }
    public event PropertyChangedEventHandler? PropertyChanged;

    // Called on the host's UI dispatcher. Received pages contain only the current request's items;
    // fetching is provisional until the atomic refresh returns successfully.
    public void Apply(GachaRefreshProgress progress)
    {
        if (!IsRunning || progress.Page < 0 || progress.FetchedCount < 0) return;
        fetchedRecords = Math.Max(fetchedRecords, progress.FetchedCount);
        if (progress.Stage == GachaRefreshProgressStage.Saving)
        {
            CurrentPool = AppLanguage.Text("Saving");
            Detail = AppLanguage.Format($"Saving {fetchedRecords} fetched gacha records…");
        }
        else
        {
            CurrentPool = AppLanguage.Format($"Fetching {PoolName(progress.GachaType)}");
            Detail = progress.Stage == GachaRefreshProgressStage.RequestingPage
                ? AppLanguage.Format($"Requesting page {progress.Page}")
                : AppLanguage.Format($"Fetched page {progress.Page}");
            if (progress.Stage == GachaRefreshProgressStage.PageReceived)
                foreach (var record in progress.Records) Add(record);
        }
        Changed();
    }

    public void Complete(bool succeeded, GachaRefreshResult? result)
    {
        if (!IsRunning) return;
        IsRunning = false;
        Succeeded = succeeded;
        Title = succeeded ? AppLanguage.Text("Gacha refresh completed") : AppLanguage.Text("Gacha refresh did not complete");
        CurrentPool = succeeded ? AppLanguage.Text("Done") : AppLanguage.Text("Close to view the notification.");
        Detail = succeeded && result is not null
            ? AppLanguage.Format($"Fetched {result.FetchedCount} · Added {result.InsertedCount} · Corrected {result.UpdatedCount} · Duplicates {result.DuplicateCount} · Skipped previously deleted {result.SuppressedCount}")
            : AppLanguage.Text("Preview only. Saving these records has not been confirmed.");
        Changed();
    }

    private void Add(GachaRemoteRecord record)
    {
        string recordKey = string.IsNullOrWhiteSpace(record.ExternalRecordId)
            ? $"anonymous:{++anonymousRecord}" : record.ExternalRecordId;
        if (!seenRecords.Add(recordKey)) return;
        string? itemId = string.IsNullOrWhiteSpace(record.ItemId) ? null : record.ItemId.Trim();
        // Unresolved items remain separate records; a display name cannot establish identity.
        string key = itemId is null ? $"record:{recordKey}" : $"id:{itemId}";
        int count = Math.Max(1, record.Count);
        itemCount += count;
        if (byItem.TryGetValue(key, out var existing))
        {
            existing.Add(count);
            return;
        }
        var game = record.System.GetMetadataGame();
        var item = new GachaRefreshDisplayItem(
            names?.Resolve(game, itemId, record.ItemName, record.ReportedLanguage) ?? record.ItemName,
            record.RankType, new(itemId, cachedIconPath(itemId)) { Game = game }, count);
        byItem.Add(key, item);
        items.Add(item);
    }

    private static string PoolName(string type)
    {
        var group = GachaPoolGroupResolver.FromType(type);
        return group == GachaPoolGroup.Unknown ? AppLanguage.Text("Other banners") : GachaPoolLabels.DisplayName(group);
    }

    private void Changed() => PropertyChanged?.Invoke(this, new(string.Empty));
}

public sealed class GachaRefreshDisplayItem : INotifyPropertyChanged
{
    public GachaRefreshDisplayItem(string? name, int? rarity, GachaImageReference image, int count)
    {
        Name = string.IsNullOrWhiteSpace(name) ? AppLanguage.Text("Unknown item") : name.Trim();
        Rarity = rarity;
        Image = image;
        Count = Math.Max(1, count);
    }
    public string Name { get; }
    public int? Rarity { get; }
    public GachaImageReference Image { get; }
    public long Count { get; private set; }
    public bool HasCount => true;
    public string Subtitle => string.Empty;
    public string CountText => Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Add(int count)
    {
        Count += count;
        PropertyChanged?.Invoke(this, new(nameof(CountText)));
    }
}
