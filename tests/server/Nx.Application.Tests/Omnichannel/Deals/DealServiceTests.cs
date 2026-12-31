// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Deals;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Deals;

/// <summary>Who may do what with a deal and its steps, what is refused before the store, and what is published afterwards.</summary>
public sealed class DealServiceTests : IAsyncLifetime
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly MemberId s_owner = MemberId.NewVersion7();
    private static readonly MemberId s_stranger = MemberId.NewVersion7();
    private static readonly Guid s_account = Guid.CreateVersion7();

    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryIdentityStore _identity = new();
    private readonly IDealRealtimeNotifier _realtime = Substitute.For<IDealRealtimeNotifier>();
    private readonly InMemoryInboxQueryStore _inbox;
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryDealStore _deals;
    private readonly DealService _service;
    private readonly Guid _conversation = Guid.CreateVersion7();
    private readonly Guid _contact = Guid.CreateVersion7();

    public DealServiceTests()
    {
        _inbox = new InMemoryInboxQueryStore(_store);
        _routing = new InMemoryRoutingStore(_store, TimeProvider.System);
        _deals = new InMemoryDealStore(_store, _inbox);
        _service = new DealService(_deals, _deals, _deals, _inbox, _identity, _realtime, TimeProvider.System, NullLogger<DealService>.Instance);
    }

    private static RequestContext Agent => Ctx(s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private static RequestContext Unassigned => Ctx(s_stranger, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private static RequestContext Manager => Ctx(s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);

    public async Task InitializeAsync()
    {
        await this.SeedMemberAsync(s_owner).ConfigureAwait(true);
        await this.SeedMemberAsync(s_stranger).ConfigureAwait(true);
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = _conversation,
                ChannelAccountId = s_account,
                ContactId = _contact,
                ProviderThreadId = "thread",
                State = ConversationState.Open,
                AssigneeMemberIds = [s_owner.Value],
                Kind = ChannelConversationKind.Direct,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            "Khách");
        _inbox.SeedContact(s_organization, new ContactProfile { Id = _contact, DisplayName = "Khách" });
        _ = await _routing
            .SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_owner)
            .ConfigureAwait(true);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AnAgentWhoDoesNotSeeTheContact_ReadsAndWritesNothing()
    {
        DealRecord deal = await this.OpenAsync().ConfigureAwait(true);
        _realtime.ClearReceivedCalls();

        Assert.Equal(OpStatus.NotFound, (await _service.GetContactDealsAsync(Unassigned, _contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _service.OpenAsync(Unassigned, _contact, _conversation, Guid.Empty).ConfigureAwait(true)).Status);
        DealMutationResult[] writes =
        [
            await _service.UpdateAsync(Unassigned, deal.Id, 1, "x", null).ConfigureAwait(true),
            await _service.MoveAsync(Unassigned, deal.Id, 1, deal.StageId).ConfigureAwait(true),
            await _service.CloseAsync(Unassigned, deal.Id, 1, DealOutcome.Won, 1, DealLostReason.None).ConfigureAwait(true),
            await _service.ReopenAsync(Unassigned, deal.Id, 1).ConfigureAwait(true),
        ];

        Assert.All(writes, static w => Assert.Equal((OpStatus.NotFound, null), (w.Status, w.Deal)));
        Assert.Equal(1L, (await _deals.GetAsync(s_organization, deal.Id).ConfigureAwait(true))!.Version);
        Assert.Empty(_realtime.ReceivedCalls());
        Assert.Equal(OpStatus.Ok, (await _service.GetContactDealsAsync(Manager, _contact).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task EachOperation_NeedsItsPermission()
    {
        RequestContext reader = Ctx(s_owner, Permissions.OmnichannelConversationRead);
        RequestContext none = Ctx(s_owner);
        Guid id = Guid.CreateVersion7();

        Assert.Equal(OpStatus.Forbidden, (await _service.ListStagesAsync(none, false).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.GetContactDealsAsync(none, _contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.OpenAsync(reader, _contact, _conversation, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.UpdateAsync(reader, id, 1, "x", null).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.MoveAsync(reader, id, 1, id).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.CloseAsync(reader, id, 1, DealOutcome.Won, 1, DealLostReason.None).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.ReopenAsync(reader, id, 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.UpsertStageAsync(Agent, Guid.Empty, Guid.Empty, "x", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await _service.SetStageArchivedAsync(Agent, id, true, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.ReorderStagesAsync(Agent, [id]).ConfigureAwait(true));
    }

    // A member's own pipeline needs the node for it together with the reply node; the others need the assign node.
    [Fact]
    public async Task Pipelines_AreChangedWithTheRightNodes_AndPublishedAfterwards()
    {
        RequestContext owner = Ctx(s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelPipelineOwn);
        RequestContext nodeAlone = Ctx(s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelPipelineOwn);
        RequestContext reader = Ctx(s_owner, Permissions.OmnichannelConversationRead);
        DealPipelineDraft own = new(Guid.Empty, "  Riêng  ", Personal: true, ForEverybody: false, []);
        DealPipelineDraft shared = new(Guid.Empty, "Chung", Personal: false, ForEverybody: true, []);

        foreach (RequestContext refused in new[] { reader, nodeAlone, Agent })
        {
            Assert.Equal(OpStatus.Forbidden, (await _service.UpsertPipelineAsync(refused, own).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, await _service.SetPipelineArchivedAsync(refused, Guid.CreateVersion7(), true, Guid.Empty).ConfigureAwait(true));
        }

        Assert.Equal(OpStatus.Forbidden, (await _service.UpsertPipelineAsync(owner, shared).ConfigureAwait(true)).Status);
        Assert.Empty(_realtime.ReceivedCalls());

        DealPipelineUpsertOutcome mine = await _service.UpsertPipelineAsync(owner, own).ConfigureAwait(true);
        DealPipelineUpsertOutcome theirs = await _service.UpsertPipelineAsync(Manager, shared).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (mine.Status, theirs.Status));
        Assert.Equal(OpStatus.Forbidden, await _service.SetDefaultPipelineAsync(owner, theirs.PipelineId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.SetDefaultPipelineAsync(Manager, theirs.PipelineId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.ReorderPipelinesAsync(reader, [mine.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.ReorderPipelinesAsync(owner, []).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.ReorderPipelinesAsync(owner, [mine.PipelineId, mine.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.ReorderPipelinesAsync(owner, [theirs.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.ReorderPipelinesAsync(owner, [mine.PipelineId]).ConfigureAwait(true));
        DealPipelineRecord listed = (await _service.ListPipelinesAsync(reader, false).ConfigureAwait(true)).Pipelines.Single(p => p.Id == theirs.PipelineId);
        Assert.Equal((true, false), (listed.IsDefault, listed.CanChange));
        Assert.Contains((await _service.ListPipelinesAsync(owner, false).ConfigureAwait(true)).Pipelines, p => p.Name == "Riêng" && p.CanChange);
        await _realtime.Received(4).PublishDealStagesChangedAsync(s_organization, Arg.Any<DealStageSet>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0123456789012345678901234567890123456789x")]
    public async Task APipelineName_OutsideOneToFortyCharacters_IsRefused(string name)
        => Assert.Equal(
            OpStatus.Invalid,
            (await _service.UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, name, false, true, [])).ConfigureAwait(true)).Status);

    [Fact]
    public async Task APipeline_WithTooManyMembersOrAnEmptyOne_IsRefused()
    {
        foreach (Guid[] members in new[] { [Guid.Empty], Enumerable.Range(0, DealRules.MaxPipelineMembers + 1).Select(static _ => Guid.CreateVersion7()).ToArray() })
        {
            Assert.Equal(
                OpStatus.Invalid,
                (await _service.UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, "x", false, false, members)).ConfigureAwait(true)).Status);
        }
    }

    [Theory]
    [InlineData(DealOutcome.Won, null, DealLostReason.None)]
    [InlineData(DealOutcome.Won, -5L, DealLostReason.None)]
    [InlineData(DealOutcome.Won, 1L, DealLostReason.Price)]
    [InlineData(DealOutcome.Lost, null, DealLostReason.None)]
    [InlineData(DealOutcome.Lost, null, DealLostReason.Merged)]
    [InlineData(DealOutcome.Lost, 1_000_000_000_001L, DealLostReason.Price)]
    [InlineData(DealOutcome.Open, 1L, DealLostReason.None)]
    public async Task Close_RefusesWhatDoesNotFitTheOutcome(DealOutcome outcome, long? amount, DealLostReason reason)
    {
        DealRecord deal = await this.OpenAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await _service.CloseAsync(Agent, deal.Id, 1, outcome, amount, reason).ConfigureAwait(true)).Status);
        Assert.Equal(DealOutcome.Open, (await _deals.GetAsync(s_organization, deal.Id).ConfigureAwait(true))!.Outcome);
    }

    [Fact]
    public async Task Update_TrimsTheNeed_AndRefusesOneTooLongOrAnAmountOutOfRange()
    {
        DealRecord deal = await this.OpenAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await _service.UpdateAsync(Agent, deal.Id, 1, new string('a', 201), null).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.UpdateAsync(Agent, deal.Id, 1, "a", -2).ConfigureAwait(true)).Status);
        DealMutationResult ok = await _service.UpdateAsync(Agent, deal.Id, 1, "  " + new string('a', 200) + "  ", 0).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 200, 0L), (ok.Status, ok.Deal!.Need.Length, ok.Deal.Amount!.Value));
    }

    [Fact]
    public async Task StaleAndSecondOpen_AnswerWithTheDealThatStands_AndPublishNothing()
    {
        DealRecord deal = await this.OpenAsync().ConfigureAwait(true);
        _realtime.ClearReceivedCalls();

        DealMutationResult stale = await _service.UpdateAsync(Agent, deal.Id, 9, "x", null).ConfigureAwait(true);
        DealMutationResult twice = await _service.OpenAsync(Agent, _contact, _conversation, Guid.Empty).ConfigureAwait(true);

        Assert.Equal((OpStatus.Stale, deal.Id), (stale.Status, stale.Deal!.Id));
        Assert.Equal((OpStatus.Conflict, deal.Id), (twice.Status, twice.Deal!.Id));
        Assert.Empty(_realtime.ReceivedCalls());
    }

    [Fact]
    public async Task EveryWrite_PublishesTheDeal_AndTheRowsOnlyWhenTheStepCanChange()
    {
        DealRecord deal = await this.OpenAsync().ConfigureAwait(true);
        await this.AssertPublishedAsync(rows: true).ConfigureAwait(true);

        _ = await _service.UpdateAsync(Agent, deal.Id, 1, "x", null).ConfigureAwait(true);
        await this.AssertPublishedAsync(rows: false).ConfigureAwait(true);

        IReadOnlyList<DealStageRecord> stages = (await _service.ListStagesAsync(Agent, false).ConfigureAwait(true)).Stages;
        _ = await _service.MoveAsync(Agent, deal.Id, 2, stages[1].Id).ConfigureAwait(true);
        await this.AssertPublishedAsync(rows: true).ConfigureAwait(true);

        _ = await _service.CloseAsync(Agent, deal.Id, 3, DealOutcome.Won, 1, DealLostReason.None).ConfigureAwait(true);
        await this.AssertPublishedAsync(rows: true).ConfigureAwait(true);

        _ = await _service.ReopenAsync(Agent, deal.Id, 4).ConfigureAwait(true);
        await this.AssertPublishedAsync(rows: true).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFailingPublish_DoesNotFailTheWrite()
    {
        _ = _realtime.PublishDealsChangedAsync(default, default!, default!, default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));

        Assert.Equal(OpStatus.Ok, (await _service.OpenAsync(Agent, _contact, _conversation, Guid.Empty).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task StageChanges_AreAudited_AndPublishedWithTheArchivedOnes()
    {
        DealStageUpsertOutcome created = await _service.UpsertStageAsync(Manager, Guid.Empty, Guid.Empty, "  Học thử  ", 7).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, await _service.SetStageArchivedAsync(Manager, created.StageId, true, Guid.Empty).ConfigureAwait(true));
        Guid[] order = [.. (await _service.ListStagesAsync(Manager, false).ConfigureAwait(true)).Stages.Select(static s => s.Id).Reverse()];
        Assert.Equal(OpStatus.Ok, await _service.ReorderStagesAsync(Manager, order).ConfigureAwait(true));

        Assert.All(_deals.Audits, static a => Assert.Equal((AuditAction.DealStagesChanged, s_owner, AuditTargetKind.None), (a.Action, a.ActorMemberId!.Value, a.TargetKind)));
        Assert.Equal(3, _deals.Audits.Count);
        await _realtime.Received(3)
            .PublishDealStagesChangedAsync(s_organization, Arg.Is<DealStageSet>(s => s.Stages.Any(x => x.Name == "Học thử")), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("01234567890123456789012345678901234567890")]
    public async Task AStageName_OfTheWrongLength_IsRefused(string name)
        => Assert.Equal(OpStatus.Invalid, (await _service.UpsertStageAsync(Manager, Guid.Empty, Guid.Empty, name, 1).ConfigureAwait(true)).Status);

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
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
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private async Task<DealRecord> OpenAsync()
        => (await _service.OpenAsync(Agent, _contact, _conversation, Guid.Empty).ConfigureAwait(true)).Deal!;

    // One publish since the last check, and the calls are forgotten.
    private async Task AssertPublishedAsync(bool rows)
    {
        await _realtime.Received(1)
            .PublishDealsChangedAsync(
                s_organization,
                Arg.Is<IReadOnlyList<DealRecord>>(d => d.Count == 1),
                Arg.Is<IReadOnlyList<ConversationSummary>>(r => r.Count == 1),
                rows,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
        _realtime.ClearReceivedCalls();
    }

    private Task SeedMemberAsync(MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = DateTimeOffset.UtcNow,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = DateTimeOffset.UtcNow,
            });
}
