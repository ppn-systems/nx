// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Members;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Member directory, profiles and member administration.</summary>
public interface IMemberSocketClient
{
    /// <summary>Pre-provisions a member inside the caller's organization (<c>ExpiresAtUnixMs</c> 0 = permanent).</summary>
    Task<(OpStatus Status, Guid MemberId, int MinPasswordLength)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default);

    /// <summary>
    /// Searches active members by name or email, one page at a time; an empty cursor asks for the first page.
    /// </summary>
    Task<MemberSearchSnapshot> SearchOrganizationMembersAsync(
        string query,
        int pageSize,
        string afterSortName = "",
        Guid afterMemberId = default,
        CancellationToken ct = default);

    /// <summary>Lists every member (any status) with roles, last seen and active device count.</summary>
    Task<(OpStatus Status, IReadOnlyList<AdminMemberSnapshot> Members)> ListMembersForAdminAsync(
        CancellationToken ct = default);

    /// <summary>Disables or re-enables a member account (disabling signs out all of its devices).</summary>
    Task<OpStatus> SetMemberDisabledAsync(Guid memberId, bool disabled, CancellationToken ct = default);

    /// <summary>Changes a member's display name and email; an empty value leaves that field as it is.</summary>
    Task<OpStatus> UpdateMemberByAdminAsync(
        Guid memberId,
        string displayName,
        string email,
        CancellationToken ct = default);

    /// <summary>Sets a new password for a member (forces a change at next sign-in and signs out all devices).</summary>
    Task<PasswordWriteSnapshot> ResetMemberPasswordAsync(Guid memberId, string newPassword, CancellationToken ct = default);

    /// <summary>
    /// Reads the picture ids of at most 100 members of the caller's organization; a member without a picture is absent
    /// from <c>Pictures</c>, which is empty unless the status is ok.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyDictionary<Guid, Guid> Pictures)> GetMemberPicturesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default);

    /// <summary>Gets a member's profile inside the caller's organization.</summary>
    Task<(OpStatus Status, MemberProfileSnapshot? Profile)> GetMemberProfileAsync(
        Guid targetMemberId = default,
        CancellationToken ct = default);

    /// <summary>Updates the caller's own profile details and S3 avatar/cover references.</summary>
    Task<(OpStatus Status, MemberProfileSnapshot? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default);
}
