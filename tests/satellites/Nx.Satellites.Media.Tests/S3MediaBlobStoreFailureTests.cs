// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Satellites.Media.Tests;

/// <summary>A bucket that gives no answer is a storage failure of the store, whatever the SDK throws; no container needed.</summary>
public sealed class S3MediaBlobStoreFailureTests
{
    [Theory]
    [InlineData("put")]
    [InlineData("get")]
    [InlineData("delete")]
    public async Task RefusedConnection_IsAStorageFailure(string call)
    {
        using S3MediaBlobStore store = LoopbackS3Store.Store(LoopbackS3Store.ClosedPort());

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => Call(store, call, default)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("put")]
    [InlineData("get")]
    [InlineData("delete")]
    public async Task ConnectionClosedWithoutAnAnswer_IsAStorageFailure(string call)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource stop = new();
        Task server = CloseEveryConnectionAsync(listener, stop.Token);
        using S3MediaBlobStore store = LoopbackS3Store.Store(((IPEndPoint)listener.LocalEndpoint).Port);

        _ = await Assert.ThrowsAsync<MediaStorageException>(() => Call(store, call, default)).ConfigureAwait(true);

        await stop.CancelAsync().ConfigureAwait(true);
        await server.ConfigureAwait(true);
    }

    [Theory]
    [InlineData("put")]
    [InlineData("get")]
    [InlineData("delete")]
    public async Task CancelledCaller_KeepsItsCancellation(string call)
    {
        using S3MediaBlobStore store = LoopbackS3Store.Store(LoopbackS3Store.ClosedPort());
        using CancellationTokenSource caller = new();
        await caller.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Call(store, call, caller.Token)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(100, "Media download failed.")]
    [InlineData(2000, "Media object is too large.")]
    public async Task Get_OfABodyThatEndsBeforeItsDeclaredLength_OrDeclaresMoreThanTheCap_IsAStorageFailure(int declared, string message)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using CancellationTokenSource stop = new();
        Task server = AnswerShortAsync(listener, declared, stop.Token);
        using S3MediaBlobStore store = LoopbackS3Store.Store(((IPEndPoint)listener.LocalEndpoint).Port);

        MediaStorageException failure = await Assert.ThrowsAsync<MediaStorageException>(() => store.GetAsync("a/b", 1024, default)).ConfigureAwait(true);

        Assert.Equal(message, failure.Message);
        await stop.CancelAsync().ConfigureAwait(true);
        await server.ConfigureAwait(true);
    }

    private static Task Call(S3MediaBlobStore store, string call, CancellationToken ct)
        => call switch
        {
            "put" => store.PutAsync("a/b", MediaTestBytes.Png, "image/png", ct),
            "get" => store.GetAsync("a/b", 1024, ct),
            _ => store.DeleteAsync("a/b", ct),
        };

    // Declares a length, sends ten bytes of it and closes.
    private static async Task AnswerShortAsync(TcpListener listener, int declared, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        byte[] answer = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {declared}\r\nConnection: close\r\n\r\n0123456789");
        try
        {
            while (true)
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = await client.GetStream().ReadAsync(buffer, ct).ConfigureAwait(false);
                await client.GetStream().WriteAsync(answer, ct).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);
            }
        }
        catch (OperationCanceledException)
        {
            // The test is over.
        }
    }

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
