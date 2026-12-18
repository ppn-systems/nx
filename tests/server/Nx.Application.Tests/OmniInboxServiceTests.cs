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

public sealed class OmniInboxServiceTests
{
    private static readonly OrganizationId s_org = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000e100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryOmniRoutingStore _routing;
    private readonly InMemoryOmniInboxQueryStore _inbox;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private OmniInboxService? _service;

    public OmniInboxServiceTests()
    {
        _routing = new InMemoryOmniRoutingStore(_store, _time);
        _inbox = new InMemoryOmniInboxQueryStore(_store);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task PermissionMatrix_QueryAndGetAndBulkNeedRead_UpdateNeedsHandle()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid conversation, Guid contact) = this.Seed([]);

        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Forbidden, (await service.QueryAsync(none, new OmniInboxQuery(), 0, Guid.Empty, 10).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.QueryAsync(reader, new OmniInboxQuery(), 0, Guid.Empty, 10).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.GetContactAsync(none, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(reader, contact).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, (await service.BulkMarkReadAsync(none, [conversation]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.BulkMarkReadAsync(reader, [conversation]).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, await service.UpdateContactAsync(none, contact, "A", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.UpdateContactAsync(reader, contact, "A", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(handler, contact, "A", "").ConfigureAwait(true));
    }

    [Fact]
    public async Task Query_Validation_RejectsOversizedAndMalformedInput()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);

        async Task<OpStatus> RunAsync(OmniInboxQuery query, long cursor = 0, Guid? cursorId = null)
            => (await service.QueryAsync(AdminCtx, query, cursor, cursorId ?? Guid.Empty, 10).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, await RunAsync(new OmniInboxQuery { ChannelAccountIds = [.. Enumerable.Range(0, 20).Select(static _ => Guid.NewGuid())] }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { ChannelAccountIds = [.. Enumerable.Range(0, 21).Select(static _ => Guid.NewGuid())] }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { TagIds = [.. Enumerable.Range(0, 21).Select(static _ => Guid.NewGuid())] }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await RunAsync(new OmniInboxQuery { Text = new string('a', 100) }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { Text = new string('a', 101) }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { From = _time.GetUtcNow(), To = _time.GetUtcNow().AddMinutes(-1) }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await RunAsync(new OmniInboxQuery { From = _time.GetUtcNow(), To = _time.GetUtcNow() }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { Assignee = AssigneeFilter.Member }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { Reply = (ReplyFilter)9 }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { Sort = (ConversationSort)9 }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery { States = [(ConversationState)9] }).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery(), -1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await RunAsync(new OmniInboxQuery(), 5, Guid.Empty).ConfigureAwait(true));
    }

    [Fact]
    public async Task Query_AppliesVisibilityOnlyForCallersWithoutAssign_AndTrimsText()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);

        _ = await service.QueryAsync(AgentCtx(s_a1), new OmniInboxQuery { Text = "  nguyen  " }, 0, Guid.Empty, 10).ConfigureAwait(true);
        Assert.True(_inbox.LastApplyVisibility);
        Assert.Equal("nguyen", _inbox.LastQuery!.Text);

        _ = await service.QueryAsync(AdminCtx, new OmniInboxQuery(), 0, Guid.Empty, 10).ConfigureAwait(true);
        Assert.False(_inbox.LastApplyVisibility);
    }

    [Fact]
    public async Task Visibility_HidesContactAndConversationsFromAgentsOutsideTheInboxMode()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid conversation, Guid contact) = this.Seed([s_a1.Value]);
        _ = await _routing.SaveSettingsAsync(s_org, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.GetContactAsync(AgentCtx(s_a2), contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(AdminCtx, contact).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AgentCtx(s_a2), contact, "Hack", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Chị Lan", "").ConfigureAwait(true));
        Assert.Equal("Chị Lan", _inbox.Peek(s_org, contact)!.DisplayName);

        Assert.Equal(OpStatus.NotFound, (await service.GetContactAsync(AdminCtx, Guid.CreateVersion7()).ConfigureAwait(true)).Status);
        _ = conversation;
    }

    [Fact]
    public async Task GetContact_FollowsMergedIntoToTheSurvivor()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid survivor) = this.Seed([]);
        Guid stale = Guid.CreateVersion7();
        _inbox.SeedMerge(s_org, stale, survivor);

        OmniContactResult result = await service.GetContactAsync(AdminCtx, stale).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(survivor, result.Contact!.Id);
    }

