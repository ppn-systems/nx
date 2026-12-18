// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Storage;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>
/// Coordinates S3-backed object upload, completion, and download transfers over <see cref="IStorageSocketClient"/> and <see cref="SidecarStorageHttpClient"/>.
/// </summary>
internal sealed class WorkspaceObjectTransferService : IDisposable
{
    private readonly IStorageSocketClient _socket;
    private readonly SidecarStorageHttpClient _storageClient;
    private readonly ConcurrentDictionary<Guid, Task<byte[]?>> _inflight = new();

    public WorkspaceObjectTransferService(
        IStorageSocketClient socket,
        SidecarStorageHttpClient storageClient)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(storageClient);
        _socket = socket;
        _storageClient = storageClient;
    }

    public async Task<(OpStatus Status, Guid ObjectId)> UploadAndCommitAsync(
        StorageObjectPurpose purpose,
        Guid roomId,
        PickedMediaFile file,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        ObjectUploadTicketOutcome ticket = await _socket.RequestObjectUploadAsync(
            purpose,
            roomId,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            file.ImageWidth,
            file.ImageHeight,
            ct).ConfigureAwait(false);

        if (!ticket.IsOk || string.IsNullOrWhiteSpace(ticket.SidecarBaseUrl) || string.IsNullOrWhiteSpace(ticket.PresignTicket))
        {
            return (ticket.Status, Guid.Empty);
        }

        bool uploaded = await _storageClient.UploadAsync(
            ticket.SidecarBaseUrl,
            ticket.PresignTicket,
            ticket.ObjectId,
            file.ContentType,
            file.Data,
            ct).ConfigureAwait(false);

        if (!uploaded)
        {
            return (OpStatus.Fault, Guid.Empty);
        }

        OpStatus commitStatus = await _socket.CompleteObjectUploadAsync(ticket.ObjectId, ct).ConfigureAwait(false);
        return (commitStatus, commitStatus == OpStatus.Ok ? ticket.ObjectId : Guid.Empty);
    }

    public bool IsCached(Guid objectId) => _storageClient.Cache.Contains(objectId);

    public Task<byte[]?> TryReadCachedAsync(Guid objectId, CancellationToken ct = default)
        => objectId == Guid.Empty
            ? Task.FromResult<byte[]?>(null)
            : _storageClient.Cache.TryReadAsync(objectId, ct);

    public Task<byte[]?> DownloadBytesAsync(Guid objectId, CancellationToken ct = default)
    {
        if (objectId == Guid.Empty)
        {
            return Task.FromResult<byte[]?>(null);
        }

        return _inflight.GetOrAdd(objectId, id => this.RunDownloadAsync(id, ct));
    }

    private async Task<byte[]?> RunDownloadAsync(Guid objectId, CancellationToken ct)
    {
        try
        {
            // Yield so the dictionary entry exists before any synchronous completion removes it.
            await Task.Yield();
            return await _storageClient.DownloadAsync(
                objectId,
                async token =>
                {
                    ObjectDownloadTicketOutcome ticket = await _socket
                        .RequestObjectDownloadAsync(objectId, token)
                        .ConfigureAwait(false);
                    if (!ticket.IsOk || string.IsNullOrWhiteSpace(ticket.SidecarBaseUrl) || string.IsNullOrWhiteSpace(ticket.PresignTicket))
                    {
                        return null;
                    }

                    return (ticket.SidecarBaseUrl, ticket.PresignTicket);
                },
                ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _inflight.TryRemove(objectId, out _);
        }
    }

    public async Task<(byte[]? AvatarBytes, byte[]? CoverBytes)> DownloadProfileMediaAsync(
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
    {
        byte[]? avatarBytes = avatarObjectId != Guid.Empty
            ? await this.DownloadBytesAsync(avatarObjectId, ct).ConfigureAwait(false)
            : null;
        byte[]? coverBytes = coverObjectId != Guid.Empty
            ? await this.DownloadBytesAsync(coverObjectId, ct).ConfigureAwait(false)
            : null;
        return (avatarBytes, coverBytes);
    }

    public void Dispose() => _storageClient.Dispose();
}
