// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Realtime;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles member provisioning, own-password change, member listing, and member profile packets.
/// </summary>
[PacketHandler("Nx.Identity.Members")]
public sealed class MemberAccountHandlers
{
    private readonly IMemberAccountService _members;
    private readonly ConnectionRegistry _registry;

    private readonly RealtimePublisher _realtime;
    private readonly IConnectionRoomBinder? _roomBinder;

    internal MemberAccountHandlers(
        IMemberAccountService members,
        ConnectionRegistry registry,
        RealtimePublisher realtime,
        IConnectionRoomBinder? roomBinder = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(realtime);

        _realtime = realtime;
        _roomBinder = roomBinder;

        _members = members;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x100C</c>. Pre-provisions a member account inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.ProvisionMember)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberCreate)]
    public ValueTask HandleProvisionMemberAsync(IPacketContext<ProvisionMember> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ProvisionMember packet = context.Packet;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ProvisionMember, ProvisionMemberReply, (IMemberAccountService Members, ProvisionMember Packet), (OpStatus Status, Guid MemberId, int MinPasswordLength)>(
            context,
            this._registry,
            (this._members, packet),
            static async (rc, state, ct) =>
            {
                if (!TryBuildProvisionMemberCommand(state.Packet, out ProvisionMemberCommand command))
                {
                    return (OpStatus.Invalid, Guid.Empty, 0);
                }

                ProvisionMemberOutcome outcome = await state.Members
                    .ProvisionMemberAsync(rc, command, ct)
                    .ConfigureAwait(false);
                return (outcome.Status, outcome.MemberId.Value, outcome.MinPasswordLength);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.MemberId = res.MemberId;
                reply.MinPasswordLength = res.MinPasswordLength;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MemberId = Guid.Empty;
                reply.MinPasswordLength = 0;
            });
    }

    /// <summary>Opcode <c>0x100E</c>. Changes the authenticated caller's own password.</summary>
    [PacketOpcode(IdentityOpCode.ChangeOwnPassword)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.PasswordChangeOwn)]
    public ValueTask HandleChangeOwnPasswordAsync(IPacketContext<ChangeOwnPassword> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ChangeOwnPasswordCommand command = BuildChangePasswordCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ChangeOwnPassword, ChangeOwnPasswordReply, (IMemberAccountService _members, ChangeOwnPasswordCommand command, RealtimePublisher _realtime, IConnectionRoomBinder? _roomBinder), PasswordWriteOutcome>(
            context,
            _registry,
            (_members, command, _realtime, _roomBinder),
            static async (rc, state, ct) =>
            {
                PasswordWriteOutcome outcome = await state._members.ChangeOwnPasswordAsync(rc, state.command, ct).ConfigureAwait(false);
                if (outcome.Status == OpStatus.Ok)
                {
                    // Before the reply: what the client sends on reading it must pass.
                    await state._realtime
                        .ReleasePasswordGateAsync(rc.OrganizationId, rc.MemberId, state._roomBinder)
                        .ConfigureAwait(false);
                }

                return outcome;
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.MinPasswordLength = res.MinPasswordLength;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MinPasswordLength = 0;
            });
    }

    private static bool TryBuildProvisionMemberCommand(ProvisionMember packet, out ProvisionMemberCommand command)
    {
        if (!IdentityWireMapper.TryToRoleGrants(packet.RoleGrants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            command = null!;
            return false;
        }

        command = new ProvisionMemberCommand
        {
            Email = packet.Email,
            DisplayName = packet.DisplayName,
            InitialPassword = packet.InitialPassword,
            MustChangePassword = packet.MustChangePassword,
            RoleSlugs = slugs,
            RoleExpiresAtUtc = expiresAtUtc ?? [],
        };
        return true;
    }

    private static ChangeOwnPasswordCommand BuildChangePasswordCommand(ChangeOwnPassword packet)
        => new()
        {
            CurrentPassword = packet.CurrentPassword,
            NewPassword = packet.NewPassword,
            RevokeOtherSessions = packet.RevokeOtherSessions,
        };

    /// <summary>Opcode <c>0x1054</c>. Returns one page of the organization's active members that match a text.</summary>
    [PacketOpcode(IdentityOpCode.SearchOrganizationMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberRead)]
    public ValueTask HandleSearchOrganizationMembersAsync(IPacketContext<SearchOrganizationMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SearchOrganizationMembers packet = context.Packet;
        MemberSearchCursor? after = packet.AfterMemberId == Guid.Empty && packet.AfterSortName.Length == 0
            ? null
            : new MemberSearchCursor(packet.AfterSortName, new MemberId(packet.AfterMemberId));
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SearchOrganizationMembers, SearchOrganizationMembersReply, (IMemberAccountService Members, string Query, int PageSize, MemberSearchCursor? After), (MemberSearchOutcome Outcome, OrganizationMemberWire[] Members)>(
            context,
            this._registry,
            (this._members, packet.Query, packet.PageSize, after),
            static async (rc, state, ct) =>
            {
                MemberSearchOutcome outcome = await state.Members
                    .SearchOrganizationMembersAsync(rc, state.Query, state.PageSize, state.After, ct)
                    .ConfigureAwait(false);
                return (outcome, IdentityWireMapper.ToWireMembers(outcome.Members));
            },
            static (reply, res) =>
            {
                reply.Status = res.Outcome.Status;
                reply.Members = res.Members;
                reply.HasMore = res.Outcome.Next is not null;
                reply.NextSortName = res.Outcome.Next?.SortName ?? string.Empty;
                reply.NextMemberId = res.Outcome.Next?.MemberId.Value ?? Guid.Empty;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Members = [];
                reply.HasMore = false;
                reply.NextSortName = string.Empty;
                reply.NextMemberId = Guid.Empty;
            });
    }

    /// <summary>Opcode <c>0x101A</c>. Gets a member's profile inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.GetMemberProfile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleGetMemberProfileAsync(IPacketContext<GetMemberProfile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId? targetId = context.Packet.TargetMemberId == Guid.Empty ? null : new MemberId(context.Packet.TargetMemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetMemberProfile, GetMemberProfileReply, (IMemberAccountService Members, MemberId? TargetId), (OpStatus Status, MemberProfileWire Profile)>(
            context,
            this._registry,
            (this._members, targetId),
            static async (rc, state, ct) =>
            {
                MemberProfileOutcome outcome = await state.Members
                    .GetMemberProfileAsync(rc, state.TargetId, ct)
                    .ConfigureAwait(false);
                return (outcome.Status, ToProfileWire(outcome));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Profile = res.Profile;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Profile = MemberProfileWire.Create();
            });
    }

    /// <summary>Opcode <c>0x101E</c>. Gets the picture ids of members of the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.GetMemberPictures)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleGetMemberPicturesAsync(IPacketContext<GetMemberPictures> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId[] ids = ToMemberIds(context.Packet.MemberIds);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetMemberPictures, GetMemberPicturesReply, (IMemberAccountService Members, MemberId[] Ids), (OpStatus Status, MemberPictureWire[] Pictures)>(
            context,
            this._registry,
            (this._members, ids),
            static async (rc, state, ct) =>
            {
                MemberPicturesOutcome outcome = await state.Members
                    .GetMemberPicturesAsync(rc, state.Ids, ct)
                    .ConfigureAwait(false);
                return (outcome.Status, ToPictureWires(outcome));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Pictures = res.Pictures;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Pictures = [];
            });
    }

    private static MemberId[] ToMemberIds(Guid[] ids) => [.. ids.Select(static id => new MemberId(id))];

    private static MemberPictureWire[] ToPictureWires(MemberPicturesOutcome outcome)
        => [.. outcome.Pictures.Select(static p => new MemberPictureWire { MemberId = p.Key.Value, AvatarObjectId = p.Value.Value })];

    /// <summary>Opcode <c>0x101C</c>. Updates the caller's own profile information and S3 avatar/cover references.</summary>
    [PacketOpcode(IdentityOpCode.UpdateOwnProfile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(15, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpdateOwnProfileAsync(IPacketContext<UpdateOwnProfile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        UpdateOwnProfileCommand command = IdentityWireMapper.ToUpdateProfileCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpdateOwnProfile, UpdateOwnProfileReply, (IMemberAccountService Members, UpdateOwnProfileCommand Command), (OpStatus Status, MemberProfileWire Profile)>(
            context,
            this._registry,
            (this._members, command),
            static async (rc, state, ct) =>
            {
                MemberProfileOutcome outcome = await state.Members
                    .UpdateOwnProfileAsync(rc, state.Command, ct)
                    .ConfigureAwait(false);
                return (outcome.Status, ToProfileWire(outcome));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Profile = res.Profile;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Profile = MemberProfileWire.Create();
            });
    }

    private static MemberProfileWire ToProfileWire(MemberProfileOutcome outcome)
        => outcome.Status == OpStatus.Ok && outcome.Member is not null
            ? IdentityWireMapper.ToWireProfile(outcome.Member)
            : MemberProfileWire.Create();

}
