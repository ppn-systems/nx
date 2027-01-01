// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Customers;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Customers;

public sealed class CustomerListServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly MemberId s_member = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryCustomerListStore _store = new();
    private readonly CustomerListService _service;

    public CustomerListServiceTests() => _service = new CustomerListService(_store, _identity, _time);

    private long NowMs => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private long InAnHour => this.NowMs + 3_600_000;

    [Fact]
    public async Task BothReads_NeedTheReadNode_AndAnActiveCaller()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext none = Context(s_member);
        RequestContext assignOnly = Context(s_member, Permissions.OmnichannelConversationAssign);
        RequestContext disabled = Context(s_disabled, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Forbidden, (await _service.ListAsync(none, this.Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.ListAsync(assignOnly, this.Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.ListAsync(disabled, this.Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.CountAsync(none, mine: false, this.InAnHour, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.CountAsync(disabled, mine: false, this.InAnHour, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Empty(_store.Lists);
        Assert.Empty(_store.Counts);
    }

    [Fact]
    public async Task ClosedDeals_NeedTheReadNode_AnOutcomeAndAUsableCursor_AndReachBackThirtyDays()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        Guid pipeline = Guid.CreateVersion7();
        ClosedDealListRequest asked = new(DealOutcome.Won, pipeline, Mine: true, Guid.Empty, 0, 0);

        Assert.Equal(OpStatus.Forbidden, (await _service.ListClosedAsync(Context(s_member), asked).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await _service.ListClosedAsync(reader, asked with { Outcome = DealOutcome.Open }).ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Invalid,
            (await _service.ListClosedAsync(reader, asked with { AfterDealId = Guid.CreateVersion7(), AfterClosedAtUnixMs = long.MaxValue }).ConfigureAwait(true)).Status);
        Assert.Empty(_store.ClosedLists);

        Assert.Equal(OpStatus.Ok, (await _service.ListClosedAsync(reader, asked).ConfigureAwait(true)).Status);

        (_, CustomerScope scope, DealOutcome outcome, Guid asPipeline, DateTimeOffset since, ClosedDealCursor? after, int limit) = Assert.Single(_store.ClosedLists);
        Assert.Equal((DealOutcome.Won, pipeline, _time.GetUtcNow().AddDays(-30), 50), (outcome, asPipeline, since, limit));
        Assert.Equal((s_member.Value, false, true), (scope.MemberId, scope.SeesEveryContact, scope.Mine));
        Assert.Null(after);
    }

    [Theory]
    [InlineData(-1L, false)]
    [InlineData(0L, false)]
    [InlineData(1L, true)]
    [InlineData(93_600_000L, true)]
    [InlineData(93_600_001L, false)]
    [InlineData(long.MaxValue / 2, false)]
    public async Task TheEndOfTheDay_MustLieInTheNext26Hours(long ahead, bool accepted)
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        OpStatus expected = accepted ? OpStatus.Ok : OpStatus.Invalid;

        Assert.Equal(expected, (await _service.ListAsync(reader, this.Request() with { EndOfDayAtUnixMs = this.NowMs + ahead }).ConfigureAwait(true)).Status);
        Assert.Equal(expected, (await _service.CountAsync(reader, mine: false, this.NowMs + ahead, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(accepted ? (1, 1) : (0, 0), (_store.Lists.Count, _store.Counts.Count));
    }

    [Theory]
    [InlineData(-5, 50)]
    [InlineData(0, 50)]
    [InlineData(1, 1)]
    [InlineData(50, 50)]
    [InlineData(51, 50)]
    public async Task APage_HoldsAtMostFifty(int asked, int read)
    {
        await this.SeedAsync().ConfigureAwait(true);

        _ = await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), this.Request() with { Limit = asked }).ConfigureAwait(true);

        Assert.Equal(read, Assert.Single(_store.Lists).Limit);
    }

    [Fact]
    public async Task TheRequest_ReachesTheStore_AsTheCallerAndTheServerClockSay()
    {
        await this.SeedAsync().ConfigureAwait(true);
        Guid stage = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        long end = this.InAnHour;
        RequestContext agent = Context(s_member, Permissions.OmnichannelConversationRead);
        RequestContext assigner = Context(s_member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);
        _store.Page = new CustomerPage([new CustomerRecord { ContactId = after, DisplayName = "Khách" }], true);
        _store.Totals = new CustomerTotals(4, 3, 2, 1, []);

        CustomerListResult page = await _service
            .ListAsync(agent, new CustomerListRequest(CustomerListFilter.Today, stage, true, end, after, true, 12_345, 20))
            .ConfigureAwait(true);
        CustomerTotalsResult totals = await _service.CountAsync(assigner, mine: true, end, Guid.Empty).ConfigureAwait(true);

        Assert.Same(_store.Page, page.Page);
        Assert.Same(_store.Totals, totals.Totals);
        CustomerScope scope = new(s_member.Value, false, true, _time.GetUtcNow(), DateTimeOffset.FromUnixTimeMilliseconds(end));
        Assert.Equal(
            (s_organization, scope, CustomerListFilter.Today, stage, (CustomerCursor?)new CustomerCursor(true, DateTimeOffset.FromUnixTimeMilliseconds(12_345), after), 20),
            Assert.Single(_store.Lists));
        Assert.Equal((s_organization, scope with { SeesEveryContact = true }), Assert.Single(_store.Counts));
    }

    [Fact]
    public async Task AnUnknownFilter_OrAnImpossibleCursorTime_IsRefused_AndAnEmptyContactMeansTheStart()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);

        CustomerListResult filter = await _service.ListAsync(reader, this.Request() with { Filter = (CustomerListFilter)9 }).ConfigureAwait(true);
        CustomerListResult early = await _service.ListAsync(reader, this.Request() with { AfterContactId = Guid.CreateVersion7(), AfterAtUnixMs = long.MinValue }).ConfigureAwait(true);
        CustomerListResult late = await _service.ListAsync(reader, this.Request() with { AfterContactId = Guid.CreateVersion7(), AfterAtUnixMs = long.MaxValue }).ConfigureAwait(true);
        Assert.Empty(_store.Lists);
        CustomerListResult start = await _service.ListAsync(reader, this.Request() with { AfterAtUnixMs = long.MaxValue }).ConfigureAwait(true);

        Assert.Equal((OpStatus.Invalid, OpStatus.Invalid, OpStatus.Invalid, OpStatus.Ok), (filter.Status, early.Status, late.Status, start.Status));
        Assert.Null(Assert.Single(_store.Lists).After);
    }

    private CustomerListRequest Request()
        => new(CustomerListFilter.All, Guid.Empty, false, this.InAnHour, Guid.Empty, false, 0, 0);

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

    private async Task SeedAsync()
    {
        await this.SeedMemberAsync(s_member, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
    }
}
