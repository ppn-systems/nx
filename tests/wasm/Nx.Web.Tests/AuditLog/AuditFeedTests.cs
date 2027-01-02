// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.AuditLog;

/// <summary>The one request of a view, the walk through its pages, stale answers, member search and reconnect of the audit page.</summary>
public sealed class AuditFeedTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone("utc+7", TimeSpan.FromHours(7), "utc+7", "utc+7");
    private static readonly DateTimeOffset s_now = new(2026, 3, 11, 5, 0, 0, TimeSpan.Zero);

    // A server in memory: the entry's position is its age, filtered and keyset-paged by id like the real query.
    private sealed class Log
    {
        private readonly List<AuditEntrySnapshot> _entries = [];

        public Log(params AuditAction[] newestFirst)
            : this(1, newestFirst)
        {
        }

        public Log(int minutesApart, params AuditAction[] newestFirst)
        {
            for (int i = 0; i < newestFirst.Length; i++)
            {
                DateTimeOffset at = s_now.AddMinutes(-i * minutesApart);
                _entries.Add(new AuditEntrySnapshot(
                    Guid.CreateVersion7(at), at.ToUnixTimeMilliseconds(), newestFirst[i], Guid.Empty, string.Empty,
                    AuditTargetKind.None, Guid.Empty, Guid.Empty, string.Empty, string.Empty));
            }
        }

        public IReadOnlyList<AuditEntrySnapshot> All => _entries;

        public Func<AuditLogFilter, AuditLogPage> Answer => filter =>
        {
            AuditEntrySnapshot[] matched = [.. _entries
                .Where(e => filter.Actions.Count == 0 || filter.Actions.Contains(e.Action))
                .OrderByDescending(static e => e.Id)];
            AuditEntrySnapshot[] side = filter.AfterId != Guid.Empty
                ? [.. matched.Where(e => e.Id.CompareTo(filter.AfterId) > 0).Reverse()]
                : [.. matched.Where(e => filter.BeforeId == Guid.Empty || e.Id.CompareTo(filter.BeforeId) < 0)];
            AuditEntrySnapshot[] rows = [.. side.Take(filter.Limit).OrderByDescending(static e => e.Id)];
            return new AuditLogPage(OpStatus.Ok, rows, side.Length > filter.Limit, new PagedTotal(matched.Length, false));
        };
    }

    private static (AuditLogScreen Screen, ISocketSession Client, List<AuditLogFilter> Asked) Create(
        Func<AuditLogFilter, AuditLogPage> answer,
        Func<string, bool>? can = null,
        OrganizationMemberSnapshot[]? members = null,
        TimeProvider? time = null)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        List<AuditLogFilter> asked = [];
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        FakeMemberDirectory.Serve(client.Members, members ?? []);
        _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            AuditLogFilter filter = call.Arg<AuditLogFilter>();
            asked.Add(filter);
            return Task.FromResult(answer(filter));
        });
        AuditLogScreen screen = new(() => client.Compliance, () => client.Members, can ?? (static _ => true), time ?? new FakeTimeProvider(s_now), s_zone);
        return (screen, client, asked);
    }

    private static OrganizationMemberSnapshot Member(string name)
        => new(Guid.CreateVersion7(), name, "x@example.test");

    [Fact]
    public void Detail_OfAStorageLimitChange_ReadsAsSizes()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
        try
        {
            AuditDetailItem item = Assert.Single(AuditDetailReader.Parse("{\"before\":{\"storageLimitBytes\":0},\"after\":{\"storageLimitBytes\":1610612736}}"));

            Assert.True(item.IsKnown);
            // 0 is "no limit" and stays as written.
            Assert.Equal(["0"], item.Before!);
            Assert.Equal(["1,5 GB"], item.Values);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static AuditLogPage Refused(OpStatus status) => new(status, [], false, default);

    private static Guid[] Ids(IEnumerable<AuditEntrySnapshot> entries) => [.. entries.Select(static e => e.Id)];

    private static Guid[] Ids(AuditLogScreen screen) => [.. screen.Rows.Select(static r => r.Entry.Id)];

    [Fact]
    public async Task Question_IsOneRequestWithAllItsActions()
    {
        Log log = new(AuditAction.SignInLockedOut, AuditAction.MemberDisabled, AuditAction.PasswordSignInFailed);
        (AuditLogScreen screen, _, List<AuditLogFilter> asked) = Create(log.Answer);

        await screen.ShowAsync("audit?question=signins");

        Assert.Equal(AuditQuery.ActionsOf(AuditQuestion.SignIns), Assert.Single(asked).Actions);
        Assert.Equal([log.All[0].Id, log.All[2].Id], Ids(screen));
        Assert.Equal(new PagedTotal(2, false), screen.Total);
    }

    [Fact]
    public async Task OlderAndNewer_WalkThePages_WithoutGapOrRepeat()
    {
        Log log = new([.. Enumerable.Repeat(AuditAction.MemberDisabled, 120)]);
        (AuditLogScreen screen, _, List<AuditLogFilter> asked) = Create(log.Answer);
        await screen.ShowAsync("audit");
        Assert.Equal((false, true), (screen.HasNewer, screen.HasOlder));

        await screen.ShowAsync(screen.Older.ToAddress(screen.Today));
        Assert.Equal(Ids(log.All.Skip(50).Take(50)), Ids(screen));
        Assert.Equal((true, true), (screen.HasNewer, screen.HasOlder));
        Assert.Equal(new PagedTotal(120, false), screen.Total);

        await screen.ShowAsync(screen.Older.ToAddress(screen.Today));
        Assert.Equal(Ids(log.All.Skip(100)), Ids(screen));
        Assert.Equal((true, false), (screen.HasNewer, screen.HasOlder));

        await screen.ShowAsync(screen.Newer.ToAddress(screen.Today));
        Assert.Equal(Ids(log.All.Skip(50).Take(50)), Ids(screen));
        asked.Clear();
        await screen.ShowAsync(screen.Newer.ToAddress(screen.Today));

        Assert.Equal(Ids(log.All.Take(50)), Ids(screen));
        Assert.Equal((false, true), (screen.HasNewer, screen.HasOlder));
        Assert.False(screen.LeftPlace);
        _ = Assert.Single(asked);
    }

    [Theory]
    [InlineData("after", 30)]
    [InlineData("after", 0)]
    [InlineData("before", 59)]
    public async Task PlaceWithNothingOrAShortNewestPage_BecomesTheNewestPage(string side, int index)
    {
        Log log = new([.. Enumerable.Repeat(AuditAction.MemberDisabled, 60)]);
        (AuditLogScreen screen, _, _) = Create(log.Answer);

        await screen.ShowAsync($"audit?{side}={log.All[index].Id:D}");

        Assert.True(screen.LeftPlace);
        Assert.Equal("audit", screen.Query.ToAddress(screen.Today));
        Assert.Equal(Ids(log.All.Take(50)), Ids(screen));
        Assert.False(screen.HasNewer);
    }

    [Fact]
    public async Task FailedMove_KeepsTheShownRows_AndReloadAsksForThePlaceAgain()
    {
        Log log = new([.. Enumerable.Repeat(AuditAction.MemberDisabled, 60)]);
        bool fail = false;
        (AuditLogScreen screen, _, _) = Create(f => fail ? throw new InvalidOperationException("dropped") : log.Answer(f));
        await screen.ShowAsync("audit");

        fail = true;
        await screen.ShowAsync(screen.Older.ToAddress(screen.Today));

        Assert.Equal(ScreenErrors.Network, screen.ErrorKey);
        Assert.Equal(Ids(log.All.Take(50)), Ids(screen));

        fail = false;
        await screen.ReloadAsync();

        Assert.Null(screen.ErrorKey);
        Assert.Equal(Ids(log.All.Skip(50)), Ids(screen));
    }

    [Fact]
    public async Task ChangeOfFilter_ShowsNoRowOfTheOldOne_EvenWhenItFails()
    {
        Log log = new(AuditAction.MemberDisabled);
        bool fail = false;
        (AuditLogScreen screen, _, _) = Create(f => fail ? Refused(OpStatus.RateLimited) : log.Answer(f));
        await screen.ShowAsync("audit");

        fail = true;
        await screen.ShowAsync("audit?question=signins");

        Assert.Equal("Error_RateLimited", screen.ErrorKey);
        Assert.Empty(screen.Rows);
        Assert.Equal(default, screen.Total);
    }

    [Theory]
    [InlineData(OpStatus.Ok)]
    [InlineData(OpStatus.Forbidden)]
    public async Task AnswerForReplacedFilters_ChangesNothing(OpStatus late)
    {
        Log log = new(AuditAction.MemberDisabled);
        TaskCompletionSource<AuditLogPage> slow = new();
        (AuditLogScreen screen, ISocketSession client, _) = Create(log.Answer);
        _ = client.Compliance.ReadAuditLogAsync(Arg.Is<AuditLogFilter>(f => f.Actions.Count > 0), Arg.Any<CancellationToken>())
            .Returns(slow.Task);

        Task old = screen.ShowAsync("audit?question=signins");
        Assert.True(screen.IsLoading);
        await screen.ShowAsync("audit");
        slow.SetResult(Refused(late));
        await old.ConfigureAwait(true);

        Assert.Null(screen.ErrorKey);
        _ = Assert.Single(screen.Rows);
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task WithoutAuditRead_NothingIsAsked()
    {
        (AuditLogScreen screen, ISocketSession client, List<AuditLogFilter> asked) = Create(
            new Log().Answer, static node => node != AdminPermissions.AuditRead);

        await screen.ShowAsync("audit");
        await screen.ReloadAsync();

        Assert.Empty(asked);
        Assert.Equal(0, FakeMemberDirectory.Searches(client.Members));
    }

    [Fact]
    public async Task WithoutMemberRead_NoPeopleSearch_AndNoDirectoryRequest()
    {
        (AuditLogScreen screen, ISocketSession client, _) = Create(
            new Log(AuditAction.MemberDisabled).Answer, static node => node != AdminPermissions.MemberRead);

        await screen.ShowAsync("audit");

        Assert.False(screen.CanPickPeople);
        Assert.False(screen.MembersFailed);
        _ = Assert.Single(screen.Rows);
        Assert.Equal(0, FakeMemberDirectory.Searches(client.Members));
    }

    [Fact]
    public async Task AdministrativeListFailed_LogStillShows()
    {
        (AuditLogScreen screen, ISocketSession client, _) = Create(new Log(AuditAction.MemberDisabled).Answer);
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Unavailable, (IReadOnlyList<AdminMemberSnapshot>)[])));

        await screen.ShowAsync("audit");

        Assert.False(screen.CanPickPeople);
        Assert.True(screen.MembersFailed);
        _ = Assert.Single(screen.Rows);
    }

    [Fact]
    public async Task PeopleSearch_HasLockedMembers_WhenTheAdministrativeListIsAllowed()
    {
        Guid locked = Guid.CreateVersion7();
        (AuditLogScreen screen, ISocketSession client, _) = Create(new Log().Answer);
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((
            OpStatus.Ok,
            (IReadOnlyList<AdminMemberSnapshot>)[new AdminMemberSnapshot(locked, "Lê Văn Khoá", "k@example.test", MemberStatus.Disabled, false, [], 0, 0, 0)])));

        await screen.ShowAsync("audit");

        screen.TargetPicker.Search("khoa");
        Assert.Equal(locked, Assert.Single(screen.TargetPicker.Matches).MemberId);
        Assert.Equal(0, FakeMemberDirectory.Searches(client.Members));
    }

    [Fact]
    public async Task Reload_AsksOnlyForTheShownPlace_AndTheDirectoryOnce()
    {
        Log log = new([.. Enumerable.Repeat(AuditAction.MemberDisabled, 120)]);
        (AuditLogScreen screen, ISocketSession client, List<AuditLogFilter> asked) = Create(log.Answer);
        await screen.ShowAsync("audit?action=13");
        await screen.ShowAsync(screen.Older.ToAddress(screen.Today));
        asked.Clear();

        await screen.ReloadAsync();

        AuditLogFilter only = Assert.Single(asked);
        Assert.Equal([AuditAction.MemberDisabled], only.Actions);
        Assert.Equal(log.All[49].Id, only.BeforeId);
        Assert.Equal(50, screen.Rows.Count);
        _ = await client.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal(0, FakeMemberDirectory.Searches(client.Members));
    }

    [Fact]
    public async Task PastMidnight_TheDefaultViewRollsOn_AndChosenDaysStay()
    {
        FakeTimeProvider time = new(s_now);
        (AuditLogScreen screen, _, List<AuditLogFilter> asked) = Create(new Log().Answer, time: time);
        await screen.ShowAsync("audit");

        time.Advance(TimeSpan.FromDays(1));

        Assert.Equal(AuditQuery.Default(new DateOnly(2026, 3, 12)), screen.Query);
        asked.Clear();
        await screen.ReloadAsync();
        Assert.Equal(new DateTimeOffset(2026, 3, 13, 0, 0, 0, TimeSpan.FromHours(7)).ToUnixTimeMilliseconds(), Assert.Single(asked).ToUnixMs);
        Assert.Equal("audit", screen.Query.ToAddress(screen.Today));

        await screen.ShowAsync("audit?from=2026-03-06&to=2026-03-12");
        time.Advance(TimeSpan.FromDays(1));
        asked.Clear();
        await screen.ReloadAsync();
        Assert.Equal(new DateTimeOffset(2026, 3, 13, 0, 0, 0, TimeSpan.FromHours(7)).ToUnixTimeMilliseconds(), Assert.Single(asked).ToUnixMs);
        Assert.Equal(new DateOnly(2026, 3, 12), screen.Query.To);
    }

    [Fact]
    public async Task PeopleSearch_IgnoresAccents_AndIsBounded()
    {
        OrganizationMemberSnapshot dang = Member("Đặng Thị Hồng");
        OrganizationMemberSnapshot[] members = [dang, .. Enumerable.Range(1, 11).Select(static i => Member("Trần " + i))];
        (AuditLogScreen screen, ISocketSession client, _) = Create(new Log().Answer);
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((
            OpStatus.Ok,
            (IReadOnlyList<AdminMemberSnapshot>)[.. members.Select(static m => new AdminMemberSnapshot(m.MemberId, m.DisplayName, m.Email, MemberStatus.Active, false, [], 0, 0, 0))])));
        await screen.ShowAsync("audit");

        screen.ActorPicker.Search("dang thi hong");
        Assert.Equal(dang.MemberId, Assert.Single(screen.ActorPicker.Matches).MemberId);
        screen.ActorPicker.Search("tran");
        Assert.Equal(AuditPersonPicker.MaxMatches, screen.ActorPicker.Matches.Count);
        Assert.Equal(3, screen.ActorPicker.MoreCount);
        screen.ActorPicker.Search("zz");
        Assert.True(screen.ActorPicker.NothingFound);
        screen.ActorPicker.Search("  ");
        Assert.Empty(screen.ActorPicker.Matches);
        Assert.False(screen.ActorPicker.NothingFound);
        Assert.Equal("Đặng Thị Hồng", screen.NameOf(dang.MemberId));
    }

    [Fact]
    public async Task Days_GroupByTheBrowsersDay()
    {
        // s_now is 12:00 in UTC+7: entry 12 hours back is the first of the day, 13 hours back is the day before.
        Log log = new(60, [.. Enumerable.Repeat(AuditAction.MemberDisabled, 14)]);
        (AuditLogScreen screen, _, _) = Create(log.Answer);

        await screen.ShowAsync("audit");

        IReadOnlyList<AuditDay> days = screen.Days();
        Assert.Equal([new DateOnly(2026, 3, 11), new DateOnly(2026, 3, 10)], days.Select(static d => d.Date));
        Assert.Equal([13, 1], days.Select(static d => d.Rows.Count));
    }

    [Fact]
    public void Sentence_NamesTheRoleCode_WhenNoMemberIsAffected()
    {
        AuditEntrySnapshot entry = new(
            Guid.CreateVersion7(), 0, AuditAction.CustomRoleDeleted, Guid.Empty, string.Empty, AuditTargetKind.None, Guid.Empty, Guid.Empty, string.Empty,
            "{\"slug\":\"support-lead\"}");

        Assert.Equal("support-lead", new AuditRow(entry).TargetText);
        Assert.Equal("An", new AuditRow(entry with { TargetDisplayName = "An" }).TargetText);
        Assert.Empty(new AuditRow(entry with { Detail = string.Empty }).TargetText);
    }

    [Fact]
    public void Question_AndAction_ReplaceEachOther()
    {
        (AuditLogScreen screen, _, _) = Create(new Log().Answer);

        Assert.Equal(AuditQuestion.Roles, screen.WithQuestion(AuditQuestion.Roles).Question);
        Assert.Equal(AuditAction.MemberDisabled, screen.WithAction("13").Action);
        Assert.Equal(AuditAction.None, screen.WithAction(string.Empty).Action);
    }

    [Theory]
    [InlineData(AuditAction.PasswordSignInFailed, AuditCategory.Security)]
    [InlineData(AuditAction.MemberRolesUpdated, AuditCategory.Access)]
    [InlineData(AuditAction.MemberErased, AuditCategory.Data)]
    [InlineData(AuditAction.ChatOverseeRoomRead, AuditCategory.Data)]
    [InlineData(AuditAction.PasswordSignInSucceeded, AuditCategory.RoutineSecurity)]
    [InlineData(AuditAction.OrganizationUnitCreated, AuditCategory.Access)]
    [InlineData(AuditAction.FriendRequestStarted, AuditCategory.Data)]
    [InlineData(AuditAction.ChatReceiptsEnabled, AuditCategory.None)]
    [InlineData((AuditAction)200, AuditCategory.None)]
    public void Category_MarksSecurityAccessAndData(AuditAction action, AuditCategory category)
        => Assert.Equal(category, AuditText.CategoryOf(action));

    [Fact]
    public void Detail_BeforeAndAfter_ArePaired()
    {
        AuditDetailItem[] items = AuditDetailReader.Parse("{\"before\":{\"priority\":1,\"slug\":\"a\"},\"after\":{\"priority\":5,\"roles\":[\"b\"]}}");

        Assert.Equal(["priority", "roles", "slug"], items.Select(static i => i.Key));
        Assert.Equal(["1"], items[0].Before!);
        Assert.Equal(["5"], items[0].Values);
        Assert.Empty(items[1].Before!);
        Assert.Empty(items[2].Values);

        AuditDetailItem single = Assert.Single(AuditDetailReader.Parse("{\"before\":1,\"after\":2}"));
        Assert.Equal(["1"], single.Before!);
        Assert.Equal(["2"], single.Values);
        Assert.Null(Assert.Single(AuditDetailReader.Parse("{\"after\":2}")).Before);
    }

    [Theory]
    [InlineData(AuditAction.PasswordSignInFailed, "failure", "3", "Login_Error_InvalidCredentials")]
    [InlineData(AuditAction.OrganizationUnitCreated, "kind", "1", "UnitKind_Class")]
    [InlineData(AuditAction.DataSubjectErasureRequested, "kind", "2", "Dsr_Kind_MemberErasure")]
    [InlineData(AuditAction.DataSubjectExportRequested, "kind", "6", "Dsr_Kind_ContactExport")]
    [InlineData(AuditAction.PasswordSignInFailed, "failure", "99", null)]
    [InlineData(AuditAction.CustomRoleUpserted, "priority", "1", null)]
    public void Detail_Codes_HaveWords(AuditAction action, string key, string value, string? expected)
        => Assert.Equal(expected, AuditText.ValueKey(action, key, value));
}
