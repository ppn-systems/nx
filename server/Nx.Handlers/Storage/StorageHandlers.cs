// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Storage;

/// <summary>
/// Handles private S3 storage ticket requests (<c>0x6000–0x63FF</c>).
/// </summary>
[PacketHandler("Nx.Storage")]
public sealed class StorageHandlers
{
    private readonly IStorageService _storageService;
    private readonly ConnectionRegistry _registry;

    internal StorageHandlers(IStorageService storageService, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(storageService);
        ArgumentNullException.ThrowIfNull(registry);

        _storageService = storageService;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x6000</c>. Issues a short-lived upload ticket for private S3 storage.</summary>
    [PacketOpcode(StorageOpCode.RequestObjectUploadTicket)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRequestObjectUploadTicketAsync(IPacketContext<RequestObjectUploadTicket> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RequestObjectUploadTicketCommand command = StorageWireMapper.ToUploadCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestObjectUploadTicket, RequestObjectUploadTicketReply, (IStorageService Service, RequestObjectUploadTicketCommand Command), RequestObjectUploadTicketOutcome>(
            context,
            this._registry,
            (this._storageService, command),
            static (rc, state, ct) => state.Service.RequestUploadAsync(rc, state.Command, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.ObjectId = res.ObjectId.Value;
                reply.SidecarBaseUrl = res.SidecarBaseUrl;
                reply.PresignTicket = res.PresignTicket;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.ObjectId = Guid.Empty;
                reply.SidecarBaseUrl = string.Empty;
                reply.PresignTicket = string.Empty;
            });
    }

    /// <summary>Opcode <c>0x6002</c>. Marks a pending storage object upload as committed.</summary>
    [PacketOpcode(StorageOpCode.CompleteObjectUpload)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleCompleteObjectUploadAsync(IPacketContext<CompleteObjectUpload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StorageObjectId objectId = new(context.Packet.ObjectId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_storageService, objectId),
            static (rc, state, ct) => state._storageService.CompleteUploadAsync(rc, state.objectId, ct));
    }

    /// <summary>Opcode <c>0x6004</c>. Issues a short-lived download ticket for an authorized storage object.</summary>
    [PacketOpcode(StorageOpCode.RequestObjectDownloadTicket)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 20)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRequestObjectDownloadTicketAsync(IPacketContext<RequestObjectDownloadTicket> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StorageObjectId objectId = new(context.Packet.ObjectId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestObjectDownloadTicket, RequestObjectDownloadTicketReply, (IStorageService Service, StorageObjectId ObjectId), RequestObjectDownloadTicketOutcome>(
            context,
            this._registry,
            (this._storageService, objectId),
            static (rc, state, ct) => state.Service.RequestDownloadAsync(rc, state.ObjectId, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.SidecarBaseUrl = res.SidecarBaseUrl;
                reply.PresignTicket = res.PresignTicket;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.SidecarBaseUrl = string.Empty;
                reply.PresignTicket = string.Empty;
            });
    }

    /// <summary>Opcode <c>0x600C</c>. Issues a finished upload link to the object store.</summary>
    [PacketOpcode(StorageOpCode.RequestObjectUploadLink)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRequestObjectUploadLinkAsync(IPacketContext<RequestObjectUploadLink> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RequestObjectUploadTicketCommand command = StorageWireMapper.ToUploadCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestObjectUploadLink, RequestObjectUploadLinkReply, (IStorageService Service, RequestObjectUploadTicketCommand Command), RequestObjectUploadLinkOutcome>(
            context,
            this._registry,
            (this._storageService, command),
            static (rc, state, ct) => state.Service.RequestUploadLinkAsync(rc, state.Command, ct),
            static (reply, res) => StorageWireMapper.Fill(reply, res),
            static (reply, _) => StorageWireMapper.Refuse(reply, OpStatus.Unauthorized));
    }

    /// <summary>Opcode <c>0x600E</c>. Issues a finished download link to the object store.</summary>
    [PacketOpcode(StorageOpCode.RequestObjectDownloadLink)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 20)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRequestObjectDownloadLinkAsync(IPacketContext<RequestObjectDownloadLink> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StorageObjectId objectId = new(context.Packet.ObjectId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<RequestObjectDownloadLink, RequestObjectDownloadLinkReply, (IStorageService Service, StorageObjectId ObjectId), RequestObjectDownloadLinkOutcome>(
            context,
            this._registry,
            (this._storageService, objectId),
            static (rc, state, ct) => state.Service.RequestDownloadLinkAsync(rc, state.ObjectId, ct),
            static (reply, res) => StorageWireMapper.Fill(reply, res),
            static (reply, _) => StorageWireMapper.Refuse(reply, OpStatus.Unauthorized));
    }
}
