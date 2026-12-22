// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Identity;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class SessionChangedDuringJoinTests
{
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public async Task SessionRevokedWhileTheGroupsAreJoined_IsNotAnsweredWithOkAndAToken()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        DeviceSessionId session = DeviceSessionId.NewVersion7();
        TestConnection connection = _kit.Connect(organization, member);
        _kit.Registry.ClearPrincipal(connection.Id);
        SessionRealtimeControl control = new(_kit.Registry, new ConnectionGroupMembership(_kit.Hub, _kit.Groups, _kit.Registry));

        IIdentitySessionService service = Substitute.For<IIdentitySessionService>();
        _ = service.SignInWithPasswordAsync(Arg.Any<SignInWithPasswordCommand>(), Arg.Any<CancellationToken>())
            .Returns(new SignInWithPasswordOutcome
            {
                Succeeded = true,
                Failure = IdentityAuthFailure.None,
                SessionToken = "synthetic-token",
                OrganizationId = organization,
                MemberId = member,
                DeviceSessionId = session,
                Permissions = RealtimeTestKit.Permissions(organization),
            });

        // The revocation lands after the bind, while the groups are joined.
        IRealtimeGroupManager groups = Substitute.For<IRealtimeGroupManager>();
        _ = groups.JoinAuthenticatedGroupsAsync(connection.Id, organization, member, Arg.Any<CancellationToken>())
            .Returns(_ => control.DisconnectDeviceSessionAsync(organization, member, session, SessionRevokeReason.AdminRevoked, CancellationToken.None));

        (OpStatus Status, string Token) reply = default;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(call =>
        {
            SignInWithPasswordReply sent = (SignInWithPasswordReply)call.Arg<IPacket>();
            reply = (sent.Status, sent.SessionToken);
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012
        using SignInWithPassword packet = new();
        IPacketContext<SignInWithPassword> context = Substitute.For<IPacketContext<SignInWithPassword>>();
        _ = context.Packet.Returns(packet);
        _ = context.Connection.Returns(connection.Connection);
        _ = context.Sender.Returns(sender);

        await new IdentityHandlers(service, _kit.Registry, groups).HandleSignInWithPasswordAsync(context);

        Assert.Equal(OpStatus.Unauthorized, reply.Status);
        Assert.True(string.IsNullOrEmpty(reply.Token));
        Assert.False(_kit.Registry.TryGetPrincipal(connection.Id, out _));
        Assert.Contains(SessionRevokedEvent.StaticOpCode, connection.OpCodes);
        Assert.Contains("session revoked", connection.Disconnects);
    }

    [Fact]
    public async Task RoleTakenAwayWhileTheGroupsAreJoined_LeavesTheConnectionOutOfTheGroup()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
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
