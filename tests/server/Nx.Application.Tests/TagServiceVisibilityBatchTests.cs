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
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Bulk and single tag writes evaluate visibility with one set-based query and never read conversations one by one.</summary>
public sealed class TagServiceVisibilityBatchTests
{
    private static readonly OrganizationId s_org = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_otherOrg = new(Guid.Parse("01930000-0000-7000-8000-00000000e901"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000e100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000e901"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_otherAccount = Guid.Parse("01930000-0000-7000-8000-00000000e902");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryTagStore _tags;
    private readonly InMemoryInboxQueryStore _inbox;
    private readonly CountingConversationStore _conversations;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private TagService? _service;

    public TagServiceVisibilityBatchTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _tags = new InMemoryTagStore(_store);
        _inbox = new InMemoryInboxQueryStore(_store);
        _conversations = new CountingConversationStore(_store);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task BulkTag_ModeAll_NonAssigner_TagsAssignedToOthersUnassignedAndOwn()
    {
        foreach (bool withSettings in new[] { true, false })
        {
            TagServiceVisibilityBatchTests fresh = withSettings ? this : new TagServiceVisibilityBatchTests();
            TagService service = await fresh.CreateAsync().ConfigureAwait(true);
            if (withSettings)
            {
                await fresh.SetModeAsync(VisibilityMode.All).ConfigureAwait(true);
            }

            Guid[] ids = [fresh.SeedConversation([s_a2.Value]), fresh.SeedConversation([]), fresh.SeedConversation([s_a1.Value])];
            Guid tag = await fresh.CreateTagAsync(service, "VIP").ConfigureAwait(true);

            BulkTagOutcome outcome = await service.BulkTagAsync(AgentCtx(s_a1), ids, [tag], []).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, outcome.Status);
            Assert.Equal(3, outcome.Updated);
            Assert.Equal(1, fresh._inbox.VisibleConversationQueries);
            Assert.Equal(0, fresh._conversations.GetCalls);
        }
    }

    [Fact]
    public async Task BulkTag_ModeAssignedAndUnassigned_OneAssignedToOther_FailsClosed_ThenSucceedsWhenReassigned()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedAndUnassigned).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid unassigned = this.SeedConversation([]);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = [mine, unassigned, theirs];

        BulkTagOutcome denied = await service.BulkTagAsync(AgentCtx(s_a1), ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, denied.Status);
        Assert.Equal(0, denied.Updated);
        Assert.Empty(await _tags.GetConversationTagIdsAsync(s_org, ids).ConfigureAwait(true));
        Assert.Empty(_realtime.TaggedConversations);

