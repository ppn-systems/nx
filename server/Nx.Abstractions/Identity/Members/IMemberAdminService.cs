// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Sessions;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Organization administration commands over member accounts: full list, disable/enable, admin edit,
/// password reset, and device session list. Every mutation is audited in the same transaction.
/// </summary>
public interface IMemberAdminService
{
    /// <summary>
    /// Lists every member in any status (requires <c>organization.member.read</c> plus <c>organization.member.update</c>
    /// or <c>organization.member.disable</c>).
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<AdminMemberRow> Members)> ListMembersAsync(
        RequestContext context,
        CancellationToken ct = default);

    /// <summary>Disables or re-enables a member (requires <c>organization.member.disable</c>).</summary>
    Task<OpStatus> SetDisabledAsync(
        RequestContext context,
        MemberId targetMemberId,
        bool disabled,
        CancellationToken ct = default);

    /// <summary>
    /// Edits a member's display name and email (requires <c>organization.member.update</c>). An empty value leaves that field
    /// as it is; both empty is <see cref="OpStatus.Invalid"/>.
    /// </summary>
    Task<OpStatus> UpdateAsync(
        RequestContext context,
        MemberId targetMemberId,
        string displayName,
        string email,
        CancellationToken ct = default);

    /// <summary>Resets a member's password and revokes their sessions (requires <c>organization.member.update</c>).</summary>
    Task<PasswordWriteOutcome> ResetPasswordAsync(
        RequestContext context,
        MemberId targetMemberId,
        string newPassword,
        CancellationToken ct = default);

    /// <summary>
    /// Lists active device sessions of the caller (empty target) or of another member
    /// (requires <c>organization.session.revoke_any</c>).
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<DeviceSessionRecord> Sessions)> ListDeviceSessionsAsync(
        RequestContext context,
        MemberId targetMemberId,
        CancellationToken ct = default);
}
