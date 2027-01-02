// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Exceptions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Xunit;

namespace Nx.Host.Tests.Protocol;

// A read under way when its connection breaks: the server closes it before answering.
public sealed partial class RepeatedReadWebSocketTests
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task ListOfMembers_WhoseConnectionCloses_IsAskedOnceMoreOnTheNextAndArrives()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);
            await ReconnectAsync(session).ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await pending.WaitAsync(s_limit).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal(_handlers.Member, Assert.Single(members).MemberId);
            Assert.Equal(2, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task AuditedRead_WhoseConnectionCloses_FailsAtOnceAndIsSentOnce()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task pending = session.Oversee.ReadOverseeRoomHistoryAsync(Guid.CreateVersion7(), 0);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            await ReconnectAsync(session).ConfigureAwait(true);
            await this.ControlAsync(session).ConfigureAwait(true);
            Assert.Equal(1, _handlers.HistoryRequests);
        }
    }

    [Fact]
    public async Task SentMessage_WhoseConnectionCloses_FailsAtOnceAndIsSentOnce()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task pending = session.Messages.SendMessageAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "x");

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            await ReconnectAsync(session).ConfigureAwait(true);
            await this.ControlAsync(session).ConfigureAwait(true);
            Assert.Equal(1, _handlers.Sends);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AnotherMemberOrOrganizationSignedInOnTheNextConnection_GetsNothingOfTheRead(bool otherOrganization, bool otherMember)
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);
            _handlers.Organization = otherOrganization ? Guid.CreateVersion7() : _handlers.Organization;
            _handlers.Member = otherMember ? Guid.CreateVersion7() : _handlers.Member;

            await ReconnectAsync(session).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            await this.ControlAsync(session).ConfigureAwait(true);
            Assert.Equal(1, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task SignInByPasswordOnTheNextConnection_EvenAsTheSameMember_EndsTheRead()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);
            Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);

            _ = await session.DeviceSessions.SignInWithPasswordAsync("acme", "a@acme.vn", "Test-Password-123!", Guid.CreateVersion7(), "d").ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(1, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task SignOutWhileTheReadWaits_EndsIt()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);

            // There is no connection to say it on; the session still takes it as said.
            _ = await Assert.ThrowsAsync<NetworkException>(() => session.DeviceSessions.SignOutSessionAsync()).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            await ReconnectAsync(session).ConfigureAwait(true);
            await this.ControlAsync(session).ConfigureAwait(true);
            Assert.Equal(1, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task SessionRevokedByTheServer_BeforeItCloses_EndsTheReadWithoutAWait()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            TaskCompletionSource<SessionRevokeReason> told = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = session.DeviceSessions.SubscribeSessionRevoked(reason => told.TrySetResult(reason));
            _handlers.Revokes = true;
            Task pending = session.Rooms.ListRoomMembersAsync(Guid.CreateVersion7());

            // The app hears it too, and the read does not sit out its deadline.
            Assert.Equal(SessionRevokeReason.AdminRevoked, await told.Task.WaitAsync(s_limit).ConfigureAwait(true));
            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.Unauthorized, false)]
    [InlineData(OpStatus.Ok, true)]
    public async Task ResumeThatIsRefusedOrHeldOnThePassword_EndsTheRead(OpStatus status, bool mustChangePassword)
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);
            _handlers.ResumeStatus = status;
            _handlers.MustChangePassword = mustChangePassword;

            await ReconnectAsync(session).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(1, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task ResumeThatTheServerIsTooBusyFor_LeavesTheReadWaitingForTheNextOne()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);
            _handlers.ResumeStatus = OpStatus.Unavailable;
            await ReconnectAsync(session).ConfigureAwait(true);
            Assert.False(pending.IsCompleted);

            _handlers.ResumeStatus = OpStatus.Ok;
            await ReconnectAsync(session).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, (await pending.WaitAsync(s_limit).ConfigureAwait(true)).Status);
            Assert.Equal(2, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task NoConnectionComingBackInTime_EndsTheReadWithTheErrorOfTheLostOne()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            session.RepeatDeadlineMs = 1_500;
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(1, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task CallerCancellingWhileTheReadWaits_EndsTheWaitAtOnce()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using CancellationTokenSource caller = new();
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session, caller.Token).ConfigureAwait(true);

            await caller.CancelAsync().ConfigureAwait(true);

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DisposeWhileTheReadWaits_EndsIt()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);

        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ConnectionClosingASecondTime_EndsTheRead()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            _handlers.MemberRequestsToClose = 2;
            Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = await this.WaitingReadAsync(session).ConfigureAwait(true);

            await ReconnectAsync(session).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<NetworkException>(() => pending.WaitAsync(s_limit)).ConfigureAwait(true);
            await ReconnectAsync(session).ConfigureAwait(true);
            await this.ControlAsync(session).ConfigureAwait(true);
            Assert.Equal(2, _handlers.MemberRequests);
        }
    }

    [Fact]
    public async Task ReadStartedWithoutAConnection_FailsAtOnce()
    {
        SocketSession session = await this.SignedInAsync().ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            await session.DropConnectionAsync().ConfigureAwait(true);
            bool waited = false;
            session.ReadWaits = () => waited = true;

            _ = await Assert.ThrowsAsync<NetworkException>(
                () => session.Rooms.ListRoomMembersAsync(Guid.CreateVersion7()).WaitAsync(s_limit)).ConfigureAwait(true);
            Assert.Equal(0, _handlers.MemberRequests);
            Assert.False(waited, "The read waited for a connection.");
        }
    }

    private static async Task ReconnectAsync(SocketSession session)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
        _ = await session.DeviceSessions.AuthenticateSessionAsync("nxs_test", Guid.CreateVersion7()).ConfigureAwait(true);
    }

    // A later request that arrives shows that a repeat, had there been one, would have arrived before it.
    private async Task ControlAsync(SocketSession session)
    {
        int before = _handlers.MemberRequests;
        _handlers.MemberRequestsToClose = 0;
        Assert.Equal(OpStatus.Ok, (await session.Rooms.ListRoomMembersAsync(Guid.CreateVersion7()).ConfigureAwait(true)).Status);
        _handlers.MemberRequests = before;
    }

    // The server closes the connection on the request; the read then waits for a next one.
    private async Task<Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)>> WaitingReadAsync(
        SocketSession session,
        CancellationToken ct = default)
    {
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.ReadWaits = () => waits.TrySetResult();
        Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> pending = session.Rooms.ListRoomMembersAsync(Guid.CreateVersion7(), ct);
        Task first = await Task.WhenAny(waits.Task, pending).WaitAsync(s_limit, CancellationToken.None).ConfigureAwait(true);
        Assert.True(ReferenceEquals(first, waits.Task), "The read ended instead of waiting.");
        return pending;
    }

    private async Task<SocketSession> SignedInAsync()
    {
        _handlers.MemberRequestsToClose = 1;
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = _wsUri, ServerPublicKeyHex = Startup.GetServerPublicKeyHex() });
        await ReconnectAsync(session).ConfigureAwait(true);
        return session;
    }
}
