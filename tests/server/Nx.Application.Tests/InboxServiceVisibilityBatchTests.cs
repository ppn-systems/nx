// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class InboxServiceVisibilityBatchTests
{
    private static readonly OrganizationId s_org = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_otherOrg = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000f100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryInboxQueryStore _inbox;
    private readonly CountingConversationStore _conversationStore;
    private readonly CountingRoutingSettingsStore _routingStore;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private InboxService? _service;

    public InboxServiceVisibilityBatchTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _inbox = new InMemoryInboxQueryStore(_store);
        _conversationStore = new CountingConversationStore(_store);
        _routingStore = new CountingRoutingSettingsStore(_routing);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BulkMarkRead_ModeAll_NonAssigner_MarksAssignedToOthersUnassignedAndOwn(bool explicitRow)
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        if (explicitRow)
        {
            await this.SetModeAsync(VisibilityMode.All).ConfigureAwait(true);
        }

        Guid[] ids = this.SeedThree();

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), ids).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(3, outcome.Updated);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_ModeAssignedAndUnassigned_NonAssigner_SkipsOnlyConversationsAssignedToOthers()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedAndUnassigned).ConfigureAwait(true);
        Guid[] ids = this.SeedThree();

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), ids).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(2, outcome.Updated);
        Assert.Equal(0, (await _store.GetConversationSummaryAsync(s_org, s_a2, ids[0]).ConfigureAwait(true))!.LastReadSeq);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_ModeAssignedOnly_NonAssigner_MarksOnlyOwn()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid[] ids = this.SeedThree();

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), ids).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, outcome.Updated);
        Assert.Equal(0, (await _store.GetConversationSummaryAsync(s_org, s_a1, ids[1]).ConfigureAwait(true))!.LastReadSeq);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_Assigner_UnderAssignedOnly_MarksEverything_WithoutAnyVisibilityQuery()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid[] ids = this.SeedThree();

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AdminCtx, ids).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(3, outcome.Updated);
        Assert.Equal(0, _inbox.VisibleConversationQueries);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_AccountManagerWithoutAssign_GainsNoVisibility()
    {
        InboxService service = await this.CreateAsync(managerMemberId: s_a1).ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        (Guid others, _) = this.Seed([s_a2.Value]);
        _ = this.AddInbound(others);

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), [others]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(0, outcome.Updated);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_UnknownAndOtherOrganizationIds_AreSkipped_AndStatusStaysOk()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid mine, _) = this.Seed([s_a1.Value]);
        _ = this.AddInbound(mine);
        Guid foreign = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_otherOrg,
                Id = foreign,
                ChannelAccountId = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "foreign",
                State = ConversationState.Open,
                AssigneeMemberIds = [s_a1.Value],
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Other");

        BulkReadOutcome outcome = await service
            .BulkMarkReadAsync(AgentCtx(s_a1), [mine, Guid.CreateVersion7(), foreign])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, outcome.Updated);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_AllIdsInvisible_ReturnsOkWithZeroUpdated()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        (Guid a, _) = this.Seed([s_a2.Value]);
        (Guid b, _) = this.Seed([]);
        _ = this.AddInbound(a);
        _ = this.AddInbound(b);

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), [a, b]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(0, outcome.Updated);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task BulkMarkRead_MaxHundredIds_UsesExactlyOneVisibilityQuery()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        List<Guid> ids = [];
        for (int i = 0; i < 100; i++)
        {
            (Guid id, _) = this.Seed([s_a1.Value]);
            ids.Add(id);
        }

        BulkReadOutcome outcome = await service.BulkMarkReadAsync(AgentCtx(s_a1), [.. ids, ids[0]]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, _inbox.VisibleConversationQueries);
        Assert.Equal(100, _inbox.LastVisibleProbeIds!.Count);

        BulkReadOutcome tooMany = await service
            .BulkMarkReadAsync(AgentCtx(s_a1), [.. ids, Guid.CreateVersion7()])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, tooMany.Status);
        Assert.Equal(1, _inbox.VisibleConversationQueries);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task GetContact_NonAssigner_VisibleViaAnyOfTheContactsConversations_UsesOneQuery()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _ = this.Seed([s_a2.Value], contact);
        _ = this.Seed([], contact);
        (Guid third, _) = this.Seed([s_a1.Value], contact);

        ContactResult visible = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, visible.Status);
        Assert.Equal(1, _inbox.VisibleConversationQueries);

        _ = await _store.SetConversationAssigneesAsync(s_org, third, [s_a2.Value]).ConfigureAwait(true);
        ContactResult hidden = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, hidden.Status);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task GetContact_ContactWithoutConversations_NonAssigner_IsNotFound_WithoutQuery()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _inbox.SeedContact(s_org, new ContactProfile { Id = contact, DisplayName = "X", ProviderDisplayName = "X", UpdatedAt = _time.GetUtcNow() });

        ContactResult result = await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        Assert.Equal(0, _inbox.VisibleConversationQueries);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task GetContact_Assigner_IsOk_WithoutQuery()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        _ = this.Seed([s_a2.Value], contact);

        ContactResult result = await service.GetContactAsync(AdminCtx, contact).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(0, _inbox.VisibleConversationQueries);
        this.AssertNoPerIdLookups();
    }

    [Fact]
    public async Task UpdateContact_NonAssigner_NotFoundWhenNoConversationVisible_OkWhenOneIs()
    {
        InboxService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        (Guid conversation, _) = this.Seed([s_a2.Value], contact);

        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Lan", "").ConfigureAwait(true));

        _ = await _store.SetConversationAssigneesAsync(s_org, conversation, [s_a1.Value]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Lan", "").ConfigureAwait(true));
        this.AssertNoPerIdLookups();
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_org,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = s_org,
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

    private void AssertNoPerIdLookups()
    {
        Assert.Equal(0, _conversationStore.GetCalls);
        Assert.Equal(0, _routingStore.GetSettingsCalls);
    }

    private Task SetModeAsync(VisibilityMode mode)
        => _routing.SaveSettingsAsync(s_org, new RoutingSettings { ChannelAccountId = s_account, Visibility = mode }, [], false, s_admin);

    // Returns [assignedToOther(a2), unassigned, assignedToCaller(a1)], each with one inbound message.
    private Guid[] SeedThree()
    {
        (Guid other, _) = this.Seed([s_a2.Value]);
        (Guid none, _) = this.Seed([]);
        (Guid own, _) = this.Seed([s_a1.Value]);
        _ = this.AddInbound(other);
        _ = this.AddInbound(none);
        _ = this.AddInbound(own);
        return [other, none, own];
    }

    private (Guid ConversationId, Guid ContactId) Seed(IReadOnlyList<Guid> assignees, Guid? contactId = null)
    {
        Guid id = Guid.CreateVersion7();
        Guid contact = contactId ?? Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_org,
                Id = id,
                ChannelAccountId = s_account,
                ContactId = contact,
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = assignees,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Khách Zalo");
        _inbox.SeedContact(
            s_org,
            new ContactProfile
            {
                Id = contact,
                DisplayName = "Khách Zalo",
                ProviderDisplayName = "Khách Zalo",
                UpdatedAt = _time.GetUtcNow(),
            });
        return (id, contact);
    }

    private ChannelMessageRecord AddInbound(Guid conversationId)
        => _store.SeedInboundMessage(s_org, conversationId, "xin chào", _time.GetUtcNow());

    private async Task<InboxService> CreateAsync(MemberId? managerMemberId = null)
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a2).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_org,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            ManagerMemberId = managerMemberId,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        _service = new InboxService(_inbox, _conversationStore, _routingStore, _identity, _realtime, _time, NullLogger<InboxService>.Instance);
        return _service;
    }

    private Task SeedMemberAsync(MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            s_org,
            new MemberRecord
            {
                OrganizationId = s_org,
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
                OrganizationId = s_org,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private sealed class CountingConversationStore(IConversationStore inner) : IConversationStore
    {
        public int GetCalls { get; private set; }

        public Task<IReadOnlyList<ConversationRecord>> ListConversationsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
            => inner.ListConversationsAsync(organizationId, limit, ct);

        public Task<ConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
        {
            this.GetCalls++;
            return inner.GetConversationAsync(organizationId, conversationId, ct);
        }

        public Task<IReadOnlyList<ConversationSummary>> ListConversationsForMemberAsync(
            OrganizationId organizationId,
            MemberId memberId,
            int limit,
            bool applyVisibility = false,
            CancellationToken ct = default)
            => inner.ListConversationsForMemberAsync(organizationId, memberId, limit, applyVisibility, ct);

        public Task<ConversationSummary?> GetConversationSummaryAsync(
            OrganizationId organizationId,
            MemberId memberId,
            Guid conversationId,
            CancellationToken ct = default)
            => inner.GetConversationSummaryAsync(organizationId, memberId, conversationId, ct);

        public Task<long?> MarkConversationReadAsync(
            OrganizationId organizationId,
            Guid conversationId,
            MemberId memberId,
            long upToSeq,
            CancellationToken ct = default)
            => inner.MarkConversationReadAsync(organizationId, conversationId, memberId, upToSeq, ct);

        public Task<bool> SetConversationAssigneesAsync(
            OrganizationId organizationId,
            Guid conversationId,
            IReadOnlyList<Guid> assigneeMemberIds,
            CancellationToken ct = default)
            => inner.SetConversationAssigneesAsync(organizationId, conversationId, assigneeMemberIds, ct);

        public Task<bool> SetConversationStateAsync(
            OrganizationId organizationId,
            Guid conversationId,
            ConversationState state,
            CancellationToken ct = default)
            => inner.SetConversationStateAsync(organizationId, conversationId, state, ct);
    }

    private sealed class CountingRoutingSettingsStore(IRoutingSettingsStore inner) : IRoutingSettingsStore
    {
        public int GetSettingsCalls { get; private set; }

        public Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
        {
            this.GetSettingsCalls++;
            return inner.GetSettingsAsync(organizationId, channelAccountId, ct);
        }

        public Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => inner.GetAgentsAsync(organizationId, channelAccountId, ct);

        public Task<RoutingSettings?> SaveSettingsAsync(
            OrganizationId organizationId,
            RoutingSettings settings,
            IReadOnlyList<RoutingAgent> agents,
            bool resetCycle,
            MemberId updatedBy,
            CancellationToken ct = default)
            => inner.SaveSettingsAsync(organizationId, settings, agents, resetCycle, updatedBy, ct);

        public Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => inner.ResetCycleAsync(organizationId, channelAccountId, ct);

        public Task<IReadOnlyList<CycleSlot>> GetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => inner.GetCycleAsync(organizationId, channelAccountId, ct);
    }
}
