// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Members;

/// <summary>Member directory, profiles and member administration.</summary>
internal sealed class MemberSocketClient : IMemberSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public MemberSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Pre-provisions a member inside the caller's organization.</summary>
    public async Task<(OpStatus Status, Guid MemberId, int MinPasswordLength)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ProvisionMember> lease = PacketFactory<ProvisionMember>.Acquire();
        lease.Value.Email = email ?? string.Empty;
        lease.Value.DisplayName = displayName ?? string.Empty;
        lease.Value.InitialPassword = initialPassword ?? string.Empty;
        lease.Value.MustChangePassword = mustChangePassword;
        lease.Value.RoleGrants = roleGrants ?? [];

        using ProvisionMemberReply reply = await _channel
            .RequestAsync<ProvisionMemberReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberId, reply.MinPasswordLength);
    }

    private static OrganizationMemberSnapshot[] CopyMembers(OrganizationMemberWire[]? members)
        => members is null
            ? []
            : [.. members.Select(static wire => new OrganizationMemberSnapshot(wire.MemberId, wire.DisplayName ?? string.Empty, wire.Email ?? string.Empty))];

    /// <inheritdoc />
    public async Task<MemberSearchSnapshot> SearchOrganizationMembersAsync(
        string query,
        int pageSize,
        string afterSortName = "",
        Guid afterMemberId = default,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(afterSortName);
        return await _channel.RequestPooledAsync<SearchOrganizationMembers, SearchOrganizationMembersReply, MemberSearchSnapshot>(
            packet =>
            {
                packet.Query = query;
                packet.PageSize = pageSize;
                packet.AfterSortName = afterSortName;
                packet.AfterMemberId = afterMemberId;
            },
            static reply => new MemberSearchSnapshot(
                reply.Status,
                CopyMembers(reply.Members),
                reply.HasMore,
                reply.NextSortName ?? string.Empty,
                reply.NextMemberId),
            ct,
            RequestRetryMode.Idempotent).ConfigureAwait(false);
    }

    /// <summary>Lists every member (any status) with roles, last seen and active device count.</summary>
    public Task<(OpStatus Status, IReadOnlyList<AdminMemberSnapshot> Members)> ListMembersForAdminAsync(
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListMembersForAdmin, ListMembersForAdminReply, (OpStatus, IReadOnlyList<AdminMemberSnapshot>)>(
            static _ => { },
            static reply => (reply.Status, CopyAdminMembers(reply.Members)),
            ct,
            RequestRetryMode.Idempotent);

    /// <summary>Disables or re-enables a member account (disabling signs out all of its devices).</summary>
    public Task<OpStatus> SetMemberDisabledAsync(Guid memberId, bool disabled, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetMemberDisabled>(packet => PopulateSetMemberDisabled(packet, memberId, disabled), ct);

    /// <summary>Changes a member's display name and email.</summary>
    public Task<OpStatus> UpdateMemberByAdminAsync(
        Guid memberId,
        string displayName,
        string email,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<UpdateMemberByAdmin>(
            packet => PopulateUpdateMemberByAdmin(packet, memberId, displayName, email),
            ct);

    /// <summary>Sets a new password for a member (forces a change at next sign-in and signs out all devices).</summary>
    public Task<PasswordWriteSnapshot> ResetMemberPasswordAsync(Guid memberId, string newPassword, CancellationToken ct = default)
        => _channel.RequestPasswordWriteAsync<ResetMemberPassword, ResetMemberPasswordReply>(
            packet => PopulateResetMemberPassword(packet, memberId, newPassword),
            static reply => new PasswordWriteSnapshot(reply.Status, reply.MinPasswordLength),
            ct);

    internal static void PopulateSetMemberDisabled(SetMemberDisabled packet, Guid memberId, bool disabled)
    {
        packet.TargetMemberId = memberId;
        packet.Disabled = disabled;
    }

    internal static void PopulateUpdateMemberByAdmin(UpdateMemberByAdmin packet, Guid memberId, string? displayName, string? email)
    {
        packet.TargetMemberId = memberId;
        packet.DisplayName = displayName ?? string.Empty;
        packet.Email = email ?? string.Empty;
    }

    internal static void PopulateResetMemberPassword(ResetMemberPassword packet, Guid memberId, string? newPassword)
    {
        packet.TargetMemberId = memberId;
        packet.NewPassword = newPassword ?? string.Empty;
    }

    internal static AdminMemberSnapshot[] CopyAdminMembers(AdminMemberWire[]? wires)
        => wires is null
            ? []
            : [.. wires.Select(static wire => new AdminMemberSnapshot(
                wire.MemberId,
                wire.DisplayName ?? string.Empty,
                wire.Email ?? string.Empty,
                wire.Status,
                wire.MustChangePassword,
                wire.RoleGrants is null
                    ? []
                    : [.. wire.RoleGrants.Select(static g => new RoleGrantWire { Slug = g.Slug, ExpiresAtUnixMs = g.ExpiresAtUnixMs })],
                wire.LastSeenAtUnixMs,
                wire.CreatedAtUnixMs,
                wire.ActiveSessionCount))];

    /// <summary>Gets a member's profile inside the caller's organization.</summary>
    public Task<(OpStatus Status, MemberProfileSnapshot? Profile)> GetMemberProfileAsync(
        Guid targetMemberId = default,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetMemberProfile, GetMemberProfileReply, (OpStatus, MemberProfileSnapshot?)>(
            packet => packet.TargetMemberId = targetMemberId,
            static reply => (reply.Status, reply.Status == OpStatus.Ok ? CopyProfile(reply.Profile) : null),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyDictionary<Guid, Guid> Pictures)> GetMemberPicturesAsync(
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        return await _channel.RequestPooledAsync<GetMemberPictures, GetMemberPicturesReply, (OpStatus, IReadOnlyDictionary<Guid, Guid>)>(
            packet => packet.MemberIds = [.. memberIds],
            static reply => (reply.Status, reply.Status == OpStatus.Ok
                ? reply.Pictures.ToDictionary(static p => p.MemberId, static p => p.AvatarObjectId)
                : new Dictionary<Guid, Guid>()),
            ct,
            RequestRetryMode.Idempotent).ConfigureAwait(false);
    }

    /// <summary>Updates the caller's own profile details and S3 avatar/cover references.</summary>
    public Task<(OpStatus Status, MemberProfileSnapshot? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpdateOwnProfile, UpdateOwnProfileReply, (OpStatus, MemberProfileSnapshot?)>(
            packet =>
            {
                packet.DisplayName = displayName ?? string.Empty;
                packet.BioDescription = bioDescription ?? string.Empty;
                packet.Gender = gender;
                packet.BirthDay = birthDay;
                packet.BirthMonth = birthMonth;
                packet.BirthYear = birthYear;
                packet.PhoneNumber = phoneNumber ?? string.Empty;
                packet.AvatarObjectId = avatarObjectId;
                packet.CoverObjectId = coverObjectId;
            },
            static reply => (reply.Status, reply.Status == OpStatus.Ok ? CopyProfile(reply.Profile) : null),
            ct,
            RequestRetryMode.None);

    private static MemberProfileSnapshot CopyProfile(MemberProfileWire wire)
        => new(
            wire.MemberId,
            wire.DisplayName ?? string.Empty,
            wire.Email ?? string.Empty,
            wire.PhoneNumber ?? string.Empty,
            wire.BioDescription ?? string.Empty,
            wire.Gender,
            wire.BirthDay,
            wire.BirthMonth,
            wire.BirthYear,
            wire.AvatarObjectId,
            wire.CoverObjectId);
}
