// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies.S2C;
using Nx.Contracts.Omnichannel.Routing.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class OmnichannelRealtimeNotifierTests
{
    private readonly RealtimeTestKit _kit = new();

    private RealtimeCollaborators Create()
        => RealtimeCollaborators.Create(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry, audienceResolver: null);

    [Fact]
    public async Task PublishChannelAccountStatusChanged_RedactedToReadersFirst_FullToAccountManagersSecond()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.NewGuid(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Account",
            State = ChannelAccountState.Active,
            StateReason = "reason-code",
            CreatedByMemberId = RealtimeIds.NewMember(),
        };

        await this.Create().ChannelAccounts.PublishChannelAccountStatusChangedAsync(organization, account, CancellationToken.None);

        Assert.Equal(
            [RealtimeIds.Omnichannel(organization), RealtimeIds.OmnichannelAccountManager(organization)],
            _kit.Broadcaster.Multicasts.Select(m => m.Group));
        Assert.All(_kit.Broadcaster.Multicasts, m => Assert.Equal(ChannelAccountStatusChangedEvent.StaticOpCode, m.OpCode));
        Assert.Equal(string.Empty, ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[0].Bytes).Account.StateReason);
        Assert.Equal("reason-code", ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[1].Bytes).Account.StateReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishChannelAccountStatusChanged_HealthFields_ReachOnlyAccountManagers(bool unserved)
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        DateTimeOffset since = new(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.NewGuid(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Account",
            State = unserved ? ChannelAccountState.Active : ChannelAccountState.Degraded,
            DownSince = unserved ? null : since,
            UnservedSince = unserved ? since : null,
            CreatedByMemberId = RealtimeIds.NewMember(),
        };

        await this.Create().ChannelAccounts.PublishChannelAccountStatusChangedAsync(organization, account, CancellationToken.None);

        ChannelAccountWire reader = ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[0].Bytes).Account;
        Assert.Equal(0, reader.DownSinceUnixMs);
        Assert.False(reader.IsUnserved);
        ChannelAccountWire manager = ChannelAccountStatusChangedEvent.Deserialize(_kit.Broadcaster.Multicasts[1].Bytes).Account;
        Assert.Equal(since.ToUnixTimeMilliseconds(), manager.DownSinceUnixMs);
        Assert.Equal(unserved, manager.IsUnserved);
    }

    [Fact]
    public async Task PublishChannelAccountStatusChanged_ConnectionWithoutManagerAccess_GetsOnlyTheRedactedStatus()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.NewGuid(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Account",
            State = ChannelAccountState.Active,
            StateReason = "reason-code",
            CreatedByMemberId = RealtimeIds.NewMember(),
        };
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection manager = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelAccountManager(organization), manager.Connection, CancellationToken.None);

        await this.Create().ChannelAccounts.PublishChannelAccountStatusChangedAsync(organization, account, CancellationToken.None);

        Assert.Equal(string.Empty, ChannelAccountStatusChangedEvent.Deserialize(Assert.Single(reader.Received).Bytes).Account.StateReason);
        Assert.Equal(2, manager.Received.Count);
    }

    [Fact]
    public async Task PublishChannelAccountStatusChanged_NamesTheEgressProxyToAccountManagersOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        Guid proxyId = Guid.NewGuid();
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.NewGuid(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Account",
            State = ChannelAccountState.Active,
            CreatedByMemberId = RealtimeIds.NewMember(),
            EgressProxyId = proxyId,
        };

        await this.Create().ChannelAccounts.PublishChannelAccountStatusChangedAsync(organization, account, CancellationToken.None);

        Assert.Equal(
            [Guid.Empty, proxyId],
            _kit.Broadcaster.Multicasts.Select(static m => ChannelAccountStatusChangedEvent.Deserialize(m.Bytes).Account.EgressProxyId));
    }

    [Fact]
    public async Task PublishQuickRepliesChanged_PersonalScope_SendsOnlyToOwnerConnections_NeverMulticasts()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId owner = RealtimeIds.NewMember();
        TestConnection ownerFirst = _kit.Connect(organization, owner);
        TestConnection ownerSecond = _kit.Connect(organization, owner);
        TestConnection otherMember = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection foreignSameId = _kit.Connect(otherOrganization, owner);

        await this.Create().Catalogs.PublishQuickRepliesChangedAsync(organization, QuickReplyScope.Personal, owner, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Equal([QuickRepliesChangedEvent.StaticOpCode], ownerFirst.OpCodes);
        Assert.Equal([QuickRepliesChangedEvent.StaticOpCode], ownerSecond.OpCodes);
        // The client reloads only the list the event names.
        Assert.Equal(QuickReplyScope.Personal, QuickRepliesChangedEvent.Deserialize(ownerFirst.Received[0].Bytes).Scope);
        Assert.Empty(otherMember.Received);
        Assert.Empty(foreignSameId.Received);
    }

    [Fact]
    public async Task PublishQuickRepliesChanged_PersonalScopeWithoutOwner_SendsNothing()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        TestConnection connection = _kit.Connect(organization, RealtimeIds.NewMember());

        await this.Create().Catalogs.PublishQuickRepliesChangedAsync(organization, QuickReplyScope.Personal, null, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Empty(connection.Received);
    }

    [Fact]
    public async Task PublishQrLoginUpdated_SendsOnlyToRequesterConnectionsOfThatOrganization()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId requester = RealtimeIds.NewMember();
        TestConnection own = _kit.Connect(organization, requester);
        TestConnection otherMember = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection foreignSameId = _kit.Connect(otherOrganization, requester);
        QrLoginUpdate update = new(Guid.NewGuid(), QrLoginStatus.Failed, string.Empty, 0, string.Empty, QrLoginFailure.ProviderRefused);

        await this.Create().ChannelAccounts.PublishQrLoginUpdatedAsync(organization, requester, update, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
        Assert.Equal([QrLoginUpdatedEvent.StaticOpCode], own.OpCodes);
        using QrLoginUpdatedEvent received = QrLoginUpdatedEvent.Deserialize(own.Received[0].Bytes);
        Assert.Equal(QrLoginFailure.ProviderRefused, received.Failure);
        Assert.Empty(otherMember.Received);
        Assert.Empty(foreignSameId.Received);
    }

    [Fact]
    public async Task PublishChannelContactChanged_NoConversations_ReachesManagersOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        ContactProfile contact = new() { Id = Guid.NewGuid(), DisplayName = "Contact" };
        TestConnection manager = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.OmnichannelManager(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), manager.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);

        await this.Create().Contacts.PublishChannelContactChangedAsync(organization, contact, [], CancellationToken.None);

        Assert.Equal(RealtimeIds.OmnichannelManager(organization), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([ContactChangedEvent.StaticOpCode], manager.OpCodes);
        Assert.Empty(reader.Received);
    }

    // A customer added by hand has no conversation: the member who added them sees them, and another member who may not
    // assign conversations does not.
    [Fact]
    public async Task PublishChannelContactChanged_NoConversations_AlsoReachesWhoAddedTheContact()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId addedBy = RealtimeIds.NewMember();
        ContactProfile contact = new() { Id = Guid.NewGuid(), DisplayName = "Contact", CreatedByMemberId = addedBy.Value };
        TestConnection creator = _kit.Connect(organization, addedBy, Permissions.OmnichannelConversationRead);
        TestConnection other = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), creator.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), other.Connection, CancellationToken.None);

        await this.Create().Contacts.PublishChannelContactChangedAsync(organization, contact, [], CancellationToken.None);

        Assert.Equal([ContactChangedEvent.StaticOpCode], creator.OpCodes);
        Assert.Empty(other.Received);
    }

    [Fact]
    public async Task PublishRoutingSettingsChanged_AnotherOrganizationGroup_ReceivesNothing()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        TestConnection foreignReader = _kit.Connect(otherOrganization, RealtimeIds.NewMember(), Permissions.OmnichannelConversationRead);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(organization), reader.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Omnichannel(otherOrganization), foreignReader.Connection, CancellationToken.None);

        await this.Create().Routing.PublishRoutingSettingsChangedAsync(organization, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(RealtimeIds.Omnichannel(organization), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([RoutingSettingsChangedEvent.StaticOpCode], reader.OpCodes);
        Assert.Empty(foreignReader.Received);
    }
}
