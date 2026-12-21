// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.Archives.Portable;

// Shared constraints for account-owned NDJSON datasets.
internal static class ArchiveAccountLines
{
    internal readonly record struct Owner(Guid Archive, Guid Role);

    internal static Dictionary<Guid, Owner> Owners(ArchiveCatalog catalog)
    {
        var roles = catalog.RoleIdentities.ToDictionary(x => x.RoleIdentityReference);
        var owners = new Dictionary<Guid, Owner>();
        foreach (var archive in catalog.Archives)
        foreach (var account in archive.Accounts)
        {
            if (account.IsPlaceholder || account.RoleIdentityReference is not Guid role ||
                !roles.TryGetValue(role, out var identity) || identity.IdentityId == Guid.Empty ||
                !GenshinGameRoleIdentity.TryCreate(account.LegacyUid, account.LegacyServer, out var natural) ||
                natural != identity.NaturalIdentity)
                continue;
            owners.Add(account.AccountReference, new Owner(archive.ArchiveReference, role));
        }
        return owners;
    }

    // The returned memory is valid until the consumer advances the enumerator.
    internal static async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadAsync(
        Stream input, string path, int maximumBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Bound the bytes before parsing, including malformed input without a newline.
        using var line = new MemoryStream();
        byte[] buffer = new byte[64 * 1024];
        int length;
        while ((length = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            int offset = 0;
            while (offset < length)
            {
                int end = Array.IndexOf(buffer, (byte)'\n', offset, length - offset);
                int count = (end < 0 ? length : end) - offset;
                if (line.Length + count > maximumBytes)
                    throw new ArchivePackageException(ArchivePackageErrorCode.ResourceLimitExceeded,
                        "An Archive record exceeds its size limit.", path);
                line.Write(buffer, offset, count);
                if (end < 0) break;
                cancellationToken.ThrowIfCancellationRequested();
                yield return line.GetBuffer().AsMemory(0, (int)line.Length);
                line.SetLength(0);
                offset = end + 1;
            }
        }
        if (line.Length != 0)
            throw new ArchivePackageException(ArchivePackageErrorCode.InvalidPackage,
                "Each Archive record must end with LF.", path);
    }
}
