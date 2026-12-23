// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

namespace FurinaChronicle.Tests.Presentation;

public sealed class PassportCredentialAndSTokenTests
{
    private const string SyntheticSToken = "synthetic-token-value";
    private const string SyntheticMid = "123456789012";
    private const string BoundUid = "100000001";

    [Fact]
    public void CredentialValidationMasksSensitiveValues()
    {
        Assert.Null(CredentialValidation.ValidateSToken(SyntheticSToken));
        Assert.Null(CredentialValidation.ValidateMid(SyntheticMid));
        Assert.Null(CredentialValidation.ValidateBoundUid(BoundUid));
        Assert.Contains("Enter an SToken", CredentialValidation.ValidateSToken(" "));
        Assert.Contains("digits only", CredentialValidation.ValidateMid("12ab"));
        Assert.Contains("9", CredentialValidation.ValidateBoundUid("123"));
        string masked = CredentialValidation.MaskMid(SyntheticMid);
        Assert.DoesNotContain(SyntheticMid, masked);
        Assert.Contains("****", masked);
    }

    [Fact]
    public async Task PassportStateListsSavesDeletesAndClearsWithoutSecretsInSnapshot()
    {
        var store = new FakeCredentialStore();
        var state = new PassportCredentialState(store);
        await state.EnterAsync();
        Assert.False(state.Snapshot.HasCredentials);

        PassportCredentialActionResult invalid = await state.SaveAsync(
            " ", SyntheticMid, BoundUid, null);
        Assert.False(invalid.Succeeded);
        Assert.Equal(0, store.SaveCallCount);

        PassportCredentialActionResult saved = await state.SaveAsync(
            SyntheticSToken, SyntheticMid, BoundUid, "测试凭据");
        Assert.True(saved.Succeeded);
        Assert.Equal(1, store.SaveCallCount);
        Assert.True(state.Snapshot.HasCredentials);
        Assert.NotNull(state.Snapshot.SelectedCredential);
        Assert.DoesNotContain(SyntheticSToken, state.Snapshot.Status);
        Assert.DoesNotContain(SyntheticMid, state.Snapshot.Status);
        Assert.DoesNotContain(SyntheticSToken, state.Snapshot.SelectedCredential!.MaskedMid);
        Assert.DoesNotContain(SyntheticMid, state.Snapshot.SelectedCredential!.MaskedMid);

        PassportCredentialActionResult deleted = await state.DeleteSelectedAsync();
        Assert.True(deleted.Succeeded);
        Assert.Equal(1, store.DeleteCallCount);
        Assert.Contains("Game records are still available", deleted.Message);
        Assert.False(state.Snapshot.HasCredentials);

        await state.ClearAsync();
        Assert.Equal(1, store.ClearCallCount);
    }

    [Fact]
    public async Task PassportStateSurfacesCorruptStoreWarningAndSafeErrors()
    {
        var store = new FakeCredentialStore
        {
            LoadWarning = "本机隔离宿主凭据文件无法解密或已损坏；已按空列表退化，未删除档案。",
            ListError = new UnauthorizedAccessException("C:\\secret\\credentials.bin")
        };
        var state = new PassportCredentialState(store);

        await state.EnterAsync();

        Assert.Equal(store.LoadWarning, state.Snapshot.LoadWarning);
        Assert.NotNull(state.Snapshot.Error);
        Assert.DoesNotContain("C:\\", state.Snapshot.Error);
        Assert.DoesNotContain("secret", state.Snapshot.Error);
    }

