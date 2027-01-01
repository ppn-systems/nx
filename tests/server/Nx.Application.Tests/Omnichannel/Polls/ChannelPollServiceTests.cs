// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Polls;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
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
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Polls;

/// <summary>When a press of the button under a poll writes a read command, and when it writes none.</summary>
public sealed class ChannelPollServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly Guid _conversation = Guid.CreateVersion7();
    private InMemoryChannelPollActionStore? _actions;
    private IConnectorCommandStore? _queue;

    [Fact]
    public async Task AGroupPoll_WritesOneCommandOfIdsOnly()
    {
        ChannelPollService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord message = this.Seed();

        RefreshChannelPollResult result = await this.PressAsync(service, message).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        ConnectorCommandRecord command = Assert.Single(_store.Commands);
        Assert.Equal(result.CommandId, command.Id);
        Assert.Equal(ConnectorCommandKind.ReadConversationPoll, command.Kind);
        Assert.Equal((short)54, (short)command.Kind);
        Assert.Equal(_time.GetUtcNow() + ChannelPollService.CommandLifetime, command.ExpiresAt);
        using JsonDocument json = JsonDocument.Parse(command.PayloadJson);
        Assert.Equal(["providerPollId", "conversationId", "seq"], json.RootElement.EnumerateObject().Select(static p => p.Name));
        PollReadRequest request = JsonSerializer.Deserialize(command.PayloadJson, ConnectorCommandJsonContext.Default.PollReadRequest)!;
        Assert.Equal(new PollReadRequest(message.Poll!.ProviderPollId, message.ConversationId, message.Seq), request);
    }

    [Theory]
    [InlineData("off", OpStatus.Unavailable)]
    [InlineData("direct", OpStatus.Invalid)]
    [InlineData("facebook", OpStatus.Invalid)]
    [InlineData("inactive", OpStatus.Unavailable)]
    [InlineData("hidden", OpStatus.NotFound)]
    [InlineData("recalled", OpStatus.NotFound)]
    [InlineData("blanked", OpStatus.NotFound)]
    [InlineData("no-poll", OpStatus.NotFound)]
    public async Task NoCommand_IsWritten(string why, OpStatus expected)
    {
        ChannelPollService service = await this.CreateAsync(
            enabled: why != "off",
            kind: why == "facebook" ? ChannelKind.FacebookPage : ChannelKind.ZaloPersonal,
            conversationKind: why == "direct" ? ChannelConversationKind.Direct : ChannelConversationKind.Group,
            state: why == "inactive" ? ChannelAccountState.NeedsRelogin : ChannelAccountState.Active,
            assigned: why != "hidden").ConfigureAwait(true);
        ChannelMessageRecord message = this.Seed(
            poll: why != "no-poll",
            body: why == "blanked" ? string.Empty : "Ăn gì?",
            recalled: why == "recalled");

        RefreshChannelPollResult result = await this.PressAsync(service, message).ConfigureAwait(true);

        Assert.Equal(expected, result.Status);
        Assert.Equal(Guid.Empty, result.CommandId);
        Assert.Empty(_store.Commands);
    }

    [Fact]
    public async Task ASecondPressWithinAMinute_AnswersWithTheStoredPoll_AndTheSeventhPollOfAMinuteWaits()
    {
        ChannelPollService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord first = this.Seed();
        _ = await this.PressAsync(service, first).ConfigureAwait(true);

        _time.Advance(ChannelPollService.PollSpacing - TimeSpan.FromSeconds(1));
        RefreshChannelPollResult again = await this.PressAsync(service, first).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, again.Status);
        Assert.Equal(Guid.Empty, again.CommandId);
        Assert.NotNull(again.Poll);
        _ = Assert.Single(_store.Commands);

        _time.Advance(ChannelPollService.AccountWindow);
        for (int i = 0; i < ChannelPollService.ReadsPerAccount; i++)
        {
            Assert.NotEqual(Guid.Empty, (await this.PressAsync(service, this.Seed()).ConfigureAwait(true)).CommandId);
        }

        Assert.Equal(OpStatus.RateLimited, (await this.PressAsync(service, this.Seed()).ConfigureAwait(true)).Status);
        Assert.Equal(1 + ChannelPollService.ReadsPerAccount, _store.Commands.Count);
    }

    private Task<RefreshChannelPollResult> PressAsync(ChannelPollService service, ChannelMessageRecord message)
        => service.RefreshAsync(
            new RequestContext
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
                        Permissions = [Permissions.OmnichannelConversationRead],
                        Inherits = [],
                        CreatedAt = DateTimeOffset.UnixEpoch,
                    },
                ]),
            },
            _conversation,
            message.Id,
            default);

    [Fact]
    public async Task APressWhoseCommandCouldNotBeStored_TakesNeitherTheWindowNorAReadOfTheAccount()
    {
        _queue = Substitute.For<IConnectorCommandStore>();
        ChannelPollService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord message = this.Seed();
        _ = _queue.CreateConnectorCommandAsync(Arg.Any<ConnectorCommandRecord>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("down"));

        for (int press = 0; press <= ChannelPollService.ReadsPerAccount; press++)
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.PressAsync(service, message)).ConfigureAwait(true);
        }

        _ = _queue.CreateConnectorCommandAsync(Arg.Any<ConnectorCommandRecord>(), Arg.Any<CancellationToken>())
            .Returns(static call => Task.FromResult(call.Arg<ConnectorCommandRecord>()));
        RefreshChannelPollResult result = await this.PressAsync(service, message).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.NotEqual(Guid.Empty, result.CommandId);
    }

    [Fact]
    public async Task AnActWithAnUnknownOutcome_DoesNotWaitForTheWindowOfTheLastRead()
    {
        ChannelPollService service = await this.CreateAsync().ConfigureAwait(true);
        ChannelMessageRecord message = this.Seed();
        _ = await this.PressAsync(service, message).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(5));
        ChannelPollActionRecord act = new()
        {
            OrganizationId = s_organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = _conversation,
            PollSeq = message.Seq,
            ClientRequestId = Guid.CreateVersion7(),
            Kind = ChannelPollActionKind.Vote,
            Status = ChannelPollActionStatus.Pending,
            RequestedByMemberId = s_agent,
            CreatedAt = _time.GetUtcNow(),
        };
        _ = await _actions!.ReserveAsync(act, new ConnectorCommandRecord { OrganizationId = s_organization, Id = act.Id, ChannelKind = ChannelKind.ZaloPersonal, ChannelAccountId = _account, Kind = ConnectorCommandKind.VoteConversationPoll, State = ConnectorCommandState.Pending, RequestedByMemberId = s_agent, PayloadJson = "{}", ExpiresAt = _time.GetUtcNow() }, Entry(), null).ConfigureAwait(true);
        _ = await _actions.FinishAsync(s_organization, act.Id, ChannelPollActionStatus.Unknown, null, _time.GetUtcNow()).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromSeconds(1));
        RefreshChannelPollResult after = await this.PressAsync(service, message).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(5));
        RefreshChannelPollResult again = await this.PressAsync(service, message).ConfigureAwait(true);

        Assert.NotEqual(Guid.Empty, after.CommandId);
        Assert.Equal(Guid.Empty, again.CommandId);
    }

    private static AuditLogEntry Entry()
        => new()
        {
            OrganizationId = s_organization,
            Id = Guid.CreateVersion7(),
            ActorMemberId = s_agent,
            Action = AuditAction.ChannelPollVoted,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

    private ChannelMessageRecord Seed(bool poll = true, string body = "Ăn gì?", bool recalled = false)
        => _store.SeedMessage(new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = _conversation,
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            Body = body,
            CreatedAt = _time.GetUtcNow(),
            RecalledAt = recalled ? _time.GetUtcNow() : null,
            Poll = poll ? new ChannelPollRecord { ProviderPollId = 5_550_001 } : null,
        });

    private async Task<ChannelPollService> CreateAsync(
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
        return new ChannelPollService(_store, _store, _queue ?? _store, _actions, new CallerAccessGuard(_identity, _store), new ChannelPollSettings(enabled), _time);
    }
}
