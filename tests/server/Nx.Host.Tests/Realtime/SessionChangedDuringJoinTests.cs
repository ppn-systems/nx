// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Sessions;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Identity;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class SessionChangedDuringJoinTests
{
    private readonly RealtimeTestKit _kit = new();

    private readonly OrganizationId _organization = RealtimeIds.NewOrganization();
    private readonly MemberId _member = RealtimeIds.NewMember();
    private readonly DeviceSessionId _session = DeviceSessionId.NewVersion7();

    [Fact]
    public async Task SessionRevokedWhileTheGroupsAreJoined_IsNotAnsweredWithOkAndAToken()
    {
        TestConnection connection = this.Anonymous(_kit);
        SessionRealtimeControl control = new(_kit.Registry, new ConnectionGroupMembership(_kit.Hub, _kit.Groups, _kit.Registry));

        // The revocation lands after the bind, while the groups are joined.
        IConnectionGroupMembership groups = Substitute.For<IConnectionGroupMembership>();
        _ = groups.JoinAuthenticatedGroupsAsync(connection.Id, _organization, _member, Arg.Any<CancellationToken>())
            .Returns(_ => control.DisconnectDeviceSessionAsync(_organization, _member, _session, SessionRevokeReason.AdminRevoked, CancellationToken.None));

        (OpStatus status, string token) = await this.SignInAsync(_kit, connection, this.Service(() => { }), groups);

        Assert.Equal(OpStatus.Unauthorized, status);
        Assert.True(string.IsNullOrEmpty(token));
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Contains(SessionRevokedEvent.StaticOpCode, connection.OpCodes);
        Assert.Contains("session revoked", connection.Disconnects);
    }

    [Fact]
    public async Task PasswordChangedWhileTheSignInRuns_LeavesTheConnectionReleasedAndInItsRooms()
    {
        TestConnection connection = this.Anonymous(_kit);
        IIdentitySessionService service = this.Service(
            () => _ = _kit.Registry.ReleasePasswordGate(_organization, _member),
            mustChangePassword: true);
        IConnectionRoomBinder roomBinder = Substitute.For<IConnectionRoomBinder>();
        bool? repliedMustChange = null;

        (OpStatus status, _) = await this.SignInAsync(
            _kit, connection, service, Substitute.For<IConnectionGroupMembership>(), roomBinder: roomBinder, replied: r => repliedMustChange = r.MustChangePassword);

        Assert.Equal(OpStatus.Ok, status);
        Assert.False(repliedMustChange);
        Assert.True(_kit.Registry.TryGetPrincipal(connection.Id, out AuthenticatedPrincipal? principal));
        Assert.False(principal!.MustChangePassword);
        Assert.Contains(connection.Connection, _kit.Registry.FindConnectionsByMember(_organization, _member));
        await roomBinder.Received(1).BindConnectionRoomsAsync(Arg.Any<RequestContext>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SessionTheJournalCannotJudge_IsNotBound_AndIsWarnedOncePerOrganization(bool full)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        RealtimeTestKit kit = new(new AuthenticationJournal(time, maxEntries: 1));
        CapturingLogger logger = new();
        kit.Registry.Logger = logger;
        IConnectionGroupMembership groups = Substitute.For<IConnectionGroupMembership>();
        IIdentitySessionService service = this.Service(() =>
        {
            if (full)
            {
                kit.Registry.RecordRevocation(_organization, RealtimeIds.NewMember(), DeviceSessionId.NewVersion7(), SessionRevokeReason.AdminRevoked);
                kit.Registry.RecordRevocation(_organization, RealtimeIds.NewMember(), DeviceSessionId.NewVersion7(), SessionRevokeReason.AdminRevoked);
            }
            else
            {
                time.Advance(AuthenticationJournal.MaxAge + TimeSpan.FromSeconds(1));
            }
        });

        for (int i = 0; i < 2; i++)
        {
            TestConnection connection = this.Anonymous(kit);

            (OpStatus status, string token) = await this.SignInAsync(kit, connection, service, groups);

            Assert.Equal(OpStatus.RateLimited, status);
            Assert.True(string.IsNullOrEmpty(token));
            Assert.False(kit.Registry.TryGetPrincipal(connection.Id, out _));
        }

        Assert.Empty(groups.ReceivedCalls());
        // The second refusal of a full journal is within the minute of the first; one that aged out is not.
        Assert.Equal(full ? 1 : 2, logger.Entries.Count);
        foreach (string entry in logger.Entries)
        {
            Assert.Contains(_organization.Value.ToString(), entry, StringComparison.Ordinal);
            Assert.DoesNotContain(_member.Value.ToString(), entry, StringComparison.Ordinal);
            Assert.DoesNotContain(_session.Value.ToString(), entry, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RefusedConnection_IsClosed_WhenTheNoticeAndTheReplyThrow()
    {
        TestConnection connection = this.Anonymous(_kit);
        connection.ThrowOnSend = true;
        IIdentitySessionService service = this.Service(
            () => _kit.Registry.RecordRevocation(_organization, _member, _session, SessionRevokeReason.AdminRevoked));

        _ = await Assert.ThrowsAnyAsync<IOException>(
            () => this.SignInAsync(_kit, connection, service, Substitute.For<IConnectionGroupMembership>()));

        Assert.Equal(["session revoked"], connection.Disconnects);
    }

    [Fact]
    public async Task RefusedConnection_IsClosed_WhenOnlyTheReplyThrows()
    {
        TestConnection connection = this.Anonymous(_kit);
        IIdentitySessionService service = this.Service(
            () => _kit.Registry.RecordRevocation(_organization, _member, _session, SessionRevokeReason.AdminRevoked));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => this.SignInAsync(_kit, connection, service, Substitute.For<IConnectionGroupMembership>(), replyThrows: true));

        Assert.Equal(["session revoked"], connection.Disconnects);
    }

    private TestConnection Anonymous(RealtimeTestKit kit)
    {
        TestConnection connection = kit.Connect(_organization, _member);
        kit.Registry.ClearPrincipal(connection.Id);
        return connection;
    }

    private IIdentitySessionService Service(Action afterCommit, bool mustChangePassword = false)
    {
        IIdentitySessionService service = Substitute.For<IIdentitySessionService>();
        _ = service.SignInWithPasswordAsync(Arg.Any<SignInWithPasswordCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                afterCommit();
                return new SignInWithPasswordOutcome
                {
                    Succeeded = true,
                    Failure = IdentityAuthFailure.None,
                    SessionToken = "synthetic-token",
                    OrganizationId = _organization,
                    MemberId = _member,
                    DeviceSessionId = _session,
                    Permissions = RealtimeTestKit.Permissions(_organization),
                    MustChangePassword = mustChangePassword,
                };
            });
        return service;
    }

    private async Task<(OpStatus Status, string Token)> SignInAsync(
        RealtimeTestKit kit,
        TestConnection connection,
        IIdentitySessionService service,
        IConnectionGroupMembership groups,
        bool replyThrows = false,
        IConnectionRoomBinder? roomBinder = null,
        Action<SignInWithPasswordReply>? replied = null)
    {
        (OpStatus Status, string Token) reply = default;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(call =>
        {
            if (replyThrows || connection.ThrowOnSend)
            {
                throw connection.ThrowOnSend ? new IOException("send failed") : new InvalidOperationException("reply failed");
            }

            SignInWithPasswordReply sent = (SignInWithPasswordReply)call.Arg<IPacket>();
            reply = (sent.Status, sent.SessionToken);
            replied?.Invoke(sent);
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012
        using SignInWithPassword packet = new();
        IPacketContext<SignInWithPassword> context = Substitute.For<IPacketContext<SignInWithPassword>>();
        _ = context.Packet.Returns(packet);
        _ = context.Connection.Returns(connection.Connection);
        _ = context.Sender.Returns(sender);

        await new IdentityHandlers(service, kit.Registry, groups, roomBinder).HandleSignInWithPasswordAsync(context).ConfigureAwait(false);
        return reply;
    }

    [Fact]
    public async Task RoleTakenAwayWhileTheGroupsAreJoined_LeavesTheConnectionOutOfTheGroup()
    {
        OrganizationId organization = _organization;
        MemberId member = _member;
        TestConnection connection = _kit.Connect(organization, member, Permissions.OmnichannelConversationRead);
        ConnectionGroupMembership membership = new(_kit.Hub, _kit.Groups, _kit.Registry);
        SessionRealtimeControl control = new(_kit.Registry, membership);
        string omnichannel = RealtimeIds.Omnichannel(organization);
        bool revoked = false;

        // The change and its own group sync run between the join reading the old permissions and adding the group.
        _kit.Groups.BeforeAdd = async group =>
        {
            if (group == omnichannel && !revoked)
            {
                revoked = true;
                await control.NotifyMemberPermissionsChangedAsync(
                    organization, member, RealtimeTestKit.Permissions(organization), 2, CancellationToken.None).ConfigureAwait(false);
            }
        };

        await membership.JoinAuthenticatedGroupsAsync(connection.Id, organization, member, CancellationToken.None);

        Assert.True(revoked);
        Assert.DoesNotContain(connection.Connection, _kit.Groups.GetGroupMembers(omnichannel));
    }
}
