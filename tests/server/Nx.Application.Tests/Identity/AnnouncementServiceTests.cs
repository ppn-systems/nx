// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity;

public sealed class AnnouncementServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly OrganizationId s_otherOrganization = OrganizationId.NewVersion7();

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly Notifier _realtime = new();
    private readonly AnnouncementService _service;
    private readonly RequestContext _admin = Context(s_organization, Permissions.OrganizationAnnouncementManage);
    private readonly RequestContext _member = Context(s_organization, Permissions.ChatMessagePost);

    public AnnouncementServiceTests() => _service = new AnnouncementService(new InMemoryAnnouncementStore(), _realtime, _time);

    [Theory]
    [InlineData("", "text", 0, 1)]
    [InlineData("   ", "text", 0, 1)]
    [InlineData("title\u0007", "text", 0, 1)]
    [InlineData("title", "text", 2, 1)]
    [InlineData("title", "text", 0, 91 * 24)]
    public async Task Create_WhatTheRulesRefuse_IsInvalid(string title, string body, int startHours, int endHours)
        => Assert.Equal(OpStatus.Invalid, await _service.CreateAsync(_admin, Input(startHours, endHours, title, body)).ConfigureAwait(true));

    [Fact]
    public async Task Create_HoldsTheLengthLimitsExactly()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(0, 90 * 24, new string('a', 120), new string('b', 2000))).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.CreateAsync(_admin, Input(0, 1, new string('a', 121))).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.CreateAsync(_admin, Input(0, 1, "t", new string('b', 2001))).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.CreateAsync(_admin, Input(0, -1)).ConfigureAwait(true));
    }

    [Fact]
    public async Task Create_TheSixthAtOnce_IsRefused_ButOneForLaterIsNot()
    {
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(0, 24)).ConfigureAwait(true));
        }

        Assert.Equal(OpStatus.Conflict, await _service.CreateAsync(_admin, Input(1, 2)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(24, 48)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(Context(s_otherOrganization, Permissions.OrganizationAnnouncementManage), Input(0, 24)).ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutThePermission_NothingIsWrittenOrListed_ButEveryMemberReads()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(0, 24)).ConfigureAwait(true));
        Guid id = (await this.MineAsync(_member).ConfigureAwait(true))[0].Id;

        Assert.Equal(OpStatus.Forbidden, await _service.CreateAsync(_member, Input(0, 24)).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.UpdateAsync(_member, id, Input(0, 24), 1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.EndAsync(_member, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.WithdrawAsync(_member, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await _service.ListAsync(_member, 0, Guid.Empty).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, await _service.DismissAsync(_member, id).ConfigureAwait(true));
        Assert.True((await this.MineAsync(_member).ConfigureAwait(true))[0].Dismissed);
        Assert.False((await this.MineAsync(_admin).ConfigureAwait(true))[0].Dismissed);
    }

    [Fact]
    public async Task AStartAndAnEnd_ReachedLater_ArePublishedOnce()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(1, 2)).ConfigureAwait(true));
        Assert.Equal(0, _realtime.Published);
        Assert.Empty(await this.MineAsync(_member).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromHours(1));
        await _service.ProcessDueAsync(s_organization).ConfigureAwait(true);
        await _service.ProcessDueAsync(s_organization).ConfigureAwait(true);
        Assert.Equal(1, _realtime.Published);
        _ = Assert.Single(await this.MineAsync(_member).ConfigureAwait(true));

        _time.Advance(TimeSpan.FromHours(1));
        await _service.ProcessDueAsync(s_organization).ConfigureAwait(true);
        Assert.Equal(2, _realtime.Published);
        Assert.Empty(await this.MineAsync(_member).ConfigureAwait(true));
    }

    [Fact]
    public async Task AWithdrawnOne_CannotBeCorrected_AndLeavesEverybodysList()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(1, 2)).ConfigureAwait(true));
        Guid id = (await _service.ListAsync(_admin, 0, Guid.Empty).ConfigureAwait(true)).Page!.Announcements[0].Id;

        Assert.Equal(OpStatus.Ok, await _service.WithdrawAsync(_admin, id).ConfigureAwait(true));

        Assert.Equal(OpStatus.Stale, await _service.UpdateAsync(_admin, id, Input(1, 2), s_now.ToUnixTimeMilliseconds()).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await _service.UpdateAsync(_admin, Guid.CreateVersion7(), Input(1, 2), 1).ConfigureAwait(true));
        Assert.Equal(1, _realtime.Published);
    }

    [Fact]
    public async Task Closing_TellsOnlyThatMembersOwnDevices_AndOnlyTheFirstTime()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(0, 24)).ConfigureAwait(true));
        Guid id = (await this.MineAsync(_member).ConfigureAwait(true))[0].Id;
        int toEverybody = _realtime.Published;

        Assert.Equal(OpStatus.Ok, await _service.DismissAsync(_member, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.DismissAsync(_member, id).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await _service.DismissAsync(_member, Guid.CreateVersion7()).ConfigureAwait(true));

        Assert.Equal([(_member.OrganizationId, _member.MemberId)], _realtime.ToMembers);
        Assert.Equal(toEverybody, _realtime.Published);
    }

    [Fact]
    public async Task ACorrectionOfAnOlderVersion_IsStale_AndChangesNothing()
    {
        Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(1, 2)).ConfigureAwait(true));
        ManagedAnnouncement read = (await _service.ListAsync(_admin, 0, Guid.Empty).ConfigureAwait(true)).Page!.Announcements[0];
        long seen = read.UpdatedAt.ToUnixTimeMilliseconds();

        Assert.Equal(OpStatus.Ok, await _service.UpdateAsync(_admin, read.Id, Input(1, 2, "first"), seen).ConfigureAwait(true));
        Assert.Equal(OpStatus.Stale, await _service.UpdateAsync(_admin, read.Id, Input(1, 2, "second"), seen).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.UpdateAsync(_admin, read.Id, Input(1, 2), 0).ConfigureAwait(true));

        Assert.Equal("first", (await _service.ListAsync(_admin, 0, Guid.Empty).ConfigureAwait(true)).Page!.Announcements[0].Content.Title);
    }

    [Fact]
    public async Task List_GivesPagesOfFifty_AndSaysThereIsMore()
    {
        for (int i = 0; i <= AnnouncementService.PageSize; i++)
        {
            Assert.Equal(OpStatus.Ok, await _service.CreateAsync(_admin, Input(i * 2, (i * 2) + 1)).ConfigureAwait(true));
        }

        ManagedAnnouncementView first = View((await _service.ListAsync(_admin, 0, Guid.Empty).ConfigureAwait(true)).Page!);
        ManagedAnnouncementView second = View((await _service.ListAsync(_admin, first.LastEndsAtUnixMs, first.LastId).ConfigureAwait(true)).Page!);

        Assert.Equal((AnnouncementService.PageSize, true), (first.Count, first.HasMore));
        Assert.Equal((1, false), (second.Count, second.HasMore));
        Assert.Equal(OpStatus.Invalid, (await _service.ListAsync(_admin, -1, Guid.Empty).ConfigureAwait(true)).Status);
    }

    private static ManagedAnnouncementView View(Nx.Abstractions.Identity.ManagedAnnouncementPage page)
        => new(page.Announcements.Count, page.HasMore, page.Announcements[^1].Content.EndsAt.ToUnixTimeMilliseconds(), page.Announcements[^1].Id);

    private async Task<IReadOnlyList<MemberAnnouncement>> MineAsync(RequestContext context)
        => (await _service.ListMineAsync(context).ConfigureAwait(false)).Announcements;

    private static Nx.Abstractions.Identity.AnnouncementInput Input(int startHours, int endHours, string title = "Title", string body = "Body")
        => new(title, body, AnnouncementLevel.Normal, s_now.AddHours(startHours).ToUnixTimeMilliseconds(), s_now.AddHours(endHours).ToUnixTimeMilliseconds());

    private static RequestContext Context(OrganizationId organization, params string[] permissions)
        => new()
        {
            OrganizationId = organization,
            MemberId = MemberId.NewVersion7(),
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

    private readonly record struct ManagedAnnouncementView(int Count, bool HasMore, long LastEndsAtUnixMs, Guid LastId);

    private sealed class Notifier : IAnnouncementRealtimeNotifier
    {
        public int Published { get; private set; }

        public Task PublishAnnouncementsChangedAsync(OrganizationId organizationId, CancellationToken ct = default)
        {
            this.Published++;
            return Task.CompletedTask;
        }

        public List<(OrganizationId Organization, MemberId Member)> ToMembers { get; } = [];

        public Task PublishAnnouncementsChangedToMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            this.ToMembers.Add((organizationId, memberId));
            return Task.CompletedTask;
        }
    }
}
