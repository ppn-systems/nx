// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Satellites.Media.Tests;

/// <summary>A bucket that gives no answer is a storage failure of the store, whatever the SDK throws; no container needed.</summary>
public sealed class S3MediaBlobStoreFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedConnection_IsAStorageFailure(bool delete)
    {
        using S3MediaBlobStore store = S3FailureServer.Store(S3FailureServer.ClosedPort());

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => Call(store, delete, default)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectionClosedWithoutAnAnswer_IsAStorageFailure(bool delete)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource stop = new();
        Task server = CloseEveryConnectionAsync(listener, stop.Token);
        using S3MediaBlobStore store = S3FailureServer.Store(((IPEndPoint)listener.LocalEndpoint).Port);

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => Call(store, delete, default)).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await server.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledCaller_KeepsItsCancellation(bool delete)
    {
        using S3MediaBlobStore store = S3FailureServer.Store(S3FailureServer.ClosedPort());
        using CancellationTokenSource caller = new();
        await caller.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Call(store, delete, caller.Token)).ConfigureAwait(true);
    }

    private static Task Call(S3MediaBlobStore store, bool delete, CancellationToken ct)
        => delete ? store.DeleteAsync("a/b", ct) : store.PutAsync("a/b", MediaTestBytes.Png, "image/png", ct);

    // Reads the start of the request, then closes.
    private static async Task CloseEveryConnectionAsync(TcpListener listener, CancellationToken ct)
    {
        byte[] buffer = new byte[1024];
        try
        {
            while (true)
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = await client.GetStream().ReadAsync(buffer, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The test is over.
        }
    }
}
