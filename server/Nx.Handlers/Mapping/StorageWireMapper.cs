// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Mapping;

internal static class StorageWireMapper
{
    public static RequestObjectUploadTicketCommand ToUploadCommand(RequestObjectUploadTicket packet)
        => new()
        {
            Purpose = packet.Purpose,
            RoomId = packet.RoomId == Guid.Empty ? null : new RoomId(packet.RoomId),
            OriginalFileName = packet.OriginalFileName,
            ContentType = packet.ContentType,
            SizeBytes = packet.SizeBytes,
            ImageWidth = packet.ImageWidth,
            ImageHeight = packet.ImageHeight,
        };

    public static RequestObjectUploadTicketCommand ToUploadCommand(RequestObjectUploadLink packet)
        => new()
        {
            Purpose = packet.Purpose,
            OriginalFileName = packet.OriginalFileName,
            ContentType = packet.ContentType,
            SizeBytes = packet.SizeBytes,
        };

    public static void Fill(RequestObjectUploadLinkReply reply, RequestObjectUploadLinkOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.ObjectId = outcome.ObjectId.Value;
        reply.Url = outcome.Link?.Url ?? string.Empty;
        reply.ContentType = outcome.ContentType;
        reply.Headers = [.. (outcome.Link?.Headers ?? new Dictionary<string, string>()).Select(static h => new StorageLinkHeaderWire { Name = h.Key, Value = h.Value })];
    }

    public static void Fill(RequestObjectDownloadLinkReply reply, RequestObjectDownloadLinkOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.Url = outcome.Link?.Url ?? string.Empty;
    }

    public static void Refuse(RequestObjectUploadLinkReply reply, OpStatus status)
    {
        reply.Status = status;
        reply.ObjectId = Guid.Empty;
        reply.Url = string.Empty;
        reply.ContentType = string.Empty;
        reply.Headers = [];
    }

    public static void Refuse(RequestObjectDownloadLinkReply reply, OpStatus status)
    {
        reply.Status = status;
        reply.Url = string.Empty;
    }

    // Every member of the pooled reply is assigned, so nothing of an earlier answer can remain.
    public static void Fill(GetStorageUsageReply reply, StorageUsageOutcome outcome)
    {
        StorageUsageFigures? figures = outcome.Status == OpStatus.Ok ? outcome.Figures : null;
        reply.Status = outcome.Status;
        reply.TotalBytes = figures?.TotalBytes ?? 0;
        reply.PendingBytes = figures?.PendingBytes ?? 0;
        reply.WaitingBytes = figures?.WaitingBytes ?? 0;
        reply.DirectMessageBytes = figures?.DirectMessageBytes ?? 0;
        reply.OtherRoomBytes = figures?.OtherRoomBytes ?? 0;
        reply.LimitBytes = outcome.LimitBytes;
        reply.CeilingBytes = outcome.CeilingBytes;
        reply.Purposes = [.. (figures?.Purposes ?? []).Select(static p => new StoragePurposeUsageWire { Purpose = p.Purpose, SizeBytes = p.SizeBytes })];
        reply.Months = [.. (figures?.Months ?? []).Select(static m => new StorageMonthUsageWire { MonthStartUnixMs = m.MonthStartUtc.ToUnixTimeMilliseconds(), SizeBytes = m.SizeBytes })];
        reply.Members = Holders(figures?.Members ?? []);
        reply.Rooms = Holders(figures?.Rooms ?? []);
        reply.AsOfUnixMs = figures is null ? 0 : outcome.AsOf.ToUnixTimeMilliseconds();
    }

    public static void Fill(GetStorageLevelReply reply, StorageLevelOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.LimitBytes = outcome.LimitBytes;
        reply.UsedBytes = outcome.UsedBytes;
    }

    private static StorageHolderUsageWire[] Holders(IReadOnlyList<StorageHolderUsage> holders)
        => [.. holders.Select(static h => new StorageHolderUsageWire { Name = h.Name, SizeBytes = h.SizeBytes })];
}
