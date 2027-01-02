// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the contact profile and bulk mark-read packets (<c>0x4052–0x4058</c>, <c>0x40F0</c>). Handlers with a typed
/// reply carry no <c>[RequirePermission]</c>: a denied attribute would be answered with the common mutation result, so the
/// service enforces <c>omnichannel.conversation.read</c> and replies with the typed packet carrying <c>Forbidden</c>.
/// Search text and phone numbers are never logged.
/// </summary>
[PacketHandler("Nx.OmnichannelContacts")]
public sealed class OmnichannelContactHandlers
{
    private readonly IContactService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelContactHandlers(IContactService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4052</c>. Reads a contact profile (follows merges).</summary>
    [PacketOpcode(OmnichannelOpCode.GetContact)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleGetContactAsync(IPacketContext<GetContact> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, contactId),
            static (rc, state, ct) => state._service.GetContactAsync(rc, state.contactId, ct),
            static (GetContactReply reply, ContactResult state) =>
            {
                reply.Status = state.Status;
                if (state.Contact is not null)
                {
                    reply.Contact = CustomerWireMapper.ToWire(state.Contact);
                }
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40F0</c>. Reads the other contacts with the phone number of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.ListPhoneDuplicates)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleListPhoneDuplicatesAsync(IPacketContext<ListPhoneDuplicates> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, contactId),
            static (rc, state, ct) => state._service.ListPhoneDuplicatesAsync(rc, state.contactId, ct),
            static (ListPhoneDuplicatesReply reply, PhoneDuplicatesResult state) =>
            {
                reply.Status = state.Status;
                reply.Duplicates = CustomerWireMapper.ToWire(state.Duplicates);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4054</c>. Sets the agent-edited name and phone of a contact.</summary>
    [PacketOpcode(OmnichannelOpCode.UpdateContact)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleUpdateContactAsync(IPacketContext<UpdateContact> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid contactId = context.Packet.ContactId;
        string displayName = context.Packet.DisplayName ?? string.Empty;
        string phone = context.Packet.Phone ?? string.Empty;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, contactId, displayName, phone),
            static (rc, state, ct) => state._service.UpdateContactAsync(rc, state.contactId, state.displayName, state.phone, ct));
    }

    /// <summary>Opcode <c>0x4058</c>. Folds other contacts into a surviving contact.</summary>
    [PacketOpcode(OmnichannelOpCode.MergeContacts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(10_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleMergeContactsAsync(IPacketContext<MergeContacts> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid targetContactId = context.Packet.TargetContactId;
        Guid[] sourceContactIds = ConversationWireMapper.CopyIds(context.Packet.SourceContactIds);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, targetContactId, sourceContactIds),
            static (rc, state, ct) => state._service.MergeContactsAsync(rc, state.targetContactId, state.sourceContactIds, ct));
    }
}
