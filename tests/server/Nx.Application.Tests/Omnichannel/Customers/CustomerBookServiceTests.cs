// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Customers;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Customers;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

public sealed partial class CustomerBookServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly MemberId s_member = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
    private static readonly Guid s_own = Guid.Parse("01930000-0000-7000-8000-00000000d201");
    private static readonly Guid s_unseen = Guid.Parse("01930000-0000-7000-8000-00000000d202");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryCustomerBookStore _store = new();
    private readonly InMemoryInboxStore _inbox = new(new InMemoryOmnichannelStore());
    private readonly CustomerBookService _service;

    public CustomerBookServiceTests() => _service = new CustomerBookService(_store, _inbox, _identity, _identity, _time);

    [Fact]
    public async Task ReadingNeedsTheReadNode_ChangingTheHandleNode_AndAnActiveCaller()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        RequestContext handler = Context(s_member, Permissions.OmnichannelConversationHandle);
        RequestContext disabled = Context(s_disabled, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);

        Assert.Equal(OpStatus.Forbidden, (await _service.ListAsync(handler, Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.GetDetailsAsync(handler, s_own).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.SetDetailsAsync(reader, s_own, 0, Input()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.CreateAsync(reader, "Khách", string.Empty, Input()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.ListAsync(disabled, Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.GetDetailsAsync(disabled, s_own).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.SetDetailsAsync(disabled, s_own, 0, Input()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.CreateAsync(disabled, "Khách", string.Empty, Input()).ConfigureAwait(true)).Status);
        Assert.Empty(_store.Lists);
        Assert.Empty(_store.Counts);
        Assert.Empty(_store.Reads);
        Assert.Empty(_store.Writes);
        Assert.Empty(_store.Added);
    }

    [Fact]
    public async Task TheRequest_ReachesTheStore_AndOnlyTheFirstPageIsCounted()
    {
        await this.SeedAsync().ConfigureAwait(true);
        Guid stage = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        _store.Page = new CustomerBookPage([], true, 7);
        _store.Count = new CustomerBookCount(1_000, true);
        CustomerBookRequest request = new("  An ", stage, [tag, tag], s_member.Value, false, InboxPhoneFilter.WithPhone, [account, account], CustomerBoughtFilter.NotBought, 1_000, 2_000, CustomerBookOrder.Name, true, Guid.Empty, 99, 20);

        CustomerBookResult first = await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), request).ConfigureAwait(true);
        CustomerBookResult next = await _service
            .ListAsync(Context(s_member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign), request with { AfterContactId = after, AfterPosition = 42, AfterName = "an" })
            .ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, _store.Count), (first.Status, first.Count));
        Assert.Equal((OpStatus.Ok, null), (next.Status, next.Count));
        Assert.Same(_store.Page, next.Page);
        Assert.Equal((new CustomerBookScope(s_member.Value, false), null, 20), (_store.Lists[0].Scope, _store.Lists[0].After, _store.Lists[0].Limit));
        Assert.Equal((new CustomerBookScope(s_member.Value, true), new CustomerBookCursor(after, 42, "an")), (_store.Lists[1].Scope, _store.Lists[1].After));
        CustomerBookQuery query = Assert.Single(_store.Counts).Query;
        Assert.Equal(
            ("An", stage, s_member.Value, false, InboxPhoneFilter.WithPhone, CustomerBoughtFilter.NotBought, CustomerBookOrder.Name, true),
            (query.Text, query.StageId, query.AssigneeMemberId, query.Unassigned, query.Phone, query.Bought, query.Order, query.Ascending));
        Assert.Equal([tag], query.TagIds);
        Assert.Equal([account], query.ChannelAccountIds);
        Assert.Equal((DateTimeOffset.FromUnixTimeMilliseconds(1_000), DateTimeOffset.FromUnixTimeMilliseconds(2_000)), (query.AddedFrom!.Value, query.AddedTo!.Value));
    }

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(0, 50)]
    [InlineData(1, 1)]
    [InlineData(51, 50)]
    public async Task APage_HoldsAtMostFifty(int asked, int read)
    {
        await this.SeedAsync().ConfigureAwait(true);

        _ = await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), Request() with { Limit = asked }).ConfigureAwait(true);

        Assert.Equal(read, Assert.Single(_store.Lists).Limit);
    }

    [Fact]
    public async Task ARequestThatCannotBeMeant_IsRefused()
    {
        await this.SeedAsync().ConfigureAwait(true);
        CustomerBookRequest[] refused =
        [
            Request() with { Text = new string('a', 101) },
            Request() with { Phone = (InboxPhoneFilter)9 },
            Request() with { Bought = (CustomerBoughtFilter)9 },
            Request() with { Order = (CustomerBookOrder)9 },
            Request() with { Ascending = true },
            Request() with { Unassigned = true, AssigneeMemberId = s_member.Value },
            Request() with { AddedFromUnixMs = -1 },
            Request() with { AddedToUnixMs = long.MaxValue },
            Request() with { AddedFromUnixMs = 5, AddedToUnixMs = 5 },
        ];

        foreach (CustomerBookRequest request in refused)
        {
            Assert.Equal(OpStatus.Invalid, (await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), request).ConfigureAwait(true)).Status);
        }

        Assert.Empty(_store.Lists);
        Assert.Equal(
            OpStatus.Ok,
            (await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), Request() with { Text = new string('a', 100) }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Details_AreReadAndWrittenOnlyForAContactTheCallerSees()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext agent = Context(s_member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle);
        _store.Details = new CustomerDetailsRead(new CustomerDetails(3, 1, 2, 0, "a@b.vn", MemberGender.Male), IsGroup: false);
        _store.Written = new CustomerDetailsWriteResult(CustomerDetailsWriteStatus.Ok, _store.Details.Details);

        Assert.Equal((OpStatus.NotFound, null), Outcome(await _service.GetDetailsAsync(agent, s_unseen).ConfigureAwait(true)));
        Assert.Equal((OpStatus.NotFound, null), Outcome(await _service.SetDetailsAsync(agent, s_unseen, 3, Input()).ConfigureAwait(true)));
        Assert.Equal((OpStatus.NotFound, null), Outcome(await _service.GetDetailsAsync(agent, Guid.CreateVersion7()).ConfigureAwait(true)));
        Assert.Equal((OpStatus.Invalid, null), Outcome(await _service.GetDetailsAsync(agent, Guid.Empty).ConfigureAwait(true)));
        Assert.Empty(_store.Reads);
        Assert.Empty(_store.Writes);

        Assert.Equal((OpStatus.Ok, _store.Details.Details), Outcome(await _service.GetDetailsAsync(agent, s_own).ConfigureAwait(true)));
        CustomerDetailsResult written = await _service
            .SetDetailsAsync(agent, s_own, 3, new CustomerDetailsInput(29, 2, 2000, " An@Example.VN ", MemberGender.Female))
            .ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, _store.Details.Details), Outcome(written));
        (Guid contact, CustomerDetails details, DateTimeOffset at) = Assert.Single(_store.Writes);
        Assert.Equal((s_own, _time.GetUtcNow()), (contact, at));
        Assert.Equal((3L, (byte)29, (byte)2, (short)2000, MemberGender.Female), (details.Version, details.BirthDay, details.BirthMonth, details.BirthYear, details.Gender));
        Assert.Equal("an@example.vn", details.Email.ToLowerInvariant());
        Assert.DoesNotContain(" ", details.Email, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDetailsOfAGroup_AreNotRead()
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Details = new CustomerDetailsRead(new CustomerDetails(0, 0, 0, 0, string.Empty, MemberGender.Unspecified), IsGroup: true);

        CustomerDetailsResult result = await _service.GetDetailsAsync(Context(s_member, Permissions.OmnichannelConversationRead), s_own).ConfigureAwait(true);

        Assert.Equal((OpStatus.Invalid, null), Outcome(result));
    }

    [Theory]
    [InlineData(CustomerDetailsWriteStatus.Stale, OpStatus.Stale)]
    [InlineData(CustomerDetailsWriteStatus.Merged, OpStatus.Conflict)]
    [InlineData(CustomerDetailsWriteStatus.NotFound, OpStatus.NotFound)]
    [InlineData(CustomerDetailsWriteStatus.Group, OpStatus.Invalid)]
    public async Task ARefusedWrite_SaysWhy(CustomerDetailsWriteStatus stored, OpStatus answered)
    {
        await this.SeedAsync().ConfigureAwait(true);
        _store.Written = new CustomerDetailsWriteResult(stored, null);

        CustomerDetailsResult result = await _service
            .SetDetailsAsync(Context(s_member, Permissions.OmnichannelConversationHandle), s_own, 1, Input())
            .ConfigureAwait(true);

        Assert.Equal(answered, result.Status);
    }

    [Theory]
    [InlineData(31, 4, 0, "", 0)]
    [InlineData(29, 2, 2001, "", 0)]
    [InlineData(1, 0, 0, "", 0)]
    [InlineData(0, 0, 1990, "", 0)]
    [InlineData(1, 1, 1899, "", 0)]
    [InlineData(1, 1, 2101, "", 0)]
    [InlineData(0, 0, 0, "not-an-address", 0)]
    [InlineData(0, 0, 0, "", 9)]
    public async Task DetailsThatCannotBeTrue_AreRefused(int day, int month, int year, string email, int gender)
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext agent = Context(s_member, Permissions.OmnichannelConversationHandle);
        CustomerDetailsInput input = new((byte)day, (byte)month, (short)year, email, (MemberGender)gender);

        Assert.Equal(OpStatus.Invalid, (await _service.SetDetailsAsync(agent, s_own, 0, input).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.CreateAsync(agent, "Khách", string.Empty, input).ConfigureAwait(true)).Status);
        Assert.Empty(_store.Writes);
        Assert.Empty(_store.Added);
    }

    [Fact]
    public async Task ANewCustomer_NeedsAName_AndAPhoneThatIsOne()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext agent = Context(s_member, Permissions.OmnichannelConversationHandle);

        foreach ((string name, string phone) in new[] { (" ", string.Empty), (new string('a', 101), string.Empty), ("Khách", "12345"), ("Khách", new string('0', 33)) })
        {
            Assert.Equal(OpStatus.Invalid, (await _service.CreateAsync(agent, name, phone, Input()).ConfigureAwait(true)).Status);
        }

        Assert.Empty(_store.Added);
        CustomerCreateResult added = await _service.CreateAsync(agent, "  Khách ", "+84 901 234 567", Input()).ConfigureAwait(true);

        NewCustomer customer = Assert.Single(_store.Added);
        Assert.Equal((OpStatus.Ok, customer.ContactId), (added.Status, added.ContactId));
        Assert.Equal(("Khách", "0901234567", s_member.Value, _time.GetUtcNow()), (customer.DisplayName, customer.Phone, customer.CreatedBy, customer.CreatedAt));
        Assert.NotEqual(Guid.Empty, customer.ContactId);
    }

    [Fact]
    public async Task ANumberInUse_NamesItsHolderOnlyToACallerWhoSeesThem()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext agent = Context(s_member, Permissions.OmnichannelConversationHandle);
        RequestContext assigner = Context(s_member, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

        _store.Holders = [s_unseen];
        CustomerCreateResult hidden = await _service.CreateAsync(agent, "Khách", "0901234567", Input()).ConfigureAwait(true);
        CustomerCreateResult assigned = await _service.CreateAsync(assigner, "Khách", "0901234567", Input()).ConfigureAwait(true);
        _store.Holders = [s_unseen, s_own];
        CustomerCreateResult visible = await _service.CreateAsync(agent, "Khách", "0901234567", Input()).ConfigureAwait(true);

        Assert.Equal((OpStatus.Conflict, Guid.Empty), (hidden.Status, hidden.ContactId));
        Assert.Equal((OpStatus.Conflict, s_unseen), (assigned.Status, assigned.ContactId));
        Assert.Equal((OpStatus.Conflict, s_own), (visible.Status, visible.ContactId));
    }

    [Fact]
    public async Task ANumberedPage_AsksForItsOffset_AndEveryPageIsCounted()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        _store.Page = new CustomerBookPage([], false, 0);
        _store.Count = new CustomerBookCount(1_234, false);

        CustomerBookResult third = await _service.ListAsync(reader, Request() with { Page = 3, Limit = 25 }).ConfigureAwait(true);
        CustomerBookResult last = await _service.ListAsync(reader, Request() with { Page = 100, Limit = 500 }).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, new CustomerBookCount(1_234, false)), (third.Status, third.Count));
        Assert.Equal((OpStatus.Ok, new CustomerBookCount(1_234, false)), (last.Status, last.Count));
        Assert.Equal([50, 9_900], _store.Offsets);
        Assert.Equal([25, 100], _store.Lists.Select(static l => l.Limit));
    }

    [Fact]
    public async Task APageWithACursor_OrBehindTheRowCap_IsRefused()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        CustomerBookRequest[] refused =
        [
            Request() with { Page = 1, AfterContactId = Guid.CreateVersion7() },
            Request() with { Page = 1, AfterPosition = 1 },
            Request() with { Page = 1, AfterName = "a" },
            Request() with { Page = 101, Limit = 100 },
            Request() with { Page = -1 },
        ];

        foreach (CustomerBookRequest request in refused)
        {
            Assert.Equal(OpStatus.Invalid, (await _service.ListAsync(reader, request).ConfigureAwait(true)).Status);
        }

        Assert.Empty(_store.Lists);
    }

    private static (OpStatus, CustomerDetails?) Outcome(CustomerDetailsResult result) => (result.Status, result.Details);

    private static CustomerDetailsInput Input() => new(0, 0, 0, string.Empty, MemberGender.Unspecified);

    private static CustomerBookRequest Request()
        => new(string.Empty, Guid.Empty, [], Guid.Empty, false, InboxPhoneFilter.Any, [], CustomerBoughtFilter.Any, 0, 0, CustomerBookOrder.LastMessage, false, Guid.Empty, 0, 0);

    private static RequestContext Context(MemberId member, params string[] permissions)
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

    private Task SeedMemberAsync(MemberId member, MemberStatus status)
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
                Status = status,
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

    // Two contacts without a conversation: one the caller added, one somebody else did.
    private async Task SeedAsync()
    {
        await this.SeedMemberAsync(s_member, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
        _inbox.SeedContact(s_organization, new ContactProfile { Id = s_own, DisplayName = "Của tôi", CreatedByMemberId = s_member.Value });
        _inbox.SeedContact(s_organization, new ContactProfile { Id = s_unseen, DisplayName = "Của người khác", CreatedByMemberId = Guid.CreateVersion7() });
    }
}
