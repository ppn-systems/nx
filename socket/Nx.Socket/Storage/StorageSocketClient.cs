// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Abstractions;

namespace Nx.Socket.Storage;

/// <summary>Object upload and download tickets.</summary>
internal sealed class StorageSocketClient : IStorageSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public StorageSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Requests a short-lived upload ticket for private S3 storage.</summary>
    public Task<ObjectUploadTicketOutcome> RequestObjectUploadAsync(
        StorageObjectPurpose purpose,
        Guid roomId,
        string originalFileName,
        string contentType,
        long sizeBytes,
        int imageWidth = 0,
        int imageHeight = 0,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<RequestObjectUpload, RequestObjectUploadReply, ObjectUploadTicketOutcome>(
            packet =>
            {
                packet.Purpose = purpose;
                packet.RoomId = roomId;
                packet.OriginalFileName = originalFileName ?? string.Empty;
                packet.ContentType = contentType ?? string.Empty;
                packet.SizeBytes = sizeBytes;
                packet.ImageWidth = imageWidth;
                packet.ImageHeight = imageHeight;
            },
            static reply => new ObjectUploadTicketOutcome(
                reply.Status,
                reply.ObjectId,
                reply.SidecarBaseUrl ?? string.Empty,
                reply.PresignTicket ?? string.Empty,
                reply.ExpiresAtUnixMs),
            ct);

    /// <summary>Marks a pending upload object as committed after S3 upload completes.</summary>
    public Task<OpStatus> CompleteObjectUploadAsync(Guid objectId, CancellationToken ct = default)
        => _channel.SendMutationAsync<CompleteObjectUpload>(
            packet => packet.ObjectId = objectId,
            ct);

    /// <summary>Requests a short-lived download ticket for an authorized storage object.</summary>
    public Task<ObjectDownloadTicketOutcome> RequestObjectDownloadAsync(
        Guid objectId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<RequestObjectDownload, RequestObjectDownloadReply, ObjectDownloadTicketOutcome>(
            packet => packet.ObjectId = objectId,
            static reply => new ObjectDownloadTicketOutcome(
                reply.Status,
                reply.ObjectId,
                reply.SidecarBaseUrl ?? string.Empty,
                reply.PresignTicket ?? string.Empty,
                reply.OriginalFileName ?? string.Empty,
                reply.ContentType ?? string.Empty,
                reply.SizeBytes,
                reply.ExpiresAtUnixMs),
            ct);
}
