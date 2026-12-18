// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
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
    [PacketOpcode(StorageOpCode.RequestObjectUpload)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleRequestObjectUploadAsync(IPacketContext<RequestObjectUpload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        RequestObjectUploadCommand command = StorageWireMapper.ToUploadCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUploadErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        RequestObjectUploadOutcome outcome = await _storageService
            .RequestUploadAsync(rc, command, ct)
            .ConfigureAwait(false);

        await PacketReplies.ReplyAsync<RequestObjectUploadReply, RequestObjectUploadOutcome>(
            sender,
            outcome,
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.ObjectId = res.ObjectId.Value;
                reply.SidecarBaseUrl = res.SidecarBaseUrl;
                reply.PresignTicket = res.PresignTicket;
                reply.ExpiresAtUnixMs = res.ExpiresAtUnixMs;
            },
            ct).ConfigureAwait(false);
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
    [PacketOpcode(StorageOpCode.RequestObjectDownload)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 20)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleRequestObjectDownloadAsync(IPacketContext<RequestObjectDownload> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        StorageObjectId objectId = new(context.Packet.ObjectId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendDownloadErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        RequestObjectDownloadOutcome outcome = await _storageService
            .RequestDownloadAsync(rc, objectId, ct)
            .ConfigureAwait(false);

        await PacketReplies.ReplyAsync<RequestObjectDownloadReply, RequestObjectDownloadOutcome>(
            sender,
            outcome,
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.ObjectId = res.ObjectId.Value;
                reply.SidecarBaseUrl = res.SidecarBaseUrl;
                reply.PresignTicket = res.PresignTicket;
                reply.OriginalFileName = res.OriginalFileName;
                reply.ContentType = res.ContentType;
                reply.SizeBytes = res.SizeBytes;
                reply.ExpiresAtUnixMs = res.ExpiresAtUnixMs;
            },
            ct).ConfigureAwait(false);
    }

    private static ValueTask SendUploadErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<RequestObjectUploadReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.ObjectId = Guid.Empty;
                reply.SidecarBaseUrl = string.Empty;
                reply.PresignTicket = string.Empty;
                reply.ExpiresAtUnixMs = 0L;
            },
            ct);

    private static ValueTask SendDownloadErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<RequestObjectDownloadReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.ObjectId = Guid.Empty;
                reply.SidecarBaseUrl = string.Empty;
                reply.PresignTicket = string.Empty;
                reply.OriginalFileName = string.Empty;
                reply.ContentType = string.Empty;
                reply.SizeBytes = 0L;
                reply.ExpiresAtUnixMs = 0L;
            },
            ct);
}
