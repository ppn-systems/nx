// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Polls;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Polls;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Polls;

/// <summary>Who may vote, end and create a poll of a group, and what is refused before anything is queued.</summary>
public sealed class ChannelPollActionServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private InMemoryChannelPollActionStore? _actions;

    [Theory]
    [InlineData(true, false, OpStatus.Ok)]
    [InlineData(false, true, OpStatus.Ok)]
    [InlineData(false, false, OpStatus.NotFound)]
    public async Task AVote_TakesTheAssigneeOrSomebodyWhoMayAssign(bool assigned, bool mayAssign, OpStatus expected)
    {
        ChannelPollActionService service = await this.CreateAsync(assigned: assigned).ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed();

        OpStatus status = (await service.VoteAsync(Context(mayAssign), Guid.CreateVersion7(), _conversation, poll.Id, 0, [1], default).ConfigureAwait(true)).Status;

        Assert.Equal(expected, status);
        Assert.Equal(expected == OpStatus.Ok ? 1 : 0, _store.Commands.Count);
    }

    [Fact]
    public async Task ReadingAConversation_IsNotEnoughToVote()
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed();

        VoteChannelPollResult result = await service
            .VoteAsync(Context(mayHandle: false), Guid.CreateVersion7(), _conversation, poll.Id, 0, [1], default)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Empty(_store.Commands);
    }

    [Theory]
    [InlineData(true, false, false, OpStatus.Ok)]
    [InlineData(false, false, false, OpStatus.Forbidden)]
    [InlineData(false, true, false, OpStatus.Ok)]
    [InlineData(true, false, true, OpStatus.Invalid)]
    public async Task AnEnd_TakesTheCreatorInNxOrSomebodyWhoMayAssign_AndAPollOfTheAccount(bool creator, bool mayAssign, bool fromOthers, OpStatus expected)
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed(isOwn: !fromOthers, createdBy: creator ? s_agent.Value : null);

        OpStatus status = await service.EndAsync(Context(mayAssign), Guid.CreateVersion7(), _conversation, poll.Id, default).ConfigureAwait(true);

        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task AnEndOfAPollThatHasEnded_IsStale_AndQueuesNothing()
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed(closed: true);

        OpStatus status = await service.EndAsync(Context(), Guid.CreateVersion7(), _conversation, poll.Id, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, status);
        Assert.Empty(_store.Commands);
    }

    [Theory]
    [InlineData("off", OpStatus.Unavailable)]
    [InlineData("inactive", OpStatus.Unavailable)]
    [InlineData("direct", OpStatus.Invalid)]
    [InlineData("facebook", OpStatus.Invalid)]
    [InlineData("recalled", OpStatus.NotFound)]
    public async Task NoAct_IsQueued(string why, OpStatus expected)
    {
        ChannelPollActionService service = await this.CreateAsync(
            enabled: why != "off",
            kind: why == "facebook" ? ChannelKind.FacebookPage : ChannelKind.ZaloPersonal,
            conversationKind: why == "direct" ? ChannelConversationKind.Direct : ChannelConversationKind.Group,
            state: why == "inactive" ? ChannelAccountState.NeedsRelogin : ChannelAccountState.Active).ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed(recalled: why == "recalled");

        VoteChannelPollResult vote = await service.VoteAsync(Context(), Guid.CreateVersion7(), _conversation, poll.Id, 0, [1], default).ConfigureAwait(true);
        OpStatus end = await service.EndAsync(Context(), Guid.CreateVersion7(), _conversation, poll.Id, default).ConfigureAwait(true);

        Assert.Equal(expected, vote.Status);
        Assert.Equal(expected, end);
        Assert.Empty(_store.Commands);
    }

    [Theory]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { -1 })]
    [InlineData(new[] { 0, 0 })]
    [InlineData(new[] { 0, 1 })]
    public async Task APositionThatCannotBeChosen_QueuesNothing(int[] positions)
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed();

        VoteChannelPollResult result = await service.VoteAsync(Context(), Guid.CreateVersion7(), _conversation, poll.Id, 0, positions, default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task AVoteOnAnOlderVersion_IsStale_AndCarriesThePollAsItIs()
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord poll = this.Seed();

        VoteChannelPollResult result = await service.VoteAsync(Context(), Guid.CreateVersion7(), _conversation, poll.Id, 3, [1], default).ConfigureAwait(true);

        Assert.Equal(OpStatus.Stale, result.Status);
        Assert.NotNull(result.Poll);
        Assert.Empty(_store.Commands);
    }

    // The text the connector reads, as it was written before: a zero, a false and an empty list are written.
    [Fact]
    public async Task AVoteAnEndAndACreate_AreWrittenAsTheConnectorReadsThem()
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord voted = this.Seed();
        ChannelMessageRecord ended = this.Seed(createdBy: s_agent.Value);
        string conversation = _conversation.ToString("D");

        _ = await service.VoteAsync(Context(), Guid.CreateVersion7(), _conversation, voted.Id, 0, [1], default).ConfigureAwait(true);
        Assert.Equal(
            $"{{\"conversationId\":\"{conversation}\",\"providerPollId\":5550001,\"seq\":{voted.Seq},\"optionIds\":[1,2],\"chosen\":[false,false],\"wish\":[2]}}",
            _store.Commands[^1].PayloadJson);
        PollChoiceRequest vote = JsonSerializer.Deserialize(_store.Commands[^1].PayloadJson, ConnectorCommandJsonContext.Default.PollChoiceRequest)!;
        Assert.Equal((_conversation, 5_550_001L, voted.Seq), (vote.ConversationId, vote.ProviderPollId, vote.Seq));
        Assert.Equal([2L], vote.Wish);
        Assert.True(await _actions!.FinishAsync(s_organization, _store.Commands[^1].Id, ChannelPollActionStatus.Done, null, _time.GetUtcNow()).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(OpStatus.Ok, await service.EndAsync(Context(), Guid.CreateVersion7(), _conversation, ended.Id, default).ConfigureAwait(true));
        Assert.Equal(ConnectorCommandKind.EndConversationPoll, _store.Commands[^1].Kind);
        Assert.Equal(
            $"{{\"conversationId\":\"{conversation}\",\"providerPollId\":5550001,\"seq\":{ended.Seq},\"optionIds\":[],\"chosen\":[],\"wish\":[]}}",
            _store.Commands[^1].PayloadJson);
        Assert.True(await _actions.FinishAsync(s_organization, _store.Commands[^1].Id, ChannelPollActionStatus.Done, null, _time.GetUtcNow()).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(OpStatus.Ok, await service.CreateAsync(Context(), Guid.CreateVersion7(), _conversation, "Lunch?", ["A", "B"], false, false, default).ConfigureAwait(true));
        PollCreateRequest create = JsonSerializer.Deserialize(_store.Commands[^1].PayloadJson, ConnectorCommandJsonContext.Default.PollCreateRequest)!;
        Assert.Equal(
            $"{{\"conversationId\":\"{conversation}\",\"threadId\":\"{create.ThreadId}\",\"question\":\"Lunch?\",\"options\":[\"A\",\"B\"],\"multiple\":false,\"anonymous\":false}}",
            _store.Commands[^1].PayloadJson);
        Assert.False(string.IsNullOrEmpty(create.ThreadId));
        Assert.Equal(["A", "B"], create.Options);
    }

    [Fact]
    public async Task TheSameRequestTwice_IsOneCommand_AndTheAuditHoldsNoWordOfThePoll()
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        Guid request = Guid.CreateVersion7();

        OpStatus first = await service.CreateAsync(Context(), request, _conversation, "Ăn gì?", ["Phở", "Bún"], false, false, default).ConfigureAwait(true);
        OpStatus again = await service.CreateAsync(Context(), request, _conversation, "Ăn gì?", ["Phở", "Bún"], false, false, default).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (first, again));
        _ = Assert.Single(_store.Commands);
        AuditLogEntry audit = Assert.Single(_actions!.Audits);
        Assert.Equal(AuditAction.ChannelPollCreated, audit.Action);
        Assert.DoesNotContain("Phở", audit.DetailJson ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("gì", audit.DetailJson ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ChannelPollActionStatus.Blocked, 1)]
    [InlineData(ChannelPollActionStatus.Refused, 3)]
    public async Task ABlockedReply_OrThreeRefusalsInARow_PauseTheAccount_ForTwoMinutes(ChannelPollActionStatus outcome, int times)
    {
        ChannelPollActionService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < times; i++)
        {
            Assert.Equal(OpStatus.Ok, await this.VoteOnANewPollAsync(service).ConfigureAwait(true));
            Assert.True(await _actions!.FinishAsync(s_organization, _store.Commands[^1].Id, outcome, null, _time.GetUtcNow()).ConfigureAwait(true));
            _time.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(OpStatus.RateLimited, await this.VoteOnANewPollAsync(service).ConfigureAwait(true));
        Assert.Equal(times, _store.Commands.Count);
        AuditLogEntry refused = _identity.AuditEntriesSnapshot()[^1];
        Assert.Equal(AuditAction.ChannelPollActionRefused, refused.Action);
        Assert.Contains("\"pollLimit\":\"paused\"", refused.DetailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Phở", refused.DetailJson, StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(OpStatus.Ok, await this.VoteOnANewPollAsync(service).ConfigureAwait(true));
    }

    private async Task<OpStatus> VoteOnANewPollAsync(ChannelPollActionService service)
        => (await service.VoteAsync(Context(), Guid.CreateVersion7(), _conversation, this.Seed().Id, 0, [1], default).ConfigureAwait(false)).Status;

    [Fact]
    public void TheActSwitch_WithoutTheReadSwitch_StopsTheStart_AndNamesBoth()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ChannelPollSettings.Parse("0", "1"));

        Assert.Contains(ChannelPollSettings.ReadEnabledVariable, error.Message, StringComparison.Ordinal);
        Assert.Contains(ChannelPollSettings.ActionsEnabledVariable, error.Message, StringComparison.Ordinal);
        Assert.False(ChannelPollSettings.Parse("1", "0").ActionsEnabled);
        Assert.True(ChannelPollSettings.Parse("1", "1").ActionsEnabled);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", "  ")]
    [InlineData("1", "true")]
    public void PollSwitches_UnsetOrEmpty_AreOn(string? read, string? actions)
    {
        ChannelPollSettings settings = ChannelPollSettings.Parse(read, actions);

        Assert.True(settings.ReadEnabled);
        Assert.True(settings.ActionsEnabled);
        Assert.Equal(new ChannelPollSettings(), settings);
        Assert.Equal(ChannelPollSettings.Default, settings);
    }

    [Theory]
    [InlineData("0", null, false, false)]
    [InlineData("false", "", false, false)]
    [InlineData("0", "0", false, false)]
    [InlineData(null, "0", true, false)]
    [InlineData("", "FALSE", true, false)]
    public void PollSwitches_TurnedOff_AndReadingOffTakesActingWithIt(string? read, string? actions, bool readOn, bool actionsOn)
    {
        ChannelPollSettings settings = ChannelPollSettings.Parse(read, actions);

        Assert.Equal(readOn, settings.ReadEnabled);
        Assert.Equal(actionsOn, settings.ActionsEnabled);
    }

    [Theory]
    [InlineData("maybe", null, ChannelPollSettings.ReadEnabledVariable)]
    [InlineData(null, "maybe", ChannelPollSettings.ActionsEnabledVariable)]
    public void PollSwitches_InvalidText_IsRefused(string? read, string? actions, string variable)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ChannelPollSettings.Parse(read, actions));

        Assert.Contains(variable, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("maybe", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_ReadingOff_NeverLeavesActingOn()
        => Assert.False(new ChannelPollSettings(false).ActionsEnabled);

    private static RequestContext Context(bool mayAssign = false, bool mayHandle = true)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = s_agent,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions =
                    [
                        Permissions.OmnichannelConversationRead,
                        .. mayHandle ? new[] { Permissions.OmnichannelConversationHandle } : [],
                        .. mayAssign ? new[] { Permissions.OmnichannelConversationAssign } : [],
                    ],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private ChannelMessageRecord Seed(bool isOwn = true, Guid? createdBy = null, bool recalled = false, bool closed = false)
        => _store.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = _conversation,
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            Body = "Ăn gì?",
            CreatedAt = _time.GetUtcNow(),
            RecalledAt = recalled ? _time.GetUtcNow() : null,
            Poll = new ChannelPollRecord
            {
                ProviderPollId = 5_550_001,
                OptionIds = [1, 2],
                OptionTexts = ["Phở", "Bún"],
                OptionCounts = [0, 0],
                OptionChosen = [false, false],
                IsOwn = isOwn,
                IsClosed = closed,
                CreatedByMemberId = createdBy,
            },
        });

    private async Task<ChannelPollActionService> CreateAsync(
        bool enabled = true,
        ChannelKind kind = ChannelKind.ZaloPersonal,
        ChannelConversationKind conversationKind = ChannelConversationKind.Group,
        ChannelAccountState state = ChannelAccountState.Active,
        bool assigned = true)
    {
        await _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
                Id = s_agent,
                DisplayName = "Member",
                EmailNormalized = "agent@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_agent,
                TargetMemberId = s_agent,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = _account,
            Kind = kind,
            DisplayName = "Shop",
            State = state,
            CreatedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = _conversation,
                ChannelAccountId = _account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-poll",
                State = ConversationState.Open,
                AssigneeMemberIds = assigned ? [s_agent.Value] : [Guid.CreateVersion7()],
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
                Kind = conversationKind,
            },
            "Nhóm");
        InMemoryRoutingStore routing = new(_store, _time);
        _ = await routing
            .SaveSettingsAsync(s_organization, RoutingSettings.CreateDefault(_account) with { Visibility = VisibilityMode.AssignedOnly }, [], false, s_agent)
            .ConfigureAwait(false);
        _actions = new InMemoryChannelPollActionStore(_store);
        return new ChannelPollActionService(
            _store, _store, _actions, _identity, new CallerAccessGuard(_identity, _store), new ChannelPollSettings(true, enabled), _time);
    }
}