    [Fact]
    public async Task UpdateContact_ValidatesNameAndPhone_NormalizesPhone_AndEmptyStringsClear()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid contact) = this.Seed([]);

        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, new string('x', 101), "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "not a phone").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, Guid.Empty, "Lan", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AdminCtx, Guid.CreateVersion7(), "Lan", "").ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "  Chị Lan  ", "+84 912 345 678").ConfigureAwait(true));
        OmniContactProfile edited = _inbox.Peek(s_org, contact)!;
        Assert.Equal("Chị Lan", edited.DisplayName);
        Assert.Equal("0912345678", edited.Phone);
        Assert.Equal(2, edited.PhoneSource);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "", "").ConfigureAwait(true));
        OmniContactProfile cleared = _inbox.Peek(s_org, contact)!;
        Assert.Equal("Khách Zalo", cleared.DisplayName);
        Assert.Equal(string.Empty, cleared.Phone);
        Assert.Equal(0, cleared.PhoneSource);
    }

    [Fact]
    public async Task UpdateContact_PublishesContactAndConversationEventsAfterTheWrite()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid conversation, Guid contact) = this.Seed([]);

        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "zzz").ConfigureAwait(true));
        Assert.Empty(_realtime.ContactChanges);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "0912345678").ConfigureAwait(true));

        (OrganizationId org, OmniContactProfile profile, IReadOnlyList<OmniConversationSummary> rows) = Assert.Single(_realtime.ContactChanges);
        Assert.Equal(s_org, org);
        Assert.Equal(contact, profile.Id);
        Assert.Equal(conversation, Assert.Single(rows).Conversation.Id);
    }

    [Fact]
    public async Task BulkMarkRead_SkipsInvisibleAndUnknownIds_AndCountsOnlyChangedOnes()
    {
        OmniInboxService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid mine, _) = this.Seed([s_a1.Value]);
        (Guid theirs, _) = this.Seed([s_a2.Value]);
        (Guid alreadyRead, _) = this.Seed([s_a1.Value]);
        _ = this.AddInbound(mine);
        _ = this.AddInbound(theirs);
        _ = this.AddInbound(alreadyRead);
        _ = await _store.MarkConversationReadAsync(s_org, alreadyRead, s_a1, long.MaxValue).ConfigureAwait(true);
        _ = await _routing.SaveSettingsAsync(s_org, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);

        OmniBulkReadOutcome outcome = await service
            .BulkMarkReadAsync(AgentCtx(s_a1), [mine, theirs, alreadyRead, Guid.CreateVersion7(), mine])
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(1, outcome.Updated);
        Assert.Equal(1, (await _store.GetConversationSummaryAsync(s_org, s_a1, mine).ConfigureAwait(true))!.Conversation.LastSeq);
        Assert.Equal(1, (await _store.GetConversationSummaryAsync(s_org, s_a1, mine).ConfigureAwait(true))!.LastReadSeq);
        Assert.Equal(0, (await _store.GetConversationSummaryAsync(s_org, s_a2, theirs).ConfigureAwait(true))!.LastReadSeq);

        Assert.Equal(OpStatus.Invalid, (await service.BulkMarkReadAsync(AgentCtx(s_a1), []).ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Invalid,
            (await service.BulkMarkReadAsync(AgentCtx(s_a1), [.. Enumerable.Range(0, 101).Select(static _ => Guid.NewGuid())]).ConfigureAwait(true)).Status);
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

    private (Guid ConversationId, Guid ContactId) Seed(IReadOnlyList<Guid> assignees)
    {
        Guid id = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        _store.SeedConversation(
            new OmniConversationRecord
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
            new OmniContactProfile
            {
                Id = contact,
                DisplayName = "Khách Zalo",
                ProviderDisplayName = "Khách Zalo",
                UpdatedAt = _time.GetUtcNow(),
            });
        return (id, contact);
    }

    private OmniMessageRecord AddInbound(Guid conversationId)
        => _store.SeedInboundMessage(s_org, conversationId, "xin chào", _time.GetUtcNow());

    private async Task<OmniInboxService> CreateAsync()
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
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        _service = new OmniInboxService(_inbox, _store, _routing, _identity, _realtime, _time, NullLogger<OmniInboxService>.Instance);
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
}
