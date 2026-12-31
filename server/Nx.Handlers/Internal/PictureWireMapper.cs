// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Abstractions.Storage;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;

namespace Nx.Handlers.Internal;

/// <summary>Copies the packets of the picture library in and out.</summary>
internal static class PictureWireMapper
{
    public static PictureListFilter ToFilter(ListPictures packet) => new()
    {
        Sort = packet.Sort,
        Place = packet.Place,
        SenderId = packet.SenderId,
        RoomId = packet.RoomId,
        FromUtc = ToTime(packet.FromUnixMs),
        ToUtc = ToTime(packet.ToUnixMs),
        MinSizeBytes = packet.MinSizeBytes,
        AfterMessageId = packet.AfterMessageId,
        AfterSizeBytes = packet.AfterSizeBytes,
        Limit = packet.Limit,
    };

    public static (IPictureLibraryService Service, Guid[] MessageIds, PictureLinkIntent Intent) ToLinkRequest(
        IPictureLibraryService service,
        RequestPictureLinks packet)
        => (service, [.. packet.MessageIds], packet.Intent);

    public static void Fill(ListPicturesReply reply, PictureListOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Items = [.. outcome.Items.Select(static r => new PictureWire
        {
            MessageId = r.MessageId,
            ObjectId = r.ObjectId,
            RoomId = r.RoomId,
            Place = r.Place,
            PlaceName = r.PlaceName,
            PlaceIsArchived = r.PlaceIsArchived,
            PlaceIsDeleted = r.PlaceIsDeleted,
            SenderId = r.SenderId,
            SenderName = r.SenderName,
            SenderIsErased = r.SenderIsErased,
            SentAtUnixMs = r.SentAtUtc.ToUnixTimeMilliseconds(),
            SizeBytes = r.SizeBytes,
            Width = r.Width,
            Height = r.Height,
            ContentType = r.ContentType,
            HasText = r.HasText,
            IsAlsoElsewhere = r.IsAlsoElsewhere,
        })];
        reply.HasMore = outcome.HasMore;
    }

    public static void Fill(RequestPictureFiguresReply reply, PictureFiguresOutcome outcome)
    {
        PictureFigures? figures = outcome.Figures;
        reply.Status = outcome.Status;
        reply.ChannelCount = figures?.Channels.Count ?? 0;
        reply.ChannelBytes = figures?.Channels.SizeBytes ?? 0;
        reply.DirectCount = figures?.Direct.Count ?? 0;
        reply.DirectBytes = figures?.Direct.SizeBytes ?? 0;
        reply.Senders = figures is null ? [] : [.. figures.Senders.Select(static s => new PictureSenderWire
        {
            MemberId = s.MemberId,
            Name = s.Name,
            IsErased = s.IsErased,
            Count = s.Count,
            SizeBytes = s.SizeBytes,
        })];
        reply.Places = figures is null ? [] : [.. figures.Places.Select(static p => new PicturePlaceWire
        {
            RoomId = p.RoomId,
            Place = p.Place,
            Name = p.Name,
            OtherName = p.OtherName,
            IsArchived = p.IsArchived,
            IsDeleted = p.IsDeleted,
            Count = p.Count,
            SizeBytes = p.SizeBytes,
        })];
        reply.AsOfUnixMs = figures is null ? 0 : outcome.ReadAt.ToUnixTimeMilliseconds();
    }

    public static void Fill(RequestPictureLinksReply reply, PictureLinksOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Links = [.. outcome.Links.Select(static l => new PictureLinkWire
        {
            MessageId = l.MessageId,
            Status = l.Status,
            Url = l.Url,
            FileName = l.FileName,
        })];
    }

    // A value outside the range of a time is no bound a caller can mean: it becomes the nearest one.
    private static DateTimeOffset? ToTime(long unixMs)
        => unixMs == 0
            ? null
            : DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(
                unixMs,
                DateTimeOffset.MinValue.ToUnixTimeMilliseconds(),
                DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()));
}
