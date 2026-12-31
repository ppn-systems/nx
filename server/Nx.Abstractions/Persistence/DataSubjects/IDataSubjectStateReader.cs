// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Abstractions.Persistence.DataSubjects;

/// <summary>Organization-scoped read port for the erased flag, last-active-owner state and legal hold of data subjects (every call runs in an organization session under forced RLS).</summary>
public interface IDataSubjectStateReader
{
    /// <summary>Reads existence, erased flag and whether the member is the last active owner without an expiry.</summary>
    Task<DataSubjectSubjectState> GetMemberStateAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default);

    /// <summary>Reads existence and erased flag of a customer contact.</summary>
    Task<DataSubjectSubjectState> GetContactStateAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Reads whether at least one message of a group conversation of the channel account carries exactly the provider user id.
    /// <c>Erased</c> is always false and <c>IsLastActiveOwner</c> is false.
    /// </summary>
    Task<DataSubjectSubjectState> GetGroupSenderStateAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, CancellationToken ct = default);

    /// <summary>Returns true when the member row carries <c>erased_at</c>.</summary>
    Task<bool> IsMemberErasedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);

    /// <summary>Returns the organization-level legal hold flag.</summary>
    Task<bool> IsOrganizationOnLegalHoldAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Returns the contact that <paramref name="contactId"/> was merged into, or the id itself (also when it does not exist).</summary>
    Task<Guid> GetContactMergeRootAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);
}