    [Fact]
    public async Task PlanFailsWithoutCredentialOrMatchingUidWithoutCallingRefresh()
    {
        var executor = new FakeExecutor();
        var account = Account();
        var coordinator = new GachaSTokenRefreshCoordinator(
            new FakeCredentialStore(),
            new FakeAccountRepository(account),
            executor);

        GachaSTokenRefreshPlanResult noCredential = await coordinator.PlanAsync(account.Id);
        Assert.False(noCredential.Succeeded);
        Assert.Contains("Save credentials", noCredential.FailureMessage);
        Assert.Equal(0, executor.CallCount);

        var mismatchedStore = new FakeCredentialStore();
        mismatchedStore.Add(BoundUid: "999999999");
        var mismatch = new GachaSTokenRefreshCoordinator(
            mismatchedStore,
            new FakeAccountRepository(account),
            executor);
        GachaSTokenRefreshPlanResult mismatchResult = await mismatch.PlanAsync(account.Id);
        Assert.False(mismatchResult.Succeeded);
        Assert.Contains("No local credentials are linked", mismatchResult.FailureMessage);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task PlanUsesVerifiedRoleAndSkipsCredentialsWithoutSTokenCapability()
    {
        var store = new FakeCredentialStore();
        store.Add();
        store.Entries[0] = store.Entries[0] with { CanRefreshGacha = false };
        store.Add(BoundUid: "");
        store.Entries[1] = store.Entries[1] with { RoleUids = [BoundUid] };
        var account = Account();
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(account), new FakeExecutor());

        GachaSTokenRefreshPlanResult result = await coordinator.PlanAsync(account.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(store.Entries[1].Id, result.Plan!.PassportAccountId);
    }

    [Fact]
    public async Task PlanFreezesFullModeAndExecuteUsesSnapshot()
    {
        var store = new FakeCredentialStore();
        store.Add();
        var account = Account();
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(account), executor);

        GachaSTokenRefreshPlanResult planned = await coordinator.PlanAsync(account.Id);
        Assert.True(planned.Succeeded);
        Assert.Equal(GachaImportMode.Full, planned.Plan!.Mode);
        Assert.Equal(account.Id, planned.Plan.TargetAccount.Id);
        Assert.DoesNotContain(SyntheticSToken, planned.Plan.ConfirmationText);

        GachaSTokenRefreshOutcome outcome = await coordinator.ExecuteAsync(planned.Plan);

        Assert.True(outcome.Succeeded);
        Assert.Equal(1, executor.CallCount);
        Assert.Equal(GachaRefreshSource.SToken, executor.LastRequest!.Source);
        Assert.Equal(GachaImportMode.Full, executor.LastRequest.Mode);
        Assert.Equal(account.Id, executor.LastRequest.GameAccount.Id);
        Assert.Contains("inserted 1", outcome.Message);
    }

    [Fact]
    public async Task InvalidCredentialMarksStoreUnusableWithoutLeakingValues()
    {
        var store = new FakeCredentialStore();
        store.Add();
        var account = Account();
        var executor = new FakeExecutor
        {
            Error = new InvalidOperationException("genAuthKey failed (123): synthetic body")
        };
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(account), executor);
        GachaSTokenRefreshPlanResult planned = await coordinator.PlanAsync(account.Id);

        GachaSTokenRefreshOutcome outcome =
            await coordinator.ExecuteAsync(planned.Plan!);

