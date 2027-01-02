// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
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
using Nx.Domain.Omnichannel.Routing;
using Nx.Host.Composition;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

/// <summary>Reading one conversation: gate, tenancy, visibility and the caller's own read position.</summary>
public sealed class GetConversationServiceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
    private static readonly MemberId s_agentA = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly MemberId s_otherA = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
    private static readonly MemberId s_agentB = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));
    private static readonly Guid s_accountA = Guid.Parse("01930000-0000-7000-8000-00000000a201");
    private static readonly Guid s_conversationA = Guid.Parse("01930000-0000-7000-8000-00000000a301");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;

    public GetConversationServiceTests() => _routing = new InMemoryRoutingStore(_store, _time);

    [Fact]
    public async Task VisibleConversation_CarriesTheCallersReadPosition_NotAnotherMembers()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _ = await _store.MarkConversationReadAsync(s_organizationA, s_conversationA, s_agentA, 2).ConfigureAwait(true);
        _ = await _store.MarkConversationReadAsync(s_organizationA, s_conversationA, s_otherA, 4).ConfigureAwait(true);

        GetConversationResult result = await service.Sync.GetConversationAsync(Reader(), s_conversationA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(s_conversationA, result.Conversation!.Conversation.Id);
        Assert.Equal(2, result.Conversation.LastReadSeq);
    }

    [Fact]
    public async Task WithoutReadPermission_IsForbidden()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);

        GetConversationResult result = await service.Sync.GetConversationAsync(Context(s_organizationA, s_agentA), s_conversationA).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Null(result.Conversation);
    }

    [Fact]
    public async Task HiddenForeignAndUnknown_AreTheSameNotFound()
    {
        OmnichannelServices service = await this.CreateAsync().ConfigureAwait(true);
        _ = await _routing
            .SaveSettingsAsync(
                s_organizationA,
                new RoutingSettings { ChannelAccountId = s_accountA, Visibility = VisibilityMode.AssignedOnly },
                [],
                false,
                s_agentA)
            .ConfigureAwait(true);

        GetConversationResult hidden = await service.Sync.GetConversationAsync(Reader(), s_conversationA).ConfigureAwait(true);
        GetConversationResult foreign = await service
            .Sync.GetConversationAsync(Context(s_organizationB, s_agentB, Permissions.OmnichannelConversationRead), s_conversationA)
            .ConfigureAwait(true);
        GetConversationResult unknown = await service.Sync.GetConversationAsync(Reader(), Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(new GetConversationResult(OpStatus.NotFound, null), hidden);
        Assert.Equal(hidden, foreign);
        Assert.Equal(hidden, unknown);
    }

    private static RequestContext Reader()
        => Context(s_organizationA, s_agentA, Permissions.OmnichannelConversationRead);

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

    private async Task<OmnichannelServices> CreateAsync()
    {
        await this.SeedMemberAsync(s_organizationA, s_agentA).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organizationB, s_agentB).ConfigureAwait(false);
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organizationA,
            Id = s_accountA,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_agentA,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedConversation(this.Conversation(s_organizationA, s_conversationA, s_accountA, ChannelConversationKind.Direct, 0) with { LastSeq = 5 }, "Khách");
        return OmnichannelServiceComposer.Create(_store, _identity, new RecordingOmnichannelRealtimeNotifier(), _time, _routing);
    }

    private ConversationRecord Conversation(OrganizationId organization, Guid id, Guid account, ChannelConversationKind kind, int memberCount)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            ChannelAccountId = account,
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-" + id.ToString("N"),
            State = ConversationState.Open,
            AssigneeMemberIds = [],
            Kind = kind,
            GroupMemberCount = memberCount,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

    private Task SeedMemberAsync(OrganizationId organization, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });
}
