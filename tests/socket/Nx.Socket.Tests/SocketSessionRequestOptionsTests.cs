// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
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
            s => s.Messages.SyncRoomAsync(id, 0),
            s => s.Rooms.SyncRoomsAsync(),
            s => s.Messages.GetRoomHistoryAsync(id, 10),
            s => s.Rooms.ListPublicChannelsAsync("a", id),
            s => s.Messages.SendMessageAsync(id, Guid.CreateVersion7(), "x"),
            s => s.Messages.MarkRoomReadAsync(id, 1),
            s => s.Conversations.MarkConversationReadAsync(id, 1),
        ];

        foreach (Func<SocketSession, Task> call in calls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.True(options.RetryOnRejection);
            Assert.True(options.FailOnDirective);
        }
    }

    [Fact]
    public async Task MarkConversationRead_RefusedAfterItsRetries_IsAnAnswer()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
            // Stands for the rejection the SDK throws once its retries are used up.
            RequestOptionsObserver = static _ => throw new RequestRejectedException(
                ProtocolReason.RATE_LIMITED, ProtocolAdvice.RETRY, 0, 0, TimeSpan.FromSeconds(1), 0),
        });
        await using (session.ConfigureAwait(true))
        {
            Assert.Equal(OpStatus.RateLimited, await session.Conversations.MarkConversationReadAsync(Guid.CreateVersion7(), 1).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task NonIdempotentCalls_FailFastButNeverRetry()
    {
        Guid id = Guid.CreateVersion7();
        Func<SocketSession, Task>[] calls =
        [
            s => s.Rooms.OpenDirectRoomAsync(id),
            s => s.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "n"),
            s => s.Rooms.JoinPublicChannelAsync(id),
            s => s.Rooms.LeaveRoomAsync(id),
            s => s.Labels.UpsertConversationLabelAsync(id, "n", 0, 0),
            s => s.Labels.SetRoomConversationLabelsAsync(id),
            s => s.Rooms.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            s => s.Labels.DeleteConversationLabelAsync(id),
            s => s.Messages.SetTypingAsync(id, true),
            s => s.DeviceSessions.SignOutSessionAsync(),
            s => s.DeviceSessions.ChangeOwnPasswordAsync("a", "b"),
            s => s.Compliance.AcknowledgePrivacyNoticeAsync(1),
            s => s.Rooms.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            s => s.Rooms.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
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
            s => s.Rooms.JoinPublicChannelAsync(id),
            s => s.Rooms.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            s => s.Rooms.LeaveRoomAsync(id),
            s => s.Messages.MarkRoomReadAsync(id, 1),
            s => s.Labels.DeleteConversationLabelAsync(id),
            s => s.Labels.SetRoomConversationLabelsAsync(id),
            s => s.Messages.SetTypingAsync(id, true),
            s => s.DeviceSessions.ChangeOwnPasswordAsync("a", "b"),
            s => s.Compliance.AcknowledgePrivacyNoticeAsync(1),
            s => s.Rooms.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            s => s.Rooms.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
        ];

        foreach (Func<SocketSession, Task> call in defaultTimeoutCalls)
        {
            RequestOptions options = await CaptureAsync(call).ConfigureAwait(true);
            Assert.Equal(10_000, options.TimeoutMs);
        }

        RequestOptions signOut = await CaptureAsync(s => s.DeviceSessions.SignOutSessionAsync()).ConfigureAwait(true);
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
            () => session.Rooms.JoinPublicChannelAsync(id),
            () => session.Rooms.AddRoomMembersAsync(id, [Guid.CreateVersion7()]),
            () => session.Rooms.LeaveRoomAsync(id),
            () => session.Messages.MarkRoomReadAsync(id, 1),
            () => session.Labels.DeleteConversationLabelAsync(id),
            () => session.Labels.SetRoomConversationLabelsAsync(id),
            () => session.Messages.SetTypingAsync(id, true),
            () => session.DeviceSessions.SignOutSessionAsync(),
            () => session.DeviceSessions.ChangeOwnPasswordAsync("a", "b"),
            () => session.Compliance.AcknowledgePrivacyNoticeAsync(1),
            () => session.Rooms.RemoveRoomMemberAsync(id, Guid.CreateVersion7()),
            () => session.Rooms.SetRoomMemberRoleAsync(id, Guid.CreateVersion7(), RoomMemberRole.Member),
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
