// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Deals;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Deals;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Deals;

/// <summary>Who may do what with pipelines and steps, what is refused before the store, what is audited and what is published.</summary>
public sealed class DealPipelineServiceTests : IAsyncLifetime
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly MemberId s_owner = MemberId.NewVersion7();

    private readonly InMemoryIdentityStore _identity = new();
    private readonly IDealRealtimeNotifier _realtime = Substitute.For<IDealRealtimeNotifier>();
    private readonly InMemoryDealStore _store;
    private readonly DealPipelineService _pipelines;

    public DealPipelineServiceTests()
    {
        InMemoryOmnichannelStore conversations = new();
        _store = new InMemoryDealStore(conversations, new InMemoryInboxStore(conversations));
        _pipelines = new DealPipelineService(_store, _store, _identity, _realtime, TimeProvider.System, NullLogger<DealPipelineService>.Instance);
    }

    private static RequestContext Agent => DealTestCallers.Of(s_organization, s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private static RequestContext Manager => DealTestCallers.Of(s_organization, s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);

    public Task InitializeAsync() => DealTestCallers.SeedAsync(_identity, s_organization, s_owner);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EachOperation_NeedsItsPermission()
    {
        RequestContext none = DealTestCallers.Of(s_organization, s_owner);
        Guid id = Guid.CreateVersion7();

        Assert.Equal(OpStatus.Forbidden, (await _pipelines.ListStagesAsync(none, false).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _pipelines.ListPipelinesAsync(none, false).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await _pipelines.SetDefaultPipelineAsync(Agent, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await _pipelines.UpsertStageAsync(Agent, Guid.Empty, Guid.Empty, "x", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await _pipelines.SetStageArchivedAsync(Agent, id, true, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _pipelines.ReorderStagesAsync(Agent, [id]).ConfigureAwait(true));
        Assert.Empty(_store.Audits);
        Assert.Empty(_realtime.ReceivedCalls());
    }

    [Fact]
    public async Task AnotherOrganization_SeesAndChangesNothing()
    {
        DealStageUpsertOutcome stage = await _pipelines.UpsertStageAsync(Manager, Guid.Empty, Guid.Empty, "Học thử", 7).ConfigureAwait(true);
        DealPipelineUpsertOutcome pipeline = await _pipelines
            .UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, "Chung", Personal: false, ForEverybody: true, []))
            .ConfigureAwait(true);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await DealTestCallers.SeedAsync(_identity, other, member).ConfigureAwait(true);
        RequestContext foreign = DealTestCallers.Of(other, member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        int audits = _store.Audits.Count;
        _realtime.ClearReceivedCalls();

        Assert.DoesNotContain((await _pipelines.ListStagesAsync(foreign, true).ConfigureAwait(true)).Stages, s => s.Id == stage.StageId);
        Assert.DoesNotContain((await _pipelines.ListPipelinesAsync(foreign, true).ConfigureAwait(true)).Pipelines, p => p.Id == pipeline.PipelineId);
        Assert.Equal(OpStatus.NotFound, (await _pipelines.UpsertStageAsync(foreign, stage.StageId, Guid.Empty, "x", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await _pipelines.SetStageArchivedAsync(foreign, stage.StageId, true, Guid.Empty).ConfigureAwait(true));
        Assert.NotEqual(OpStatus.Ok, await _pipelines.ReorderStagesAsync(foreign, [stage.StageId]).ConfigureAwait(true));
        Assert.Equal(
            OpStatus.NotFound,
            (await _pipelines.UpsertPipelineAsync(foreign, new DealPipelineDraft(pipeline.PipelineId, "x", false, true, [])).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await _pipelines.SetPipelineArchivedAsync(foreign, pipeline.PipelineId, true, Guid.Empty).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await _pipelines.SetDefaultPipelineAsync(foreign, pipeline.PipelineId).ConfigureAwait(true));
        Assert.NotEqual(OpStatus.Ok, await _pipelines.ReorderPipelinesAsync(foreign, [pipeline.PipelineId]).ConfigureAwait(true));

        Assert.Equal(audits, _store.Audits.Count);
        Assert.Empty(_realtime.ReceivedCalls());
    }

    [Fact]
    public async Task PipelineChanges_AreAudited()
    {
        Guid id = (await _pipelines
            .UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, "Chung", Personal: false, ForEverybody: true, []))
            .ConfigureAwait(true)).PipelineId;
        Guid[] order = [.. (await _pipelines.ListPipelinesAsync(Manager, false).ConfigureAwait(true)).Pipelines.Select(static p => p.Id).Reverse()];
        Assert.Contains(id, order);
        Assert.Equal(OpStatus.Ok, await _pipelines.ReorderPipelinesAsync(Manager, order).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _pipelines.SetDefaultPipelineAsync(Manager, id).ConfigureAwait(true));

        Assert.Equal(3, _store.Audits.Count);
        Assert.All(_store.Audits, static a => Assert.Equal((AuditAction.DealPipelinesChanged, s_owner), (a.Action, a.ActorMemberId!.Value)));
    }

    // A member's own pipeline needs the node for it together with the reply node; the others need the assign node.
    [Fact]
    public async Task Pipelines_AreChangedWithTheRightNodes_AndPublishedAfterwards()
    {
        RequestContext owner = DealTestCallers.Of(s_organization, s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelPipelineOwn);
        RequestContext nodeAlone = DealTestCallers.Of(s_organization, s_owner, Permissions.OmnichannelConversationRead, Permissions.OmnichannelPipelineOwn);
        RequestContext reader = DealTestCallers.Of(s_organization, s_owner, Permissions.OmnichannelConversationRead);
        DealPipelineDraft own = new(Guid.Empty, "  Riêng  ", Personal: true, ForEverybody: false, []);
        DealPipelineDraft shared = new(Guid.Empty, "Chung", Personal: false, ForEverybody: true, []);

        foreach (RequestContext refused in new[] { reader, nodeAlone, Agent })
        {
            Assert.Equal(OpStatus.Forbidden, (await _pipelines.UpsertPipelineAsync(refused, own).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, await _pipelines.SetPipelineArchivedAsync(refused, Guid.CreateVersion7(), true, Guid.Empty).ConfigureAwait(true));
        }

        Assert.Equal(OpStatus.Forbidden, (await _pipelines.UpsertPipelineAsync(owner, shared).ConfigureAwait(true)).Status);
        Assert.Empty(_realtime.ReceivedCalls());

        DealPipelineUpsertOutcome mine = await _pipelines.UpsertPipelineAsync(owner, own).ConfigureAwait(true);
        DealPipelineUpsertOutcome theirs = await _pipelines.UpsertPipelineAsync(Manager, shared).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, OpStatus.Ok), (mine.Status, theirs.Status));
        Assert.Equal(OpStatus.Forbidden, await _pipelines.SetDefaultPipelineAsync(owner, theirs.PipelineId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _pipelines.SetDefaultPipelineAsync(Manager, theirs.PipelineId).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _pipelines.ReorderPipelinesAsync(reader, [mine.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _pipelines.ReorderPipelinesAsync(owner, []).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _pipelines.ReorderPipelinesAsync(owner, [mine.PipelineId, mine.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _pipelines.ReorderPipelinesAsync(owner, [theirs.PipelineId]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _pipelines.ReorderPipelinesAsync(owner, [mine.PipelineId]).ConfigureAwait(true));
        DealPipelineRecord listed = (await _pipelines.ListPipelinesAsync(reader, false).ConfigureAwait(true)).Pipelines.Single(p => p.Id == theirs.PipelineId);
        Assert.Equal((true, false), (listed.IsDefault, listed.CanChange));
        Assert.Contains((await _pipelines.ListPipelinesAsync(owner, false).ConfigureAwait(true)).Pipelines, p => p.Name == "Riêng" && p.CanChange);
        await _realtime.Received(4).PublishDealStagesChangedAsync(s_organization, Arg.Any<DealStageSet>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0123456789012345678901234567890123456789x")]
    public async Task APipelineName_OutsideOneToFortyCharacters_IsRefused(string name)
        => Assert.Equal(
            OpStatus.Invalid,
            (await _pipelines.UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, name, false, true, [])).ConfigureAwait(true)).Status);

    [Fact]
    public async Task APipeline_WithTooManyMembersOrAnEmptyOne_IsRefused()
    {
        foreach (Guid[] members in new[] { [Guid.Empty], Enumerable.Range(0, DealRules.MaxPipelineMembers + 1).Select(static _ => Guid.CreateVersion7()).ToArray() })
        {
            Assert.Equal(
                OpStatus.Invalid,
                (await _pipelines.UpsertPipelineAsync(Manager, new DealPipelineDraft(Guid.Empty, "x", false, false, members)).ConfigureAwait(true)).Status);
        }
    }

    [Fact]
    public async Task StageChanges_AreAudited_AndPublishedWithTheArchivedOnes()
    {
        DealStageUpsertOutcome created = await _pipelines.UpsertStageAsync(Manager, Guid.Empty, Guid.Empty, "  Học thử  ", 7).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, await _pipelines.SetStageArchivedAsync(Manager, created.StageId, true, Guid.Empty).ConfigureAwait(true));
        Guid[] order = [.. (await _pipelines.ListStagesAsync(Manager, false).ConfigureAwait(true)).Stages.Select(static s => s.Id).Reverse()];
        Assert.Equal(OpStatus.Ok, await _pipelines.ReorderStagesAsync(Manager, order).ConfigureAwait(true));

        Assert.All(_store.Audits, static a => Assert.Equal((AuditAction.DealStagesChanged, s_owner, AuditTargetKind.None), (a.Action, a.ActorMemberId!.Value, a.TargetKind)));
        Assert.Equal(3, _store.Audits.Count);
        await _realtime.Received(3)
            .PublishDealStagesChangedAsync(s_organization, Arg.Is<DealStageSet>(s => s.Stages.Any(x => x.Name == "Học thử")), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("01234567890123456789012345678901234567890")]
    public async Task AStageName_OfTheWrongLength_IsRefused(string name)
        => Assert.Equal(OpStatus.Invalid, (await _pipelines.UpsertStageAsync(Manager, Guid.Empty, Guid.Empty, name, 1).ConfigureAwait(true)).Status);
}
