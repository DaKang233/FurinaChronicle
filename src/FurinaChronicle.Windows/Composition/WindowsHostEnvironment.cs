// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Gacha.Importing;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Infrastructure.Gacha.Portable;
using FurinaChronicle.Infrastructure.Gacha.Refreshing;
using FurinaChronicle.Infrastructure.Gacha.Uigf.Compatibility;
using FurinaChronicle.Infrastructure.Gacha.Uigf.V4_2;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Windows.Composition;

// The shared WinUI data environment. Production mode opens the same furinachronicle.db3 file as
// the MAUI Windows host and never seeds synthetic rows; isolated mode keeps the UI-1 synthetic
// fixture for tests/verification. The composition root owns the shared production lease.
public sealed class WindowsHostEnvironment : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly FileGachaItemIconCache gachaIconCache;
    private readonly FileGachaBannerImageCache gachaBannerCache;
    private readonly MiHoYoGachaLogClient gachaLogClient;
    private readonly TeyvatHelperUigfClient teyvatHelperClient;
    private bool initialized;

    public WindowsHostEnvironment(WindowsPaths paths, SqliteDatabaseSession databaseSession, FurinaChronicle.Services.Ai.IAiConversationCopyCoordinator? copies = null)
    {
        RootDirectory = paths.DataRoot;
        DatabasePath = paths.DatabasePath;
        MetadataDirectory = paths.MetadataDirectory;
        ImageCacheDirectory = paths.ImageCacheDirectory;
        TemporaryDirectory = paths.TemporaryDirectory;
        IsSynthetic = paths.IsIsolated;
        Database = new(new SqliteDatabaseOptions(DatabasePath), paths.IsProduction ? databaseSession : null);
        Archives = new(Database);
        Accounts = new(Database);
        Records = new(Database);
        Changes = copies is null ? new(Database) : new(Database, null, copies);
        var uigfReader = new UigfCompatibleGachaReader(
            new UigfV42GachaReader(),
            new EmbeddedGachaLocalizationSource(),
            TimeProvider.System);
        GachaImportReader = uigfReader;
        GachaImporter = new ImportUigfGachaRecords(
            uigfReader,
            new EmptyGachaItemMetadataProvider(),
            Archives,
            Accounts,
            new CommitGachaRecords(Changes));
        PortableLimits = new GachaPortableLimits();
        PortableInputStager = new FileGachaPortableInputStager(
            PortableStagingDirectory,
            PortableLimits);
        PortableIndexFactory = new GachaPortableIndexedPackageFactory(
            PortableStagingDirectory,
            PortableLimits);
        PortablePlanner = new PlanGachaPortableImport(
            Archives,
            Accounts,
            Records,
            TimeProvider.System);
        PortableExport = new GachaPortableExportFileService(
            new SqliteGachaPortableExportSnapshotFactory(
                Database,
                new SqliteDatabaseOptions(DatabasePath),
                TimeProvider.System),
            new GachaPortablePackageWriter(PortableLimits));
        GachaHistory = new ManageGachaHistory(Changes);
        gachaIconCache = new FileGachaItemIconCache(
            new GachaItemIconCacheOptions(Path.Combine(ImageCacheDirectory, "gacha-item-icons")),
            TimeProvider.System);
        gachaBannerCache = new FileGachaBannerImageCache(
            new GachaBannerImageCacheOptions(Path.Combine(ImageCacheDirectory, "gacha-banner-images")),
            TimeProvider.System);
        gachaLogClient = new MiHoYoGachaLogClient();
        IGachaLogClient refreshClient = gachaLogClient;
#if DEBUG
        if (IsSynthetic) refreshClient = SyntheticGachaRefreshClient.TryCreate() ?? refreshClient;
#endif
        WindowsCacheUrlProvider = new WindowsGachaCacheUrlProvider();
        GachaRefresher = new RefreshGachaRecords(
            Records,
            new CommitGachaRecords(Changes),
            new IsolatedPassportAccountStore(),
            new UnavailableSTokenUrlProvider(),
            WindowsCacheUrlProvider,
            refreshClient,
            new EmptyGachaItemMetadataProvider());
        teyvatHelperClient = new TeyvatHelperUigfClient();
        TeyvatHelperImport = new TeyvatHelperUigfImportSource(
            new IsolatedPassportAccountStore(),
            new IsolatedPassportSelectionStore(),
            new UnavailableSTokenUrlProvider(),
            teyvatHelperClient);
    }

    public string RootDirectory { get; }

    public string DatabasePath { get; }

    public string MetadataDirectory { get; }

    public string ImageCacheDirectory { get; }

    public string TemporaryDirectory { get; }

    public bool IsSynthetic { get; }

    public FurinaDatabase Database { get; }

    public SqlitePlayerArchiveRepository Archives { get; }

    public SqliteGameAccountRepository Accounts { get; }

    public SqliteGachaRecordRepository Records { get; }

    public SqliteGachaAtomicChangeStore Changes { get; }

    public IGachaImportReader GachaImportReader { get; }

    public ImportUigfGachaRecords GachaImporter { get; }

    public string PortableStagingDirectory => Path.Combine(TemporaryDirectory, "portable");

    public GachaPortableLimits PortableLimits { get; }

    public IGachaPortableInputStager PortableInputStager { get; }

    public IGachaPortableIndexedPackageFactory PortableIndexFactory { get; }

    public PlanGachaPortableImport PortablePlanner { get; }

    public IGachaPortableImportApplier PortableApplier => Changes;

    public IGachaPortableExportFileService PortableExport { get; }

    public ManageGachaHistory GachaHistory { get; }

    public FileGachaItemIconCache GachaIconCache => gachaIconCache;

    public FileGachaBannerImageCache GachaBannerCache => gachaBannerCache;

    public RefreshGachaRecords GachaRefresher { get; }

    public WindowsGachaCacheUrlProvider WindowsCacheUrlProvider { get; }

    public TeyvatHelperUigfImportSource TeyvatHelperImport { get; }

    internal ITeyvatHelperUigfClient TeyvatClient => teyvatHelperClient;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (initialized) return;
            foreach (string path in new[] { MetadataDirectory, ImageCacheDirectory, TemporaryDirectory })
            {
                Directory.CreateDirectory(path);
            }

            await Database.InitializeAsync(cancellationToken).ConfigureAwait(false);
            if (IsSynthetic) await SeedAsync(cancellationToken).ConfigureAwait(false);
            initialized = true;
        }
        finally
        {
            gate.Release();
        }
    }

    public string? GetCachedIconPath(string? resourceKey) =>
        gachaIconCache.GetCachedPath(GachaGame.GenshinImpact, resourceKey);

    private async Task SeedAsync(CancellationToken token)
    {
        var create = new CreatePlayerArchive(Archives);
        var add = new AddGameAccount(Archives, Accounts);
        foreach ((string name, int scenario) in new[]
        {
            ("01 合成档案", 0), ("02 同 UID 独立副本", 1), ("03 空档案", 2)
        })
        {
            PlayerArchive archive = (await Archives.GetAllAsync(token).ConfigureAwait(false))
                .FirstOrDefault(a => a.Name == name) ??
                await create.ExecuteAsync(name, token).ConfigureAwait(false);
            if (scenario == 2) continue;
            int accountCount = scenario == 0 ? 3 : 1;
            for (int accountIndex = 0; accountIndex < accountCount; accountIndex++)
            {
                string uid = $"10000000{accountIndex + 1}";
                string label = accountIndex switch
                {
                    0 => "A 合成账号",
                    1 => "B 合成账号",
                    _ => "C 空账号"
                };
                GameAccount account = (await Accounts.GetByArchiveIdAsync(
                        archive.Id, token).ConfigureAwait(false))
                    .FirstOrDefault(a => a.Uid == uid) ??
                    await add.ExecuteAsync(
                        archive.Id,
                        uid,
                        GameServerRegion.ChinaOfficial,
                        label,
                        token).ConfigureAwait(false);
                if (scenario == 0 && accountIndex == 0)
                {
                    var diary = new SqliteTravelersDiaryStore(Database);
                    if ((await diary.ReadAsync(account.Id, token).ConfigureAwait(false)).Count == 0)
                    {
                        await diary.SaveAsync(archive.Id, account.Id, [DiarySample.Create()], token).ConfigureAwait(false);
                    }
                }
                int count = scenario == 1 ? 3 : accountIndex switch
                {
                    0 => 61,
                    1 => 7,
                    _ => 0
                };
                if (count == 0) continue;
                DateTimeOffset time = new(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(8));
                GachaRecord[] records = Enumerable.Range(1, count).Select(i => new GachaRecord(
                    account.Id,
                    (100000 + i).ToString(),
                    $"合成物品 {scenario}-{accountIndex}-{i:00}",
                    i % 10 == 0 ? 5 : i % 3 == 0 ? 4 : 3,
                    time.AddMinutes(i))
                {
                    ItemId = $"demo{i % 4}",
                    ItemType = i % 10 == 0 ? "角色" : "武器",
                    GachaType = "301",
                    UigfGachaType = "301",
                    Provenance = i % 2 == 0
                        ? new(DataOrigin.UserEntered)
                        : RecordProvenance.Unknown
                }).ToArray();
                if (scenario == 0 && accountIndex == 0 &&
                    Environment.GetEnvironmentVariable("FURINA_UI1_GACHA_SCENARIO") == "ode")
                {
                    records = [.. records, .. SyntheticOdes(account.Id, time)];
                }
                var committer = new CommitGachaRecords(Changes);
                CommitGachaRecordsResult result = await committer.ExecuteAsync(new(
                    new OperationId(Guid.NewGuid()),
                    DataChangeOperationKind.Import,
                    DataOrigin.UserEntered,
                    "UI-1 synthetic fixture",
                    time,
                    time,
                    records,
                    GachaRecordConflictPolicy.PreserveExisting,
                    true,
                    CaptureUndo: false), token).ConfigureAwait(false);
                if (result.Status is not (ChangeExecutionStatus.Applied or ChangeExecutionStatus.NoOp))
                {
                    throw new InvalidOperationException("UI-1 synthetic initialization failed.");
                }
            }
        }
    }

    // Called only by the isolated UI-1 host. IDs deliberately overlap the prayer fixture.
    private static IEnumerable<GachaRecord> SyntheticOdes(Guid accountId, DateTimeOffset time)
    {
        int[] ranks = [2, 2, 4, 3, 4, 2, 2, 3, 3, 4, 3, 5, 4, 5, 3];
        for (int i = 0; i < ranks.Length; i++)
        {
            string pool = i < 7 ? "1000" : i < 11 ? "20011" : "20021";
            string item = i < 7 ? "常驻" : "活动";
            yield return new GachaRecord(accountId, GachaSystems.RecordId(GachaSystem.Ode, (100001 + i).ToString()),
                $"合成{item}套装 {i + 1:00}", ranks[i], time.AddMinutes(i + 1))
            {
                ItemId = (900001 + i).ToString(),
                ItemType = "套装",
                GachaType = pool,
                UigfGachaType = GachaSystems.NormalizeType(pool),
                ScheduleId = i < 7 ? "0" : i < 11 ? "1" : "2",
                IsUp = ranks[i] == 5 ? 1 : 0,
                Provenance = new(DataOrigin.UserEntered)
            };
        }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            gachaIconCache.Dispose();
            gachaBannerCache.Dispose();
            gachaLogClient.Dispose();
            teyvatHelperClient.Dispose();
            await Database.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed class IsolatedPassportAccountStore : IPassportAccountStore
    {
        public Task<IReadOnlyList<PassportAccount>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PassportAccount>>([]);

        public Task<PassportAccount?> GetByIdAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PassportAccount?>(null);

        public Task SaveAsync(
            PassportAccount account,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Passport accounts are not stored in this environment.");

        public Task<bool> TrySaveIfUnchangedAsync(
            PassportAccount original,
            PassportAccount updated,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Passport accounts are not stored in this environment.");

        public Task DeleteAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Passport accounts are not stored in this environment.");
    }

    private sealed class IsolatedPassportSelectionStore : IPassportSelectionStore
    {
        public Task<PassportSelection?> LoadAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PassportSelection?>(null);

        public Task SaveAsync(
            PassportSelection selection,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Passport role selections are not stored in this environment.");

        public Task ClearAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Passport role selections are not stored in this environment.");
    }

    private sealed class UnavailableSTokenUrlProvider : ISTokenGachaUrlProvider
    {
        public Task<Uri> CreateAsync(
            PassportAccount passportAccount,
            GameAccount gameAccount,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "SToken refresh is not available in this environment.");
    }
}
