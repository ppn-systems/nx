// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Inbox;

public sealed class InboxFilterServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));
    private static readonly MemberId s_member = new(Guid.Parse("01930000-0000-7000-8000-00000000c101"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000c102"));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryInboxFilterStore _store = new();
    private readonly InboxFilterService _service;

    public InboxFilterServiceTests()
        => _service = new InboxFilterService(_store, new CallerAccessGuard(_identity, new InMemoryOmnichannelStore()));

    [Fact]
    public async Task BothReads_NeedTheReadNode_AndAnActiveCaller()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext none = Context(s_member, Permissions.OmnichannelConversationAssign);
        RequestContext disabled = Context(s_disabled, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.Forbidden, (await _service.ListAsync(none, Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.ListAsync(disabled, Request()).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await _service.CountAsync(none, []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Unauthorized, (await _service.CountAsync(disabled, []).ConfigureAwait(true)).Status);
        Assert.Empty(_store.Lists);
        Assert.Empty(_store.Counts);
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

        _ = await _service.ListAsync(Context(s_member, Permissions.OmnichannelConversationRead), Request() with { Limit = asked }).ConfigureAwait(true);

        Assert.Equal(read, Assert.Single(_store.Lists).Limit);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task OnlyACallerWithTheAssignNode_ReadsPastTheVisibilityMode(bool assigns, bool applied)
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext caller = assigns
            ? Context(s_member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign)
            : Context(s_member, Permissions.OmnichannelConversationRead);
        Guid account = Guid.CreateVersion7();
        _store.Totals = new InboxCounts(3, 2, 1);

        _ = await _service.ListAsync(caller, Request()).ConfigureAwait(true);
        InboxCountsResult counts = await _service.CountAsync(caller, [account]).ConfigureAwait(true);

        Assert.Equal((s_organization, s_member, applied), (_store.Lists[0].Organization, _store.Lists[0].Member, _store.Lists[0].ApplyVisibility));
        Assert.Equal((s_organization, s_member, applied), (_store.Counts[0].Organization, _store.Counts[0].Member, _store.Counts[0].ApplyVisibility));
        Assert.Equal([account], _store.Counts[0].Accounts);
        Assert.Equal((OpStatus.Ok, _store.Totals), (counts.Status, counts.Counts));
    }

    [Fact]
    public async Task EveryFilter_ReachesTheStore_AndWhatIsNotSetAsNone()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        Guid member = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid stage = Guid.CreateVersion7();

        _ = await _service
            .ListAsync(reader, new InboxListRequest(true, true, InboxPhoneFilter.WithPhone, member, false, [tag], [account], 5, 9, stage, Guid.Empty, 77, 0))
            .ConfigureAwait(true);
        _ = await _service.ListAsync(reader, Request() with { Phone = InboxPhoneFilter.WithoutPhone, Unassigned = true }).ConfigureAwait(true);
        _ = await _service.ListAsync(reader, Request()).ConfigureAwait(true);

        InboxFilter all = _store.Lists[0].Filter;
        Assert.Equal(
            (true, true, true, member, false, DateTimeOffset.FromUnixTimeMilliseconds(5), DateTimeOffset.FromUnixTimeMilliseconds(9), stage),
            (all.NotAnswered, all.Unread, all.HasPhone, all.AssigneeMemberId, all.Unassigned, all.LastMessageFrom, all.LastMessageTo, all.StageId));
        Assert.Equal([tag], all.TagIds);
        Assert.Equal([account], all.ChannelAccountIds);
        Assert.Null(_store.Lists[0].After);
        Assert.Equal((false, true), (_store.Lists[1].Filter.HasPhone, _store.Lists[1].Filter.Unassigned));
        InboxFilter none = _store.Lists[2].Filter;
        Assert.Equal(
            (false, false, null, null, false, null, null, null),
            (none.NotAnswered, none.Unread, none.HasPhone, none.AssigneeMemberId, none.Unassigned, none.LastMessageFrom, none.LastMessageTo, none.StageId));
    }

    [Fact]
    public async Task AnImpossibleRequest_IsRefused_WithoutARead()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        Guid id = Guid.CreateVersion7();
        InboxListRequest[] refused =
        [
            Request() with { Phone = (InboxPhoneFilter)9 },
            Request() with { Unassigned = true, AssigneeMemberId = id },
            Request() with { LastMessageFromUnixMs = -1 },
            Request() with { LastMessageToUnixMs = long.MaxValue },
            Request() with { LastMessageFromUnixMs = 10, LastMessageToUnixMs = 9 },
            // The upper bound is left out, so this range holds nothing.
            Request() with { LastMessageFromUnixMs = 9, LastMessageToUnixMs = 9 },
            Request() with { AfterConversationId = id, AfterPosition = long.MaxValue },
            Request() with { AfterConversationId = id, AfterPosition = long.MinValue + 1 },
            // A conversation without a message never waits for a reply.
            Request() with { AfterConversationId = id, AfterPosition = long.MinValue, NotAnswered = true },
        ];

        foreach (InboxListRequest request in refused)
        {
            Assert.Equal(OpStatus.Invalid, (await _service.ListAsync(reader, request).ConfigureAwait(true)).Status);
        }

        Assert.Empty(_store.Lists);
        Assert.Equal(OpStatus.Ok, (await _service.ListAsync(reader, Request() with { LastMessageFromUnixMs = 9, LastMessageToUnixMs = 10 }).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ThePosition_OfTheNextPage_ComesBackAsTheSameInstant()
    {
        await this.SeedAsync().ConfigureAwait(true);
        RequestContext reader = Context(s_member, Permissions.OmnichannelConversationRead);
        Guid last = Guid.CreateVersion7();
        DateTimeOffset at = _time.GetUtcNow().AddTicks(12_340);

        foreach (DateTimeOffset? instant in new DateTimeOffset?[] { at, null })
        {
            _store.Page = new InboxPage([], new InboxCursor(instant, last));
            InboxListResult page = await _service.ListAsync(reader, Request()).ConfigureAwait(true);
            _store.Page = new InboxPage([], null);
            InboxListResult end = await _service
                .ListAsync(reader, Request() with { AfterConversationId = page.NextConversationId, AfterPosition = page.NextPosition })
                .ConfigureAwait(true);

            Assert.Equal(new InboxCursor(instant, last), _store.Lists[^1].After);
            Assert.Equal((Guid.Empty, 0L), (end.NextConversationId, end.NextPosition));
        }
    }

    private static InboxListRequest Request()
        => new(false, false, InboxPhoneFilter.Any, Guid.Empty, false, [], [], 0, 0, Guid.Empty, Guid.Empty, 0, 0);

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