        Assert.False(outcome.Succeeded);
        Assert.Contains("expired", outcome.Message);
        Assert.DoesNotContain(SyntheticSToken, outcome.Message);
        Assert.DoesNotContain(SyntheticMid, outcome.Message);
        Assert.Equal(1, store.MarkUnusableCallCount);
        Assert.False(store.LastWasUnusable);
    }

    [Fact]
    public async Task NetworkFailureIsReportedWithoutMarkingCredentialInvalid()
    {
        var store = new FakeCredentialStore();
        store.Add();
        var account = Account();
        var executor = new FakeExecutor { Error = new HttpRequestException("offline") };
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(account), executor);
        GachaSTokenRefreshPlanResult planned = await coordinator.PlanAsync(account.Id);

        GachaSTokenRefreshOutcome outcome =
            await coordinator.ExecuteAsync(planned.Plan!);

        Assert.False(outcome.Succeeded);
        Assert.Contains("connection", outcome.Message);
        Assert.Equal(0, store.MarkUnusableCallCount);
    }

    [Fact]
    public async Task MissingCredentialAtExecuteTimeDoesNotCallRefresh()
    {
        var store = new FakeCredentialStore();
        store.Add();
        var account = Account();
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(account), executor);
        GachaSTokenRefreshPlanResult planned = await coordinator.PlanAsync(account.Id);
        await store.DeleteAsync(store.Entries[0].Id);

        GachaSTokenRefreshOutcome outcome =
            await coordinator.ExecuteAsync(planned.Plan!);

        Assert.False(outcome.Succeeded);
        Assert.Contains("refresh did not start", outcome.Message);
        Assert.Equal(0, executor.CallCount);
    }

    private static GameAccount Account() => new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        BoundUid,
        GameServerRegion.ChinaOfficial,
        "测试账号",
        false,
        DateTimeOffset.Now.AddDays(-1),
        DateTimeOffset.Now);

    private sealed class FakeCredentialStore : IIsolatedCredentialStore
    {
        public List<IsolatedCredentialSummary> Entries { get; } = [];
        public string? LoadWarning { get; set; }
        public Exception? ListError { get; set; }
        public Exception? MarkUsableError { get; set; }
        public int SaveCallCount { get; private set; }
        public int DeleteCallCount { get; private set; }
        public int ClearCallCount { get; private set; }
        public int MarkUnusableCallCount { get; private set; }
        public bool LastWasUnusable { get; private set; } = true;

        public void Add(string BoundUid = PassportCredentialAndSTokenTests.BoundUid)
        {
            Entries.Add(new IsolatedCredentialSummary(
                Guid.NewGuid(),
                "测试凭据",
                CredentialValidation.MaskMid(SyntheticMid),
                BoundUid,
                DateTimeOffset.Now,
                true,
                null));
        }

        public Task<IReadOnlyList<IsolatedCredentialSummary>> ListAsync(
            CancellationToken cancellationToken = default)
        {
            if (ListError is not null)
            {
                return Task.FromException<IReadOnlyList<IsolatedCredentialSummary>>(ListError);
            }

            return Task.FromResult<IReadOnlyList<IsolatedCredentialSummary>>(
                Entries.ToArray());
        }

        public Task<Guid> SaveAsync(
            string sToken,
            string mid,
            string boundRoleUid,
            string? label,
            CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            Guid id = Guid.NewGuid();
            Entries.Add(new IsolatedCredentialSummary(
                id,
                label,
                CredentialValidation.MaskMid(mid),
                boundRoleUid,
                DateTimeOffset.Now,
                true,
                null));
            return Task.FromResult(id);
        }

        public Task DeleteAsync(Guid accountId, CancellationToken cancellationToken = default)
        {
            DeleteCallCount++;
            Entries.RemoveAll(item => item.Id == accountId);
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            ClearCallCount++;
            Entries.Clear();
            return Task.CompletedTask;
        }

        public Task MarkUnusableAsync(
            Guid accountId,
            string safeReason,
            CancellationToken cancellationToken = default)
        {
            MarkUnusableCallCount++;
            LastWasUnusable = false;
            Entries.RemoveAll(item => item.Id == accountId);
            Entries.Add(new IsolatedCredentialSummary(
                accountId,
                "测试凭据",
                CredentialValidation.MaskMid(SyntheticMid),
                BoundUid,
                DateTimeOffset.Now,
                false,
                safeReason));
            return Task.CompletedTask;
        }

        public Task MarkUsableAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            MarkUsableError is null ? Task.CompletedTask : Task.FromException(MarkUsableError);
    }

    private sealed class FakeAccountRepository(GameAccount account) : IGameAccountRepository
    {
        public Task<GameAccount?> GetByIdAsync(
            Guid gameAcountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GameAccount?>(gameAcountId == account.Id ? account : null);

        public Task<IReadOnlyList<GameAccount>> GetByArchiveIdAsync(
            Guid archiveId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameAccount>>([account]);

        public Task<GameAccount?> GetByArchiveIdAndNaturalIdentityAsync(
            Guid archiveId,
            GameRoleNaturalIdentity naturalIdentity,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GameAccount?>(null);

        public Task<GameRoleIdentity?> GetRoleIdentityByNaturalIdentityAsync(
            GameRoleNaturalIdentity naturalIdentity,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GameRoleIdentity?>(null);

        public Task<GameRoleIdentity?> GetRoleIdentityByIdAsync(
            GameRoleIdentityId roleIdentityId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GameRoleIdentity?>(null);

        public Task<IReadOnlyList<GameAccount>> GetUnresolvedAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameAccount>>([]);

        public Task AddAsync(
            GameAccount account,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateAsync(
            GameAccount account,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Theory]
    [InlineData(GachaImportMode.Incremental)]
    [InlineData(GachaImportMode.Full)]
    public async Task ExplicitModeIsFrozenAndProgressReachesExecutor(GachaImportMode mode)
    {
        var store = new FakeCredentialStore();
        store.Add();
        var account = Account();
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(store, new FakeAccountRepository(account), executor);
        var plan = (await coordinator.PlanAsync(account.Id, mode)).Plan!;
        var progress = new CaptureProgress();
        Assert.Equal(mode, plan.Mode);
        Assert.True((await coordinator.ExecuteAsync(plan, progress)).Succeeded);
        Assert.Equal(mode, executor.LastRequest!.Mode);
        Assert.Same(progress, executor.LastProgress);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CredentialStatusFailureAfterCommitPreservesSuccessfulResult(bool cancellation)
    {
        var store = new FakeCredentialStore
        {
            MarkUsableError = cancellation
                ? new OperationCanceledException("synthetic status failure")
                : new IOException("synthetic status failure"),
        };
        store.Add();
        var account = Account();
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(store, new FakeAccountRepository(account), executor);
        var plan = (await coordinator.PlanAsync(account.Id, GachaImportMode.Incremental)).Plan!;
        var outcome = await coordinator.ExecuteAsync(plan);
        Assert.True(outcome.Succeeded);
        Assert.NotNull(outcome.Result);
        Assert.Equal(1, outcome.Result.InsertedCount);
        Assert.Equal(1, executor.CallCount);
        Assert.Contains("Gacha records were saved", outcome.Message);
        Assert.DoesNotContain("synthetic status failure", outcome.Message);
        Assert.Equal(0, store.MarkUnusableCallCount);
    }

    [Fact]
    public async Task ExplicitPassportAndRoleSelectOnlyTheirCopyAndNeverFallBackToSameUid()
    {
        await using var c = FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite.SqliteRepositoryTestContext.Create();
        var create = new CreatePlayerArchive(c.Archives);
        var add = new AddGameAccount(c.Archives, c.Accounts);
        var archive = await create.ExecuteAsync("目标档案");
        var other = await create.ExecuteAsync("另一档案");
        await add.ExecuteAsync(other.Id, BoundUid, GameServerRegion.ChinaOfficial, null);
        await add.ExecuteAsync(archive.Id, "100000002", GameServerRegion.ChinaOfficial, null);
        var target = await add.ExecuteAsync(archive.Id, BoundUid, GameServerRegion.ChinaOfficial, null);
        var store = new FakeCredentialStore();
        store.Add();
        store.Add();
        var chosen = store.Entries[1].Id;
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(store, c.Accounts, executor,
            new PrepareGachaRefreshTarget(c.Archives, c.Accounts, TimeProvider.System));

        Assert.False((await coordinator.PlanAsync(target.Id, GachaImportMode.Incremental)).Succeeded);
        Assert.Equal(2, (await coordinator.GetRoleChoicesAsync()).Count);
        var plan = (await coordinator.PlanRoleAsync(chosen, BoundUid, archive.Id, GachaImportMode.Incremental)).Plan!;
        Assert.Equal(target.Id, plan.TargetAccount.Id);
        Assert.False(plan.RequiresConfirmation);
        Assert.True((await coordinator.PlanRoleAsync(chosen, BoundUid, archive.Id, GachaImportMode.Full)).Plan!.RequiresConfirmation);
        Assert.True((await coordinator.ExecuteAsync(plan)).Succeeded);
        Assert.Equal(chosen, executor.LastRequest!.PassportAccountId);
        Assert.Equal(target.Id, executor.LastRequest.GameAccount.Id);

        store.Entries[1] = store.Entries[1] with { Roles = [] };
        Assert.False((await coordinator.ExecuteAsync(plan)).Succeeded);
        Assert.False((await coordinator.PlanRoleAsync(chosen, BoundUid, archive.Id, GachaImportMode.Incremental)).Succeeded);
        Assert.Equal(1, executor.CallCount);
    }

    [Fact]
    public async Task VerifiedGenshinRoleTakesPrecedenceOverOldUidsAndRejectsMismatchedServers()
    {
        var store = new FakeCredentialStore();
        store.Add();
        store.Entries[0] = store.Entries[0] with
        {
            Roles =
            [
                new("hk4e_cn", "cn_qd01", "500000001", "合成角色", 55, "哔哩哔哩"),
                new("hk4e_cn", "cn_qd01", BoundUid, "服区不匹配", 55, "哔哩哔哩"),
                new("hkrpg_cn", "cn_gf01", BoundUid, "游戏不匹配", 55, "星穹铁道"),
            ],
        };
        var coordinator = new GachaSTokenRefreshCoordinator(
            store, new FakeAccountRepository(Account()), new FakeExecutor());
        Assert.Equal("500000001", Assert.Single(await coordinator.GetRoleChoicesAsync()).Uid);
        store.Entries[0] = store.Entries[0] with { Roles = [] };
        Assert.Empty(await coordinator.GetRoleChoicesAsync());
    }

    [Fact]
    public async Task FirstRefreshInExistingArchiveNeedsNoExtraPromptOrEarlyParentWrite()
    {
        await using var c = FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite.SqliteRepositoryTestContext.Create();
        var archive = await new CreatePlayerArchive(c.Archives).ExecuteAsync("目标档案");
        var store = new FakeCredentialStore();
        store.Add();
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(store, c.Accounts, executor,
            new PrepareGachaRefreshTarget(c.Archives, c.Accounts, TimeProvider.System));
        var role = Assert.Single(await coordinator.GetRoleChoicesAsync());
        var plan = (await coordinator.PlanRoleAsync(role.PassportAccountId, role.Uid, archive.Id,
            GachaImportMode.Incremental)).Plan!;
        Assert.False(plan.RequiresConfirmation);
        Assert.Null(plan.TargetPreparation!.ArchiveToCreate);
        Assert.Equal(archive.Id, plan.TargetPreparation.AccountToCreate!.PlayerArchiveId);
        var full = await coordinator.PlanRoleAsync(role.PassportAccountId, role.Uid, archive.Id, GachaImportMode.Full);
        Assert.True(full.Plan!.RequiresConfirmation);
        Assert.Empty(await c.Accounts.GetByArchiveIdAsync(archive.Id));
        var unresolved = FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite.SqliteRepositoryTestContext
            .CreateAccount(archive.Id, BoundUid, GameServerRegion.ChinaOfficial, isPlaceholder: true);
        await c.Accounts.AddAsync(unresolved);
        var retry = await coordinator.PlanRoleAsync(role.PassportAccountId, role.Uid, archive.Id, GachaImportMode.Incremental);
        Assert.False(retry.Succeeded);
        Assert.Contains("unresolved identity", retry.FailureMessage);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task RoleSelectionPreparesParentsWithoutWritingAndPassesThemToExistingExecutor()
    {
        await using var c = FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite.SqliteRepositoryTestContext.Create();
        var store = new FakeCredentialStore();
        store.Add();
        store.Add(BoundUid: "bad-uid");
        store.Entries[0] = store.Entries[0] with { RoleUids = [BoundUid, BoundUid, "500000001", "800000001"] };
        var executor = new FakeExecutor();
        var coordinator = new GachaSTokenRefreshCoordinator(store, c.Accounts, executor,
            new PrepareGachaRefreshTarget(c.Archives, c.Accounts, TimeProvider.System));
        var roles = await coordinator.GetRoleChoicesAsync();
        Assert.Equal(2, roles.Count);
        var choice = Assert.Single(roles, role => role.Uid == BoundUid);
        var plan = (await coordinator.PlanRoleAsync(choice.PassportAccountId, choice.Uid, null,
            GachaImportMode.Incremental)).Plan!;
        Assert.Empty(await c.Archives.GetAllAsync());
        Assert.True(plan.RequiresConfirmation);
        Assert.Contains("cannot be undone as a batch", plan.ConfirmationText);
        Assert.NotNull(plan.TargetPreparation!.ArchiveToCreate);
        Assert.NotNull(plan.TargetPreparation.AccountToCreate);
        var outcome = await coordinator.ExecuteAsync(plan);
        Assert.True(outcome.Succeeded);
        Assert.Same(plan.TargetPreparation.ArchiveToCreate, executor.LastRequest!.ArchiveToCreate);
        Assert.Same(plan.TargetPreparation.AccountToCreate, executor.LastRequest.AccountToCreate);
        Assert.Equal(GachaImportMode.Incremental, executor.LastRequest.Mode);
        // This executor is a port spy, not persistence evidence.
        Assert.Empty(await c.Archives.GetAllAsync());
        await store.DeleteAsync(choice.PassportAccountId);
        Assert.False((await coordinator.ExecuteAsync(plan)).Succeeded);
        Assert.Equal(1, executor.CallCount);
    }

    private sealed class CaptureProgress : IProgress<GachaRefreshProgress>
    {
        public void Report(GachaRefreshProgress value) { }
    }

    private sealed class FakeExecutor : IGachaSTokenRefreshExecutor
    {
        public Exception? Error { get; set; }
        public int CallCount { get; private set; }
        public GachaRefreshRequest? LastRequest { get; private set; }
        public IProgress<GachaRefreshProgress>? LastProgress { get; private set; }

        public Task<GachaRefreshResult> ExecuteAsync(
            GachaRefreshRequest request,
            IProgress<GachaRefreshProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastRequest = request;
            LastProgress = progress;
            if (Error is not null) return Task.FromException<GachaRefreshResult>(Error);
            return Task.FromResult(new GachaRefreshResult(1, 1, 0, 0, 1, 0));
        }
    }
}
