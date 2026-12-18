// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class OmnichannelRealtimeNotifierTests
{
    private readonly RealtimeTestKit _kit = new();

    private OmnichannelRealtimeNotifier Create()
        => new(_kit.Broadcaster, _kit.Groups, _kit.Registry, new ConversationAudienceFanOut(_kit.Broadcaster, _kit.Groups, _kit.Registry, new ManagersOnlyAudienceResolver(RealtimeFailureLog.Disabled)));

    [Fact]
    public async Task PublishChannelAccountStatusChanged_RedactedToReadersFirst_FullToAccountManagersSecond()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        ChannelAccountRecord account = new()
        {
            OrganizationId = org,
            Id = Guid.NewGuid(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Account",
            State = ChannelAccountState.Active,
            StateReason = "reason-code",
            CreatedByMemberId = RealtimeIds.NewMember(),
        };

        await this.Create().PublishChannelAccountStatusChangedAsync(org, account, CancellationToken.None);

        Assert.Equal(
            [RealtimeIds.Omnichannel(org), RealtimeIds.OmnichannelAccountManager(org)],
            _kit.Broadcaster.Multicasts.Select(m => m.Group));
        Assert.All(_kit.Broadcaster.Multicasts, m => Assert.Equal(ChannelAccountStatusChangedEvent.StaticOpCode, m.OpCode));
        Assert.Equal(string.Empty, ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[0].Bytes).Account.StateReason);
        Assert.Equal("reason-code", ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[1].Bytes).Account.StateReason);
    }

    [Fact]
    public async Task PublishQuickRepliesChanged_PersonalScope_SendsOnlyToOwnerConnections_NeverMulticasts()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId owner = RealtimeIds.NewMember();
        TestConnection ownerFirst = _kit.Connect(org, owner);
        TestConnection ownerSecond = _kit.Connect(org, owner);
        TestConnection otherMember = _kit.Connect(org, RealtimeIds.NewMember());
        TestConnection foreignSameId = _kit.Connect(otherOrg, owner);

        await this.Create().PublishQuickRepliesChangedAsync(org, QuickReplyScope.Personal, owner, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Equal([QuickRepliesChangedEvent.StaticOpCode], ownerFirst.OpCodes);
        Assert.Equal([QuickRepliesChangedEvent.StaticOpCode], ownerSecond.OpCodes);
        Assert.Empty(otherMember.Received);
        Assert.Empty(foreignSameId.Received);
    }

    [Fact]
    public async Task PublishQuickRepliesChanged_PersonalScopeWithoutOwner_SendsNothing()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        TestConnection connection = _kit.Connect(org, RealtimeIds.NewMember());

        await this.Create().PublishQuickRepliesChangedAsync(org, QuickReplyScope.Personal, null, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task PublishZaloQrLoginUpdated_SendsOnlyToRequesterConnectionsOfThatOrganization()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        MemberId requester = RealtimeIds.NewMember();
        TestConnection own = _kit.Connect(org, requester);
        TestConnection otherMember = _kit.Connect(org, RealtimeIds.NewMember());
        TestConnection foreignSameId = _kit.Connect(otherOrg, requester);
        ZaloQrLoginUpdate update = new(Guid.NewGuid(), ZaloQrLoginStatus.Pending, string.Empty, 0, Guid.NewGuid(), string.Empty);

        await this.Create().PublishZaloQrLoginUpdatedAsync(org, requester, update, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Equal([ZaloQrLoginUpdatedEvent.StaticOpCode], own.OpCodes);
        Assert.Empty(otherMember.Received);
        Assert.Empty(foreignSameId.Received);
    }

    [Fact]
    public async Task PublishChannelContactChanged_NoConversations_ReachesManagersOnly()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        ContactProfile contact = new() { Id = Guid.NewGuid(), DisplayName = "Contact" };
        TestConnection manager = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(org), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);

        await this.Create().PublishChannelContactChangedAsync(org, contact, [], CancellationToken.None);

        Assert.Equal(RealtimeIds.OmnichannelManager(org), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([ContactChangedEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    [Fact]
    public async Task PublishRoutingSettingsChanged_AnotherOrganizationGroup_ReceivesNothing()
    {
        OrganizationId org = RealtimeIds.NewOrg();
        OrganizationId otherOrg = RealtimeIds.NewOrg();
        TestConnection reader = _kit.Connect(org, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreignReader = _kit.Connect(otherOrg, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(org), reader.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(otherOrg), foreignReader.Connection, CancellationToken.None);

        await this.Create().PublishRoutingSettingsChangedAsync(org, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(RealtimeIds.Omnichannel(org), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([RoutingSettingsChangedEvent.StaticOpCode], reader.OpCodes);
        Assert.Empty(foreignReader.Received);
    }
}
