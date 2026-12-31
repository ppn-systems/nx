// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Routing;

public sealed class AudienceResolverTests
{
    private readonly InMemoryOmnichannelStore _store = new();

    [Fact]
    public async Task Resolve_AnswersTheAccountsVisibilityAndTheAssignees()
    {
        InMemoryRoutingStore routing = new(_store, TimeProvider.System);
        AudienceResolver resolver = new(_store, routing);
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        Guid assignee = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord { OrganizationId = organization, Id = conversation, ChannelAccountId = account, ContactId = Guid.CreateVersion7(), ProviderThreadId = "t", State = Nx.Contracts.Omnichannel.Conversations.ConversationState.Open, AssigneeMemberIds = [assignee] },
            "Khách");

        Audience withoutSettings = await resolver.ResolveAsync(organization, conversation).ConfigureAwait(true);
        _ = await routing
            .SaveSettingsAsync(organization, RoutingSettings.CreateDefault(account) with { Visibility = VisibilityMode.AssignedOnly }, [], false, MemberId.NewVersion7())
            .ConfigureAwait(true);
        Audience restricted = await resolver.ResolveAsync(organization, conversation).ConfigureAwait(true);

        Assert.Equal(VisibilityMode.All, withoutSettings.Visibility);
        Assert.Equal(VisibilityMode.AssignedOnly, restricted.Visibility);
        Assert.Equal([assignee], restricted.AssigneeMemberIds);
        Assert.Same(Audience.Everyone, await resolver.ResolveAsync(organization, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Same(Audience.Everyone, await resolver.ResolveAsync(OrganizationId.NewVersion7(), conversation).ConfigureAwait(true));
    }
}
