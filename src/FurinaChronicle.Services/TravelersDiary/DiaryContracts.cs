// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Archives;

namespace FurinaChronicle.Services.TravelersDiary;

public enum DiaryStatus
{
    Received, AuthenticationRequired, UnsupportedRealm, RoleNotBound, TargetUnavailable,
    NetworkError, RateLimited, InvalidResponse, NoData, Incomplete, ProviderError, Saved
}

public sealed record DiaryFetchResult(
    DiaryStatus Status, IReadOnlyList<DiaryMonth>? Months = null, int? ProviderCode = null);

public interface ITravelersDiarySource
{
    Task<DiaryFetchResult> FetchAsync(PassportAccount passport, GameRoleNaturalIdentity role,
        CancellationToken cancellationToken = default);
}

public interface ITravelersDiaryStore
{
    Task<IReadOnlyList<DiaryMonth>> ReadAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task SaveAsync(Guid archiveId, Guid accountId, IReadOnlyList<DiaryMonth> months,
        CancellationToken cancellationToken = default, GameRoleNaturalIdentity? expectedRole = null,
        PreparedCollectionTarget? target = null);
}
