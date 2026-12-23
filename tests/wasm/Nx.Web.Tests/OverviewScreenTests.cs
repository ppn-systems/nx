// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>The overview: a verdict that never claims more than was checked, figures, and one block per right.</summary>
public sealed class OverviewScreenTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private sealed class Fixture
    {
        public Fixture(params string[] permissions)
        {
            PermissionSet set = new(permissions.Length == 0 ? ["*", AdminPermissions.EraseMember] : permissions);
            this.Time = new FakeTimeProvider(s_now);
            bool can(string node) => !this.Revoked.Contains(node) && set.Has(node);
            this.Channels = new ChannelAccountsScreen(() => this.Disconnected ? null : this.Replacement ?? this.Omni, can, this.Time);
            this.Screen = new OverviewScreen(() => this.Offline ? null : this.Session.Compliance, () => this.Offline ? null : this.Session.Members, () => this.Offline ? null : this.Session.Storage, this.Channels, can, this.Time);
            this.SetAccounts();
            this.SetMembers();
            this.SetRequests();
            this.SetStorage(0, 0);
            _ = this.Session.Compliance.ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(this.Audit(call.Arg<AuditLogFilter>())));
        }

        public ISocketSession Session { get; } = Substitute.For<ISocketSession>();

        public IChannelAccountSocketClient Omni { get; } = Substitute.For<IChannelAccountSocketClient>();

        public FakeTimeProvider Time { get; }

        public ChannelAccountsScreen Channels { get; }

        public OverviewScreen Screen { get; }

        public bool Offline { get; set; }

        public bool Disconnected { get; set; }

        public IChannelAccountSocketClient? Replacement { get; set; }

        public HashSet<string> Revoked { get; } = [];

        public Func<AuditLogFilter, (OpStatus, IReadOnlyList<AuditEntrySnapshot>, bool)> Audit { get; set; }
            = static _ => (OpStatus.Ok, [], false);

        public void SetAccounts(params ChannelAccountState[] states)
            => _ = this.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListChannelAccountsOutcome(
                OpStatus.Ok,
                [.. states.Select(static state => ChannelTestSupport.Account("Nx", state))],
                true)));

        public void SetMembers(params AdminMemberSnapshot[] members)
            => _ = this.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)members)));

        public void SetStorage(long used, long limit)
            => _ = this.Session.Storage.GetStorageUsageAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new StorageUsageSnapshot { Status = OpStatus.Ok, TotalBytes = used, LimitBytes = limit }));

        public void SetRequests(params DataSubjectRequestSnapshot[] requests)
            => _ = this.Session.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)requests)));
    }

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
        Assert.Equal(new ChannelFigures(1, 0, 0, 0, 0), f.Screen.ChannelFigures);
        Assert.Equal(1, f.Screen.Requests.Data!.Open.Value);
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
        f.Audit = filter => filter.Action == AuditAction.SignInLockedOut
            ? (OpStatus.Ok, [Entry(AuditAction.SignInLockedOut, TimeSpan.FromHours(23)), Entry(AuditAction.SignInLockedOut, TimeSpan.FromHours(25))], false)
            : (OpStatus.Ok, [], false);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Attention, f.Screen.Verdict);
        Assert.Equal(
            [
                ("Overview_Item_Relogin", "1", "channels"),
                ("Overview_Item_Overdue", "1", "data-requests"),
                ("Overview_Item_Failed", "1", "data-requests"),
                ("Overview_Item_Blocked", "2", "data-requests"),
                ("Overview_Item_Lockouts", "1", "audit"),
                ("Overview_Item_Degraded", "1", "channels"),
            ],
            f.Screen.Attention.Select(static i => (i.TextKey, i.Count.Text, i.Href)));
        Assert.Equal("2", f.Screen.SignIns.Data!.LockoutsSevenDays.Text);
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
    public async Task SignIns_AskForSevenDays_AndMarkAFullPageAsAtLeast()
    {
        List<AuditLogFilter> filters = [];
        Fixture f = new()
        {
            Audit = filter =>
            {
                filters.Add(filter);
                TimeSpan age = filter.Action == AuditAction.SignInLockedOut ? TimeSpan.FromHours(1) : TimeSpan.FromDays(3);
                return (OpStatus.Ok, Entries(100, filter.Action, age), true);
            },
        };

        await f.Screen.SignIns.LoadAsync().ConfigureAwait(true);

        Assert.Equal("100+", f.Screen.SignIns.Data!.FailedSevenDays.Text);
        Assert.Equal("100+", f.Screen.SignIns.Data.LockoutsSevenDays.Text);
        Assert.Equal("100+", f.Screen.SignIns.Data.LockoutsLastDay.Text);
        Assert.All(filters, static x => Assert.Equal((s_now.AddDays(-7).ToUnixTimeMilliseconds(), 100), (x.FromUnixMs, x.Limit)));
    }

    [Fact]
    public async Task Lockouts_FullPageReachingPastADay_GivesTheExactCountOfTheDay()
    {
        Fixture f = new()
        {
            Audit = filter => filter.Action == AuditAction.SignInLockedOut
                ? (OpStatus.Ok, [.. Entries(2, filter.Action, TimeSpan.FromHours(1)), .. Entries(98, filter.Action, TimeSpan.FromDays(2))], true)
                : (OpStatus.Ok, [], false),
        };

        await f.Screen.SignIns.LoadAsync().ConfigureAwait(true);

        Assert.Equal("2", f.Screen.SignIns.Data!.LockoutsLastDay.Text);
    }

    [Fact]
    public async Task Members_CountByStatus_NotYetIn_AndSessions()
    {
        Fixture f = new();
        f.SetMembers(
            Member(MemberStatus.Active, sessions: 2),
            Member(MemberStatus.Active, mustChange: true, sessions: 1),
            Member(MemberStatus.Invited, lastSeen: 0),
            Member(MemberStatus.Disabled, mustChange: true, lastSeen: 0));

        await f.Screen.Members.LoadAsync().ConfigureAwait(true);

        MemberFigures figures = f.Screen.Members.Data!;
        Assert.Equal(("2", "1", "1", "2", "3"), (figures.Active.Text, figures.Invited.Text, figures.Disabled.Text, figures.NotYetIn.Text, figures.ActiveSessions.Text));
    }

    [Fact]
    public async Task Requests_MorePagesThanTheBound_ReadAtLeast_AndACappedZeroIsADash()
    {
        Fixture f = new();
        f.SetRequests([.. Enumerable.Range(0, 100).Select(_ => Request(DataSubjectRequestStatus.Queued))]);

        await f.Screen.Requests.LoadAsync().ConfigureAwait(true);

        // The stub answers every page with the same full one, so the bound is reached.
        Assert.Equal("500+", f.Screen.Requests.Data!.Open.Text);
        Assert.Equal("—", f.Screen.Requests.Data.Failed.Text);
        Assert.True(f.Screen.Requests.Data.OlderNotChecked);
        _ = f.Session.Compliance.Received(5).ListDataSubjectRequestsAsync(100, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Activity_KeepsTheTenNewestAdministrativeActions_ReadingOlderPagesPastSignIns()
    {
        Fixture f = new();
        IReadOnlyList<AuditEntrySnapshot> first =
            [.. Entries(95, AuditAction.PasswordSignInSucceeded, TimeSpan.Zero), .. Entries(5, AuditAction.MemberDisabled, TimeSpan.Zero)];
        IReadOnlyList<AuditEntrySnapshot> second = Entries(20, AuditAction.MemberEnabled, TimeSpan.FromDays(1));
        f.Audit = filter => filter.Action != AuditAction.None ? (OpStatus.Ok, [], false)
            : filter.BeforeId == Guid.Empty ? (OpStatus.Ok, first, true)
            : filter.BeforeId == first[^1].Id ? (OpStatus.Ok, second, true)
            : (OpStatus.Invalid, [], false);

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(
            first.Skip(95).Concat(second.Take(5)).Select(static e => e.Id),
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
            Audit = _ => (OpStatus.Ok, [own, other], false),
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
            return (OpStatus.Ok, Entries(100, AuditAction.PasswordSignInSucceeded, TimeSpan.Zero), true);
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
        Assert.Equal((requests ? 1 : 0) + (audit ? 3 : 0), f.Session.Compliance.ReceivedCalls().Count());
        Assert.Equal(channels ? 1 : 0, f.Omni.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IChannelAccountSocketClient.ListChannelAccountsAsync)));
        Assert.Equal(requests || audit || channels ? OverviewVerdict.InOrder : OverviewVerdict.None, f.Screen.Verdict);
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
            Audit = _ => (OpStatus.Ok, [Entry(action, TimeSpan.Zero), kept], false),
        };

        await f.Screen.Activity.LoadAsync().ConfigureAwait(true);

        Assert.Equal(kept.Id, Assert.Single(f.Screen.Activity.Data!.Rows).Entry.Id);
        Assert.False(f.Screen.Activity.Data.OlderNotRead);
    }

    [Fact]
    public async Task Reconnect_WhileTheReloadRuns_IsCheckingNotTheOldInOrder()
    {
        Fixture f = new();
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
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task FailedRequests_NeverShowZeroOrInOrder_AndTheRetryLoadsThem()
    {
        Fixture f = new();
        _ = f.Session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        _ = f.Omni.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        f.Audit = static _ => (OpStatus.Unavailable, [], false);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(ScreenErrors.Network, f.Screen.Members.ErrorKey);
        Assert.Null(f.Screen.Members.Data);
        Assert.Null(f.Screen.ChannelFigures);
        Assert.Null(f.Screen.SignIns.Data);
        Assert.Null(f.Screen.Activity.Data);
        Assert.False(f.Screen.IsChecking);
        Assert.Equal(OverviewVerdict.Incomplete, f.Screen.Verdict);

        f.SetAccounts(ChannelAccountState.Active);
        f.Audit = static _ => (OpStatus.Ok, [], false);
        await f.Screen.RetryVerdictAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }

    [Fact]
    public async Task Problem_IsListedEvenWhenAnotherSourceFailed()
    {
        Fixture f = new();
        f.SetAccounts(ChannelAccountState.NeedsRelogin);
        f.Audit = static _ => (OpStatus.Unavailable, [], false);

        await f.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(OverviewVerdict.Attention, f.Screen.Verdict);
        Assert.True(f.Screen.IsIncomplete);
    }

    [Fact]
    public async Task PendingSource_IsCheckingAndNotInOrder_AndEachBlockReportsOnItsOwn()
    {
        Fixture f = new();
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
        Assert.Equal(OverviewVerdict.InOrder, f.Screen.Verdict);
    }
}
