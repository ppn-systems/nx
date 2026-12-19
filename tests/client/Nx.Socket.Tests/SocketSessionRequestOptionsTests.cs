// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.SDK.Options;
using Nx.Contracts.Chat;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionRequestOptionsTests
{
    private sealed class CapturedException : Exception
    {
    }

    [Fact]
    public void BuildRequestOptions_None_FailsFastWithoutRetry()
    {
        RequestOptions options = SocketSession.BuildRequestOptions(10_000, RequestRetryMode.None);

        Assert.True(options.FailOnDirective);
        Assert.False(options.RetryOnRejection);
        Assert.Equal(0, options.RetryCount);
        Assert.Equal(0, options.DeadlineMs);
        Assert.True(options.Encrypt);
        Assert.Equal(10_000, options.TimeoutMs);
    }

    [Fact]
    public void BuildRequestOptions_Idempotent_RetriesBounded()
    {
        RequestOptions options = SocketSession.BuildRequestOptions(10_000, RequestRetryMode.Idempotent);

        Assert.True(options.FailOnDirective);
        Assert.True(options.RetryOnRejection);
        Assert.Equal(2, options.RetryCount);
        Assert.Equal(300, options.RetryDelayMs);
        Assert.Equal(20_000, options.DeadlineMs);
        Assert.Equal(5_000, options.MaxRetryAfterMs);
    }

    [Fact]
    public async Task IdempotentCalls_UseRetryOptions()
    {
        Guid id = Guid.CreateVersion7();
        Func<SocketSession, Task>[] calls =
        [
            s => s.SyncRoomAsync(id, 0),
            s => s.SyncRoomsAsync(),
            s => s.GetRoomHistoryAsync(id, 10),
            s => s.SendMessageAsync(id, Guid.CreateVersion7(), "x"),
        ];

        foreach (Func<SocketSession, Task> call in calls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.True(options.RetryOnRejection);
            Assert.True(options.FailOnDirective);
        }
    }

    [Fact]
    public async Task NonIdempotentCalls_FailFastButNeverRetry()
    {
        Guid id = Guid.CreateVersion7();
        Func<SocketSession, Task>[] calls =
        [
            s => s.OpenDirectRoomAsync(id),
            s => s.CreateChannelAsync(RoomKind.PublicChannel, "n"),
            s => s.JoinPublicChannelAsync(id),
            s => s.LeaveRoomAsync(id),
            s => s.MarkRoomReadAsync(id, 1),
            s => s.UpsertConversationLabelAsync(id, "n", 0, 0),
            s => s.SetRoomConversationLabelsAsync(id),
        ];

        foreach (Func<SocketSession, Task> call in calls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.True(options.FailOnDirective);
            Assert.False(options.RetryOnRejection);
            Assert.Equal(0, options.RetryCount);
        }
    }

    private static async Task<RequestOptions> CaptureAsync(Func<SocketSession, Task> call)
    {
        List<RequestOptions> captured = [];
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
            RequestOptionsObserver = o =>
            {
                captured.Add(o);
                throw new CapturedException();
            },
        });

        await using (session.ConfigureAwait(true))
        {
            _ = await Assert.ThrowsAsync<CapturedException>(() => call(session)).ConfigureAwait(true);
        }

        return Assert.Single(captured);
    }
}
