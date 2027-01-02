// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Tags;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Tags;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Tags;

/// <summary>What a tag commit publishes (summaries, tag ids, order, failure handling) and how many store reads it takes to do so.</summary>
public sealed class TagConversationPublishTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000f100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryTagStore _inMemoryTags;
    private readonly InMemoryInboxStore _inbox;
    private readonly RecordingTagStore _tags;
    private readonly FaultingInboxStore _faultingInbox;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly CapturingLogger _logger = new();

    private TagService? _service;

    public TagConversationPublishTests()
    {
        _inMemoryTags = new InMemoryTagStore(_store);
        _tags = new RecordingTagStore(_inMemoryTags);
        _inbox = new InMemoryInboxStore(_store);
        _faultingInbox = new FaultingInboxStore(_inbox);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    [Fact]
    public async Task BulkTag_HundredChanged_ReadsAllSummariesInOneQuery()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = this.SeedConversations(100);

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(100, outcome.Updated);
        Assert.Equal(1, _inbox.RowQueries);
        Assert.Equal(ids.AsEnumerable(), _inbox.LastRowIds!.OrderBy(id => Array.IndexOf(ids, id)));
        Assert.Equal(100, _inbox.LastRowIds!.Count);
        Assert.Equal(1, _inbox.VisibleConversationQueries);
        Assert.Equal(1, _tags.TagIdReads);
        Assert.Equal(1, _tags.BulkTagCalls);
        Assert.Equal(100, _realtime.TaggedSummaries.Count);
    }

    [Fact]
    public async Task SetConversationTags_Changed_ReadsTheSummaryInOneQuery()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid id = this.SeedConversation([s_a1.Value]);

        OpStatus status = await service.SetConversationTagsAsync(AdminCtx, id, [tag]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, _inbox.RowQueries);
        Assert.Equal([id], _inbox.LastRowIds!);
        Assert.Equal(id, Assert.Single(_realtime.TaggedConversations).ConversationId);
    }

    [Fact]
    public async Task SetConversationTags_Unchanged_DoesNotReadASummary()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid id = this.SeedConversation([s_a1.Value]);
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AdminCtx, id, [tag]).ConfigureAwait(true));
        int rowQueries = _inbox.RowQueries;
        int published = _realtime.TaggedConversations.Count;

        OpStatus status = await service.SetConversationTagsAsync(AdminCtx, id, [tag]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(rowQueries, _inbox.RowQueries);
        Assert.Equal(published, _realtime.TaggedConversations.Count);
    }

    [Fact]
    public async Task SetConversationTags_TagArchivedBetweenReadAndWrite_IsKept_AndPublishesNothing()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid kept = await this.CreateTagAsync(service, "Kept").ConfigureAwait(true);
        Guid late = await this.CreateTagAsync(service, "Late").ConfigureAwait(true);
        Guid id = this.SeedConversation([s_a1.Value]);
        Assert.Equal(OpStatus.Ok, await service.SetConversationTagsAsync(AdminCtx, id, [kept, late]).ConfigureAwait(true));
        int published = _realtime.TaggedConversations.Count;
        _tags.BeforeSet = async () => Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(AdminCtx, late, true).ConfigureAwait(false));

        OpStatus status = await service.SetConversationTagsAsync(AdminCtx, id, [kept]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> stored = await _inMemoryTags.GetConversationTagIdsAsync(s_organization, [id]).ConfigureAwait(true);
        Assert.Equal([kept, late], stored[id]);
        Assert.Equal(published, _realtime.TaggedConversations.Count);
    }

    [Fact]
    public async Task SetConversationTags_NewTagArchivedBetweenReadAndWrite_IsInvalid_AsWhenSeenBefore()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid late = await this.CreateTagAsync(service, "Late").ConfigureAwait(true);
        Guid id = this.SeedConversation([s_a1.Value]);
        _tags.BeforeSet = async () => Assert.Equal(OpStatus.Ok, await service.SetArchivedAsync(AdminCtx, late, true).ConfigureAwait(false));

        OpStatus status = await service.SetConversationTagsAsync(AdminCtx, id, [late]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Empty(await _inMemoryTags.GetConversationTagIdsAsync(s_organization, [id]).ConfigureAwait(true));
    }

    [Fact]
    public async Task BulkTag_PublishedSummariesAndTagIds_AreExactlyTheStoreSummaries()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid first = await this.CreateTagAsync(service, "First").ConfigureAwait(true);
        Guid second = await this.CreateTagAsync(service, "Second").ConfigureAwait(true);
        Guid[] ids = [this.SeedConversation([s_a1.Value]), this.SeedConversation([s_a1.Value, s_a2.Value]), this.SeedConversation([])];
        _ = _store.SeedInboundMessage(s_organization, ids[0], "xin chào", _time.GetUtcNow());
        _ = _store.SeedInboundMessage(s_organization, ids[1], "hai", _time.GetUtcNow());
        _ = _store.SeedInboundMessage(s_organization, ids[1], "ba", _time.GetUtcNow().AddMinutes(1));
        _ = await _store.MarkConversationReadAsync(s_organization, ids[1], s_a1, 1).ConfigureAwait(true);
        ConversationSummary phoneSource = (await _store.GetConversationSummaryAsync(s_organization, MemberId.Empty, ids[2]).ConfigureAwait(true))!;
        _store.SetAgentPhone(s_organization, phoneSource.Conversation.ContactId, "0900000000");

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, ids, [second, first], []).ConfigureAwait(true);

        Assert.Equal(3, outcome.Updated);
        IReadOnlyList<(OrganizationId OrganizationId, ConversationSummary Summary, IReadOnlyList<Guid> TagIds)> published = _realtime.TaggedSummaries;
        Assert.Equal(3, published.Count);
        foreach ((OrganizationId organization, ConversationSummary summary, IReadOnlyList<Guid> tagIds) in published)
        {
            Assert.Equal(s_organization, organization);
            ConversationSummary expected = (await _store.GetConversationSummaryAsync(s_organization, MemberId.Empty, summary.Conversation.Id).ConfigureAwait(true))!;
            AssertSummaryEqual(expected, summary);
            IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> stored = await _inMemoryTags.GetConversationTagIdsAsync(s_organization, [summary.Conversation.Id]).ConfigureAwait(true);
            Assert.Equal(stored[summary.Conversation.Id], tagIds);
            Assert.Equal([second, first], tagIds);
        }

        Assert.All(published, p => Assert.Equal((0, 0L), (p.Summary.UnreadCount, p.Summary.LastReadSeq)));
        Assert.Contains(published, p => p.Summary.LastMessagePreview.Length > 0);
    }

    [Fact]
    public async Task BulkTag_PublishOrder_FollowsTheChangedList()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = this.SeedConversations(12);
        Guid[] requested = [.. Enumerable.Reverse(ids).Take(7), .. ids.Take(5)];

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, requested, [tag], []).ConfigureAwait(true);

        Assert.Equal(12, outcome.Updated);
        Assert.NotNull(_tags.LastChanged);
        Assert.Equal(_tags.LastChanged!, _realtime.TaggedConversations.Select(t => t.ConversationId));
        Assert.Equal(requested.AsEnumerable(), _realtime.TaggedConversations.Select(t => t.ConversationId));
    }

    [Fact]
    public async Task BulkTag_DeletedBetweenCommitAndPublish_IsSkipped_OthersStillPublished()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = this.SeedConversations(4);
        _ = _faultingInbox.Hidden.Add(ids[1]);

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(4, outcome.Updated);
        Assert.Equal(new[] { ids[0], ids[2], ids[3] }.AsEnumerable(), _realtime.TaggedConversations.Select(t => t.ConversationId));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task BulkTag_SummaryReadThrows_LogsOnceWithFirstId_AndStillReturnsOk()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = this.SeedConversations(100);
        InvalidOperationException boom = new("store down");
        _faultingInbox.Fault = boom;

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, ids, [tag], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(100, outcome.Updated);
        Assert.Empty(_realtime.TaggedConversations);
        LogRecord entry = Assert.Single(_logger.Entries);
        Assert.Same(boom, entry.Exception);
        Assert.Contains(s_organization.Value.ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(ids[0].ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ids[1].ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BulkTag_CancellationInThePublishStage_IsLogged_AndTheChangeStands()
    {
        TagService service = await this.CreateAsync().ConfigureAwait(true);
        Guid tag = await this.CreateTagAsync(service, "VIP").ConfigureAwait(true);
        Guid[] ids = this.SeedConversations(3);
        OperationCanceledException cancelled = new();
        _faultingInbox.Fault = cancelled;

        BulkTagOutcome outcome = await service.BulkTagAsync(AdminCtx, ids, [tag], []).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, 3), (outcome.Status, outcome.Updated));
        Assert.Same(cancelled, Assert.Single(_logger.Entries).Exception);
        Assert.Empty(_realtime.TaggedConversations);
    }

    private static void AssertSummaryEqual(ConversationSummary expected, ConversationSummary actual)
    {
        Assert.Equal(expected.ContactDisplayName, actual.ContactDisplayName);
        Assert.Equal(expected.ContactAvatarObjectId, actual.ContactAvatarObjectId);
        Assert.Equal(expected.LastReadSeq, actual.LastReadSeq);
        Assert.Equal(expected.UnreadCount, actual.UnreadCount);
        Assert.Equal(expected.LastMessagePreview, actual.LastMessagePreview);
        Assert.Equal(expected.TagIds, actual.TagIds);

        ConversationRecord e = expected.Conversation;
        ConversationRecord a = actual.Conversation;
        Assert.Equal(e.OrganizationId, a.OrganizationId);
        Assert.Equal(e.Id, a.Id);
        Assert.Equal(e.ChannelAccountId, a.ChannelAccountId);
        Assert.Equal(e.ContactId, a.ContactId);
        Assert.Equal(e.ProviderThreadId, a.ProviderThreadId);
        Assert.Equal(e.State, a.State);
        Assert.Equal(e.LastSeq, a.LastSeq);
        Assert.Equal(e.LastMessageAt, a.LastMessageAt);
        Assert.Equal(e.LastInboundAt, a.LastInboundAt);
        Assert.Equal(e.AssigneeMemberIds, a.AssigneeMemberIds);
        Assert.Equal(e.WaitingSince, a.WaitingSince);
        Assert.Equal(e.PreviousAssigneeMemberIds, a.PreviousAssigneeMemberIds);
        Assert.Equal(e.CreatedAt, a.CreatedAt);
        Assert.Equal(e.UpdatedAt, a.UpdatedAt);
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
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
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private async Task<Guid> CreateTagAsync(TagService service, string name)
    {
        TagUpsertOutcome outcome = await service.UpsertAsync(AdminCtx, Guid.Empty, name, 0xFF00FF00).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
        return outcome.TagId;
    }

    private Guid[] SeedConversations(int count)
    {
        Guid[] ids = new Guid[count];
        for (int i = 0; i < count; i++)
        {
            ids[i] = this.SeedConversation([s_a1.Value]);
        }

        return ids;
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

        await this.SeedMemberAsync(s_admin).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a1).ConfigureAwait(false);
        await this.SeedMemberAsync(s_a2).ConfigureAwait(false);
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

        _service = new TagService(_tags, _faultingInbox, _identity, _realtime, _realtime, _time, _logger);
        return _service;
    }

    private Task SeedMemberAsync(MemberId member)
        => _identity.CreateProvisionedMemberAsync(
            s_organization,
            new MemberRecord
            {
                OrganizationId = s_organization,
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
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private sealed record LogRecord(EventId EventId, LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLogger : ILogger<TagService>
    {
        private readonly List<LogRecord> _entries = [];

        public IReadOnlyList<LogRecord> Entries => [.. this._entries.Where(static e => e.EventId.Id == 2217)];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this._entries.Add(new LogRecord(eventId, logLevel, formatter(state, exception), exception));
    }

    private sealed class RecordingTagStore(ITagStore inner) : ITagStore
    {
        public IReadOnlyList<Guid>? LastChanged { get; private set; }

        public int TagIdReads { get; private set; }

        public int BulkTagCalls { get; private set; }

        public Task<IReadOnlyList<TagRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, CancellationToken ct = default)
            => inner.ListAsync(organizationId, includeArchived, ct);

        public Task<TagWriteResult> UpsertAsync(OrganizationId organizationId, Guid tagId, string name, uint colorArgb, MemberId by, int maxActive, DateTimeOffset now, AuditLogEntry? audit = null, CancellationToken ct = default)
            => inner.UpsertAsync(organizationId, tagId, name, colorArgb, by, maxActive, now, audit, ct);

        public Task<TagWriteStatus> SetArchivedAsync(OrganizationId organizationId, Guid tagId, bool archived, int maxActive, DateTimeOffset now, AuditLogEntry? audit = null, CancellationToken ct = default)
            => inner.SetArchivedAsync(organizationId, tagId, archived, maxActive, now, audit, ct);

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetConversationTagIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> conversationIds, CancellationToken ct = default)
        {
            this.TagIdReads++;
            return inner.GetConversationTagIdsAsync(organizationId, conversationIds, ct);
        }

        public Func<Task>? BeforeSet { get; set; }

        public async Task<TagAssignmentResult> SetConversationTagsAsync(OrganizationId organizationId, Guid conversationId, IReadOnlyList<Guid> tagIds, MemberId by, int maxPerConversation, DateTimeOffset now, CancellationToken ct = default)
        {
            if (this.BeforeSet is not null)
            {
                await this.BeforeSet().ConfigureAwait(false);
            }

            return await inner.SetConversationTagsAsync(organizationId, conversationId, tagIds, by, maxPerConversation, now, ct).ConfigureAwait(false);
        }

        public async Task<TagAssignmentResult> BulkTagAsync(
            OrganizationId organizationId,
            IReadOnlyList<Guid> conversationIds,
            IReadOnlyList<Guid> addTagIds,
            IReadOnlyList<Guid> removeTagIds,
            MemberId by,
            int maxPerConversation,
            DateTimeOffset now,
            CancellationToken ct = default)
        {
            this.BulkTagCalls++;
            TagAssignmentResult result = await inner.BulkTagAsync(organizationId, conversationIds, addTagIds, removeTagIds, by, maxPerConversation, now, ct).ConfigureAwait(false);
            this.LastChanged = [.. result.Changed];
            return result;
        }
    }

    private sealed class FaultingInboxStore(IInboxStore inner) : IInboxStore
    {
        public Exception? Fault { get; set; }

        public HashSet<Guid> Hidden { get; } = [];

        public async Task<IReadOnlyList<ConversationSummary>> ListConversationSummariesAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<Guid> conversationIds, CancellationToken ct = default)
        {
            if (this.Fault is not null)
            {
                throw this.Fault;
            }

            IReadOnlyList<ConversationSummary> rows = await inner.ListConversationSummariesAsync(organizationId, memberId, conversationIds, ct).ConfigureAwait(false);
            return [.. rows.Where(r => !this.Hidden.Contains(r.Conversation.Id))];
        }

        public Task<IReadOnlyList<Guid>> ListVisibleConversationIdsAsync(OrganizationId organizationId, MemberId memberId, bool applyVisibility, IReadOnlyList<Guid> conversationIds, CancellationToken ct = default)
            => inner.ListVisibleConversationIdsAsync(organizationId, memberId, applyVisibility, conversationIds, ct);

        public Task<IReadOnlyList<PhoneDuplicate>> ListPhoneDuplicatesAsync(OrganizationId organizationId, MemberId memberId, bool applyVisibility, Guid contactId, int limit, CancellationToken ct = default)
            => inner.ListPhoneDuplicatesAsync(organizationId, memberId, applyVisibility, contactId, limit, ct);

        public Task<ContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
            => inner.GetContactAsync(organizationId, contactId, ct);

        public Task<UpdateContactOutcome> UpdateContactAsync(OrganizationId organizationId, Guid contactId, string? displayNameOverride, string? phone, DateTimeOffset now, CancellationToken ct = default)
            => inner.UpdateContactAsync(organizationId, contactId, displayNameOverride, phone, now, ct);

        public Task<MergeContactsOutcome> MergeContactsAsync(OrganizationId organizationId, MemberId actorMemberId, Guid targetContactId, IReadOnlyList<Guid> sourceContactIds, DateTimeOffset now, CancellationToken ct = default)
            => inner.MergeContactsAsync(organizationId, actorMemberId, targetContactId, sourceContactIds, now, ct);
    }
}
