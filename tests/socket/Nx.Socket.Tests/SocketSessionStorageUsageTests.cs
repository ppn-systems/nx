// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Storage;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionStorageUsageTests
{
    [Fact]
    public void Usage_KeepsEveryFigureInItsPlace()
    {
        Guid room = Guid.CreateVersion7();
        using RequestStorageUsageReply reply = new()
        {
            Status = OpStatus.Ok,
            TotalBytes = 1,
            PendingBytes = 2,
            WaitingBytes = 3,
            DirectMessageBytes = 4,
            OtherRoomBytes = 5,
            LimitBytes = 6,
            CeilingBytes = 7,
            Purposes = [new StoragePurposeUsageWire { Purpose = StorageObjectPurpose.DataExport, SizeBytes = 8 }],
            Months = [new StorageMonthUsageWire { MonthStartUnixMs = 9, SizeBytes = 10 }],
            Members = [new StorageHolderUsageWire { Id = room, Name = "member", SizeBytes = 11 }],
            Rooms = [new StorageHolderUsageWire { Id = room, Name = "room", SizeBytes = 12 }],
            AsOfUnixMs = 13,
        };

        StorageUsageSnapshot usage = StorageSocketClient.ToUsage(reply);

        Assert.Equal(
            (1L, 2L, 3L, 4L, 5L, 6L, 7L),
            (usage.TotalBytes, usage.PendingBytes, usage.WaitingBytes, usage.DirectMessageBytes, usage.OtherRoomBytes, usage.LimitBytes, usage.CeilingBytes));
        Assert.Equal([new StoragePurposeSnapshot(StorageObjectPurpose.DataExport, 8)], usage.Purposes);
        Assert.Equal([new StorageMonthSnapshot(9, 10)], usage.Months);
        Assert.Equal([new StorageHolderSnapshot(room, "member", 11)], usage.Members);
        Assert.Equal([new StorageHolderSnapshot(room, "room", 12)], usage.Rooms);
        Assert.Equal(13, usage.AsOfUnixMs);
    }

    [Fact]
    public void Usage_WhenRefused_CarriesOnlyTheStatus()
    {
        using RequestStorageUsageReply reply = new() { Status = OpStatus.Forbidden, TotalBytes = 1 };

        StorageUsageSnapshot usage = StorageSocketClient.ToUsage(reply);

        Assert.Equal((OpStatus.Forbidden, 0L), (usage.Status, usage.TotalBytes));
    }
}
