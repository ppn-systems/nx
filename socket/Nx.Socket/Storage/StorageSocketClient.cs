// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Storage.Abstractions;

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
                reply.PresignTicket ?? string.Empty),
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
                reply.SidecarBaseUrl ?? string.Empty,
                reply.PresignTicket ?? string.Empty),
            ct);

    /// <inheritdoc />
    public Task<ObjectUploadLinkOutcome> RequestObjectUploadLinkAsync(
        StorageObjectPurpose purpose,
        string originalFileName,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<RequestObjectUploadLink, RequestObjectUploadLinkReply, ObjectUploadLinkOutcome>(
            packet =>
            {
                packet.Purpose = purpose;
                packet.OriginalFileName = originalFileName ?? string.Empty;
                packet.ContentType = contentType ?? string.Empty;
                packet.SizeBytes = sizeBytes;
            },
            static reply => new ObjectUploadLinkOutcome(
                reply.Status,
                reply.ObjectId,
                reply.Url ?? string.Empty,
                reply.ContentType ?? string.Empty,
                reply.Headers.ToDictionary(static h => h.Name, static h => h.Value, StringComparer.Ordinal)),
            ct);

    /// <inheritdoc />
    public Task<ObjectDownloadLinkOutcome> RequestObjectDownloadLinkAsync(Guid objectId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<RequestObjectDownloadLink, RequestObjectDownloadLinkReply, ObjectDownloadLinkOutcome>(
            packet => packet.ObjectId = objectId,
            static reply => new ObjectDownloadLinkOutcome(reply.Status, reply.Url ?? string.Empty),
            ct);

    /// <inheritdoc />
    public async Task<StorageUsageSnapshot> GetStorageUsageAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<RequestStorageUsage> lease = PacketFactory<RequestStorageUsage>.Acquire();
        using RequestStorageUsageReply reply = await _channel
            .RequestAsync<RequestStorageUsageReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToUsage(reply);
    }

    /// <inheritdoc />
    public async Task<StorageLevelSnapshot> GetStorageLevelAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<RequestStorageLevel> lease = PacketFactory<RequestStorageLevel>.Acquire();
        using RequestStorageLevelReply reply = await _channel
            .RequestAsync<RequestStorageLevelReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new StorageLevelSnapshot(reply.Status, reply.LimitBytes, reply.UsedBytes);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetStorageLimitAsync(long limitBytes, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetStorageLimit>(packet => packet.LimitBytes = limitBytes, ct);

    internal static StorageUsageSnapshot ToUsage(RequestStorageUsageReply reply)
        => reply.Status != OpStatus.Ok
            ? new StorageUsageSnapshot { Status = reply.Status }
            : new StorageUsageSnapshot
            {
                Status = reply.Status,
                TotalBytes = reply.TotalBytes,
                PendingBytes = reply.PendingBytes,
                WaitingBytes = reply.WaitingBytes,
                DirectMessageBytes = reply.DirectMessageBytes,
                OtherRoomBytes = reply.OtherRoomBytes,
                LimitBytes = reply.LimitBytes,
                CeilingBytes = reply.CeilingBytes,
                Purposes = [.. reply.Purposes.Select(static p => new StoragePurposeSnapshot(p.Purpose, p.SizeBytes))],
                Months = [.. reply.Months.Select(static m => new StorageMonthSnapshot(m.MonthStartUnixMs, m.SizeBytes))],
                Members = [.. reply.Members.Select(static h => new StorageHolderSnapshot(h.Name, h.SizeBytes))],
                Rooms = [.. reply.Rooms.Select(static h => new StorageHolderSnapshot(h.Name, h.SizeBytes))],
                AsOfUnixMs = reply.AsOfUnixMs,
            };
}
