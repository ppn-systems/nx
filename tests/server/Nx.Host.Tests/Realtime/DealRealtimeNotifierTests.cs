// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Contracts.Omnichannel.FollowUps.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

/// <summary>Who receives the deals of a contact and the steps of an organization.</summary>
public sealed class DealRealtimeNotifierTests
{
    private readonly RealtimeTestKit _kit = new();

    private RealtimeCollaborators Create(IAudienceResolver? resolver = null)
        => RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, resolver);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADealOfAContact_ReachesWhoSeesItsConversation_AndTheRowOnlyWhenItChanged(bool rowsChanged)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId assignee = RealtimeIds.NewMember();
        TestConnection assigned = await this.ReaderAsync(organization, assignee).ConfigureAwait(true);
        TestConnection other = await this.ReaderAsync(organization, RealtimeIds.NewMember());
        TestConnection manager = await this.ManagerAsync(organization);
        ConversationSummary row = new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
                AssigneeMemberIds = [assignee.Value],
            },
        };

        IAudienceResolver resolver = Substitute.For<IAudienceResolver>();
        _ = resolver.ResolveManyAsync(organization, Arg.Any<IReadOnlyList<ConversationRecord>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, Audience> { [row.Conversation.Id] = new Audience(VisibilityMode.AssignedOnly, [assignee.Value]) });

        await this.Create(resolver).Deals.PublishDealsChangedAsync(organization, [Deal()], [row], rowsChanged, Guid.Empty, CancellationToken.None).ConfigureAwait(true);

        ushort[] expected = rowsChanged ? [DealChangedEvent.StaticOpCode, ConversationChangedEvent.StaticOpCode] : [DealChangedEvent.StaticOpCode];
        Assert.Equal(expected, assigned.OpCodes);
        Assert.Equal(expected, manager.OpCodes);
        Assert.Empty(other.Received);
    }

    [Fact]
    public async Task ADealOfAContactWithoutAConversation_ReachesManagersOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection manager = await this.ManagerAsync(organization);
        TestConnection reader = await this.ReaderAsync(organization, RealtimeIds.NewMember());

        await this.Create().Deals.PublishDealsChangedAsync(organization, [Deal()], [], true, Guid.Empty, CancellationToken.None);

        Assert.Equal([DealChangedEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    // A customer added by hand has no conversation: the member who added them sees them, and hears of their care.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCareOfAContactWithoutAConversation_AlsoReachesWhoAddedIt(bool followUp)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId addedBy = RealtimeIds.NewMember();
        TestConnection creator = await this.ReaderAsync(organization, addedBy);
        TestConnection reader = await this.ReaderAsync(organization, RealtimeIds.NewMember());
        TestConnection manager = await this.ManagerAsync(organization);

        if (followUp)
        {
            await this.Create().FollowUps.PublishFollowUpChangedAsync(organization, Guid.CreateVersion7(), null, [], addedBy.Value, CancellationToken.None);
        }
        else
        {
            await this.Create().Deals.PublishDealsChangedAsync(organization, [Deal()], [], true, addedBy.Value, CancellationToken.None);
        }

        ushort[] expected = [followUp ? FollowUpChangedEvent.StaticOpCode : DealChangedEvent.StaticOpCode];
        Assert.Equal(expected, creator.OpCodes);
        Assert.Equal(expected, manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public async Task ChangedSteps_ReachTheReadersOfTheirOrganizationOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection reader = await this.ReaderAsync(organization, RealtimeIds.NewMember());
        TestConnection foreign = await this.ReaderAsync(RealtimeIds.NewOrganization(), RealtimeIds.NewMember());

        await this.Create().Deals.PublishDealStagesChangedAsync(
            organization,
            new DealStageSet(Guid.CreateVersion7(), [new DealStageRecord { Id = Guid.CreateVersion7(), Name = "Mới", SortOrder = 1 }]),
            CancellationToken.None);

        Assert.Equal([DealStagesChangedEvent.StaticOpCode], reader.OpCodes);
        Assert.Empty(foreign.Received);
    }

    [Theory]
    [InlineData(DealRules.MaxEventStages, false)]
    [InlineData(DealRules.MaxEventStages + 1, true)]
    public async Task ChangedSteps_TooManyForOneEvent_AreOnlyAnnounced(int count, bool omitted)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection reader = await this.ReaderAsync(organization, RealtimeIds.NewMember());
        Guid pipeline = Guid.CreateVersion7();
        DealStageRecord[] stages =
        [
            .. Enumerable.Range(0, count).Select(i => new DealStageRecord { Id = Guid.CreateVersion7(), Name = new string('ộ', DealRules.NameMaxLength), SortOrder = i, PipelineId = pipeline }),
        ];

        await this.Create().Deals.PublishDealStagesChangedAsync(organization, new DealStageSet(pipeline, stages), CancellationToken.None);

        // A large packet is compressed on its way out, so only the small one is read back.
        SentPacket sent = Assert.Single(reader.Received);
        if (omitted)
        {
            using DealStagesChangedEvent received = DealStagesChangedEvent.Deserialize(sent.Bytes);
            Assert.Equal((pipeline, true, 0), (received.DefaultPipelineId, received.StagesOmitted, received.Stages.Length));
        }
    }

    private static DealRecord Deal()
        => new()
        {
            Id = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
            StageId = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
        };

    private async Task<TestConnection> ReaderAsync(OrganizationId organization, MemberId member)
    {
        TestConnection connection = _kit.Connect(organization, member, Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), connection.Connection, CancellationToken.None).ConfigureAwait(true);
        return connection;
    }

    private async Task<TestConnection> ManagerAsync(OrganizationId organization)
    {
        TestConnection connection = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), connection.Connection, CancellationToken.None).ConfigureAwait(true);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), connection.Connection, CancellationToken.None).ConfigureAwait(true);
        return connection;
    }
}
