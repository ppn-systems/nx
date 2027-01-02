// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Omnichannel.Contacts;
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
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Routing;
using System.Threading;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

public sealed class ContactServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000e100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryInboxStore _inbox;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly IDealRealtimeNotifier _deals = Substitute.For<IDealRealtimeNotifier>();

    private ContactService? _service;

    public ContactServiceTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _inbox = new InMemoryInboxStore(_store);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    [Fact]
    public async Task UpdateContact_PhoneLongerThan32AfterTrim_IsInvalid_32DigitsPassTheLengthCheck()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid contact) = this.Seed([]);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(handler, contact, "A", new string('1', 33)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(handler, contact, "A", "  " + new string('1', 33) + "  ").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(handler, contact, "A", "  0912345678  ").ConfigureAwait(true));
    }

    [Fact]
    public async Task PermissionMatrix_GetNeedsRead_UpdateNeedsHandle()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid contact) = this.Seed([]);

        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext handler = AgentCtx(s_a1);

        Assert.Equal(OpStatus.Forbidden, (await service.GetContactAsync(none, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(reader, contact).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.Forbidden, await service.UpdateContactAsync(none, contact, "A", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.UpdateContactAsync(reader, contact, "A", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(handler, contact, "A", "").ConfigureAwait(true));
    }

    [Fact]
    public async Task Visibility_HidesContactAndConversationsFromAgentsOutsideTheInboxMode()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid conversation, Guid contact) = this.Seed([s_a1.Value]);
        _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(AgentCtx(s_a1), contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await service.GetContactAsync(AgentCtx(s_a2), contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await service.GetContactAsync(AdminCtx, contact).ConfigureAwait(true)).Status);

        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AgentCtx(s_a2), contact, "Hack", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AgentCtx(s_a1), contact, "Chị Lan", "").ConfigureAwait(true));
        Assert.Equal("Chị Lan", _inbox.Peek(s_organization, contact)!.DisplayName);

        Assert.Equal(OpStatus.NotFound, (await service.GetContactAsync(AdminCtx, Guid.CreateVersion7()).ConfigureAwait(true)).Status);
        _ = conversation;
    }

    [Fact]
    public async Task ListPhoneDuplicates_NeedsTheReadNodeAndSightOfTheContact_AndAsksForTheSurvivorInTheCallersVisibility()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid contact) = this.Seed([s_a1.Value]);
        _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);
        Guid stale = Guid.CreateVersion7();
        _inbox.SeedMerge(s_organization, stale, contact);
        PhoneDuplicate duplicate = new(Guid.CreateVersion7(), "Lan", Guid.CreateVersion7(), s_account, ChannelKind.ZaloPersonal);
        _inbox.PhoneDuplicates = [duplicate];

        PhoneDuplicatesResult refused = await service.ListPhoneDuplicatesAsync(Ctx(s_a1), contact).ConfigureAwait(true);
        PhoneDuplicatesResult unseen = await service.ListPhoneDuplicatesAsync(AgentCtx(s_a2), contact).ConfigureAwait(true);
        PhoneDuplicatesResult unknown = await service.ListPhoneDuplicatesAsync(AdminCtx, Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal((OpStatus.Forbidden, OpStatus.NotFound, OpStatus.NotFound), (refused.Status, unseen.Status, unknown.Status));
        Assert.Empty(refused.Duplicates);
        Assert.Empty(unseen.Duplicates);
        Assert.Empty(_inbox.PhoneDuplicateQueries);

        PhoneDuplicatesResult agent = await service.ListPhoneDuplicatesAsync(AgentCtx(s_a1), stale).ConfigureAwait(true);
        PhoneDuplicatesResult admin = await service.ListPhoneDuplicatesAsync(AdminCtx, contact).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, duplicate), (agent.Status, Assert.Single(agent.Duplicates)));
        Assert.Equal(OpStatus.Ok, admin.Status);
        Assert.Equal(
            [(s_organization, s_a1, true, contact, 10), (s_organization, s_admin, false, contact, 10)],
            _inbox.PhoneDuplicateQueries);
    }

    [Fact]
    public async Task GetContact_FollowsMergedIntoToTheSurvivor()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid survivor) = this.Seed([]);
        Guid stale = Guid.CreateVersion7();
        _inbox.SeedMerge(s_organization, stale, survivor);

        ContactResult result = await service.GetContactAsync(AdminCtx, stale).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(survivor, result.Contact!.Id);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UpdateContact_OfAMergedContact_IsAConflictAndWritesNothing_TheSurvivorStillSaves(int merges)
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid survivor) = this.Seed([]);
        Guid named = Guid.CreateVersion7();
        Guid between = merges == 1 ? survivor : Guid.CreateVersion7();
        _inbox.SeedMerge(s_organization, named, between);
        if (between != survivor)
        {
            _inbox.SeedMerge(s_organization, between, survivor);
        }

        Assert.Equal(OpStatus.Conflict, await service.UpdateContactAsync(AdminCtx, named, "Typed", "0912345678").ConfigureAwait(true));

        Assert.Equal("Khách Zalo", _inbox.Peek(s_organization, survivor)!.DisplayName);
        Assert.Empty(_realtime.ContactChanges);
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, survivor, "Chị Lan", "").ConfigureAwait(true));
    }

    [Fact]
    public async Task UpdateContact_OfAMergedContact_WithoutSightOfTheSurvivor_IsNotFound()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid survivor) = this.Seed([s_a1.Value]);
        Guid stale = Guid.CreateVersion7();
        _inbox.SeedMerge(s_organization, stale, survivor);
        await this.RestrictToAssigneesAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AgentCtx(s_a2), stale, "Typed", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Conflict, await service.UpdateContactAsync(AgentCtx(s_a1), stale, "Typed", "").ConfigureAwait(true));
    }

    [Fact]
    public async Task UpdateContact_ValidatesNameAndPhone_NormalizesPhone_AndEmptyStringsClear()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid contact) = this.Seed([]);

        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, new string('x', 101), "").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "not a phone").ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, Guid.Empty, "Lan", "").ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.UpdateContactAsync(AdminCtx, Guid.CreateVersion7(), "Lan", "").ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "  Chị Lan  ", "+84 912 345 678").ConfigureAwait(true));
        ContactProfile edited = _inbox.Peek(s_organization, contact)!;
        Assert.Equal("Chị Lan", edited.DisplayName);
        Assert.Equal("0912345678", edited.Phone);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "", "").ConfigureAwait(true));
        ContactProfile cleared = _inbox.Peek(s_organization, contact)!;
        Assert.Equal("Khách Zalo", cleared.DisplayName);
        Assert.Equal(string.Empty, cleared.Phone);
    }

    [Fact]
    public async Task UpdateContact_PublishesContactAndConversationEventsAfterTheWrite()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid conversation, Guid contact) = this.Seed([]);

        Assert.Equal(OpStatus.Invalid, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "zzz").ConfigureAwait(true));
        Assert.Empty(_realtime.ContactChanges);

        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, contact, "Lan", "0912345678").ConfigureAwait(true));

        (OrganizationId organization, ContactProfile profile, IReadOnlyList<ConversationSummary> rows) = Assert.Single(_realtime.ContactChanges);
        Assert.Equal(s_organization, organization);
        Assert.Equal(contact, profile.Id);
        Assert.Equal(conversation, Assert.Single(rows).Conversation.Id);
    }

    [Fact]
    public async Task MergeContacts_RequiresHandlePermission()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid target) = this.Seed([]);
        (_, Guid source) = this.Seed([]);

        Assert.Equal(OpStatus.Forbidden, await service.MergeContactsAsync(Ctx(s_a1), target, [source]).ConfigureAwait(true));
        Assert.Equal(
            OpStatus.Forbidden,
            await service.MergeContactsAsync(Ctx(s_a1, Permissions.OmnichannelConversationRead), target, [source]).ConfigureAwait(true));
        Assert.Equal(0, _inbox.MergeCalls);
        Assert.Equal(OpStatus.Ok, await service.MergeContactsAsync(AgentCtx(s_a1), target, [source]).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_RejectsEmptyIdsDuplicatesAndTooManySources()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid target) = this.Seed([]);
        (_, Guid source) = this.Seed([]);

        Assert.Equal(OpStatus.Invalid, await service.MergeContactsAsync(AdminCtx, Guid.Empty, [source]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MergeContactsAsync(AdminCtx, target, []).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MergeContactsAsync(AdminCtx, target, [Guid.Empty]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.MergeContactsAsync(AdminCtx, target, [source, target]).ConfigureAwait(true));
        Assert.Equal(
            OpStatus.Invalid,
            await service.MergeContactsAsync(
                AdminCtx,
                target,
                [.. Enumerable.Range(0, ContactService.MaxMergeSources + 1).Select(static _ => Guid.CreateVersion7())]).ConfigureAwait(true));
        Assert.Equal(0, _inbox.MergeCalls);
        Assert.Empty(_realtime.ContactChanges);
    }

    [Fact]
    public async Task MergeContacts_UnknownSource_ReturnsNotFoundAndWritesNothing()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid target) = this.Seed([]);
        (_, Guid source) = this.Seed([]);

        Assert.Equal(OpStatus.NotFound, await service.MergeContactsAsync(AdminCtx, target, [source, Guid.CreateVersion7()]).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.MergeContactsAsync(AdminCtx, Guid.CreateVersion7(), [source]).ConfigureAwait(true));

        Assert.Empty(_realtime.ContactChanges);
        Assert.Equal(source, (await _inbox.GetContactAsync(s_organization, source).ConfigureAwait(true))!.Id);
    }

    [Fact]
    public async Task MergeContacts_Ok_PublishesContactChangedAndOneConversationChangedPerMovedConversation()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid keptConversation, Guid target) = this.Seed([]);
        (Guid movedA, Guid sourceA) = this.Seed([]);
        (Guid movedB, Guid sourceB) = this.Seed([]);

        Assert.Equal(OpStatus.Ok, await service.MergeContactsAsync(AdminCtx, target, [sourceA, sourceB, sourceA]).ConfigureAwait(true));

        (OrganizationId organization, ContactProfile profile, IReadOnlyList<ConversationSummary> rows) = Assert.Single(_realtime.ContactChanges);
        Assert.Equal(s_organization, organization);
        Assert.Equal(target, profile.Id);
        Assert.Equal(new HashSet<Guid> { movedA, movedB }, [.. rows.Select(static r => r.Conversation.Id)]);
        Assert.DoesNotContain(rows, r => r.Conversation.Id == keptConversation);
        Assert.Equal(target, (await _inbox.GetContactAsync(s_organization, sourceA).ConfigureAwait(true))!.Id);
    }

    [Fact]
    public async Task MergeContacts_PublishesTheDealsTheMergeChanged_WithEveryRowOfTheSurvivor()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        Guid survivorId = Guid.CreateVersion7();
        Guid sourceId = Guid.CreateVersion7();
        ContactProfile survivor = new() { Id = survivorId, DisplayName = "Kept", ConversationIds = [Guid.CreateVersion7()] };
        DealRecord deal = new()
        {
            Id = Guid.CreateVersion7(),
            ContactId = survivorId,
            StageId = Guid.CreateVersion7(),
            ChannelAccountId = s_account,
        };
        IInboxStore inbox = Substitute.For<IInboxStore>();
        _ = inbox.GetContactAsync(s_organization, survivorId, Arg.Any<CancellationToken>()).Returns(survivor);
        _ = inbox.GetContactAsync(s_organization, sourceId, Arg.Any<CancellationToken>()).Returns(new ContactProfile { Id = sourceId, DisplayName = "Gone" });
        _ = inbox.ListConversationSummariesAsync(s_organization, Arg.Any<MemberId>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
        _ = inbox.MergeContactsAsync(s_organization, Arg.Any<MemberId>(), survivorId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new MergeContactsOutcome(OpStatus.Ok, survivor, [], [sourceId], [deal]));
        ContactService service = new(inbox, _identity, _realtime, _deals, _realtime, _time, NullLogger<ContactService>.Instance);

        Assert.Equal(OpStatus.Ok, await service.MergeContactsAsync(AdminCtx, survivorId, [sourceId]).ConfigureAwait(true));

        await _deals.Received(1).PublishDealsChangedAsync(
            s_organization,
            Arg.Is<IReadOnlyList<DealRecord>>(d => d.Count == 1 && d[0] == deal),
            Arg.Any<IReadOnlyList<ConversationSummary>>(),
            true,
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await inbox.Received().ListConversationSummariesAsync(s_organization, MemberId.Empty, survivor.ConversationIds, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task MergeContacts_LogsIdsOnly_NoNamesOrPhones()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        CapturingInboxLogger logger = new();
        ContactService service = new(_inbox, _identity, _realtime, _deals, _realtime, _time, logger);
        (_, Guid target) = this.Seed([]);
        (_, Guid source) = this.Seed([]);
        Assert.Equal(OpStatus.Ok, await service.UpdateContactAsync(AdminCtx, source, "Nguyễn Thị Hương", "0912345678").ConfigureAwait(true));
        logger.Messages.Clear();

        Assert.Equal(OpStatus.Ok, await service.MergeContactsAsync(AdminCtx, target, [source]).ConfigureAwait(true));

        string all = string.Join('\n', logger.Messages);
        Assert.Contains(target.ToString(), all, StringComparison.Ordinal);
        Assert.DoesNotContain("Hương", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Khách Zalo", all, StringComparison.Ordinal);
        Assert.DoesNotContain("0912345678", all, StringComparison.Ordinal);
        Assert.DoesNotContain("912345678", all, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("survivor")]
    [InlineData("source")]
    [InlineData("one of several")]
    [InlineData("behind a merged id")]
    public async Task MergeContacts_WithAGroup_IsInvalidAndMovesNothing(string groupIs)
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (Guid keptConversation, Guid target) = this.Seed([]);
        (Guid directConversation, Guid direct) = this.Seed([]);
        (Guid groupConversation, Guid group) = this.Seed([], ChannelConversationKind.Group);
        Guid stale = Guid.CreateVersion7();
        _inbox.SeedMerge(s_organization, stale, group);

        (Guid survivor, Guid[] sources) = groupIs switch
        {
            "survivor" => (group, new[] { direct }),
            "source" => (target, [group]),
            "one of several" => (target, [direct, group]),
            _ => (target, [stale]),
        };

        Assert.Equal(OpStatus.Invalid, await service.MergeContactsAsync(AdminCtx, survivor, sources).ConfigureAwait(true));

        Assert.Empty(_realtime.ContactChanges);
        Assert.Equal(target, await this.ContactOfAsync(keptConversation).ConfigureAwait(true));
        Assert.Equal(direct, await this.ContactOfAsync(directConversation).ConfigureAwait(true));
        Assert.Equal(group, await this.ContactOfAsync(groupConversation).ConfigureAwait(true));
        Assert.Equal(direct, (await _inbox.GetContactAsync(s_organization, direct).ConfigureAwait(true))!.Id);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task MergeContacts_ContactOutOfTheCallersSight_AnswersNotFoundAndMovesNothing(bool survivorSeen, bool firstSeen, bool secondSeen)
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid survivor) = this.Seed([(survivorSeen ? s_a1 : s_a2).Value]);
        (Guid first, Guid firstContact) = this.Seed([(firstSeen ? s_a1 : s_a2).Value]);
        (_, Guid secondContact) = this.Seed([(secondSeen ? s_a1 : s_a2).Value]);
        await this.RestrictToAssigneesAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await service.MergeContactsAsync(AgentCtx(s_a1), survivor, [firstContact, secondContact]).ConfigureAwait(true));

        Assert.Equal(0, _inbox.MergeCalls);
        Assert.Equal(firstContact, await this.ContactOfAsync(first).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MergeContacts_AssignerOrEveryContactVisible_Merges(bool assigner)
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        MemberId owner = assigner ? s_a2 : s_a1;
        (_, Guid survivor) = this.Seed([owner.Value]);
        (Guid moved, Guid source) = this.Seed([owner.Value]);
        await this.RestrictToAssigneesAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.MergeContactsAsync(assigner ? AdminCtx : AgentCtx(s_a1), survivor, [source]).ConfigureAwait(true));

        Assert.Equal(survivor, await this.ContactOfAsync(moved).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergeContacts_ContactOfAnotherOrganization_AnswersNotFound()
    {
        ContactService service = await this.CreateAsync().ConfigureAwait(true);
        (_, Guid mine) = this.Seed([s_a1.Value]);
        Guid foreign = Guid.CreateVersion7();
        _inbox.SeedContact(new OrganizationId(Guid.CreateVersion7()), new ContactProfile { Id = foreign, DisplayName = "B" });

        foreach (RequestContext caller in new[] { AgentCtx(s_a1), AdminCtx })
        {
            Assert.Equal(OpStatus.NotFound, await service.MergeContactsAsync(caller, mine, [foreign]).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await service.MergeContactsAsync(caller, foreign, [mine]).ConfigureAwait(true));
        }

        Assert.Empty(_realtime.ContactChanges);
    }

    private async Task RestrictToAssigneesAsync()
        => _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(false);

    private async Task<Guid> ContactOfAsync(Guid conversationId)
        => (await _store.GetConversationAsync(s_organization, conversationId).ConfigureAwait(false))!.ContactId;

    private sealed class CapturingInboxLogger : Microsoft.Extensions.Logging.ILogger<ContactService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => this.Messages.Add(formatter(state, exception));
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

    private (Guid ConversationId, Guid ContactId) Seed(IReadOnlyList<Guid> assignees, ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        Guid id = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = id,
                ChannelAccountId = s_account,
                ContactId = contact,
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = assignees,
                Kind = kind,
                CreatedAt = _time.GetUtcNow(),
            },
            "Khách Zalo");
        _inbox.SeedContact(
            s_organization,
            new ContactProfile
            {
                Id = contact,
                DisplayName = "Khách Zalo",
            });
        return (id, contact);
    }

    private async Task<ContactService> CreateAsync()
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
        });

        _service = new ContactService(_inbox, _identity, _realtime, _deals, _realtime, _time, NullLogger<ContactService>.Instance);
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
}