        Assert.True(await _store.SetConversationAssigneesAsync(s_org, theirs, [s_a1.Value]).ConfigureAwait(true));
        BulkTagOutcome allowed = await service.BulkTagAsync(AgentCtx(s_a1), ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, allowed.Status);
        Assert.Equal(3, allowed.Updated);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_ModeAssignedOnly_UnassignedAmongIds_FailsClosed()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid unassigned = this.SeedConversation([]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(AgentCtx(s_a1), [mine, unassigned], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.BulkTagAsync(AgentCtx(s_a1), [mine], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_Assigner_UnderAssignedOnly_SeesEverything_ButUnknownIdStillFails()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid unassigned = this.SeedConversation([]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await service.BulkTagAsync(AdminCtx, [theirs, unassigned], [tag], []).ConfigureAwait(true)).Status);

        BulkTagOutcome unknown = await service.BulkTagAsync(AdminCtx, [theirs, Guid.CreateVersion7()], [], [tag]).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, unknown.Status);
        Assert.Equal(0, unknown.Updated);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_AccountManagerWithoutAssign_GainsNoVisibility()
    {
        TagService service = await this.CreateAsync(managerMemberId: s_a1).ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        BulkTagOutcome outcome = await service.BulkTagAsync(AgentCtx(s_a1), [theirs], [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, outcome.Status);
        Assert.Equal(0, outcome.Updated);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_UnknownOtherOrganizationAndEmptyGuidIds_AreNotFound()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid visible = this.SeedConversation([s_a1.Value]);
        Guid foreignConversation = this.SeedForeignConversation();
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        foreach (Guid bad in new[] { Guid.CreateVersion7(), foreignConversation, Guid.Empty })
        {
            foreach (RequestContext caller in new[] { AdminCtx, AgentCtx(s_a1) })
            {
                BulkTagOutcome alone = await service.BulkTagAsync(caller, [bad], [tag], []).ConfigureAwait(true);
                Assert.Equal(OpStatus.NotFound, alone.Status);
                Assert.Equal(0, alone.Updated);

                BulkTagOutcome mixed = await service.BulkTagAsync(caller, [visible, bad], [tag], []).ConfigureAwait(true);
                Assert.Equal(OpStatus.NotFound, mixed.Status);
                Assert.Equal(0, mixed.Updated);
            }
        }

        Assert.Empty(await _tags.GetConversationTagIdsAsync(s_org, [visible]).ConfigureAwait(true));
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_DuplicateIds_AreProbedOnce_AndStillSucceed()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        BulkTagOutcome outcome = await service.BulkTagAsync(AgentCtx(s_a1), [mine, mine], [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, outcome.Updated);
        _ = Assert.Single(_inbox.LastVisibleProbeIds!);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_VisibilityIsCheckedBeforeTheTagCatalog_StatusPrecedenceIsUnchanged()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid archived = await this.CreateTagAsync(service, "Old").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(AdminCtx, archived, true).ConfigureAwait(true));
        Guid unknownTag = Guid.CreateVersion7();

        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(AgentCtx(s_a1), [theirs], [archived], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(AdminCtx, [Guid.CreateVersion7()], [archived], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(AgentCtx(s_a1), [mine], [archived], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(AgentCtx(s_a1), [theirs], [unknownTag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(AgentCtx(s_a1), [mine], [unknownTag], []).ConfigureAwait(true)).Status);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_MaxHundredIds_UsesExactlyOneVisibilityQuery()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        List<Guid> ids = [];
        for (int i = 0; i < TagService.MaxBulkConversations; i++)
        {
            ids.Add(this.SeedConversation([s_a1.Value]));
        }

        BulkTagOutcome ok = await service.BulkTagAsync(AgentCtx(s_a1), ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, ok.Status);
        Assert.Equal(1, _inbox.VisibleConversationQueries);
        Assert.Equal(100, _inbox.LastVisibleProbeIds!.Count);

        ids.Add(this.SeedConversation([s_a1.Value]));
        int before = _inbox.VisibleConversationQueries;
        BulkTagOutcome tooMany = await service.BulkTagAsync(AgentCtx(s_a1), ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, tooMany.Status);
        Assert.Equal(before, _inbox.VisibleConversationQueries);
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task SetConversationTags_NonAssigner_HiddenIsNotFound_VisibleIsOk_WithOneQueryEach()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        await this.SetModeAsync(VisibilityMode.AssignedOnly).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(AgentCtx(s_a1), theirs, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), mine, [tag]).ConfigureAwait(true));
        Assert.Equal(2, _inbox.VisibleConversationQueries);

        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(AdminCtx, Guid.CreateVersion7(), [tag]).ConfigureAwait(true));
        Assert.Equal(0, _conversations.GetCalls);
    }

    [Fact]
    public async Task BulkTag_Gate_Forbidden_And_Invalid_DoNotQueryVisibility()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Forbidden, (await service.BulkTagAsync(reader, [mine], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(AgentCtx(s_a1), [], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(AgentCtx(s_a1), [mine], [tag], [tag]).ConfigureAwait(true)).Status);

        Assert.Equal(0, _inbox.VisibleConversationQueries);
        Assert.Equal(0, _conversations.GetCalls);
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId org = member == s_foreign ? s_otherOrg : s_org;
        return new RequestContext
        {
            OrganizationId = org,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = org,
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
    }

    private Task SetModeAsync(VisibilityMode mode)
        => _routing.SaveSettingsAsync(s_org, new RoutingSettings { ChannelAccountId = s_account, Mode = RoutingMode.Manual, Visibility = mode }, [], false, s_admin);

    private async Task<Guid> CreateTagAsync(TagService service, string name)
    {
        TagUpsertOutcome outcome = await service.UpsertAsync(AdminCtx, Guid.Empty, name, 0xFF00FF00).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return outcome.TagId;
    }

    private Guid SeedConversation(IReadOnlyList<Guid> assignees)
        => this.SeedConversation(s_org, s_account, assignees);

    private Guid SeedForeignConversation()
        => this.SeedConversation(s_otherOrg, s_otherAccount, []);

    private Guid SeedConversation(OrganizationId org, Guid account, IReadOnlyList<Guid> assignees)
    {
        Guid id = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = org,
                Id = id,
                ChannelAccountId = account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = assignees,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Khách");
        return id;
    }

    private async Task<TagService> CreateAsync(MemberId? managerMemberId = null)
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_org, s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_org, s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_org, s_a2).ConfigureAwait(false);
        await this.SeedMemberAsync(s_otherOrg, s_foreign).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_org,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_admin,
            ManagerMemberId = managerMemberId,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });
        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_otherOrg,
            Id = s_otherAccount,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Other shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_foreign,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        _service = new TagService(_tags, _conversations, _inbox, _identity, _realtime, _time, NullLogger<TagService>.Instance);
        return _service;
    }

    private Task SeedMemberAsync(OrganizationId org, MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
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
                OrganizationId = org,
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
}
