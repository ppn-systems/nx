// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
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

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>A reply longer than one message of the platform may be is refused before anything is claimed or stored.</summary>
public sealed class OmnichannelTextLimitTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly MemberId s_agent = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly Guid s_accountId = Guid.Parse("01930000-0000-7000-8000-00000000d201");
    private static readonly Guid s_conversationId = Guid.Parse("01930000-0000-7000-8000-00000000d301");
    private static readonly DateTimeOffset s_customerWrote = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_customerWrote);
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    [Theory]
    [InlineData(ChannelKind.FacebookPage, 2000)]
    [InlineData(ChannelKind.ZaloPersonal, 2001)]
    [InlineData(ChannelKind.ZaloPersonal, 4000)]
    public async Task Reply_WithinThePlatformsLimit_IsQueued(ChannelKind kind, int length)
    {
        OmnichannelServices service = await this.CreateAsync(kind, s_customerWrote, []).ConfigureAwait(true);

        // The white space around the text does not leave, so it is not counted.
        AppendMessageResult result = await this.ReplyAsync(service, Guid.CreateVersion7(), "  " + new string('a', length) + "\n").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        _ = Assert.Single(_store.OutboundJobs);
    }

    [Theory]
    [InlineData("a", 2001)]
    [InlineData("\U0001F60A", 1001)]
    public async Task Reply_LongerThanThePlatformTakes_IsRefusedWithoutAnySideEffect(string character, int count)
    {
        // Unassigned: an accepted reply would claim the conversation first. The emoji is two UTF-16 units, as the connector counts.
        OmnichannelServices service = await this.CreateAsync(ChannelKind.FacebookPage, s_customerWrote, []).ConfigureAwait(true);

        AppendMessageResult result = await this.ReplyAsync(service, Guid.CreateVersion7(), string.Concat(Enumerable.Repeat(character, count))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        ConversationRecord? stored = await _store.GetConversationAsync(s_organization, s_conversationId).ConfigureAwait(true);
        Assert.Empty(stored!.AssigneeMemberIds);
        Assert.Equal(0, stored.LastSeq);
        Assert.Empty(_store.OutboundJobs);
        Assert.Empty(_realtime.Messages);
        Assert.Empty(_realtime.Conversations);
    }

    [Fact]
    public async Task RepeatOfAnAcceptedReply_LongerThanThePlatformTakes_IsAnsweredAsStored()
    {
        OmnichannelServices service = await this.CreateAsync(ChannelKind.FacebookPage, s_customerWrote, [s_agent.Value]).ConfigureAwait(true);
        Guid clientMessageId = Guid.CreateVersion7();
        string body = new('a', 2001);

        // Accepted by a server that did not count yet.
        AppendOutboundResult? accepted = await _store
            .AppendOutboundMessageAsync(s_organization, s_conversationId, clientMessageId, s_agent, body, null, null, false, [])
            .ConfigureAwait(true);

        AppendMessageResult repeat = await this.ReplyAsync(service, clientMessageId, body).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, repeat.Status);
        Assert.Equal(accepted!.Value.Seq, repeat.Seq);
        _ = Assert.Single(_store.OutboundJobs);
    }

    private Task<AppendMessageResult> ReplyAsync(OmnichannelServices service, Guid clientMessageId, string body)
        => service.Outbound.SendChannelMessageAsync(Agent(), new SendChannelMessageCommand(s_conversationId, clientMessageId, body, Guid.Empty, Guid.Empty, []));

    private static RequestContext Agent()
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
                    Permissions =
                    [
                        Permissions.OmnichannelConversationHandle,
                        Permissions.OmnichannelConversationRead,
                        Permissions.OmnichannelNoteWrite,
                    ],
                },
            ]),
        };

    private async Task<OmnichannelServices> CreateAsync(ChannelKind kind, DateTimeOffset? customerWrote, IReadOnlyList<Guid> assignees)
    {
        InMemoryRoutingStore routing = new(_store, _time);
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
                CreatedAt = s_customerWrote,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = s_agent,
                TargetMemberId = s_agent,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_customerWrote,
            }).ConfigureAwait(false);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_accountId,
            Kind = kind,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agent,
            CreatedAt = s_customerWrote,
            UpdatedAt = s_customerWrote,
        });
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = s_conversationId,
                ChannelAccountId = s_accountId,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread",
                State = ConversationState.Open,
                LastInboundAt = customerWrote,
                AssigneeMemberIds = assignees,
                CreatedAt = s_customerWrote,
                UpdatedAt = s_customerWrote,
            },
            "Khách");
        // The first agent who replies to an unassigned conversation claims it.
        _ = await routing
            .SaveSettingsAsync(s_organization, RoutingSettings.CreateDefault(s_accountId) with { Mode = RoutingMode.SelfClaim, AutoAssignFirstReplier = true }, [], false, s_agent)
            .ConfigureAwait(false);
        return OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, routing);
    }
}
