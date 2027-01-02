// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Application.Omnichannel.Conversations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

/// <summary>Load-older rules of <see cref="OmnichannelServices"/>: stored rows first, one gated provider command otherwise.</summary>
public sealed class ConversationHistoryServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly MemberId s_other = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly MemberId s_outsider = new(Guid.Parse("01930000-0000-7000-8000-00000000f103"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000f201");
    private static readonly Guid s_facebookAccountId = Guid.Parse("01930000-0000-7000-8000-00000000f202");
    private static readonly Guid s_groupId = Guid.Parse("01930000-0000-7000-8000-00000000f301");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private OmnichannelServices? _service;

    public ConversationHistoryServiceTests() => _routing = new InMemoryRoutingStore(_store, _time);

    [Fact]
    public async Task StoredOlderRows_AreReturnedAscending_WithoutAProviderCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord first = this.Seed(s_groupId, "msg-1", -2);
        ChannelMessageRecord second = this.Seed(s_groupId, "msg-2", -1);
        ChannelMessageRecord third = this.Seed(s_groupId, "msg-3", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, third.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(ConversationHistoryLoadState.Messages, result.State);
        Assert.Equal([first.Id, second.Id], result.Messages.Select(static m => m.Id));
        Assert.Equal(Guid.Empty, result.CommandId);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task NothingStored_QueuesExactlyOneLoadOlderHistoryCommand_WithAnchorOfTheLowestProviderRow_AndNoMessageText()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord note = this.Seed(s_groupId, null, 0);
        ChannelMessageRecord lowest = this.Seed(s_groupId, "msg-low", 0);
        _ = this.Seed(s_groupId, "msg-high", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, note.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryLoadState.Fetching, result.State);
        Assert.NotEqual(Guid.Empty, result.CommandId);
        Assert.Empty(result.Messages);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(result.CommandId, command.Id);
        Assert.Equal(ConnectorCommandKind.LoadOlderHistory, command.Kind);
        Assert.Equal((short)31, (short)command.Kind);
        Assert.Equal(s_agent, command.RequestedByMemberId);
        Assert.Equal(s_accountId, command.ChannelAccountId);
        using JsonDocument json = JsonDocument.Parse(command.PayloadJson);
        Assert.Equal("thread-group", json.RootElement.GetProperty("threadId").GetString());
        Assert.Equal((int)ChannelConversationKind.Group, json.RootElement.GetProperty("kind").GetInt32());
        Assert.Equal("msg-low", json.RootElement.GetProperty("beforeMsgId").GetString());
        Assert.Equal(lowest.CreatedAt.ToUnixTimeMilliseconds(), json.RootElement.GetProperty("beforeTsMs").GetInt64());
        Assert.DoesNotContain("nội dung", command.PayloadJson, StringComparison.Ordinal);
        Assert.Equal(4, json.RootElement.EnumerateObject().Count());
        long before = lowest.CreatedAt.ToUnixTimeMilliseconds();
        Assert.Equal($"{{\"threadId\":\"thread-group\",\"kind\":1,\"beforeMsgId\":\"msg-low\",\"beforeTsMs\":{before}}}", command.PayloadJson);
        Assert.Equal(
            new HistoryFetchRequest("thread-group", ChannelConversationKind.Group, "msg-low", before),
            JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.HistoryFetchRequest));
    }

    [Fact]
    public async Task SecondCallInsideCommandLifetime_ReportsFetching_AndDoesNotQueueAnotherCommand()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord only = this.Seed(s_groupId, "msg-1", 0);

        _ = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(10));
        LoadOlderHistoryResult second = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.Equal(ConversationHistoryLoadState.Fetching, second.State);
        Assert.Equal(Guid.Empty, second.CommandId);
        _ = Assert.Single(_store.Commands);
    }

    [Fact]
    public async Task RepeatAfterTheCommandLifetimeButInsideTheSpacing_IsThrottled()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord only = this.Seed(s_groupId, "msg-1", 0);

        _ = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);
        _time.Advance(ConversationHistoryService.CommandLifetime + TimeSpan.FromSeconds(1));
        LoadOlderHistoryResult second = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, second.Status);
        Assert.Equal(ConversationHistoryLoadState.Throttled, second.State);
        Assert.Equal(Guid.Empty, second.CommandId);
        _ = Assert.Single(_store.Commands);
    }

    [Fact]
    public async Task AfterTheFetchSpacing_QueuesAgain()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord only = this.Seed(s_groupId, "msg-1", 0);

        _ = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);
        _time.Advance(ConversationHistoryService.FetchSpacing);
        LoadOlderHistoryResult again = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, only.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryLoadState.Fetching, again.State);
        Assert.NotEqual(Guid.Empty, again.CommandId);
        Assert.Equal(2, _store.Commands.Count);
    }

    [Fact]
    public async Task DirectConversationOfAPagingGroupOnlyPlatform_IsUnavailable_AndQueuesNothing()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid direct = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(direct, s_accountId, ChannelConversationKind.Direct), "Khách");
        ChannelMessageRecord row = this.Seed(direct, "msg-d1", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), direct, row.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(ConversationHistoryLoadState.Unavailable, result.State);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task FacebookConversation_IsUnavailable()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _store.SeedAccount(this.Account() with { Id = s_facebookAccountId, Kind = ChannelKind.FacebookPage });
        Guid conversation = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(conversation, s_facebookAccountId, ChannelConversationKind.Direct), "Khách");
        ChannelMessageRecord row = this.Seed(conversation, "msg-f1", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), conversation, row.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryLoadState.Unavailable, result.State);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task InactiveAccount_IsUnavailable()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        Guid inactiveAccount = Guid.CreateVersion7();
        _store.SeedAccount(this.Account() with { Id = inactiveAccount, State = ChannelAccountState.Degraded });
        Guid conversation = Guid.CreateVersion7();
        _store.SeedConversation(this.Conversation(conversation, inactiveAccount, ChannelConversationKind.Group), "Nhóm");
        ChannelMessageRecord row = this.Seed(conversation, "msg-i1", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), conversation, row.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(ConversationHistoryLoadState.Unavailable, result.State);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task ConversationOfAnotherOrganization_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord row = this.Seed(s_groupId, "msg-1", 0);

        LoadOlderHistoryResult result = await service
            .History.LoadOlderAsync(Read(s_outsider, s_otherOrganization), s_groupId, row.Seq, 10, default)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task CallerWhoCannotSeeTheConversation_IsNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _ = await _routing
            .SaveSettingsAsync(s_organization, RoutingSettings.CreateDefault(s_accountId) with { Visibility = VisibilityMode.AssignedOnly }, [], false, s_agent)
            .ConfigureAwait(true);
        ChannelMessageRecord row = this.Seed(s_groupId, "msg-1", 0);

        LoadOlderHistoryResult hidden = await service.History.LoadOlderAsync(Read(s_other), s_groupId, row.Seq, 10, default).ConfigureAwait(true);
        LoadOlderHistoryResult missing = await service.History.LoadOlderAsync(Read(s_other), Guid.CreateVersion7(), row.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, hidden.Status);
        Assert.Equal(missing.Status, hidden.Status);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task CallerWithoutReadPermission_IsRefused()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord row = this.Seed(s_groupId, "msg-1", 0);

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Context(s_agent, s_organization), s_groupId, row.Seq, 10, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(result.Messages);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task LimitAbove100_IsClamped()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < 130; i++)
        {
            _ = this.Seed(s_groupId, "msg-" + i, 0);
        }

        LoadOlderHistoryResult result = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, 131, 1_000, default).ConfigureAwait(true);

        Assert.Equal(100, result.Messages.Count);
        Assert.Equal(31, result.Messages[0].Seq);
        Assert.Equal(130, result.Messages[^1].Seq);
    }

    [Fact]
    public async Task ZeroConversationId_IsInvalid()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        LoadOlderHistoryResult empty = await service.History.LoadOlderAsync(Read(s_agent), Guid.Empty, 5, 10, default).ConfigureAwait(true);
        LoadOlderHistoryResult noLimit = await service.History.LoadOlderAsync(Read(s_agent), s_groupId, 5, 0, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, empty.Status);
        Assert.Equal(OpStatus.Invalid, noLimit.Status);
        Assert.Empty(_store.Commands);
    }

    private static RequestContext Read(MemberId member, OrganizationId? organization = null)
        => Context(member, organization ?? s_organization, Permissions.OmnichannelConversationRead);

    private static RequestContext Context(MemberId member, OrganizationId organization, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    // Seeds a row on the conversation; the in-memory store allocates seq = lastSeq + 1. A null provider id seeds an internal note.
    private ChannelMessageRecord Seed(Guid conversationId, string? providerMessageId, int offsetSeconds)
        => _store.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = conversationId,
            Id = Guid.CreateVersion7(),
            Direction = providerMessageId is null ? MessageDirection.InternalNote : MessageDirection.Inbound,
            Body = "nội dung",
            CreatedAt = _time.GetUtcNow().AddSeconds(offsetSeconds),
            ProviderMessageId = providerMessageId,
        });

    private ChannelAccountRecord Account()
        => new()
        {
            OrganizationId = s_organization,
            Id = s_accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private ConversationRecord Conversation(Guid id, Guid accountId, ChannelConversationKind kind)
        => new()
        {
            OrganizationId = s_organization,
            Id = id,
            ChannelAccountId = accountId,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = kind == ChannelConversationKind.Group ? "thread-group" : "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = [s_agent.Value],
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
            Kind = kind,
        };

    private async Task<OmnichannelServices> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        foreach (MemberId member in new[] { s_agent, s_other })
        {
            await this.SeedMemberAsync(member, s_organization).ConfigureAwait(false);
        }

        await this.SeedMemberAsync(s_outsider, s_otherOrganization).ConfigureAwait(false);
        _store.SeedAccount(this.Account());
        _store.SeedConversation(this.Conversation(s_groupId, s_accountId, ChannelConversationKind.Group), "Nhóm");
        _service = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing);
        return _service;
    }

    private Task SeedMemberAsync(MemberId member, OrganizationId organization)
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
