// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;

namespace Nx.Handlers.Internal;

/// <summary>Copies the packets of the file library in and out.</summary>
internal static class LibraryWireMapper
{
    public static LibraryListFilter ToFilter(ListLibraryFiles packet) => new()
    {
        Sort = packet.Sort,
        Place = packet.Place,
        Kind = packet.Kind,
        SenderId = packet.SenderMemberId,
        RoomId = packet.RoomId,
        ConversationId = packet.ConversationId,
        SenderContactId = packet.SenderContactId,
        FromUtc = ToTime(packet.FromUnixMs),
        ToUtc = ToTime(packet.ToUnixMs),
        MinSizeBytes = packet.MinSizeBytes,
        AfterObjectId = packet.AfterObjectId,
        AfterSizeBytes = packet.AfterSizeBytes,
        Limit = packet.Limit,
    };

    public static (IFileLibraryService Service, Guid[] ObjectIds, LibraryLinkIntent Intent) ToLinkRequest(
        IFileLibraryService service,
        RequestLibraryLinks packet)
        => (service, [.. packet.ObjectIds], packet.Intent);

    public static (IFileDeletionService Service, Guid[] ObjectIds, bool WithCopies) ToDeletionRequest(
        IFileDeletionService service,
        DeleteLibraryFiles packet)
        => (service, [.. packet.ObjectIds], packet.WithCopies);

    public static void Fill(DeleteLibraryFilesReply reply, FileDeletionOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Items = [.. outcome.Items.Select(static i => new LibraryDeletionWire { ObjectId = i.ObjectId, Status = i.Status })];
        reply.CopiesDeleted = outcome.CopiesDeleted;
        reply.FreedBytes = outcome.FreedBytes;
        reply.KeptElsewhere = outcome.KeptElsewhere;
    }

    public static void Fill(ListLibraryFilesReply reply, LibraryListOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Items = [.. outcome.Items.Select(static r => new LibraryFileWire
        {
            ObjectId = r.ObjectId,
            MessageId = r.MessageId,
            Place = r.Place,
            Kind = r.Kind,
            PlaceId = r.PlaceId,
            PlaceName = r.PlaceName,
            PlaceIsPrivate = r.PlaceIsPrivate,
            PlaceIsArchived = r.PlaceIsArchived,
            PlaceIsDeleted = r.PlaceIsDeleted,
            SenderMemberId = r.SenderId,
            SenderName = r.SenderName,
            SenderIsErased = r.SenderIsErased,
            SenderIsCustomer = r.SenderIsCustomer,
            SenderIsGroupMember = r.SenderIsGroupMember,
            CreatedAtUnixMs = r.CreatedAtUtc.ToUnixTimeMilliseconds(),
            SizeBytes = r.SizeBytes,
            Width = r.Width,
            Height = r.Height,
            ContentType = r.ContentType,
            FileName = r.FileName,
            HasText = r.HasText,
            IsAlsoElsewhere = r.IsAlsoElsewhere,
            MayOpen = r.MayOpen,
        })];
        reply.HasMore = outcome.HasMore;
    }

    public static void Fill(RequestLibraryFiguresReply reply, LibraryFiguresOutcome outcome)
    {
        LibraryFigures? figures = outcome.Figures;
        reply.Status = outcome.Status;
        reply.Totals = figures is null ? [] : [.. figures.Totals.Select(static t => new LibraryTotalWire
        {
            Place = t.Place,
            Kind = t.Kind,
            Count = t.Count,
            SizeBytes = t.SizeBytes,
        })];
        reply.Senders = figures is null ? [] : [.. figures.Senders.Select(static s => new LibrarySenderWire
        {
            Id = s.SenderId,
            Name = s.Name,
            IsErased = s.IsErased,
            IsCustomer = s.IsCustomer,
            IsGroupMember = s.IsGroupMember,
            Count = s.Count,
            SizeBytes = s.SizeBytes,
        })];
        reply.Places = figures is null ? [] : [.. figures.Places.Select(static p => new LibraryPlaceWire
        {
            PlaceId = p.PlaceId,
            Place = p.Place,
            Name = p.Name,
            IsPrivate = p.IsPrivate,
            IsArchived = p.IsArchived,
            IsDeleted = p.IsDeleted,
            Count = p.Count,
            SizeBytes = p.SizeBytes,
        })];
        reply.AsOfUnixMs = figures is null ? 0 : outcome.ReadAt.ToUnixTimeMilliseconds();
    }

    public static void Fill(RequestLibraryLinksReply reply, LibraryLinksOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Links = [.. outcome.Links.Select(static l => new LibraryLinkWire
        {
            ObjectId = l.ObjectId,
            Status = l.Status,
            Url = l.Url,
            FileName = l.FileName,
            SenderName = l.SenderName,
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
