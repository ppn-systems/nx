// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services;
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
}
