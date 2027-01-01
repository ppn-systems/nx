// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Storage.Abstractions;

namespace Nx.Socket.Storage;

/// <summary>The file library.</summary>
internal sealed class FileLibrarySocketClient : IFileLibrarySocketClient
{
    private readonly ISocketRequestChannel _channel;

    public FileLibrarySocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<LibraryPageSnapshot> ListAsync(LibraryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListLibraryFiles, ListLibraryFilesReply, LibraryPageSnapshot>(
            packet => PopulateList(packet, query),
            static reply => ToPage(reply),
            ct);
    }

    internal static void PopulateList(ListLibraryFiles packet, LibraryQuery query)
    {
        packet.Sort = query.Sort;
        packet.Place = query.Place;
        packet.Kind = query.Kind;
        packet.SenderMemberId = query.SenderMemberId;
        packet.RoomId = query.RoomId;
        packet.ConversationId = query.ConversationId;
        packet.SenderContactId = query.SenderContactId;
        packet.FromUnixMs = query.FromUnixMs;
        packet.ToUnixMs = query.ToUnixMs;
        packet.MinSizeBytes = query.MinSizeBytes;
        packet.AfterObjectId = query.After?.ObjectId ?? Guid.Empty;
        packet.AfterSizeBytes = query.After?.SizeBytes ?? 0;
        packet.Limit = query.Limit;
    }

    /// <inheritdoc />
    public async Task<LibraryFiguresSnapshot> GetFiguresAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<RequestLibraryFigures> lease = PacketFactory<RequestLibraryFigures>.Acquire();
        using RequestLibraryFiguresReply reply = await _channel
            .RequestAsync<RequestLibraryFiguresReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToFigures(reply);
    }

    /// <inheritdoc />
    public Task<LibraryLinksSnapshot> GetLinksAsync(
        IReadOnlyList<Guid> objectIds,
        LibraryLinkIntent intent,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        return _channel.RequestPooledAsync<RequestLibraryLinks, RequestLibraryLinksReply, LibraryLinksSnapshot>(
            packet =>
            {
                packet.ObjectIds = [.. objectIds];
                packet.Intent = intent;
            },
            static reply => ToLinks(reply),
            ct);
    }

    /// <inheritdoc />
    public Task<LibraryDeletionSnapshot> DeleteAsync(
        IReadOnlyList<Guid> objectIds,
        bool withCopies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        return _channel.RequestPooledAsync<DeleteLibraryFiles, DeleteLibraryFilesReply, LibraryDeletionSnapshot>(
            packet =>
            {
                packet.ObjectIds = [.. objectIds];
                packet.WithCopies = withCopies;
            },
            static reply => ToDeletion(reply),
            ct);
    }

    internal static LibraryDeletionSnapshot ToDeletion(DeleteLibraryFilesReply reply)
        => new(
            reply.Status,
            [.. reply.Items.Select(static i => new LibraryDeletionItemSnapshot(i.ObjectId, i.Status))],
            reply.CopiesDeleted,
            reply.FreedBytes,
            reply.KeptElsewhere);

    internal static LibraryPageSnapshot ToPage(ListLibraryFilesReply reply)
        => new(
            reply.Status,
            [.. reply.Items.Select(static f => new LibraryFileSnapshot(
                f.ObjectId,
                f.MessageId,
                f.Place,
                f.Kind,
                f.PlaceName,
                f.PlaceIsPrivate,
                f.PlaceIsArchived,
                f.PlaceIsDeleted,
                f.SenderName,
                f.SenderIsErased,
                f.SenderIsCustomer,
                f.SenderIsGroupMember,
                f.CreatedAtUnixMs,
                f.SizeBytes,
                f.Width,
                f.Height,
                f.ContentType,
                f.FileName,
                f.HasText,
                f.IsAlsoElsewhere,
                f.MayOpen))],
            reply.HasMore);

    internal static LibraryFiguresSnapshot ToFigures(RequestLibraryFiguresReply reply)
        => new(
            reply.Status,
            [.. reply.Totals.Select(static t => new LibraryTotalSnapshot(
                t.Kind,
                t.Count,
                t.SizeBytes))],
            [.. reply.Senders.Select(static s => new LibrarySenderSnapshot(
                s.Id,
                s.Name,
                s.IsErased,
                s.IsCustomer,
                s.IsGroupMember,
                s.Count,
                s.SizeBytes))],
            [.. reply.Places.Select(static p => new LibraryPlaceSnapshot(
                p.PlaceId,
                p.Place,
                p.Name,
                p.IsPrivate,
                p.IsArchived,
                p.IsDeleted,
                p.Count,
                p.SizeBytes))],
            reply.AsOfUnixMs);

    internal static LibraryLinksSnapshot ToLinks(RequestLibraryLinksReply reply)
        => new(reply.Status, [.. reply.Links.Select(static l => new LibraryLinkSnapshot(l.ObjectId, l.Status, l.Url, l.FileName, l.SenderName))]);
}
