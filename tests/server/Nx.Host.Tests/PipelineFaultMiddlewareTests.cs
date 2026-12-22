// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nx.Handlers.Middleware;
using NSubstitute;
using Xunit;

namespace Nx.Host.Tests;

public sealed class PipelineFaultMiddlewareTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CancelledOrClosedConnection_StaysSilent(bool tokenCancelled, bool connectionDisposed)
    {
        using CancellationTokenSource cancellation = new();
        if (tokenCancelled)
        {
            await cancellation.CancelAsync().ConfigureAwait(true);
        }

        IPacketContext<IPacket> context = Substitute.For<IPacketContext<IPacket>>();
        IConnection connection = Substitute.For<IConnection>();
        _ = connection.IsDisposed.Returns(connectionDisposed);
        _ = context.Connection.Returns(connection);
        _ = context.CancellationToken.Returns(cancellation.Token);
        CapturingLogger logger = new();

        static ValueTask Cancelled(CancellationToken ct) => ValueTask.FromException(new OperationCanceledException());
        // Both boundaries, nested as in the pipeline.
        HandlerTimeoutMiddleware timeout = new(logger);
        await new PipelineFaultMiddleware(logger)
            .InvokeAsync(context, _ => timeout.InvokeAsync(context, Cancelled))
            .ConfigureAwait(true);

        Assert.Empty(logger.Entries);
        _ = context.DidNotReceive().Sender;
    }

    [Fact]
    public void FaultBoundary_IsOutsideEveryOtherNxMiddleware()
    {
        int[] others = [.. typeof(PipelineFaultMiddleware).Assembly.GetTypes()
            .Where(type => type != typeof(PipelineFaultMiddleware) && type.IsAssignableTo(typeof(IPacketMiddleware<IPacket>)))
            .Select(type => type.GetCustomAttribute<MiddlewareOrderAttribute>()!.Order)];

        Assert.NotEmpty(others);
        Assert.All(others, order => Assert.True(order > typeof(PipelineFaultMiddleware).GetCustomAttribute<MiddlewareOrderAttribute>()!.Order));
    }
}
