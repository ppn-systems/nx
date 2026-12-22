// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.SDK.Options;
using Nx.Contracts.Chat.Rooms;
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
            s => s.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            s => s.DeleteConversationLabelAsync(id),
            s => s.SetTypingAsync(id, true),
            s => s.SignOutSessionAsync(),
            s => s.ChangeOwnPasswordAsync("a", "b"),
            s => s.AcknowledgePrivacyNoticeAsync(1),
            s => s.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            s => s.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
        ];

        foreach (Func<SocketSession, Task> call in calls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.True(options.FailOnDirective);
            Assert.False(options.RetryOnRejection);
            Assert.Equal(0, options.RetryCount);
        }
    }

    [Fact]
    public async Task MutationCalls_UseDefaultTimeoutExceptSignOut()
    {
        Guid id = Guid.CreateVersion7();
        Func<SocketSession, Task>[] defaultTimeoutCalls =
        [
            s => s.JoinPublicChannelAsync(id),
            s => s.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            s => s.LeaveRoomAsync(id),
            s => s.MarkRoomReadAsync(id, 1),
            s => s.DeleteConversationLabelAsync(id),
            s => s.SetRoomConversationLabelsAsync(id),
            s => s.SetTypingAsync(id, true),
            s => s.ChangeOwnPasswordAsync("a", "b"),
            s => s.AcknowledgePrivacyNoticeAsync(1),
            s => s.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            s => s.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
        ];

        foreach (Func<SocketSession, Task> call in defaultTimeoutCalls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.Equal(10_000, options.TimeoutMs);
        }

        RequestOptions signOut = await CaptureAsync(s => s.SignOutSessionAsync()).ConfigureAwait(true);
        Assert.Equal(3_000, signOut.TimeoutMs);
    }

    [Fact]
    public async Task ConvertedMutationCalls_OnDisposedSession_ThrowObjectDisposed()
    {
        Guid id = Guid.CreateVersion7();
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
        });
        await session.DisposeAsync().ConfigureAwait(true);

        Func<Task>[] calls =
        [
            () => session.JoinPublicChannelAsync(id),
            () => session.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            () => session.LeaveRoomAsync(id),
            () => session.MarkRoomReadAsync(id, 1),
            () => session.DeleteConversationLabelAsync(id),
            () => session.SetRoomConversationLabelsAsync(id),
            () => session.SetTypingAsync(id, true),
            () => session.SignOutSessionAsync(),
            () => session.ChangeOwnPasswordAsync("a", "b"),
            () => session.AcknowledgePrivacyNoticeAsync(1),
            () => session.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            () => session.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
        ];

        foreach (Func<Task> call in calls)
        {
            _ = await Assert.ThrowsAsync<ObjectDisposedException>(call).ConfigureAwait(true);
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
