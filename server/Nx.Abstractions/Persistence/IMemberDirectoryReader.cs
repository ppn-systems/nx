// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Segregated read-only persistence port for organization-scoped member directory lookups.
/// </summary>
public interface IMemberDirectoryReader
{
    /// <summary>Finds a member by normalized email strictly inside <paramref name="organizationId"/>.</summary>
    Task<MemberRecord?> FindMemberByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        CancellationToken ct = default);

    /// <summary>Gets a member strictly inside <paramref name="organizationId"/>.</summary>
    Task<MemberRecord?> GetMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the statuses of <paramref name="memberIds"/> strictly inside <paramref name="organizationId"/> in one round trip.
    /// Ids that do not exist (or exist only in another organization) are absent from the result; an empty input returns
    /// an empty dictionary without a round trip. The caller bounds the list.
    /// </summary>
    Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the pictures of <paramref name="memberIds"/> strictly inside <paramref name="organizationId"/> in one round
    /// trip. Members without a picture, erased, unknown or of another organization are absent; an empty input returns an
    /// empty dictionary without a round trip. The caller bounds the list.
    /// </summary>
    Task<IReadOnlyDictionary<MemberId, StorageObjectId>> GetMemberPicturesAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>
    /// Lists every member (any status) with role slugs and the count of non-revoked, non-expired sessions at
    /// <paramref name="nowUtc"/>, ordered by normalized name, in a bounded number of statements. Last seen is the later of
    /// the last password sign-in and the newest use of any device session, ended ones included; an erased member has none.
    /// </summary>
    Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Lists up to <paramref name="limit"/> active members of <paramref name="organizationId"/> whose name or email
    /// contains <paramref name="text"/>, ignoring case and accents, ordered by folded name then id. Empty text matches
    /// everyone. With <paramref name="after"/>, only members that order after it.
    /// </summary>
    Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(
        OrganizationId organizationId,
        string text,
        MemberSearchCursor? after,
        int limit,
        CancellationToken ct = default);
}
