// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.StaffRecords;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.StaffRecords;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Customers;
using Nx.Socket.Storage;
using Nx.Web.Tests.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm.Reports;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Screens;

/// <summary>The overview: a verdict that never claims more than was checked, the customers of this moment, and one block per right.</summary>
public sealed class OverviewScreenTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task Reminders_AreLinesOfTheVerdict_AndTheMissingTermOneOnlyForWhoDecides(bool admin, bool manages, bool told)
    {
        Fixture fixture = new(manages
            ? [AdminPermissions.StaffRecordRead, AdminPermissions.StaffRecordManage]
            : [AdminPermissions.StaffRecordRead])
        { IsAdmin = admin };
        fixture.SetReminders(
            StaffReminderSilence.NoTerm,
            new StaffReminderTally(StaffReminderKind.Contract, 2, 1, 0),
            new StaffReminderTally(StaffReminderKind.Paper, 0, 0, 3));

        await fixture.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Attention, fixture.Screen.Verdict);
        Assert.Equal(
            told ? [("Overview_Item_Contracts", "2"), ("Overview_Item_NoTerm", "1")] : [("Overview_Item_Contracts", "2")],
            fixture.Screen.Attention.Select(static i => (i.TextKey, i.Count.Text)));
        Assert.All(fixture.Screen.Attention, static i => Assert.Equal("staff-reminders", i.Href));
    }

    [Fact]
    public async Task Reminders_NotCheckedIsNotInOrder_AndALegalHoldIsNoLine()
    {
        Fixture fixture = new(AdminPermissions.StaffRecordRead);
        fixture.SetReminders(StaffReminderSilence.LegalHold);
        await fixture.Screen.LoadAsync().ConfigureAwait(true);
        Assert.Equal((OverviewVerdict.InOrder, "Overview_InOrder_System"), (fixture.Screen.Verdict, fixture.Screen.InOrderKey));

        TaskCompletionSource<(OpStatus, StaffReminderSummary?)> late = new();
        _ = fixture.Session.StaffRecords.CountRemindersAsync(Arg.Any<CancellationToken>()).Returns(late.Task);
        fixture.Offline = true;
        await fixture.Reminders.SyncAsync().ConfigureAwait(true);
        fixture.Offline = false;
        Task loading = fixture.Screen.LoadAsync();
        Assert.Equal(OverviewVerdict.Checking, fixture.Screen.Verdict);

        late.SetResult((OpStatus.Unavailable, null));
        await loading.ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.Incomplete, fixture.Screen.Verdict);
        Assert.True(fixture.Screen.CanRetryVerdict);

        fixture.SetReminders();
        await fixture.Screen.RetryVerdictAsync().ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.InOrder, fixture.Screen.Verdict);
    }

    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private sealed class Fixture
    {
        public Fixture(params string[] permissions)
        {
            PermissionSet set = new(permissions.Length == 0 ? ["*", AdminPermissions.EraseMember] : permissions);
            this.Time = new FakeTimeProvider(s_now);
            bool can(string node) => !this.Revoked.Contains(node) && set.Has(node);
            this.Channels = new ChannelAccountsScreen(() => this.Disconnected ? null : this.Replacement ?? this.Omni, can, this.Time);
            this.Screen = new OverviewScreen(() => this.Offline ? null : this.Session.Compliance, () => this.Offline ? null : this.Session.Members, () => this.Offline ? null : this.Session.Storage, () => this.Offline ? null : this.Session.CareReports, this.Channels, this.Reminders = new StaffReminderWatch(() => this.Offline ? null : this.Session.StaffRecords, can, () => this.IsAdmin, this.Time), can, this.Time);
            this.SetAccounts();
            this.SetMembers();
            this.SetRequests();
            this.SetStorage(0, 0);
            this.SetReminders();
            this.SetCare(new CareReportOutcome(OpStatus.Ok, Report()));
            _ = this.Session.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(this.Audit(call.Arg<AuditLogFilter>())));
        }

        public ISocketSession Session { get; } = Substitute.For<ISocketSession>();

        public IChannelAccountSocketClient Omni { get; } = Substitute.For<IChannelAccountSocketClient>();

        public FakeTimeProvider Time { get; }

        public ChannelAccountsScreen Channels { get; }

        public OverviewScreen Screen { get; }

        public StaffReminderWatch Reminders { get; }

        public bool IsAdmin { get; set; } = true;

        public void SetReminders(StaffReminderSilence silence = StaffReminderSilence.None, params StaffReminderTally[] kinds)
            => _ = this.Session.StaffRecords.CountRemindersAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((OpStatus.Ok, (StaffReminderSummary?)new StaffReminderSummary(silence, kinds))));

        public bool Offline { get; set; }

        public bool Disconnected { get; set; }

        public IChannelAccountSocketClient? Replacement { get; set; }

        public HashSet<string> Revoked { get; } = [];

        public Func<AuditLogFilter, AuditLogPage> Audit { get; set; } = static _ => Page([]);

        public void SetAccounts(params ChannelAccountState[] states)
            => _ = this.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListChannelAccountsOutcome(
                OpStatus.Ok,
                [.. states.Select(static state => ChannelTestSupport.Account("Nx", state))],
                true)));

        public void SetMembers(params AdminMemberSnapshot[] members)
            => _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)members)));

        public void SetCare(CareReportOutcome outcome)
            => _ = this.Session.CareReports.GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(outcome));

        public void SetStorage(long used, long limit)
            => _ = this.Session.Storage.GetStorageLevelAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new StorageLevelSnapshot(OpStatus.Ok, limit, used)));

        public void SetRequests(params DataSubjectRequestSnapshot[] requests)
            => _ = this.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)requests)));
    }

    private static AuditLogPage Page(IReadOnlyList<AuditEntrySnapshot> entries, bool hasMore = false)
        => new(OpStatus.Ok, entries, hasMore, new PagedTotal(entries.Count, false));

    private static CareReportSnapshot Report(int open = 0, int unassigned = 0, int waiting = 0, long longestSince = 0)
        => new(open, unassigned, waiting, longestSince, new CareFiguresSnapshot(0, 0, 0, 0, 0, 0, 0, 0, 0), [], [], false);

    private static AdminMemberSnapshot Member(MemberStatus status, bool mustChange = false, long lastSeen = 5, int sessions = 0)
        => new(Guid.CreateVersion7(), "An", "an@example.test", status, mustChange, [], lastSeen, 1, sessions);

    private static DataSubjectRequestSnapshot Request(DataSubjectRequestStatus status, bool overdue = false)
        => new(Guid.CreateVersion7(), DataSubjectRequestKind.Export, status, Guid.CreateVersion7(), 1, 2, 3, 0, overdue);

    private static AuditEntrySnapshot Entry(AuditAction action, TimeSpan age)
        => new(Guid.CreateVersion7(), (s_now - age).ToUnixTimeMilliseconds(), action, Guid.CreateVersion7(), "Owner", AuditTargetKind.Member, Guid.CreateVersion7(), Guid.CreateVersion7(), "An", string.Empty);

    private static IReadOnlyList<AuditEntrySnapshot> Entries(int count, AuditAction action, TimeSpan age)
        => [.. Enumerable.Range(0, count).Select(_ => Entry(action, age))];

    [Fact]
    public async Task Load_NothingWrong_SaysEverythingIsInOrder()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        f.SetRequests(Request(DataSubjectRequestStatus.Completed), Request(DataSubjectRequestStatus.Queued));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        Assert.Empty(f.Screen.Attention);
        Assert.Equal(new ChannelFigures(1, 0, 0, 0), f.Screen.ChannelFigures);
        Assert.Equal(1, f.Screen.Requests.Data!.Pending.Value);
    }

    [Fact]
    public async Task Attention_ListsEveryProblem_MostUrgentFirst_WithItsPage()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.NeedsRelogin, ChannelAccountState.Degraded, ChannelAccountState.Disabled);
        f.SetRequests(
            Request(DataSubjectRequestStatus.Failed),
            Request(DataSubjectRequestStatus.Blocked),
            Request(DataSubjectRequestStatus.Blocked),
            Request(DataSubjectRequestStatus.Running, overdue: true));
        f.Audit = filter => filter.Actions.Contains(AuditAction.SignInLockedOut)
            ? Page([Entry(AuditAction.SignInLockedOut, TimeSpan.FromHours(23))])
            : Page([]);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Attention, f.Screen.Verdict);
        Assert.Equal(
            [
                ("Overview_Item_Relogin", "1", "channels"),
                ("Overview_Item_Overdue", "1", "data-requests"),
                ("Overview_Item_Failed", "1", "data-requests"),
                ("Overview_Item_Blocked", "2", "data-requests"),
                ("Overview_Item_Lockouts", "1", "audit"),
            ],
            f.Screen.Attention.Select(static i => (i.TextKey, i.Count.Text, i.Href)));
    }

    [Fact]
    public async Task Load_NoChannelAtAll_SaysSo_AndNeverThatAllIsWell()
    {
        Fixture f = new();

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.NoChannel, f.Screen.Verdict);
    }

    [Fact]
    public async Task Attention_MarksWhatIsBroken_ApartFromWhatOnlyWaits()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.NeedsRelogin);
        f.SetRequests(Request(DataSubjectRequestStatus.Failed), Request(DataSubjectRequestStatus.Blocked));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(
            [("Overview_Item_Relogin", true), ("Overview_Item_Failed", true), ("Overview_Item_Blocked", false)],
            f.Screen.Attention.Select(static i => (i.TextKey, i.IsBroken)));
    }

    [Theory]
    [InlineData(79, 100, null)]
    [InlineData(80, 100, "80")]
    [InlineData(120, 100, "120")]
    [InlineData(500, 0, null)]
    public async Task Storage_IsListedFromEightyPercentOfTheLimit(long used, long limit, string? percent)
    {
        Fixture f = new();
        f.SetStorage(used, limit);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(
            percent is null ? [] : [("Overview_Item_Storage", percent, "storage")],
            f.Screen.Attention.Select(static i => (i.TextKey, i.Count.Text, i.Href)));
    }

    [Fact]
    public async Task SignIns_AskTheServerToCountTheLockoutsOfADay()
    {
        List<AuditLogFilter> filters = [];
        Fixture f = new()
        {
            Audit = filter =>
            {
                filters.Add(filter);
                return new AuditLogPage(OpStatus.Ok, Entries(1, AuditAction.SignInLockedOut, TimeSpan.FromHours(1)), true, new PagedTotal(1000, true));
            },
        };

        await f.Screen.SignIns.LoadAsync().ConfigureAwait(true);

        Assert.Equal("1000+", f.Screen.SignIns.Data!.LockoutsLastDay.Text);
        AuditLogFilter asked = Assert.Single(filters);
        Assert.Equal([AuditAction.SignInLockedOut], asked.Actions);
        Assert.Equal((s_now.AddDays(-1).ToUnixTimeMilliseconds(), 1), (asked.FromUnixMs, asked.Limit));
    }

    [Fact]
    public async Task Members_CountByStatus_AndNotYetIn()
    {
        Fixture f = new();
        f.SetMembers(
            Member(MemberStatus.Active, sessions: 2),
            Member(MemberStatus.Active, mustChange: true, sessions: 1),
            Member(MemberStatus.Invited, lastSeen: 0),
            Member(MemberStatus.Disabled, mustChange: true, lastSeen: 0));

        await f.Screen.Members.LoadAsync().ConfigureAwait(true);

        MemberFigures figures = f.Screen.Members.Data!;
        Assert.Equal(("2", "1", "1", "2"), (figures.Active.Text, figures.Invited.Text, figures.Disabled.Text, figures.NotYetIn.Text));
    }

    [Fact]
    public async Task Requests_MorePagesThanTheBound_ReadAtLeast_AndACappedZeroIsADash()
    {
        Fixture f = new();
        f.SetRequests([.. Enumerable.Range(0, 100).Select(_ => Request(DataSubjectRequestStatus.Queued))]);

        await f.Screen.Requests.LoadAsync().ConfigureAwait(true);

        // The stub answers every page with the same full one, so the bound is reached.
        Assert.Equal("500+", f.Screen.Requests.Data!.Pending.Text);
        Assert.Equal("—", f.Screen.Requests.Data.Failed.Text);
        Assert.True(f.Screen.Requests.Data.OlderNotChecked);
        _ = f.Session.Compliance.Received(5).ListDataSubjectRequestsAsync(100, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Activity_KeepsTheThreeNewestAdministrativeActions_ReadingOlderPagesPastSignIns()
    {
        Fixture f = new();
        IReadOnlyList<AuditEntrySnapshot> first =
            [.. Entries(99, AuditAction.PasswordSignInSucceeded, TimeSpan.Zero), .. Entries(1, AuditAction.MemberDisabled, TimeSpan.Zero)];
        IReadOnlyList<AuditEntrySnapshot> second = Entries(20, AuditAction.MemberEnabled, TimeSpan.FromDays(1));
        f.Audit = filter => filter.Actions.Count > 0 ? Page([])
            : filter.BeforeId == Guid.Empty ? Page(first, true)
            : filter.BeforeId == first[^1].Id ? Page(second, true)
            : new AuditLogPage(OpStatus.Invalid, [], false, default);

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(
            first.Skip(99).Concat(second.Take(2)).Select(static e => e.Id),
            f.Screen.Activity.Data!.Rows.Select(static r => r.Entry.Id));
    }

    [Fact]
    public async Task Activity_LeavesOutOwnSignOuts_AndKeepsAnAdministratorEndingASession()
    {
        AuditEntrySnapshot own = Entry(AuditAction.SessionRevoked, TimeSpan.Zero);
        own = own with { TargetMemberId = own.ActorMemberId };
        AuditEntrySnapshot other = Entry(AuditAction.SessionRevoked, TimeSpan.Zero);
        Fixture f = new()
        {
            Audit = _ => Page([own, other]),
        };

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(other.Id, Assert.Single(f.Screen.Activity.Data!.Rows).Entry.Id);
    }

    [Fact]
    public async Task Activity_LogOfSignInsOnly_StopsAfterThreePages()
    {
        Fixture f = new();
        int requests = 0;
        f.Audit = filter =>
        {
            requests++;
            return Page(Entries(100, AuditAction.PasswordSignInSucceeded, TimeSpan.Zero), true);
        };

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(3, requests);
        Assert.Empty(f.Screen.Activity.Data!.Rows);
        Assert.True(f.Screen.Activity.Data.OlderNotRead);
    }

    [Theory]
    [InlineData(AdminPermissions.AuditRead, false, false, true, false)]
    [InlineData(AdminPermissions.ExportMember, false, true, false, false)]
    [InlineData(AdminPermissions.EraseMember, false, true, false, false)]
    [InlineData(AdminPermissions.ChannelAccountManage, false, false, false, true)]
    [InlineData(AdminPermissions.MemberRead, false, false, false, false)]
    [InlineData(AdminPermissions.MemberRead + " " + AdminPermissions.MemberUpdate, true, false, false, false)]
    [InlineData(AdminPermissions.MemberRead + " " + AdminPermissions.MemberDisable, true, false, false, false)]
    [InlineData(AdminPermissions.RoleRead, false, false, false, false)]
    [InlineData(AdminPermissions.MemberUpdate, false, false, false, false)]
    public async Task Load_AsksOnlyForWhatTheMemberMaySee(string permissions, bool members, bool requests, bool audit, bool channels)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        Fixture f = new(permissions.Split(' '));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal((members, requests, audit, audit), (f.Screen.Members.CanView, f.Screen.Requests.CanView, f.Screen.SignIns.CanView, f.Screen.Activity.CanView));
        Assert.Equal((members, requests, audit, channels), (
            f.Screen.Members.Data is not null,
            f.Screen.Requests.Data is not null,
            f.Screen.Activity.Data is not null,
            f.Screen.ChannelFigures is not null));
        Assert.Equal(members ? 1 : 0, f.Session.Members.ReceivedCalls().Count());
        Assert.Equal((requests ? 1 : 0) + (audit ? 2 : 0), f.Session.Compliance.ReceivedCalls().Count());
        Assert.Equal(channels ? 1 : 0, f.Omni.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelAccountSocketClient.ListChannelAccountsAsync)));
        // The channel list of this fixture is empty: nobody can write to the organization yet.
        Assert.Equal(channels ? OverviewVerdict.NoChannel : requests || audit ? OverviewVerdict.InOrder : OverviewVerdict.None, f.Screen.Verdict);
        Assert.Equal(members || requests || audit || channels, f.Screen.HasBlocks);
        Assert.Equal(f.Screen.HasBlocks, OverviewScreen.CanOpen(new PermissionSet(permissions.Split(' ')).Has));
    }

    [Theory]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    [InlineData(OpStatus.Unavailable, "Error_Unavailable")]
    public async Task FailedBlock_ShowsItsReasonAndNoFigures_AndTheOthersStand(OpStatus status, string key)
    {
        Fixture f = new();
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, (IReadOnlyList<DataSubjectRequestSnapshot>)[])));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(key, f.Screen.Requests.ErrorKey);
        Assert.Null(f.Screen.Requests.Data);
        Assert.NotNull(f.Screen.Members.Data);
        Assert.NotNull(f.Screen.SignIns.Data);
        Assert.Equal(OverviewVerdict.Incomplete, f.Screen.Verdict);
        Assert.True(f.Screen.CanRetryVerdict);
    }

    [Fact]
    public async Task ForbiddenByTheServer_LeavesTheBlockOut_AndDoesNotCountAgainstTheVerdict()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<DataSubjectRequestSnapshot>)[])));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.False(f.Screen.Requests.IsShown);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        Assert.False(f.Screen.CanRetryVerdict);
    }

    [Fact]
    public async Task Requests_AreReadPageByPage_UntilAShortOne()
    {
        Fixture f = new();
        DataSubjectRequestSnapshot[] first = [.. Enumerable.Range(0, 100).Select(_ => Request(DataSubjectRequestStatus.Completed))];
        DataSubjectRequestSnapshot old = Request(DataSubjectRequestStatus.Blocked);
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(100, first[^1].RequestId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[old])));
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(100, Guid.Empty, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)first)));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal("1", f.Screen.Requests.Data!.Blocked.Text);
        Assert.Equal("0", f.Screen.Requests.Data.Failed.Text);
        Assert.False(f.Screen.OlderRequestsNotChecked);
        Assert.Equal(("Overview_Item_Blocked", "1"), f.Screen.Attention.Select(static i => (i.TextKey, i.Count.Text)).Single());
    }

    [Fact]
    public async Task Requests_OlderThanTheBound_WithNothingFound_AreNeverInOrder_AndOfferNoRetry()
    {
        Fixture f = new();
        f.SetRequests([.. Enumerable.Range(0, 100).Select(_ => Request(DataSubjectRequestStatus.Completed))]);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Incomplete, f.Screen.Verdict);
        Assert.True(f.Screen.OlderRequestsNotChecked);
        Assert.False(f.Screen.CanRetryVerdict);
    }

    [Fact]
    public async Task FailedChannelList_Alone_IsNotInOrder_AndTheRetryLoadsIt()
    {
        Fixture f = new();
        _ = f.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Incomplete, f.Screen.Verdict);
        Assert.True(f.Screen.CanRetryVerdict);
        f.SetAccounts(ChannelAccountState.Active);
        await f.Screen.RetryVerdictAsync().ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task LostConnection_ForgetsTheChannelFigures()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        await f.Channels.SyncAsync().ConfigureAwait(true);
        Assert.NotNull(f.Screen.ChannelFigures);

        f.Disconnected = true;
        await f.Channels.SyncAsync().ConfigureAwait(true);

        Assert.Null(f.Screen.ChannelFigures);
    }

    [Fact]
    public async Task RightGainedWhileOpen_LoadsItsBlock_AndALostOneForgetsItsData()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        _ = f.Revoked.Add(AdminPermissions.AuditRead);
        await f.Screen.LoadAsync().ConfigureAwait(true);
        Assert.Null(f.Screen.SignIns.Data);

        _ = f.Revoked.Remove(AdminPermissions.AuditRead);
        await f.Screen.SyncRightsAsync().ConfigureAwait(true);

        Assert.NotNull(f.Screen.SignIns.Data);
        Assert.NotNull(f.Screen.Activity.Data);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);

        _ = f.Revoked.Add(AdminPermissions.AuditRead);
        await f.Screen.SyncRightsAsync().ConfigureAwait(true);

        Assert.Null(f.Screen.SignIns.Data);
        Assert.Null(f.Screen.Activity.Data);
    }

    [Theory]
    [InlineData(AuditAction.PasswordSignInSucceeded)]
    [InlineData(AuditAction.PasswordSignInFailed)]
    [InlineData(AuditAction.SignInLockedOut)]
    [InlineData(AuditAction.PasswordChanged)]
    [InlineData(AuditAction.SessionTokenReissued)]
    [InlineData(AuditAction.ContactsMerged)]
    [InlineData(AuditAction.FriendLookupStarted)]
    [InlineData(AuditAction.FriendRequestStarted)]
    [InlineData(AuditAction.FriendRequestWithdrawn)]
    [InlineData(AuditAction.FriendAttemptRefused)]
    public async Task Activity_LeavesOutRoutineEntries(AuditAction action)
    {
        AuditEntrySnapshot kept = Entry(AuditAction.MemberDisabled, TimeSpan.Zero);
        Fixture f = new()
        {
            Audit = _ => Page([Entry(action, TimeSpan.Zero), kept]),
        };

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(kept.Id, Assert.Single(f.Screen.Activity.Data!.Rows).Entry.Id);
        Assert.False(f.Screen.Activity.Data.OlderNotRead);
    }

    [Fact]
    public async Task Reconnect_WhileTheReloadRuns_IsCheckingNotTheOldInOrder()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        await f.Screen.LoadAsync().ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        TaskCompletionSource<(OpStatus, IReadOnlyList<DataSubjectRequestSnapshot>)> reply = new();
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(reply.Task);

        Task reload = f.Screen.LoadAsync();

        Assert.Equal(OverviewVerdict.Checking, f.Screen.Verdict);
        reply.SetResult((OpStatus.Ok, []));
        await reload.ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task NewConnection_DoesNotCountTheOldChannelListAsChecked()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        await f.Channels.SyncAsync().ConfigureAwait(true);
        await f.Screen.LoadAsync().ConfigureAwait(true);
        IChannelAccountSocketClient next = Substitute.For<IChannelAccountSocketClient>();
        TaskCompletionSource<ListChannelAccountsOutcome> reply = new();
        _ = next.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
        f.Replacement = next;

        Task sync = f.Channels.SyncAsync();

        Assert.Equal(OverviewVerdict.Checking, f.Screen.Verdict);
        reply.SetResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], true));
        await sync.ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.NoChannel, f.Screen.Verdict);
    }

    [Fact]
    public async Task FailedRequests_NeverShowZeroOrInOrder_AndTheRetryLoadsThem()
    {
        Fixture f = new();
        _ = f.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        _ = f.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        f.Audit = static _ => new AuditLogPage(OpStatus.Unavailable, [], false, default);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(ScreenErrors.Network, f.Screen.Members.ErrorKey);
        Assert.Null(f.Screen.Members.Data);
        Assert.Null(f.Screen.ChannelFigures);
        Assert.Null(f.Screen.SignIns.Data);
        Assert.Null(f.Screen.Activity.Data);
        Assert.False(f.Screen.IsChecking);
        Assert.Equal(OverviewVerdict.Incomplete, f.Screen.Verdict);

        f.SetAccounts(ChannelAccountState.Active);
        f.Audit = static _ => Page([]);
        await f.Screen.RetryVerdictAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task Problem_IsListedEvenWhenAnotherSourceFailed()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.NeedsRelogin);
        f.Audit = static _ => new AuditLogPage(OpStatus.Unavailable, [], false, default);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Attention, f.Screen.Verdict);
        Assert.True(f.Screen.IsIncomplete);
    }

    [Fact]
    public async Task PendingSource_IsCheckingAndNotInOrder_AndEachBlockReportsOnItsOwn()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        TaskCompletionSource<(OpStatus, IReadOnlyList<DataSubjectRequestSnapshot>)> reply = new();
        _ = f.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(reply.Task);
        int changes = 0;
        f.Screen.Changed += () => changes++;

        Task load = f.Screen.LoadAsync();

        Assert.Equal(OverviewVerdict.Checking, f.Screen.Verdict);
        Assert.NotNull(f.Screen.Members.Data);
        Assert.Equal(4, changes);
        reply.SetResult((OpStatus.Ok, []));
        await load.ConfigureAwait(true);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task Reconnect_LoadsAgain_OnceForEachSource()
    {
        Fixture f = new() { Offline = true };
        f.SetAccounts(ChannelAccountState.Active);
        await f.Screen.Members.LoadAsync().ConfigureAwait(true);
        Assert.Equal(ScreenErrors.Network, f.Screen.Members.ErrorKey);

        // The shell attaches the channel list to the new connection first; the page reload must not ask again.
        TaskCompletionSource<ListChannelAccountsOutcome> reply = new();
        _ = f.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
        Task sync = f.Channels.SyncAsync();
        f.Offline = false;
        Task load = f.Screen.LoadAsync();

        // The page must not wait for, or queue behind, the list request the shell already sent.
        Assert.True(load.IsCompleted);
        await load.ConfigureAwait(true);
        reply.SetResult(new ListChannelAccountsOutcome(OpStatus.Ok, [], true));
        await sync.ConfigureAwait(true);

        _ = f.Omni.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        _ = f.Session.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Null(f.Screen.Members.ErrorKey);
        Assert.Equal(OverviewVerdict.NoChannel, f.Screen.Verdict);
    }

    [Fact]
    public async Task Care_ReadsTheFiguresOfNow_WithTheDayBoundsOfTheFiguresPage()
    {
        Fixture f = new();
        f.SetCare(new CareReportOutcome(OpStatus.Ok, Report(7, 3, 2, s_now.AddMinutes(-25).ToUnixTimeMilliseconds())));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(new CareNow(2, 3, 7, TimeSpan.FromMinutes(25), s_now), f.Screen.Care.Data);
        CareReportScreen figures = new(() => f.Session.CareReports, () => f.Omni, f.Time);
        await figures.SetPeriodAsync(CarePeriodChoice.Today).ConfigureAwait(true);
        object?[][] asked = [.. f.Session.CareReports.ReceivedCalls().Select(static c => c.GetArguments()[..4])];
        Assert.Equal(2, asked.Length);
        Assert.Equal(asked[1], asked[0]);
    }

    [Theory]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.RateLimited)]
    public async Task Care_Failing_ChangesNeitherTheVerdictNorItsRetry(OpStatus status)
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        f.SetCare(new CareReportOutcome(status, null));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.NotNull(f.Screen.Care.ErrorKey);
        Assert.Null(f.Screen.Care.Data);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        Assert.Empty(f.Screen.Attention);
        Assert.False(f.Screen.CanRetryVerdict);
        Assert.False(f.Screen.IsChecking);
        Assert.NotNull(f.Screen.Activity.Data);
    }

    [Fact]
    public async Task Care_StillLoading_HoldsBackNeitherTheVerdictNorTheActions()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.Active);
        TaskCompletionSource<CareReportOutcome> answer = new();
        _ = f.Session.CareReports.GetCareReportAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);

        Task load = f.Screen.LoadAsync();

        Assert.True(f.Screen.Care.IsLoading);
        Assert.False(f.Screen.IsChecking);
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        Assert.NotNull(f.Screen.Activity.Data);
        answer.SetResult(new CareReportOutcome(OpStatus.Ok, Report()));
        await load.ConfigureAwait(true);
        Assert.NotNull(f.Screen.Care.Data);
    }

    [Fact]
    public async Task Care_WithoutTheReportRight_AsksForNothing()
    {
        Fixture f = new(AdminPermissions.AuditRead, AdminPermissions.ChannelAccountManage);

        await f.Screen.LoadAsync().ConfigureAwait(true);
        await f.Screen.SyncRightsAsync().ConfigureAwait(true);

        Assert.False(f.Screen.Care.IsShown);
        Assert.Empty(f.Session.CareReports.ReceivedCalls());
        Assert.False(OverviewScreen.CanOpen(new PermissionSet([AdminPermissions.ReportRead]).Has));
    }

    [Fact]
    public async Task Activity_IsAskedForAfterTheSourcesOfTheVerdict()
    {
        Fixture f = new();
        TaskCompletionSource<StorageLevelSnapshot> level = new();
        _ = f.Session.Storage.GetStorageLevelAsync(Arg.Any<CancellationToken>()).Returns(level.Task);
        List<AuditAction> asked = [];
        f.Audit = filter =>
        {
            asked.AddRange(filter.Actions.Count == 0 ? [AuditAction.None] : filter.Actions);
            return Page([]);
        };

        Task load = f.Screen.LoadAsync();

        Assert.DoesNotContain(AuditAction.None, asked);
        level.SetResult(new StorageLevelSnapshot(OpStatus.Ok, 0, 0));
        await load.ConfigureAwait(true);
        Assert.Equal(AuditAction.None, asked[^1]);
    }

    [Fact]
    public async Task Requests_OpenAndNotOverdue_AreCountedApart_AndAreNoTrouble()
    {
        Fixture f = new();
        f.SetRequests(
            Request(DataSubjectRequestStatus.Queued),
            Request(DataSubjectRequestStatus.Running),
            Request(DataSubjectRequestStatus.Running, overdue: true),
            Request(DataSubjectRequestStatus.Completed));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal("2", f.Screen.Requests.Data!.Pending.Text);
        Assert.Equal("Overview_Item_Overdue", Assert.Single(f.Screen.Attention).TextKey);
    }

    [Theory]
    [InlineData(AdminPermissions.ChannelAccountManage + " " + AdminPermissions.AuditRead, "Overview_InOrder_Both")]
    [InlineData(AdminPermissions.ChannelAccountManage, "Overview_InOrder_Channels")]
    [InlineData(AdminPermissions.AuditRead, "Overview_InOrder_System")]
    public async Task InOrder_NamesOnlyWhatWasChecked(string permissions, string key)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        Fixture f = new(permissions.Split(' '));
        f.SetAccounts(ChannelAccountState.Active);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
        Assert.Equal(key, f.Screen.InOrderKey);
    }

    [Theory]
    [InlineData(AdminPermissions.ChannelAccountManage + " " + AdminPermissions.AuditRead)]
    [InlineData(AdminPermissions.ChannelAccountManage)]
    public async Task WithNoChannelAccount_NothingSaysAllIsWell(string permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        Fixture f = new(permissions.Split(' '));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.True(f.Screen.ShowsStart);
        Assert.Equal(OverviewVerdict.NoChannel, f.Screen.Verdict);
    }

    [Fact]
    public async Task Channels_DegradedForAShortTime_AreCountedApartFromTheTroubles()
    {
        Fixture f = new();
        _ = f.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListChannelAccountsOutcome(
            OpStatus.Ok,
            [
                ChannelTestSupport.Account("a", ChannelAccountState.Degraded) with { DownSinceUnixMs = s_now.AddMinutes(-2).ToUnixTimeMilliseconds() },
                ChannelTestSupport.Account("b", ChannelAccountState.Degraded) with { DownSinceUnixMs = s_now.AddMinutes(-20).ToUnixTimeMilliseconds() },
            ],
            true)));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(1, f.Screen.ChannelFigures!.DegradedForShort);
    }

    [Theory]
    [InlineData("*", true, true)]
    [InlineData(AdminPermissions.ChannelAccountManage, true, false)]
    [InlineData(AdminPermissions.ChannelAccountManage + " " + AdminPermissions.MemberRead, true, false)]
    [InlineData(AdminPermissions.ChannelAccountManage + " " + AdminPermissions.MemberCreate, true, false)]
    [InlineData(AdminPermissions.ChannelAccountManage + " " + AdminPermissions.MemberRead + " " + AdminPermissions.MemberCreate, true, true)]
    [InlineData(AdminPermissions.MemberRead + " " + AdminPermissions.MemberCreate + " " + AdminPermissions.AuditRead, false, true)]
    public async Task FirstDay_OffersEachStepByItsRight(string permissions, bool start, bool employees)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        Fixture f = new(permissions.Split(' '));
        f.SetMembers(Member(MemberStatus.Active));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        // The block is for whoever can see that there is no channel account; its second step needs the right to add.
        Assert.Equal(start, f.Screen.ShowsStart);
        Assert.Equal(employees, f.Screen.OffersAddEmployees);
    }

    [Fact]
    public async Task FirstDay_AStepThatIsDone_StaysTicked()
    {
        Fixture f = new();
        f.SetMembers(Member(MemberStatus.Active), Member(MemberStatus.Invited, lastSeen: 0));

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.True(f.Screen.ShowsStart);
        Assert.True(f.Screen.OffersAddEmployees);
        Assert.True(f.Screen.HasAddedEmployees);
        f.SetAccounts(ChannelAccountState.Active);
        await f.Screen.LoadAsync().ConfigureAwait(true);
        Assert.False(f.Screen.ShowsStart);
    }
}
