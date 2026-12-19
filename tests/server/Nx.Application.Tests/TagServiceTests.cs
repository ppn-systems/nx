// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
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

public sealed class TagServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000d901"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000d100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000d901"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000d201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryTagStore _tags;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private TagService? _service;

    public TagServiceTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _tags = new InMemoryTagStore(_store);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task PermissionMatrix_CatalogNeedsAssign_ApplyingNeedsHandle_ListNeedsRead()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedConversation([]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);

        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Forbidden, (await service.ListAsync(none, false).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.ListAsync(reader, false).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.UpsertAsync(handler, Guid.Empty, "Nope", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.SetArchivedAsync(handler, tag, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.ReorderAsync(handler, [tag]).ConfigureAwait(true));

        Assert.Equal(OpStatus.Forbidden, await service.SetConversationTagsAsync(reader, conversation, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.BulkTagAsync(reader, [conversation], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(handler, conversation, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, (await service.BulkTagAsync(handler, [conversation], [], [tag]).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Upsert_TrimsAndValidatesName_AndFoldedDuplicateIsConflict()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Guid.Empty, "   ", 1).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Guid.Empty, new string('x', 41), 1).ConfigureAwait(true)).Status);

        TagUpsertOutcome first = await service.UpsertAsync(AdminCtx, Guid.Empty, "  Khách VIP  ", 0xFFFF0000).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, first.Status);

        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Guid.Empty, "khach vip", 2).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, Guid.Empty, "KHÁCH VIP", 2).ConfigureAwait(true)).Status);

        TagUpsertOutcome other = await service.UpsertAsync(AdminCtx, Guid.Empty, "Khách mới", 2).ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, (await service.UpsertAsync(AdminCtx, other.TagId, "khach vip", 2).ConfigureAwait(true)).Status);

        TagListResult list = await service.ListAsync(AdminCtx, false).ConfigureAwait(true);
        Assert.Equal("Khách VIP", list.Tags[0].Name);
        Assert.Equal(0xFFFF0000u, list.Tags[0].ColorArgb);
        Assert.Equal(OpStatus.NotFound, (await service.UpsertAsync(AdminCtx, Guid.CreateVersion7(), "Ghost", 0).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Upsert_AtMostTwoHundredActiveTags()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        for (int i = 0; i < TagService.MaxActiveTags; i++)
        {
            Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Guid.Empty, "tag" + i, 0).ConfigureAwait(true)).Status);
        }

        Assert.Equal(OpStatus.Invalid, (await service.UpsertAsync(AdminCtx, Guid.Empty, "one-too-many", 0).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Reorder_Persists_AndPublishesCatalog()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid a = await this.CreateTagAsync(service, "A").ConfigureAwait(true);
        Guid b = await this.CreateTagAsync(service, "B").ConfigureAwait(true);
        Guid c = await this.CreateTagAsync(service, "C").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.ReorderAsync(AdminCtx, [c, a, b]).ConfigureAwait(true));
        TagListResult list = await service.ListAsync(AdminCtx, false).ConfigureAwait(true);
        Assert.Equal([c, a, b], [.. list.Tags.Select(static t => t.Id)]);
        Assert.Equal([0, 1, 2], [.. list.Tags.Select(static t => t.SortOrder)]);

        Assert.Equal(OpStatus.Invalid, await service.ReorderAsync(AdminCtx, [a, a]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.ReorderAsync(AdminCtx, [a, Guid.CreateVersion7()]).ConfigureAwait(true));
        Assert.Equal([c, a, b], [.. (await service.ListAsync(AdminCtx, false).ConfigureAwait(true)).Tags.Select(static t => t.Id)]);
        // Three creates plus one successful reorder; failed reorders publish nothing.
        Assert.Equal(4, _realtime.TagCatalogs.Count);
    }

    [Fact]
    public async Task SetConversationTags_ReplacesSet_AndPublishesTagIdsAfterCommit()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedConversation([]);
        Guid a = await this.CreateTagAsync(service, "A").ConfigureAwait(true);
        Guid b = await this.CreateTagAsync(service, "B").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [a, b]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [b]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [b]).ConfigureAwait(true));

        // The unchanged third call publishes nothing.
        Assert.Equal(2, _realtime.TaggedConversations.Count);
        Guid[] firstPublished = [.. _realtime.TaggedConversations[0].TagIds];
        Assert.Equal(2, firstPublished.Length);
        Assert.Contains(a, firstPublished);
        Assert.Contains(b, firstPublished);
        Assert.Equal([b], [.. _realtime.TaggedConversations[1].TagIds]);
        Assert.All(_realtime.TaggedConversations, e => Assert.Equal(conversation, e.ConversationId));

        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [Guid.CreateVersion7()]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [a, a]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(AgentCtx(s_a1), Guid.CreateVersion7(), [a]).ConfigureAwait(true));
    }

    [Fact]
    public async Task ArchivedTag_StaysAttached_ButCannotBeNewlyApplied_AndNameIsFreedForReuse()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedConversation([]);
        Guid other = this.SeedConversation([]);
        Guid tag = await this.CreateTagAsync(service, "Khiếu nại").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [tag]).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(AdminCtx, tag, true).ConfigureAwait(true));

        Assert.Empty((await service.ListAsync(AdminCtx, false).ConfigureAwait(true)).Tags);
        Assert.True((await service.ListAsync(AdminCtx, true).ConfigureAwait(true)).Tags.Single().Archived);
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> attached = await _tags.GetConversationTagIdsAsync(s_organization, [conversation]).ConfigureAwait(true);
        Assert.Equal([tag], attached[conversation]);

        // Keeping it is fine, newly applying it is not.
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AgentCtx(s_a1), conversation, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetConversationTagsAsync(AgentCtx(s_a1), other, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(AgentCtx(s_a1), [other], [tag], []).ConfigureAwait(true)).Status);

        // The folded name is free again among active tags; restoring the old one then conflicts.
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(AdminCtx, Guid.Empty, "khieu nai", 0).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, await service.SetArchivedAsync(AdminCtx, tag, false).ConfigureAwait(true));
    }

    [Fact]
    public async Task Bulk_WithOneInvisibleConversation_ChangesNothing_AndPublishesNothing()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Mode = RoutingMode.Manual, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);
        Guid mine = this.SeedConversation([s_a1.Value]);
        Guid theirs = this.SeedConversation([s_a2.Value]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        int catalogEvents = _realtime.TagCatalogs.Count;

        BulkTagOutcome denied = await service.BulkTagAsync(AgentCtx(s_a1), [mine, theirs], [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, denied.Status);
        Assert.Equal(0, denied.Updated);
        Assert.Empty(await _tags.GetConversationTagIdsAsync(s_organization, [mine, theirs]).ConfigureAwait(true));
        Assert.Empty(_realtime.TaggedConversations);
        Assert.Equal(catalogEvents, _realtime.TagCatalogs.Count);

        // A single visible conversation works; assigners see everything.
        Assert.Equal(1, (await service.BulkTagAsync(AgentCtx(s_a1), [mine], [tag], []).ConfigureAwait(true)).Updated);
        Assert.Equal(1, (await service.BulkTagAsync(AdminCtx, [theirs], [tag], []).ConfigureAwait(true)).Updated);
        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(AgentCtx(s_a1), theirs, []).ConfigureAwait(true));
    }

    [Fact]
    public async Task Bulk_ValidatesLimits_ReportsOnlyChangedConversations()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid a = await this.CreateTagAsync(service, "A").ConfigureAwait(true);
        Guid b = await this.CreateTagAsync(service, "B").ConfigureAwait(true);
        Guid c1 = this.SeedConversation([]);
        Guid c2 = this.SeedConversation([]);
        RequestContext agent = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(agent, [], [a], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(agent, [c1], [], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(agent, [c1], [a], [a]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(agent, [.. Enumerable.Range(0, 101).Select(static _ => Guid.CreateVersion7())], [a], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await service.BulkTagAsync(agent, [c1], [.. Enumerable.Range(0, 11).Select(static _ => Guid.CreateVersion7())], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(agent, [c1], [Guid.CreateVersion7()], []).ConfigureAwait(true)).Status);

        Assert.Equal(1, (await service.BulkTagAsync(agent, [c1], [a], []).ConfigureAwait(true)).Updated);
        BulkTagOutcome second = await service.BulkTagAsync(agent, [c1, c2], [a, b], []).ConfigureAwait(true);
        Assert.Equal(2, second.Updated);
        BulkTagOutcome noop = await service.BulkTagAsync(agent, [c1, c2], [a, b], []).ConfigureAwait(true);
        Assert.Equal(0, noop.Updated);
        BulkTagOutcome removed = await service.BulkTagAsync(agent, [c1, c2], [], [a]).ConfigureAwait(true);
        Assert.Equal(2, removed.Updated);
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> ids = await _tags.GetConversationTagIdsAsync(s_organization, [c1, c2]).ConfigureAwait(true);
        Assert.Equal([b], ids[c1]);
        Assert.Equal([b], ids[c2]);
    }

    [Fact]
    public async Task Organizations_AreIsolated()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedConversation([]);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        RequestContext foreign = Ctx(s_foreign, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

        Assert.Empty((await service.ListAsync(foreign, true).ConfigureAwait(true)).Tags);
        Assert.Equal(OpStatus.NotFound, await service.SetConversationTagsAsync(foreign, conversation, [tag]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.SetArchivedAsync(foreign, tag, true).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await service.BulkTagAsync(foreign, [conversation], [tag], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.UpsertAsync(foreign, Guid.Empty, "VIP", 0).ConfigureAwait(true)).Status);
        _ = Assert.Single((await service.ListAsync(AdminCtx, true).ConfigureAwait(true)).Tags);
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId organization = member == s_foreign ? s_otherOrganization : s_organization;
        return new RequestContext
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
    }

    private async Task<Guid> CreateTagAsync(TagService service, string name)
    {
        TagUpsertOutcome outcome = await service.UpsertAsync(AdminCtx, Guid.Empty, name, 0xFF00FF00).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return outcome.TagId;
    }

    private Guid SeedConversation(IReadOnlyList<Guid> assignees)
    {
        Guid id = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = id,
                ChannelAccountId = s_account,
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

    private async Task<TagService> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_organization, s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a2).ConfigureAwait(false);
        await this.SeedMemberAsync(s_otherOrganization, s_foreign).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        _service = new TagService(_tags, new InMemoryInboxQueryStore(_store), _identity, _realtime, _time, NullLogger<TagService>.Instance);
        return _service;
    }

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
