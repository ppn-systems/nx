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
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Storage;

/// <summary>The picture library.</summary>
internal sealed class PictureLibrarySocketClient : IPictureLibrarySocketClient
{
    private readonly ISocketRequestChannel _channel;

    public PictureLibrarySocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<PicturePageSnapshot> ListAsync(PictureQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _channel.RequestPooledAsync<ListPictures, ListPicturesReply, PicturePageSnapshot>(
            packet =>
            {
                packet.Sort = query.Sort;
                packet.Place = query.Place;
                packet.SenderId = query.SenderId;
                packet.RoomId = query.RoomId;
                packet.FromUnixMs = query.FromUnixMs;
                packet.ToUnixMs = query.ToUnixMs;
                packet.MinSizeBytes = query.MinSizeBytes;
                packet.AfterMessageId = query.After?.MessageId ?? Guid.Empty;
                packet.AfterSizeBytes = query.After?.SizeBytes ?? 0;
                packet.Limit = query.Limit;
            },
            static reply => ToPage(reply),
            ct);
    }

    /// <inheritdoc />
    public async Task<PictureFiguresSnapshot> GetFiguresAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<RequestPictureFigures> lease = PacketFactory<RequestPictureFigures>.Acquire();
        using RequestPictureFiguresReply reply = await _channel
            .RequestAsync<RequestPictureFiguresReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToFigures(reply);
    }

    /// <inheritdoc />
    public Task<PictureLinksSnapshot> GetLinksAsync(
        IReadOnlyList<Guid> messageIds,
        PictureLinkIntent intent,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        return _channel.RequestPooledAsync<RequestPictureLinks, RequestPictureLinksReply, PictureLinksSnapshot>(
            packet =>
            {
                packet.MessageIds = [.. messageIds];
                packet.Intent = intent;
            },
            static reply => ToLinks(reply),
            ct);
    }

    internal static PicturePageSnapshot ToPage(ListPicturesReply reply)
        => new(
            reply.Status,
            [.. reply.Items.Select(static p => new PictureSnapshot(
                p.MessageId,
                p.ObjectId,
                p.RoomId,
                p.Place,
                p.PlaceName,
                p.PlaceIsArchived,
                p.PlaceIsDeleted,
                p.SenderId,
                p.SenderName,
                p.SenderIsErased,
                p.SentAtUnixMs,
                p.SizeBytes,
                p.Width,
                p.Height,
                p.ContentType,
                p.HasText,
                p.IsAlsoElsewhere))],
            reply.HasMore);

    internal static PictureFiguresSnapshot ToFigures(RequestPictureFiguresReply reply)
        => new(
            reply.Status,
            reply.ChannelCount,
            reply.ChannelBytes,
            reply.DirectCount,
            reply.DirectBytes,
            [.. reply.Senders.Select(static s => new PictureSenderSnapshot(s.MemberId, s.Name, s.IsErased, s.Count, s.SizeBytes))],
            [.. reply.Places.Select(static p => new PicturePlaceSnapshot(
                p.RoomId, p.Place, p.Name, p.OtherName, p.IsArchived, p.IsDeleted, p.Count, p.SizeBytes))],
            reply.AsOfUnixMs);

    internal static PictureLinksSnapshot ToLinks(RequestPictureLinksReply reply)
        => new(reply.Status, [.. reply.Links.Select(static l => new PictureLinkSnapshot(l.MessageId, l.Status, l.Url, l.FileName))]);
}
