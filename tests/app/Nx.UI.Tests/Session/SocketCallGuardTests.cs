// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Tests of <see cref="SocketCallGuard"/>.</summary>
public sealed class SocketCallGuardTests
{
    [Fact]
    public async Task StatusAsync_Throws_ReturnsFault()
    {
        OpStatus status = await SocketCallGuard
            .StatusAsync(() => throw new InvalidOperationException("boom"))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, status);
    }

    [Fact]
    public async Task StatusAsync_Cancelled_Propagates()
    {
        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => SocketCallGuard.StatusAsync(() => throw new OperationCanceledException())).ConfigureAwait(true);
    }

    [Fact]
    [SuppressMessage("Design", "CA2201:Do not raise reserved exception types", Justification = "Pins that the guard lets OutOfMemoryException escape.")]
    public async Task StatusAsync_OutOfMemory_Propagates()
    {
        _ = await Assert.ThrowsAsync<OutOfMemoryException>(
            () => SocketCallGuard.StatusAsync(() => throw new OutOfMemoryException())).ConfigureAwait(true);
    }

    [Fact]
    public async Task OutcomeAsync_Throws_ReturnsSuppliedFault()
    {
        string outcome = await SocketCallGuard
            .OutcomeAsync<string>(() => throw new InvalidOperationException("boom"), "fault")
            .ConfigureAwait(true);

        Assert.Equal("fault", outcome);
    }

    [Fact]
    public async Task OutcomeAsync_Success_ReturnsOutcome()
    {
        string outcome = await SocketCallGuard.OutcomeAsync(() => Task.FromResult("ok"), "fault").ConfigureAwait(true);

        Assert.Equal("ok", outcome);
    }

    private static RequestRejectedException Rejection(ProtocolReason reason)
        => new(reason, ProtocolAdvice.RETRY, 0x2010, 7, TimeSpan.FromSeconds(1), 3);

    [Fact]
    public async Task StatusAsync_RateLimitedRejection_ReturnsOpStatusRateLimited()
    {
        OpStatus status = await SocketCallGuard
            .StatusAsync(() => throw Rejection(ProtocolReason.RATE_LIMITED))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.RateLimited, status);
    }

    [Fact]
    public async Task StatusAsync_NonRateLimitRejection_ReturnsMappedStatus()
    {
        OpStatus status = await SocketCallGuard
            .StatusAsync(() => throw Rejection(ProtocolReason.SERVICE_UNAVAILABLE))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, status);
    }

    [Fact]
    public async Task OutcomeAsync_RateLimitedRejection_ReturnsSuppliedFault()
    {
        int result = await SocketCallGuard
            .OutcomeAsync<int>(() => throw Rejection(ProtocolReason.RATE_LIMITED), -1)
            .ConfigureAwait(true);

        Assert.Equal(-1, result);
    }
}
