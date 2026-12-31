// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Friends;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Handlers.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

public sealed class OmnichannelFriendRequestHandlerTests
{
    private const string PhoneDigits = "84912345678";

    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_otherAgent = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-00000000c201");
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-00000000c202");
    private static readonly Guid s_zaloOfB = Guid.Parse("01930000-0000-7000-8000-00000000d201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryChannelFriendRequestStore _friends = new();
    private readonly RealtimeTestKit _kit = new();

    [Fact]
    public async Task Find_WithoutThePermission_RepliesForbidden_AndQueuesNothing()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        TestConnection connection = _kit.Connect(s_organizationA, s_agent, "omnichannel.*", "omnichannel.channel_account.manage");

        ChannelFriendRequestStartedReply reply = await this.FindAsync(handlers, connection, s_zalo, "+84 912 345 678").ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
        Assert.Empty(_store.Commands);
        Assert.Empty(_friends.Rows);
    }

    [Fact]
    public async Task Find_WithKillSwitchOff_RepliesUnavailableWithKillSwitchOffRefusal()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(false).ConfigureAwait(true);
        TestConnection connection = this.Agent();

        ChannelFriendRequestStartedReply reply = await this.FindAsync(handlers, connection, s_zalo, "+84 912 345 678").ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, reply.Status);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, reply.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Find_OnAFacebookAccount_RepliesInvalidWithCapabilityRefusal()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStartedReply reply = await this.FindAsync(handlers, this.Agent(), s_facebook, "+84 912 345 678").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, reply.Status);
        Assert.Equal(ChannelFriendRequestRefusal.CapabilityUnsupported, reply.Refusal);
    }

    [Fact]
    public async Task Find_AsAnonymousConnection_RepliesUnauthorized_AndCallsNoService()
    {
        IChannelFriendRequestService service = Substitute.For<IChannelFriendRequestService>();
        OmnichannelFriendRequestHandlers handlers = new(service, _kit.Registry);
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(77_001UL);

        using FindChannelFriendByPhone packet = new() { ChannelAccountId = s_zalo, Phone = "0912345678" };
        (IPacketContext<FindChannelFriendByPhone> context, Func<IPacket?> reply) = BuildContext(anonymous, packet);
        await handlers.HandleFindChannelFriendByPhoneAsync(context).ConfigureAwait(true);

        ChannelFriendRequestStartedReply sent = Assert.IsType<ChannelFriendRequestStartedReply>(reply());
        Assert.Equal(OpStatus.Unauthorized, sent.Status);
        Assert.Empty(service.ReceivedCalls());
        sent.Dispose();
    }

    [Fact]
    public async Task Find_ReplyCarriesOnlyRequestId_AndPhoneIsNotInAnyReplyMember()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);

        ChannelFriendRequestStartedReply reply = await this.FindAsync(handlers, this.Agent(), s_zalo, "+84 912 345 678").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.NotEqual(Guid.Empty, reply.RequestId);
        foreach (PropertyInfo property in typeof(ChannelFriendRequestStartedReply).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            object? value = property.GetValue(reply);
            Assert.DoesNotContain(PhoneDigits, value?.ToString() ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("912345678", value?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }

        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(reply.RequestId, command.Id);
    }

    [Fact]
    public async Task PhoneNeverReachesOtherSessions()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        TestConnection asking = this.Agent();
        TestConnection colleague = _kit.Connect(s_organizationA, s_otherAgent, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);
        TestConnection foreign = _kit.Connect(s_organizationB, s_outsider, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);

        _ = await this.FindAsync(handlers, asking, s_zalo, "+84 912 345 678").ConfigureAwait(true);

        Assert.Empty(colleague.Received);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task GetResult_ByAnotherAgentInTheSameOrganization_RepliesNotFound()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        ChannelFriendRequestStartedReply started = await this.FindAsync(handlers, this.Agent(), s_zalo, "+84 912 345 678").ConfigureAwait(true);

        TestConnection colleague = _kit.Connect(s_organizationA, s_otherAgent, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);
        GetChannelFriendRequestReply reply = await this.GetAsync(handlers, colleague, started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
        Assert.Empty(reply.DisplayName);
    }

    [Fact]
    public async Task GetResult_ByTheRequester_RepliesStatus()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        TestConnection agent = this.Agent();
        ChannelFriendRequestStartedReply started = await this.FindAsync(handlers, agent, s_zalo, "+84 912 345 678").ConfigureAwait(true);

        GetChannelFriendRequestReply reply = await this.GetAsync(handlers, agent, started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.Equal(ChannelFriendRequestStatus.Pending, reply.RequestStatus);
    }

    [Fact]
    public async Task GetResult_ByAgentOfAnotherOrganization_RepliesNotFound()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        ChannelFriendRequestStartedReply started = await this.FindAsync(handlers, this.Agent(), s_zalo, "+84 912 345 678").ConfigureAwait(true);

        TestConnection foreign = _kit.Connect(s_organizationB, s_outsider, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);
        GetChannelFriendRequestReply reply = await this.GetAsync(handlers, foreign, started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
    }

    [Fact]
    public async Task Send_WithALookupOfAnotherAgent_RepliesNotFound()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid lookup = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationA,
            Id = lookup,
            ChannelAccountId = s_zalo,
            Kind = ChannelFriendRequestKind.Lookup,
            Status = ChannelFriendRequestStatus.Found,
            ProviderUserId = "uid-1",
            RequestedByMemberId = s_otherAgent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        using SendChannelFriendRequest packet = new() { ChannelAccountId = s_zalo, LookupRequestId = lookup, Greeting = string.Empty };
        ChannelFriendRequestStartedReply reply = await RunAsync<SendChannelFriendRequest, ChannelFriendRequestStartedReply>(
            this.Agent(),
            packet,
            handlers.HandleSendChannelFriendRequestAsync).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
        Assert.Equal(ChannelFriendRequestRefusal.LookupMissing, reply.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_WithoutThePermission_RepliesForbidden_AndQueuesNothing()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");
        TestConnection connection = _kit.Connect(s_organizationA, s_agent, "omnichannel.*", "omnichannel.channel_account.manage");

        ChannelFriendRequestStartedReply reply = await this.UndoAsync(handlers, connection, s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
        Assert.Empty(_store.Commands);
        _ = Assert.Single(_friends.Rows);
    }

    [Fact]
    public async Task Undo_WithKillSwitchOff_RepliesUnavailableWithKillSwitchOffRefusal()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(false).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");

        ChannelFriendRequestStartedReply reply = await this.UndoAsync(handlers, this.Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, reply.Status);
        Assert.Equal(ChannelFriendRequestRefusal.KillSwitchOff, reply.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_AsAnonymousConnection_RepliesUnauthorized_AndCallsNoService()
    {
        IChannelFriendRequestService service = Substitute.For<IChannelFriendRequestService>();
        OmnichannelFriendRequestHandlers handlers = new(service, _kit.Registry);
        IConnection anonymous = Substitute.For<IConnection>();
        _ = anonymous.ConnectionId.Returns(77_002UL);

        using UndoChannelFriendRequest packet = new() { ChannelAccountId = s_zalo, SendRequestId = Guid.NewGuid() };
        (IPacketContext<UndoChannelFriendRequest> context, Func<IPacket?> reply) = BuildContext(anonymous, packet);
        await handlers.HandleUndoChannelFriendRequestAsync(context).ConfigureAwait(true);

        ChannelFriendRequestStartedReply sent = Assert.IsType<ChannelFriendRequestStartedReply>(reply());
        Assert.Equal(OpStatus.Unauthorized, sent.Status);
        Assert.Empty(service.ReceivedCalls());
        sent.Dispose();
    }

    [Fact]
    public async Task Undo_OfASentRequest_RepliesOkWithAnUndoRequestId_AndQueuesOneCommand()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");

        ChannelFriendRequestStartedReply reply = await this.UndoAsync(handlers, this.Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.NotEqual(Guid.Empty, reply.RequestId);
        Assert.NotEqual(sent, reply.RequestId);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(reply.RequestId, command.Id);
        Assert.Equal(ConnectorCommandKind.UndoFriendRequest, command.Kind);
    }

    [Fact]
    public async Task Undo_OfAnUnknownOrForeignRequest_RepliesNotFoundWithUndoTargetMissing()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid foreign = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationB,
            Id = foreign,
            ChannelAccountId = s_zaloOfB,
            Kind = ChannelFriendRequestKind.Send,
            Status = ChannelFriendRequestStatus.Sent,
            ProviderUserId = "uid-b",
            RequestedByMemberId = s_outsider,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        ChannelFriendRequestStartedReply unknown = await this.UndoAsync(handlers, this.Agent(), s_zalo, Guid.NewGuid()).ConfigureAwait(true);
        ChannelFriendRequestStartedReply other = await this.UndoAsync(handlers, this.Agent(), s_zalo, foreign).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, unknown.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, unknown.Refusal);
        Assert.Equal(OpStatus.NotFound, other.Status);
        Assert.Equal(ChannelFriendRequestRefusal.UndoTargetMissing, other.Refusal);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task Undo_ReplyCarriesOnlyTheRequestId()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-secret-1");

        ChannelFriendRequestStartedReply reply = await this.UndoAsync(handlers, this.Agent(), s_zalo, sent).ConfigureAwait(true);

        Assert.NotNull(reply);
        foreach (PropertyInfo property in typeof(ChannelFriendRequestStartedReply).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            Assert.DoesNotContain("Provider", property.Name, StringComparison.Ordinal);
            Assert.DoesNotContain("uid-secret-1", property.GetValue(reply)?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Undo_ReplyGoesOnlyToTheAskingConnection()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");
        TestConnection asking = this.Agent();
        TestConnection colleague = _kit.Connect(s_organizationA, s_otherAgent, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);
        TestConnection foreign = _kit.Connect(s_organizationB, s_outsider, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);

        _ = await this.UndoAsync(handlers, asking, s_zalo, sent).ConfigureAwait(true);

        Assert.Empty(colleague.Received);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task GetResult_OfAnUndo_ByAnotherAgent_RepliesNotFound()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");
        ChannelFriendRequestStartedReply started = await this.UndoAsync(handlers, this.Agent(), s_zalo, sent).ConfigureAwait(true);

        TestConnection colleague = _kit.Connect(s_organizationA, s_otherAgent, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);
        GetChannelFriendRequestReply reply = await this.GetAsync(handlers, colleague, started.RequestId).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
    }

    [Fact]
    public async Task Undo_WithEmptyIds_RepliesNotFound()
    {
        OmnichannelFriendRequestHandlers handlers = await this.CreateAsync(true).ConfigureAwait(true);
        Guid sent = this.SeedSent("uid-1");

        ChannelFriendRequestStartedReply emptyAccount = await this.UndoAsync(handlers, this.Agent(), Guid.Empty, sent).ConfigureAwait(true);
        ChannelFriendRequestStartedReply emptyRequest = await this.UndoAsync(handlers, this.Agent(), s_zalo, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, emptyAccount.Status);
        Assert.Equal(OpStatus.NotFound, emptyRequest.Status);
        Assert.Empty(_store.Commands);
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
        ChannelFriendRequestStartedReply r => new ChannelFriendRequestStartedReply { Status = r.Status, Refusal = r.Refusal, RequestId = r.RequestId },
        GetChannelFriendRequestReply r => new GetChannelFriendRequestReply { Status = r.Status, RequestStatus = r.RequestStatus, DisplayName = r.DisplayName, ErrorCode = r.ErrorCode },
        _ => reply,
    };

    private static async Task<TReply> RunAsync<TPacket, TReply>(TestConnection connection, TPacket packet, Func<IPacketContext<TPacket>, ValueTask> handle)
        where TPacket : class, IPacket
        where TReply : class, IPacket
    {
        (IPacketContext<TPacket> context, Func<IPacket?> reply) = BuildContext(connection.Connection, packet);
        await handle(context).ConfigureAwait(false);
        return Assert.IsType<TReply>(reply());
    }

    private TestConnection Agent() => _kit.Connect(s_organizationA, s_agent, Nx.Domain.Identity.Roles.Permissions.OmnichannelFriendRequestSend);

    private async Task<ChannelFriendRequestStartedReply> FindAsync(OmnichannelFriendRequestHandlers handlers, TestConnection connection, Guid account, string phone)
    {
        using FindChannelFriendByPhone packet = new() { ChannelAccountId = account, Phone = phone };
        return await RunAsync<FindChannelFriendByPhone, ChannelFriendRequestStartedReply>(
            connection,
            packet,
            handlers.HandleFindChannelFriendByPhoneAsync).ConfigureAwait(false);
    }

    private async Task<ChannelFriendRequestStartedReply> UndoAsync(OmnichannelFriendRequestHandlers handlers, TestConnection connection, Guid account, Guid sendRequestId)
    {
        using UndoChannelFriendRequest packet = new() { ChannelAccountId = account, SendRequestId = sendRequestId };
        return await RunAsync<UndoChannelFriendRequest, ChannelFriendRequestStartedReply>(
            connection,
            packet,
            handlers.HandleUndoChannelFriendRequestAsync).ConfigureAwait(false);
    }

    private Guid SeedSent(string providerUserId)
    {
        Guid id = Guid.CreateVersion7();
        _friends.Seed(new ChannelFriendRequestRecord
        {
            OrganizationId = s_organizationA,
            Id = id,
            ChannelAccountId = s_zalo,
            Kind = ChannelFriendRequestKind.Send,
            Status = ChannelFriendRequestStatus.Sent,
            ProviderUserId = providerUserId,
            RequestedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        return id;
    }

    private async Task<GetChannelFriendRequestReply> GetAsync(OmnichannelFriendRequestHandlers handlers, TestConnection connection, Guid requestId)
    {
        using GetChannelFriendRequest packet = new() { RequestId = requestId };
        return await RunAsync<GetChannelFriendRequest, GetChannelFriendRequestReply>(
            connection,
            packet,
            handlers.HandleGetChannelFriendRequestAsync).ConfigureAwait(false);
    }

    private async Task<OmnichannelFriendRequestHandlers> CreateAsync(bool enabled)
    {
        await this.SeedMemberAsync(s_organizationA, s_agent).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationA, s_otherAgent).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_outsider).ConfigureAwait(false);
        this.SeedAccount(s_organizationA, s_zalo, ChannelKind.ZaloPersonal);
        this.SeedAccount(s_organizationA, s_facebook, ChannelKind.FacebookPage);
        this.SeedAccount(s_organizationB, s_zaloOfB, ChannelKind.ZaloPersonal);

        CallerAccessGuard guard = new(_identity, _store);
        ChannelFriendRequestService service = new(
            _store,
            _friends,
            _store,
            _identity,
            guard,
            new ChannelFriendRequestSettings(enabled, 30),
            Substitute.For<IChannelFriendInviteStore>(),
            _time,
            NullLogger.Instance);
        return new OmnichannelFriendRequestHandlers(service, _kit.Registry);
    }

    private void SeedAccount(OrganizationId organization, Guid id, ChannelKind kind)
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = id,
            Kind = kind,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = organization == s_organizationA ? s_agent : s_outsider,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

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
