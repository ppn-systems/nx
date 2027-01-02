// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.FollowUps.C2S;
using Nx.Contracts.Omnichannel.FollowUps.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the follow-up packets (<c>0x40B0–0x40B8</c>). Handlers with a typed reply carry no
/// <c>[RequirePermission]</c>: the service enforces the node and replies with the typed packet carrying <c>Forbidden</c>.
/// Notes are never logged.
/// </summary>
[PacketHandler("Nx.Omnichannel.FollowUps")]
public sealed class OmnichannelFollowUpHandlers
{
    private readonly IFollowUpService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelFollowUpHandlers(IFollowUpService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40B0</c>. Reads the follow-ups of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.GetFollowUps)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleGetAsync(IPacketContext<GetFollowUps> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, contactId),
            static (rc, state, ct) => state._service.GetAsync(rc, state.contactId, ct),
            static (GetFollowUpsReply reply, FollowUpListResult state) =>
            {
                reply.Status = state.Status;
                reply.Open = InboxCatalogWireMapper.ToWire(state.Open);
                reply.Finished = InboxCatalogWireMapper.ToWire(state.Finished);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40B2</c>. Sets the follow-up of the customer of a conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.SetFollowUp)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSetAsync(IPacketContext<SetFollowUp> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SetFollowUp packet = context.Packet;
        Guid conversationId = packet.ConversationId;
        (FollowUpKind Kind, string Note, long Due, Guid Member) asked =
            (packet.Kind, packet.Note ?? string.Empty, packet.DueAtUnixMs, packet.MemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, conversationId, asked),
            static (rc, state, ct) => state._service.SetAsync(rc, state.conversationId, Read(state.asked), ct),
            static (SetFollowUpReply reply, FollowUpResult state) =>
            {
                reply.Status = state.Status;
                reply.FollowUp = InboxCatalogWireMapper.ToWire(state.Status == OpStatus.Ok ? state.Open : null);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40B4</c>. Finishes a follow-up, optionally with the next one.</summary>
    [PacketOpcode(OmnichannelOpCode.FinishFollowUp)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleFinishAsync(IPacketContext<FinishFollowUp> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        FinishFollowUp packet = context.Packet;
        Guid followUpId = packet.FollowUpId;
        int version = packet.Version;
        (FollowUpKind Kind, string Note, long Due, Guid Member) asked =
            (packet.NextKind, packet.NextNote ?? string.Empty, packet.NextDueAtUnixMs, packet.NextMemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, followUpId, version, asked),
            static (rc, state, ct) => state._service.FinishAsync(
                rc,
                state.followUpId,
                state.version,
                state.asked.Due == 0 ? null : Read(state.asked),
                ct),
            static (FinishFollowUpReply reply, FollowUpResult state) =>
            {
                reply.Status = state.Status;
                reply.Open = InboxCatalogWireMapper.ToWire(state.Open);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40B6</c>. Cancels a follow-up.</summary>
    [PacketOpcode(OmnichannelOpCode.CancelFollowUp)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleCancelAsync(IPacketContext<CancelFollowUp> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid followUpId = context.Packet.FollowUpId;
        int version = context.Packet.Version;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, followUpId, version),
            static (rc, state, ct) => state._service.CancelAsync(rc, state.followUpId, state.version, ct));
    }

    /// <summary>Opcode <c>0x40B8</c>. Sets the follow-up of a customer named alone.</summary>
    [PacketOpcode(OmnichannelOpCode.SetContactFollowUp)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSetForContactAsync(IPacketContext<SetContactFollowUp> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SetContactFollowUp packet = context.Packet;
        Guid contactId = packet.ContactId;
        (FollowUpKind Kind, string Note, long Due, Guid Member) asked =
            (packet.Kind, packet.Note ?? string.Empty, packet.DueAtUnixMs, packet.MemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, contactId, asked),
            static (rc, state, ct) => state._service.SetForContactAsync(rc, state.contactId, Read(state.asked), ct),
            static (SetFollowUpReply reply, FollowUpResult state) =>
            {
                reply.Status = state.Status;
                reply.FollowUp = InboxCatalogWireMapper.ToWire(state.Status == OpStatus.Ok ? state.Open : null);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    private static FollowUpRequest Read((FollowUpKind Kind, string Note, long Due, Guid Member) asked)
        => new(asked.Kind, asked.Note, asked.Due, asked.Member);
}
