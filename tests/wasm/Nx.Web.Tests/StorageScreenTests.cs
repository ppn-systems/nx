// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Text;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The storage page: one request, the limit in gigabytes and the warning level.</summary>
public sealed class StorageScreenTests
{
    private readonly IStorageSocketClient _client = Substitute.For<IStorageSocketClient>();
    private bool _allowed = true;

    [Theory]
    [InlineData("", true, 0L)]
    [InlineData("  ", true, 0L)]
    [InlineData("2", true, 2L << 30)]
    [InlineData("1,5", true, 3L << 29)]
    [InlineData("1.5", true, 3L << 29)]
    [InlineData("0", false, 0L)]
    [InlineData("-1", false, 0L)]
    [InlineData("1.000,5", false, 0L)]
    [InlineData("abc", false, 0L)]
    public void Limit_IsReadInGigabytes(string text, bool accepted, long bytes)
    {
        Assert.Equal(accepted, StorageScreen.TryReadLimit(text, out long read));
        Assert.Equal(bytes, read);
    }

    [Theory]
    [InlineData(50, 0, 0, 0, false, false)]
    [InlineData(79, 100, 0, 79, false, false)]
    [InlineData(80, 100, 0, 80, true, false)]
    [InlineData(100, 100, 0, 100, true, true)]
    [InlineData(90, 0, 100, 90, true, false)]
    [InlineData(90, 1000, 100, 90, true, false)]
    [InlineData(90, 100, 1000, 90, true, false)]
    public void Level_UsesTheLowerOfLimitAndCeiling(long used, long limit, long ceiling, int percent, bool near, bool full)
    {
        StorageLevel level = StorageLevel.Of(new StorageUsageSnapshot { Status = OpStatus.Ok, TotalBytes = used, LimitBytes = limit, CeilingBytes = ceiling });

        Assert.Equal((percent, near, full), (level.Percent, level.IsNearLimit, level.IsFull));
    }

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1.023 B")]
    [InlineData(1536L, "1,5 KB")]
    [InlineData(5L << 30, "5 GB")]
    public void Bytes_ReadInTheReadersCulture(long bytes, string expected)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            Assert.Equal(expected, ByteText.Format(bytes));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public async Task Load_AsksOnce_AndKeepsTheFigures()
    {
        this.Returns(OpStatus.Ok, limit: 2L << 30);
        StorageScreen screen = this.Screen();

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal("2", screen.LimitInput);
        Assert.Equal(10, screen.Usage!.TotalBytes);
        Assert.Null(screen.LoadErrorKey);
        _ = await _client.Received(1).GetStorageUsageAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Load_WhenRefused_SaysWhyAndShowsNoFigure()
    {
        this.Returns(OpStatus.Forbidden);
        StorageScreen screen = this.Screen();

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.NotNull(screen.LoadErrorKey);
        Assert.Null(screen.Usage);
    }

    [Theory]
    [InlineData("abc", "Storage_Error_Number")]
    [InlineData("3", "Storage_Error_Ceiling")]
    public async Task Save_WhatCannotBeHeld_SendsNothing(string text, string errorKey)
    {
        this.Returns(OpStatus.Ok, ceiling: 2L << 30);
        StorageScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);
        screen.LimitInput = text;

        Assert.False(await screen.SaveLimitAsync().ConfigureAwait(true));
        Assert.Equal(errorKey, screen.SaveErrorKey);
        _ = await _client.DidNotReceive().SetStorageLimitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Save_SendsTheBytes_AndReadsTheFiguresAgain()
    {
        this.Returns(OpStatus.Ok);
        _ = _client.SetStorageLimitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        StorageScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);
        screen.LimitInput = "2";

        Assert.True(await screen.SaveLimitAsync().ConfigureAwait(true));
        _ = await _client.Received(1).SetStorageLimitAsync(2L << 30, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _client.Received(2).GetStorageUsageAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Save_WithoutTheRight_SendsNothing()
    {
        _allowed = false;
        StorageScreen screen = this.Screen();
        screen.LimitInput = "2";

        Assert.False(screen.CanManage);
        Assert.False(await screen.SaveLimitAsync().ConfigureAwait(true));
        _ = await _client.DidNotReceive().SetStorageLimitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Level_LeavesUnfinishedUploadsOut()
    {
        StorageLevel level = StorageLevel.Of(new StorageUsageSnapshot { Status = OpStatus.Ok, TotalBytes = 100, PendingBytes = 40, LimitBytes = 100 });

        Assert.Equal((60L, false), (level.UsedBytes, level.IsFull));
        await Task.CompletedTask.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(1325395043L)] // 1.2345 GB: the field shows three decimals of it.
    [InlineData(1L)]
    public async Task Save_OfAnUntouchedField_KeepsTheStoredNumber(long stored)
    {
        this.Returns(OpStatus.Ok, limit: stored);
        _ = _client.SetStorageLimitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        StorageScreen screen = this.Screen();
        await screen.LoadAsync().ConfigureAwait(true);

        Assert.False(screen.IsLimitEdited);
        Assert.True(await screen.SaveLimitAsync().ConfigureAwait(true));
        _ = await _client.Received(1).SetStorageLimitAsync(stored, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        screen.LimitInput = "7";
        Assert.True(screen.IsLimitEdited);
    }

    [Fact]
    public async Task Remainders_MakeEveryListAddUpToWhatDoesNotWaitForDeletion()
    {
        _ = _client.GetStorageUsageAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new StorageUsageSnapshot
        {
            Status = OpStatus.Ok,
            TotalBytes = 100,
            WaitingBytes = 10,
            DirectMessageBytes = 5,
            OtherRoomBytes = 6,
            Months = [new StorageMonthSnapshot(0, 70)],
            Members = [new StorageHolderSnapshot(Guid.CreateVersion7(), "An", 60)],
            Rooms = [new StorageHolderSnapshot(Guid.CreateVersion7(), "Phòng", 20)],
        }));
        StorageScreen screen = this.Screen();

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal((20L, 30L, 59L), (screen.EarlierMonthsBytes, screen.OtherMembersBytes, screen.NoRoomBytes));
    }

    private StorageScreen Screen() => new(() => _client, _ => _allowed);

    private void Returns(OpStatus status, long limit = 0, long ceiling = 0)
        => _ = _client.GetStorageUsageAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StorageUsageSnapshot { Status = status, TotalBytes = 10, LimitBytes = limit, CeilingBytes = ceiling }));
}
