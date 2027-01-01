// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Security;
using Nx.Host.Tests.Realtime;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class OmnichannelGroupParticipantHandlerTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000e002"));
    private static readonly MemberId s_agentA = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_agentB = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly Guid s_accountA = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_groupA = Guid.Parse("01930000-0000-7000-8000-00000000e301");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public async Task Get_WithoutThePermission_RepliesForbidden_WithNoParticipants()
    {
        OmnichannelGroupParticipantHandlers handlers = await this.CreateAsync().ConfigureAwait(true);
        TestConnection connection = _kit.Connect(s_organizationA, s_agentA, Permissions.OmnichannelConversationHandle);

        GetGroupParticipantsReply reply = await GetAsync(handlers, connection, s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
        Assert.Empty(reply.Participants);
    }

    [Fact]
    public async Task Get_OfAnotherOrganization_RepliesNotFound()
    {
        OmnichannelGroupParticipantHandlers handlers = await this.CreateAsync().ConfigureAwait(true);
        TestConnection foreign = _kit.Connect(s_organizationB, s_agentB, Permissions.OmnichannelConversationRead);

        GetGroupParticipantsReply reply = await GetAsync(handlers, foreign, s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
        Assert.Empty(reply.Participants);
    }

    [Fact]
    public async Task Get_Ok_MapsEveryWireField()
    {
        OmnichannelGroupParticipantHandlers handlers = await this.CreateAsync().ConfigureAwait(true);
        DateTimeOffset at = new(2026, 12, 20, 3, 0, 5, TimeSpan.Zero);
        _ = _store.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = s_organizationA,
            ConversationId = s_groupA,
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            Body = "xin chào",
            CreatedAt = at,
            SenderProviderUserId = "uid-1",
            SenderDisplayName = "Lan",
        });
        TestConnection connection = _kit.Connect(s_organizationA, s_agentA, Permissions.OmnichannelConversationRead);

        GetGroupParticipantsReply reply = await GetAsync(handlers, connection, s_groupA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.Equal(42, reply.GroupMemberCount);
        Assert.False(reply.Truncated);
        GroupParticipantWire wire = Assert.Single(reply.Participants);
        Assert.Equal("uid-1", wire.ProviderUserId);
        Assert.Equal("Lan", wire.DisplayName);
        Assert.Equal(at.ToUnixTimeMilliseconds(), wire.LastMessageAtUnixMs);
    }

    [Fact]
    public async Task Get_Unauthenticated_RepliesUnauthorized()
    {
        IOmnichannelService service = Substitute.For<IOmnichannelService>();
        OmnichannelGroupParticipantHandlers handlers = new(service, _kit.Registry);
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(88_001UL);

        using GetGroupParticipants packet = new() { ConversationId = s_groupA };
        (IPacketContext<GetGroupParticipants> context, Func<IPacket?> reply) = BuildContext(anonymous, packet);
        await handlers.HandleGetGroupParticipantsAsync(context).ConfigureAwait(true);

        GetGroupParticipantsReply sent = Assert.IsType<GetGroupParticipantsReply>(reply());
        Assert.Equal(OpStatus.Unauthorized, sent.Status);
        Assert.Empty(service.ReceivedCalls());
        sent.Dispose();
    }

    [Fact]
    public void Handler_Attributes()
    {
        MethodInfo method = typeof(OmnichannelGroupParticipantHandlers).GetMethod(nameof(OmnichannelGroupParticipantHandlers.HandleGetGroupParticipantsAsync))!;

        Assert.Equal(0x4080, method.GetCustomAttribute<PacketOpcodeAttribute>()!.OpCode);
        Assert.Equal(Permissions.OmnichannelConversationRead, method.GetCustomAttribute<RequirePermissionAttribute>()!.Permission);
        PacketRateLimitAttribute limit = method.GetCustomAttribute<PacketRateLimitAttribute>()!;
        Assert.Equal(30, limit.RequestsPerSecond);
        Assert.Equal(10, limit.Burst);
        Assert.True(method.GetCustomAttribute<PacketEncryptionAttribute>()!.IsEncrypted);
    }

    private static async Task<GetGroupParticipantsReply> GetAsync(OmnichannelGroupParticipantHandlers handlers, TestConnection connection, Guid conversationId)
    {
        using GetGroupParticipants packet = new() { ConversationId = conversationId };
        (IPacketContext<GetGroupParticipants> context, Func<IPacket?> reply) = BuildContext(connection.Connection, packet);
        await handlers.HandleGetGroupParticipantsAsync(context).ConfigureAwait(false);
        return Assert.IsType<GetGroupParticipantsReply>(reply());
    }

    private static (IPacketContext<TPacket> Context, Func<IPacket?> Reply) BuildContext<TPacket>(IConnection connection, TPacket packet)
        where TPacket : class, IPacket
    {
        IPacketSender sender = Substitute.For<IPacketSender>();
        IPacket? captured = null;
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        sender.When(x => x.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()))
            .Do(ci => captured = Snapshot(ci.Arg<IPacket>()));
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(ValueTask.CompletedTask);
#pragma warning restore CA2012

        IPacketContext<TPacket> context = Substitute.For<IPacketContext<TPacket>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(connection);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(packet);
        return (context, () => captured);
    }

    // Replies are pooled and reset after the send, so keep a copy taken at send time.
    private static IPacket Snapshot(IPacket reply) => reply switch
    {
        GetGroupParticipantsReply r => new GetGroupParticipantsReply
        {
            Status = r.Status,
            GroupMemberCount = r.GroupMemberCount,
            Truncated = r.Truncated,
            Participants = [.. r.Participants],
        },
        _ => reply,
    };

    private async Task<OmnichannelGroupParticipantHandlers> CreateAsync()
    {
        await this.SeedMemberAsync(s_organizationA, s_agentA).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_agentB).ConfigureAwait(false);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = s_accountA,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agentA,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organizationA,
                Id = s_groupA,
                ChannelAccountId = s_accountA,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-group",
                State = ConversationState.Open,
                AssigneeMemberIds = [],
                Kind = ChannelConversationKind.Group,
                GroupMemberCount = 42,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Nhóm");

        CallerAccessGuard guard = new(_identity, _store);
        ConversationSyncService sync = new(_store, _store, new InMemoryGroupParticipantStore(_store), guard);
        IOmnichannelService service = Substitute.For<IOmnichannelService>();
        _ = service
            .GetGroupParticipantsAsync(Arg.Any<RequestContext>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(ci => sync.GetGroupParticipantsAsync(ci.Arg<RequestContext>(), ci.Arg<Guid>(), ci.Arg<CancellationToken>()));
        return new OmnichannelGroupParticipantHandlers(service, _kit.Registry);
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });
}
