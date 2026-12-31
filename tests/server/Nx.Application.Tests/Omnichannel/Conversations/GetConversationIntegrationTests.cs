// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Conversations;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

/// <summary>Reading one conversation against PostgreSQL, as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class GetConversationIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _harness = null!;
    private PostgresOmnichannelTestStores _stores = null!;
    private PostgresRoutingSettingsStore _routing = null!;
    private ConversationSyncService _service = null!;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _stores = new PostgresOmnichannelTestStores(_harness.Runtime);
        _routing = new PostgresRoutingSettingsStore(_harness.Runtime);
        _service = new ConversationSyncService(
            _stores.Conversations,
            _stores.Messages,
            new PostgresGroupParticipantStore(_harness.Runtime),
            new CallerAccessGuard(new PostgresMemberDirectory(_harness.Runtime), _stores.Conversations));
    }

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task OneConversation_IsReadOnlyByWhoMaySeeIt_WithTheirOwnReadPosition()
    {
        (OrganizationId a, List<MemberId> membersA) = await _harness.SeedOrganizationAsync("one-a", 2).ConfigureAwait(true);
        (OrganizationId b, List<MemberId> membersB) = await _harness.SeedOrganizationAsync("one-b", 1).ConfigureAwait(true);
        Guid account = await this.SeedAccountAsync(a, membersA[0]).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(a, account, "1").ConfigureAwait(true);
        _ = await this.SeedMessageAsync(a, account, "t", "2").ConfigureAwait(true);
        _ = await _stores.Conversations.MarkConversationReadAsync(a, conversation, membersA[0], 1).ConfigureAwait(true);
        _ = await _stores.Conversations.MarkConversationReadAsync(a, conversation, membersA[1], 2).ConfigureAwait(true);

        GetConversationResult mine = await _service.GetConversationAsync(Reader(a, membersA[0]), conversation).ConfigureAwait(true);
        GetConversationResult theirs = await _service.GetConversationAsync(Reader(a, membersA[1]), conversation).ConfigureAwait(true);
        GetConversationResult foreign = await _service.GetConversationAsync(Reader(b, membersB[0]), conversation).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 1L, 1), (mine.Status, mine.Conversation!.LastReadSeq, mine.Conversation.UnreadCount));
        Assert.Equal((OpStatus.Ok, 2L, 0), (theirs.Status, theirs.Conversation!.LastReadSeq, theirs.Conversation.UnreadCount));
        Assert.Equal(new GetConversationResult(OpStatus.NotFound, null), foreign);

        _ = await _routing
            .SaveSettingsAsync(a, new RoutingSettings { ChannelAccountId = account, Visibility = VisibilityMode.AssignedOnly }, [], false, membersA[0])
            .ConfigureAwait(true);
        GetConversationResult hidden = await _service.GetConversationAsync(Reader(a, membersA[0]), conversation).ConfigureAwait(true);
        Assert.Equal(foreign, hidden);
    }

    [Fact]
    public async Task DeletedConversation_IsNotFound()
    {
        (OrganizationId a, List<MemberId> members) = await _harness.SeedOrganizationAsync("gone", 1).ConfigureAwait(true);
        Guid account = await this.SeedAccountAsync(a, members[0]).ConfigureAwait(true);
        Guid conversation = await this.SeedConversationAsync(a, account, "1").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, (await _service.GetConversationAsync(Reader(a, members[0]), conversation).ConfigureAwait(true)).Status);

        await _harness.ExecAdminAsync($"DELETE FROM omni_message WHERE conversation_id = '{conversation}'; DELETE FROM omni_conversation WHERE id = '{conversation}';").ConfigureAwait(true);

        GetConversationResult result = await _service.GetConversationAsync(Reader(a, members[0]), conversation).ConfigureAwait(true);
        Assert.Equal(new GetConversationResult(OpStatus.NotFound, null), result);
    }

    private static RequestContext Reader(OrganizationId organization, MemberId member)
        => Context(organization, member, Permissions.OmnichannelConversationRead);

    private static RequestContext Context(OrganizationId organization, MemberId member, params string[] permissions)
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

    private async Task<Guid> SeedAccountAsync(OrganizationId organization, MemberId creator)
    {
        ChannelAccountRecord account = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = creator,
        }).ConfigureAwait(false);
        return account.Id;
    }

    private Task<Guid> SeedConversationAsync(OrganizationId organization, Guid account, string message)
        => this.SeedMessageAsync(organization, account, "t", message);

    private async Task<Guid> SeedMessageAsync(OrganizationId organization, Guid account, string thread, string message)
    {
        ApplyInboundResult result = await _stores.InboundMessages.ApplyInboundMessageAsync(
            organization,
            new InboundMessageInput
            {
                ChannelAccountId = account,
                ProviderThreadId = thread,
                ProviderUserId = "u",
                DisplayName = "Khách",
                ProviderMessageId = "m" + message,
                Body = "xin chào",
                SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
            }).ConfigureAwait(false);
        return result.ConversationId;
    }
}
