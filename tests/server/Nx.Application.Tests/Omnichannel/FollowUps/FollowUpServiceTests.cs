// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Contacts;
using Nx.Application.Omnichannel.FollowUps;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.FollowUps;

public sealed class FollowUpServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly OrganizationId s_other = new(Guid.Parse("01930000-0000-7000-8000-00000000f002"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000f100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000f103"));
    private static readonly MemberId s_reader = new(Guid.Parse("01930000-0000-7000-8000-00000000f104"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000f201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly InMemoryFollowUpStore _followUps;
    private readonly InMemoryInboxStore _inbox;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly FollowUpService _service;

    public FollowUpServiceTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        _followUps = new InMemoryFollowUpStore(_store);
        _inbox = new InMemoryInboxStore(_store, _followUps);
        _service = new FollowUpService(
            _followUps,
            _inbox,
            _store,
            _identity,
            new HandlersResolver(),
            _realtime,
            _time,
            NullLogger<FollowUpService>.Instance);
    }

    private static RequestContext Admin => Ctx(s_admin, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext Agent(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

    private long NowMs => _time.GetUtcNow().ToUnixTimeMilliseconds();

    [Fact]
    public async Task Reading_NeedsRead_Writing_NeedsHandle()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!;
        RequestContext none = Ctx(s_a1);
        RequestContext reader = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        RequestContext writer = Ctx(s_a1, Permissions.OmnichannelConversationHandle);

        Assert.Equal(OpStatus.Forbidden, (await _service.GetAsync(none, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.GetAsync(writer, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await _service.GetAsync(reader, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await this.SetAsync(reader, conversation).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.FinishAsync(reader, open.Id, open.Version, null).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await _service.CancelAsync(reader, open.Id, open.Version).ConfigureAwait(true));
        Assert.Equal(open.Id, (await _service.GetAsync(reader, contact).ConfigureAwait(true)).Open!.Id);
        _ = Assert.Single(_realtime.FollowUpChanges);
    }

    [Fact]
    public async Task ADisabledCaller_DoesNothing()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!;
        RequestContext disabled = Agent(s_disabled);

        Assert.NotEqual(OpStatus.Ok, (await _service.GetAsync(disabled, contact).ConfigureAwait(true)).Status);
        Assert.NotEqual(OpStatus.Ok, (await this.SetAsync(disabled, conversation).ConfigureAwait(true)).Status);
        Assert.NotEqual(OpStatus.Ok, (await _service.FinishAsync(disabled, open.Id, open.Version, null).ConfigureAwait(true)).Status);
        Assert.NotEqual(OpStatus.Ok, await _service.CancelAsync(disabled, open.Id, open.Version).ConfigureAwait(true));
        _ = Assert.Single(_realtime.FollowUpChanges);
    }

    [Fact]
    public async Task AnAgentWhoMayNotSeeTheContact_GetsNotFound_AndAColleagueWhoMayFinishesIt()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync(s_a1.Value).ConfigureAwait(true);
        _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!;
        RequestContext outsider = Agent(s_a2);

        Assert.Equal(OpStatus.NotFound, (await _service.GetAsync(outsider, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.SetAsync(outsider, conversation).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _service.FinishAsync(outsider, open.Id, open.Version, null).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await _service.CancelAsync(outsider, open.Id, open.Version).ConfigureAwait(true));
        _ = Assert.Single(_realtime.FollowUpChanges);
        Assert.Equal(OpStatus.Ok, (await _service.FinishAsync(Admin, open.Id, open.Version, null).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task AnotherOrganization_FindsNothing()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Admin, conversation).ConfigureAwait(true)).Open!;
        await this.SeedMemberAsync(s_other, s_admin, MemberStatus.Active).ConfigureAwait(true);
        RequestContext foreign = Admin with { OrganizationId = s_other };

        Assert.Equal(OpStatus.NotFound, (await _service.GetAsync(foreign, contact).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await this.SetAsync(foreign, conversation).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await _service.FinishAsync(foreign, open.Id, open.Version, null).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await _service.CancelAsync(foreign, open.Id, open.Version).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(-1L, "x", FollowUpKind.Call, OpStatus.Invalid)]
    [InlineData(0L, "x", FollowUpKind.Call, OpStatus.Ok)]
    [InlineData(1L, "x", (FollowUpKind)0, OpStatus.Invalid)]
    [InlineData(1L, "x", (FollowUpKind)5, OpStatus.Invalid)]
    public async Task Set_ChecksKindAndDueTime(long fromNowMs, string note, FollowUpKind kind, OpStatus expected)
    {
        (Guid conversation, _) = await this.SeedAsync().ConfigureAwait(true);

        FollowUpResult result = await _service.SetAsync(Agent(s_a1), conversation, new FollowUpRequest(kind, note, this.NowMs + fromNowMs, Guid.Empty)).ConfigureAwait(true);

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task Set_AllowsTwoYearsAheadAndTwoHundredCharacters_NotMore()
    {
        (Guid conversation, _) = await this.SeedAsync().ConfigureAwait(true);
        long latest = _time.GetUtcNow().AddYears(2).ToUnixTimeMilliseconds();

        async Task<OpStatus> StatusAsync(string note, long due)
            => (await _service.SetAsync(Agent(s_a1), conversation, new FollowUpRequest(FollowUpKind.Call, note, due, Guid.Empty)).ConfigureAwait(true)).Status;

        Assert.Equal(OpStatus.Ok, await StatusAsync("  " + new string('a', 200) + "  ", latest).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await StatusAsync(new string('a', 201), latest).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await StatusAsync("x", latest + 1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await StatusAsync("x", long.MaxValue).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, (await _service.SetAsync(Agent(s_a1), Guid.Empty, new FollowUpRequest(FollowUpKind.Call, "x", latest, Guid.Empty)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Set_IsForTheCaller_UnlessItNamesAnActiveMemberWhoMayHandle()
    {
        (Guid conversation, _) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRequest For(MemberId member) => new(FollowUpKind.Message, "x", this.NowMs, member.Value);

        Assert.Equal(s_a1.Value, (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!.MemberId);
        Assert.Equal(s_a2.Value, (await _service.SetAsync(Agent(s_a1), conversation, For(s_a2)).ConfigureAwait(true)).Open!.MemberId);
        Assert.Equal(OpStatus.Invalid, (await _service.SetAsync(Agent(s_a1), conversation, For(s_disabled)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.SetAsync(Agent(s_a1), conversation, For(s_reader)).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.SetAsync(Agent(s_a1), conversation, For(MemberId.NewVersion7())).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Set_InAGroupConversation_IsInvalid_AndPublishesNothing()
    {
        (Guid group, _) = await this.SeedAsync(ChannelConversationKind.Group).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this.SetAsync(Admin, group).ConfigureAwait(true)).Status);
        Assert.Empty(_realtime.FollowUpChanges);
    }

    [Fact]
    public async Task EveryWrite_PublishesTheOpenOne_WithTheRowsOfTheContact()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);

        FollowUpRecord first = (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!;
        FollowUpResult finished = await _service.FinishAsync(Agent(s_a2), first.Id, first.Version, new FollowUpRequest(FollowUpKind.Meet, "tiếp", this.NowMs, Guid.Empty)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await _service.CancelAsync(Agent(s_a1), finished.Open!.Id, finished.Open!.Version).ConfigureAwait(true));

        Assert.Equal((s_a2.Value, "tiếp"), (finished.Open!.MemberId, finished.Open!.Note));
        Assert.Equal(
            [first.Id, finished.Open!.Id, null],
            _realtime.FollowUpChanges.Select(static c => c.Open?.Id));
        Assert.All(_realtime.FollowUpChanges, c =>
        {
            Assert.Equal((s_organization, contact), (c.OrganizationId, c.ContactId));
            Assert.Equal(conversation, Assert.Single(c.Conversations).Conversation.Id);
        });
        FollowUpListResult list = await _service.GetAsync(Agent(s_a1), contact).ConfigureAwait(true);
        Assert.Null(list.Open);
        Assert.Equal((first.Id, (Guid?)s_a2.Value), (Assert.Single(list.Finished).Id, list.Finished[0].DoneByMemberId));
    }

    [Fact]
    public async Task Finish_WithABadNextOne_OrAtAnotherVersion_WritesAndPublishesNothing()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Agent(s_a1), conversation).ConfigureAwait(true)).Open!;
        FollowUpRequest past = new(FollowUpKind.Call, "x", this.NowMs - 1, Guid.Empty);
        FollowUpRequest forReader = new(FollowUpKind.Call, "x", this.NowMs, s_reader.Value);

        Assert.Equal(OpStatus.Invalid, (await _service.FinishAsync(Agent(s_a1), open.Id, open.Version, past).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.FinishAsync(Agent(s_a1), open.Id, open.Version, forReader).ConfigureAwait(true)).Status);
        FollowUpResult stale = await _service.FinishAsync(Agent(s_a1), open.Id, open.Version + 1, null).ConfigureAwait(true);
        Assert.Equal(OpStatus.Stale, await _service.CancelAsync(Agent(s_a1), open.Id, open.Version + 1).ConfigureAwait(true));

        Assert.Equal((OpStatus.Stale, open.Id), (stale.Status, stale.Open!.Id));
        Assert.Equal(open.Id, (await _service.GetAsync(Agent(s_a1), contact).ConfigureAwait(true)).Open!.Id);
        _ = Assert.Single(_realtime.FollowUpChanges);
    }

    [Fact]
    public async Task APublishThatFails_DoesNotFailTheCommittedWrite()
    {
        (Guid conversation, Guid contact) = await this.SeedAsync().ConfigureAwait(true);
        IFollowUpRealtimeNotifier broken = Substitute.For<IFollowUpRealtimeNotifier>();
        _ = broken.PublishFollowUpChangedAsync(default, default, default, default!, default, default)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("offline")));
        FollowUpService service = new(_followUps, _inbox, _store, _identity, new HandlersResolver(), broken, _time, NullLogger<FollowUpService>.Instance);

        FollowUpResult result = await service.SetAsync(Agent(s_a1), conversation, new FollowUpRequest(FollowUpKind.Other, "x", this.NowMs, Guid.Empty)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(result.Open!.Id, (await service.GetAsync(Agent(s_a1), contact).ConfigureAwait(true)).Open!.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MergingContacts_PublishesTheSurvivorsFollowUp_AndEveryRowThatShowsItsDueTime(bool sourceHasOne)
    {
        (Guid keptConversation, Guid target) = await this.SeedAsync().ConfigureAwait(true);
        (Guid movedConversation, Guid source) = await this.SeedAsync().ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Admin, sourceHasOne ? movedConversation : keptConversation).ConfigureAwait(true)).Open!;
        ContactService inbox = new(_inbox, _identity, _realtime, Substitute.For<IDealRealtimeNotifier>(), _realtime, _time, NullLogger<ContactService>.Instance);

        Assert.Equal(OpStatus.Ok, await inbox.MergeContactsAsync(Admin, target, [source]).ConfigureAwait(true));

        IReadOnlyList<ConversationSummary> rows = Assert.Single(_realtime.ContactChanges).Conversations;
        if (!sourceHasOne)
        {
            // Nothing about follow-ups changed: only the moved rows, and no follow-up event.
            Assert.Equal(movedConversation, Assert.Single(rows).Conversation.Id);
            _ = Assert.Single(_realtime.FollowUpChanges);
            return;
        }

        Assert.Equal(new HashSet<Guid> { keptConversation, movedConversation }, [.. rows.Select(static r => r.Conversation.Id)]);
        Assert.Equal(2, _realtime.FollowUpChanges.Count);
        Assert.Equal((target, open.Id), (_realtime.FollowUpChanges[1].ContactId, _realtime.FollowUpChanges[1].Open!.Id));
        Assert.Equal(2, _realtime.FollowUpChanges[1].Conversations.Count);
    }

    [Theory]
    [InlineData("seesOnlyTheOther", 1)]
    [InlineData("seesBoth", 0)]
    [InlineData("seesTwoOthers", 2)]
    [InlineData("seesNone", 0)]
    [InlineData("assigns", 0)]
    public async Task FinishingWithANextOne_StoresItInAConversationItsMemberSees(string what, int expected)
    {
        (Guid[] conversations, Guid contact) = await this.SeedMergedAsync(what).ConfigureAwait(true);
        FollowUpRecord open = (await this.SetAsync(Agent(s_a1), conversations[0]).ConfigureAwait(true)).Open!;
        RequestContext finisher = what == "assigns" ? Admin : Agent(s_a2);
        // Named, so not the caller, s_admin resolves to handling without assigning and is assigned to none of them.
        Guid member = what == "seesNone" ? s_admin.Value : Guid.Empty;

        // Somebody who sees one of them may finish it and name a member who sees none.
        FollowUpResult result = await _service.FinishAsync(finisher, open.Id, 1, new FollowUpRequest(FollowUpKind.Call, "tiếp", this.NowMs, member)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal((contact, conversations[expected]), (result.Open!.ContactId, result.Open.ConversationId));
    }

    [Theory]
    [InlineData(true, "seesOnlyTheOther", 1)]
    [InlineData(false, "seesOnlyTheOther", 1)]
    [InlineData(true, "seesBoth", 0)]
    [InlineData(true, "seesTwoOthers", 2)]
    public async Task Setting_StoresItInAConversationItsMemberSees(bool named, string what, int expected)
    {
        (Guid[] conversations, _) = await this.SeedMergedAsync(what).ConfigureAwait(true);

        // Named by a colleague, or set by the member through a conversation of the contact that they do not see.
        FollowUpResult result = await _service.SetAsync(
            named ? Agent(s_a1) : Agent(s_a2),
            conversations[0],
            new FollowUpRequest(FollowUpKind.Call, "gọi lại", this.NowMs, named ? s_a2.Value : Guid.Empty)).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(conversations[expected], result.Open!.ConversationId);
    }

    // One contact with several conversations, on an account where an agent sees only what is assigned to them. s_a1 has
    // the first; which of them s_a2 has depends on the case. The third one is the most recently active.
    private async Task<(Guid[] Conversations, Guid ContactId)> SeedMergedAsync(string what)
    {
        Guid[] both = [s_a1.Value, s_a2.Value];
        (Guid first, Guid contact) = await this.SeedAsync(what is "seesBoth" ? both : [s_a1.Value]).ConfigureAwait(false);
        _ = await _routing.SaveSettingsAsync(s_organization, new RoutingSettings { ChannelAccountId = s_account, Visibility = VisibilityMode.AssignedOnly }, [], false, s_admin).ConfigureAwait(false);
        List<Guid> conversations = [first, this.SeedAnother(contact, 1, what == "seesNone" ? [s_a2.Value] : both)];
        if (what == "seesTwoOthers")
        {
            conversations.Add(this.SeedAnother(contact, 2, s_a2.Value));
        }

        return ([.. conversations], contact);
    }

    private Guid SeedAnother(Guid contact, int minutes, params Guid[] assignees)
    {
        Guid id = Guid.CreateVersion7();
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
                Kind = ChannelConversationKind.Direct,
                CreatedAt = _time.GetUtcNow(),
                LastMessageAt = _time.GetUtcNow().AddMinutes(minutes),
            },
            "Khách Zalo");
        return id;
    }

    // A customer added by hand by s_a1: seen by who added them and by who assigns.
    [Fact]
    public async Task ATaskOfACustomerWithoutAConversation_IsForWhoAddedThemOrAssigns_AndOnlySoSet()
    {
        _ = await this.SeedAsync().ConfigureAwait(true);
        Guid contact = this.SeedByHand(s_a1);
        FollowUpService service = new(_followUps, _inbox, _store, _identity, new HandlersResolver(s_admin), _realtime, _time, NullLogger<FollowUpService>.Instance);
        FollowUpRequest For(MemberId member) => new(FollowUpKind.Call, "gọi lại", this.NowMs + 60_000, member.Value);

        FollowUpResult stranger = await service.SetForContactAsync(Agent(s_a2), contact, For(s_a2)).ConfigureAwait(true);
        FollowUpResult forStranger = await service.SetForContactAsync(Admin, contact, For(s_a2)).ConfigureAwait(true);
        FollowUpResult forAssigner = await service.SetForContactAsync(Admin, contact, For(s_admin)).ConfigureAwait(true);
        FollowUpResult forCreator = await service.SetForContactAsync(Agent(s_a1), contact, For(s_a1)).ConfigureAwait(true);
        FollowUpResult handedToStranger = await service.FinishAsync(Agent(s_a1), forCreator.Open!.Id, forCreator.Open.Version, For(s_a2)).ConfigureAwait(true);
        FollowUpResult next = await service.FinishAsync(Agent(s_a1), forCreator.Open.Id, forCreator.Open.Version, For(s_a1)).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, stranger.Status);
        Assert.Equal(OpStatus.Invalid, forStranger.Status);
        Assert.Equal(OpStatus.Ok, forAssigner.Status);
        Assert.Equal((OpStatus.Ok, Guid.Empty), (forCreator.Status, forCreator.Open.ConversationId));
        Assert.Equal(OpStatus.Invalid, handedToStranger.Status);
        Assert.Equal((OpStatus.Ok, Guid.Empty), (next.Status, next.Open!.ConversationId));
    }

    [Fact]
    public async Task ATaskNamingTheContactAlone_GoesToItsNewestConversation()
    {
        (Guid first, Guid contact) = await this.SeedAsync(s_a1.Value).ConfigureAwait(true);
        Guid newest = this.SeedAnother(contact, 5, s_a1.Value);
        _inbox.SeedContact(s_organization, new ContactProfile { Id = contact, DisplayName = "Khách Zalo", ConversationIds = [first, newest] });

        FollowUpResult set = await _service.SetForContactAsync(Agent(s_a1), contact, new FollowUpRequest(FollowUpKind.Call, "gọi lại", this.NowMs + 60_000, Guid.Empty)).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, newest), (set.Status, set.Open!.ConversationId));
    }

    private Guid SeedByHand(MemberId addedBy)
    {
        Guid contact = Guid.CreateVersion7();
        _inbox.SeedContact(s_organization, new ContactProfile { Id = contact, DisplayName = "Khách mới", CreatedByMemberId = addedBy.Value });
        return contact;
    }

    private Task<FollowUpResult> SetAsync(RequestContext context, Guid conversation)
        => _service.SetAsync(context, conversation, new FollowUpRequest(FollowUpKind.Call, "gọi lại", this.NowMs + 60_000, Guid.Empty));

    private Task<(Guid ConversationId, Guid ContactId)> SeedAsync(params Guid[] assignees)
        => this.SeedAsync(ChannelConversationKind.Direct, assignees);

    private async Task<(Guid ConversationId, Guid ContactId)> SeedAsync(ChannelConversationKind kind, params Guid[] assignees)
    {
        if (await _identity.GetMemberAsync(s_organization, s_admin).ConfigureAwait(false) is null)
        {
            foreach (MemberId member in new[] { s_admin, s_a1, s_a2, s_reader })
            {
                await this.SeedMemberAsync(s_organization, member, MemberStatus.Active).ConfigureAwait(false);
            }

            await this.SeedMemberAsync(s_organization, s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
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
        }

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
        _inbox.SeedContact(s_organization, new ContactProfile { Id = contact, DisplayName = "Khách Zalo" });
        return (id, contact);
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member, MemberStatus status)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{organization.Value:N}{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = status,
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

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = Permitted(permissions),
        };

    private static EffectivePermissionSet Permitted(params string[] permissions)
        => EffectivePermissionSet.FromDefinitions(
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
        ]);

    // Everybody may handle customers but the reader.
    private sealed class HandlersResolver(MemberId? assigner = null) : IMemberPermissionResolver
    {
        public Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(MemberRecord member, CancellationToken ct = default)
            => Task.FromResult(member.Id == assigner
                ? Permitted(Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign)
                : Permitted(member.Id == s_reader ? Permissions.OmnichannelConversationRead : Permissions.OmnichannelConversationHandle));

        public Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(OrganizationId organizationId, MemberId memberId, bool forceEmptyWhenNoAssignments, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<EffectivePermissionSet>> RefreshMembersPermissionsAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet currentPermissions, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
