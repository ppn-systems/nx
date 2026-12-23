// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Internal;

internal static class StorageWireMapper
{
    public static RequestObjectUploadCommand ToUploadCommand(RequestObjectUpload packet)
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

    // Every member of the pooled reply is assigned, so nothing of an earlier answer can remain.
    public static void Fill(RequestStorageUsageReply reply, StorageUsageOutcome outcome)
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

    public static void Fill(RequestStorageLevelReply reply, StorageLevelOutcome outcome)
    {
        reply.Status = outcome.Status;
        reply.LimitBytes = outcome.LimitBytes;
        reply.UsedBytes = outcome.UsedBytes;
    }

    private static StorageHolderUsageWire[] Holders(IReadOnlyList<StorageHolderUsage> holders)
        => [.. holders.Select(static h => new StorageHolderUsageWire { Id = h.Id, Name = h.Name, SizeBytes = h.SizeBytes })];
}
