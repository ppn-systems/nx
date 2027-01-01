// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Segregated application service managing member provisioning, password self-service, and member profiles.
/// </summary>
public interface IMemberAccountService
{
    /// <summary>Pre-provisions a member account inside the caller's organization.</summary>
    Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default);

    /// <summary>Changes the authenticated caller's own password.</summary>
    Task<PasswordWriteOutcome> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default);

    /// <summary>
    /// Returns one page of the active members of the caller's organization that match <paramref name="text"/>.
    /// </summary>
    Task<MemberSearchOutcome> SearchOrganizationMembersAsync(
        RequestContext context,
        string text,
        int pageSize,
        MemberSearchCursor? after,
        CancellationToken ct = default);

    /// <summary>Gets a member's profile inside the caller's organization.</summary>
    Task<MemberProfileOutcome> GetMemberProfileAsync(
        RequestContext context,
        MemberId? targetMemberId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the pictures of <paramref name="memberIds"/> inside the caller's organization; whoever has none, is
    /// erased, unknown or of another organization is absent.
    /// </summary>
    Task<MemberPicturesOutcome> GetMemberPicturesAsync(
        RequestContext context,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Updates the authenticated caller's own profile.</summary>
    Task<MemberProfileOutcome> UpdateOwnProfileAsync(
        RequestContext context,
        UpdateOwnProfileCommand command,
        CancellationToken ct = default);
}
