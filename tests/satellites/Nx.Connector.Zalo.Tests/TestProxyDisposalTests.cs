// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Connector.Zalo.Tests;

/// <summary>A connection the proxy is still serving must not outlive the proxy and fault in another test.</summary>
public sealed class TestProxyDisposalTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData(false, "GET http://provider.invalid/ HT")]
    [InlineData(true, "\u0005")]
    public async Task Dispose_InTheMiddleOfARequest_ReturnsOnlyWhenTheConnectionHasEnded(bool socks, string start)
    {
        TaskCompletionSource closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using TestProxy proxy = TestProxy.Start(socks);
        proxy.Closing = () =>
        {
            closing.SetResult();
            return release.Task;
        };
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Port).ConfigureAwait(true);
        await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(start)).ConfigureAwait(true);
        await ProxyTestKit.WaitUntilAsync(() => proxy.Connections.Count == 1).ConfigureAwait(true);

        // The client keeps the connection open: only the disposal can end it.
        Task disposal = proxy.DisposeAsync().AsTask();
        await closing.Task.WaitAsync(s_wait).ConfigureAwait(true);

        // The connection is held open here, so a disposal that waits for it cannot return.
        Task first = await Task.WhenAny(disposal, Task.Delay(TimeSpan.FromMilliseconds(500))).ConfigureAwait(true);
        Assert.NotSame(disposal, first);

        release.SetResult();
        await disposal.WaitAsync(s_wait).ConfigureAwait(true);
        Assert.True(Assert.Single(proxy.Connections).IsCompletedSuccessfully);
    }
}
