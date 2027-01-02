// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class DataRequestsScreenTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_member = Guid.CreateVersion7();

    private static long Ms(TimeSpan offset) => (s_now + offset).ToUnixTimeMilliseconds();

    private static DataSubjectRequestSnapshot Item(DataSubjectRequestKind kind, DataSubjectRequestStatus status, TimeSpan requested, long expires = 0, bool overdue = false)
        => new(Guid.CreateVersion7(), kind, status, s_member, Ms(requested), Ms(TimeSpan.FromDays(15) + requested), expires, 0, overdue);

    private static (ISocketSession Client, DataRequestsScreen Screen) NewScreen(params DataSubjectRequestSnapshot[] items)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)items)));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[new(s_member, "An", "an@acme.vn", MemberStatus.Active, false, [], 0, 0, 0)])));
        return (client, new DataRequestsScreen(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static _ => true, new FakeTimeProvider(s_now)));
    }

    [Fact]
    public async Task Shown_PutsTheOverdueFirst_AndARowStaysOpenAcrossReads()
    {
        DataSubjectRequestSnapshot newest = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Queued, TimeSpan.Zero);
        DataSubjectRequestSnapshot late = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running, TimeSpan.FromDays(-20), overdue: true);
        DataSubjectRequestSnapshot oldest = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.FromDays(-30));
        (_, DataRequestsScreen screen) = NewScreen(newest, late, oldest);
        await screen.LoadAsync();

        screen.Toggle(late.RequestId);
        await screen.RefreshAsync();

        Assert.Equal([late.RequestId, newest.RequestId, oldest.RequestId], [.. screen.Shown.Select(static i => i.RequestId)]);
        Assert.True(screen.IsOpen(late.RequestId));
        Assert.False(screen.IsOpen(newest.RequestId));
        screen.Toggle(late.RequestId);
        Assert.False(screen.IsOpen(late.RequestId));
    }

    [Theory]
    [InlineData(DataRequestFilter.All, 5)]
    [InlineData(DataRequestFilter.Waiting, 2)]
    [InlineData(DataRequestFilter.Done, 1)]
    [InlineData(DataRequestFilter.Problem, 2)]
    [InlineData(DataRequestFilter.Expired, 0)]
    public async Task TheStateChoice_ListsOnlyRequestsInThatState(DataRequestFilter filter, int count)
    {
        (_, DataRequestsScreen screen) = NewScreen([
            .. new[]
            {
                DataSubjectRequestStatus.Queued, DataSubjectRequestStatus.Running, DataSubjectRequestStatus.Completed,
                DataSubjectRequestStatus.Failed, DataSubjectRequestStatus.Blocked,
            }.Select(static s => Item(DataSubjectRequestKind.Export, s, TimeSpan.Zero))]);
        await screen.LoadAsync();

        screen.Filter = filter;

        Assert.Equal(count, screen.Shown.Count);
        Assert.Equal(5, screen.Items.Count);
    }

    [Fact]
    public void OnlyABlockedRequest_SaysWhyUnderItsBadge()
        => Assert.Equal(
            [DataSubjectRequestStatus.Blocked],
            [.. Enum.GetValues<DataSubjectRequestStatus>().Where(static s => DataRequestsScreen.ReasonKey(s) is not null)]);

    private static DataSubjectRequestSnapshot[] FullPage(int number)
        => [.. Enumerable.Range(number * 50, 50).Select(static i => Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.FromMinutes(-i)))];

    private static void ServeOlder(ISocketSession client, Guid before, OpStatus status, params DataSubjectRequestSnapshot[] page)
        => _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), before, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, (IReadOnlyList<DataSubjectRequestSnapshot>)page)));

    [Fact]
    public async Task Load_ReadsOn_SoThatAnOverdueRequestOfTheSecondPageIsFirst()
    {
        DataSubjectRequestSnapshot[] newest = FullPage(0);
        DataSubjectRequestSnapshot late = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Queued, TimeSpan.FromDays(-30), overdue: true);
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(newest);
        ServeOlder(client, newest[^1].RequestId, OpStatus.Ok, late);

        await screen.LoadAsync();

        Assert.Equal(late.RequestId, screen.Shown[0].RequestId);
        Assert.Equal(51, screen.Shown.Count);
        Assert.False(screen.HasMore);
    }

    [Fact]
    public async Task Load_StopsAtItsLimit_AndLoadMoreReadsOnePageMore()
    {
        DataSubjectRequestSnapshot[][] pages = [.. Enumerable.Range(0, DataRequestsScreen.LoadPages + 2).Select(FullPage)];
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(pages[0]);
        for (int i = 1; i < pages.Length; i++)
        {
            ServeOlder(client, pages[i - 1][^1].RequestId, OpStatus.Ok, pages[i]);
        }

        await screen.LoadAsync();

        Assert.Equal(DataRequestsScreen.LoadPages * 50, screen.Items.Count);
        Assert.True(screen.HasMore);

        await screen.LoadMoreAsync();

        Assert.Equal((DataRequestsScreen.LoadPages + 1) * 50, screen.Items.Count);
        Assert.True(screen.HasMore);
    }

    [Fact]
    public async Task ALaterPageThatFails_KeepsWhatWasRead_AndSaysOlderOnesRemain()
    {
        DataSubjectRequestSnapshot[] newest = FullPage(0);
        DataSubjectRequestSnapshot[] second = FullPage(1);
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(newest);
        ServeOlder(client, newest[^1].RequestId, OpStatus.Ok, second);
        ServeOlder(client, second[^1].RequestId, OpStatus.RateLimited);

        await screen.LoadAsync();

        Assert.Equal(100, screen.Items.Count);
        Assert.True(screen.HasMore);
        Assert.Null(screen.ErrorKey);
    }

    [Fact]
    public async Task List_RendersQueue_NewestFirst_WithOverdueBadge()
    {
        DataSubjectRequestSnapshot newest = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Queued, TimeSpan.Zero);
        DataSubjectRequestSnapshot older = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running, TimeSpan.FromDays(-20), overdue: true);
        (_, DataRequestsScreen screen) = NewScreen(newest, older);

        await screen.LoadAsync();

        Assert.Equal([newest.RequestId, older.RequestId], [.. screen.Items.Select(static i => i.RequestId)]);
        Assert.False(screen.Items[0].IsOverdue);
        Assert.True(screen.Items[1].IsOverdue);
        Assert.Equal("An", screen.Subject(newest).Name);
    }

    [Fact]
    public async Task Download_EnabledForCompletedGroupSenderExport()
    {
        DataSubjectRequestSnapshot ready = Item(DataSubjectRequestKind.GroupSenderExport, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)));
        DataSubjectRequestSnapshot queued = Item(DataSubjectRequestKind.GroupSenderExport, DataSubjectRequestStatus.Queued, TimeSpan.Zero);
        (_, DataRequestsScreen screen) = NewScreen(ready, queued);
        await screen.LoadAsync();

        Assert.True(screen.CanDownload(ready));
        Assert.False(screen.CanDownload(queued));
    }

    [Fact]
    public async Task ContactExport_IsNamedAsItsOwnKind_AboutAContactWithoutAName_AndDownloads()
    {
        DataSubjectRequestSnapshot ready = About(Guid.Empty, DataSubjectRequestKind.ContactExport) with { ExpiresAtUnixMs = Ms(TimeSpan.FromDays(3)) };
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(ready);
        _ = client.Compliance.GetDataSubjectExportDownloadAsync(ready.RequestId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (DataSubjectExportDownloadSnapshot?)new DataSubjectExportDownloadSnapshot("https://example.test/customer"))));
        await screen.LoadAsync();

        Assert.Equal("Dsr_Kind_ContactExport", DataRequestsScreen.KindKey(ready.Kind));
        Assert.Equal("Dsr_Subject_Contact", DataRequestsScreen.SubjectKey(ready.Kind));
        Assert.True(screen.CanDownload(ready));
        Assert.Equal("https://example.test/customer", await screen.GetDownloadUrlAsync(ready));
    }

    [Fact]
    public async Task Download_DisabledForGroupSenderErasure()
    {
        DataSubjectRequestSnapshot erased = Item(DataSubjectRequestKind.GroupSenderErasure, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)));
        (_, DataRequestsScreen screen) = NewScreen(erased);
        await screen.LoadAsync();

        Assert.False(screen.CanDownload(erased));
    }

    [Fact]
    public async Task Download_OnlyEnabledForCompletedUnexpiredExports()
    {
        DataSubjectRequestSnapshot ready = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)));
        DataSubjectRequestSnapshot expiredByClock = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(-1)));
        DataSubjectRequestSnapshot queued = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Queued, TimeSpan.Zero);
        DataSubjectRequestSnapshot expired = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Expired, TimeSpan.Zero, Ms(TimeSpan.FromDays(-1)));
        DataSubjectRequestSnapshot erasure = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)));
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(ready, expiredByClock, queued, expired, erasure);
        _ = client.Compliance.GetDataSubjectExportDownloadAsync(ready.RequestId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (DataSubjectExportDownloadSnapshot?)new DataSubjectExportDownloadSnapshot("https://example.test/x"))));
        await screen.LoadAsync();

        Assert.True(screen.CanDownload(ready));
        Assert.False(screen.CanDownload(expiredByClock));
        Assert.False(screen.CanDownload(queued));
        Assert.False(screen.CanDownload(expired));
        Assert.False(screen.CanDownload(erasure));
        Assert.Equal("https://example.test/x", await screen.GetDownloadUrlAsync(ready));
        Assert.Null(await screen.GetDownloadUrlAsync(queued));
    }

    [Fact]
    public async Task Download_NotFound_ShowsExportGoneError()
    {
        DataSubjectRequestSnapshot ready = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)));
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(ready);
        _ = client.Compliance.GetDataSubjectExportDownloadAsync(ready.RequestId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.NotFound, (DataSubjectExportDownloadSnapshot?)null)));
        await screen.LoadAsync();

        Assert.Null(await screen.GetDownloadUrlAsync(ready));
        Assert.Equal("Dsr_Error_ExportGone", screen.ErrorKey);
    }

    [Fact]
    public async Task Polling_StopsWhenNothingIsActive()
    {
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Running, TimeSpan.Zero));
        await screen.LoadAsync();
        Assert.True(screen.ShouldPoll);

        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.Zero, Ms(TimeSpan.FromDays(3)))])));
        await screen.LoadAsync();

        Assert.False(screen.ShouldPoll);
    }

    private static DataSubjectRequestSnapshot WithStatus(DataSubjectRequestSnapshot item, DataSubjectRequestStatus status)
        => item with { Status = status };

    [Fact]
    public async Task Refresh_UnchangedStatuses_DoesNotRefetchMemberDirectory()
    {
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Running, TimeSpan.Zero));
        await screen.LoadAsync();

        await screen.RefreshAsync();
        await screen.RefreshAsync();
        await screen.RefreshAsync();

        _ = await client.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_StatusChanged_RefetchesMemberDirectory()
    {
        DataSubjectRequestSnapshot running = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running, TimeSpan.Zero);
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(running);
        await screen.LoadAsync();
        Assert.Equal("An", screen.Subject(running).Name);

        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[WithStatus(running, DataSubjectRequestStatus.Completed)])));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[])));
        await screen.RefreshAsync();

        _ = await client.Members.Received(2).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal(string.Empty, screen.Subject(running).Name);
    }

    [Fact]
    public async Task Refresh_FailedNamesFetchAfterStatusChange_IsRetriedOnNextPoll()
    {
        DataSubjectRequestSnapshot running = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running, TimeSpan.Zero);
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(running);
        await screen.LoadAsync();
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[WithStatus(running, DataSubjectRequestStatus.Completed)])));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Fault, (IReadOnlyList<AdminMemberSnapshot>)[])));
        await screen.RefreshAsync();
        Assert.Equal("An", screen.Subject(running).Name);

        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[])));
        await screen.RefreshAsync();

        _ = await client.Members.Received(3).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal(string.Empty, screen.Subject(running).Name);

        await screen.RefreshAsync();
        _ = await client.Members.Received(3).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_BeforeNamesLoaded_FetchesThem()
    {
        DataSubjectRequestSnapshot item = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Running, TimeSpan.Zero);
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(item);

        await screen.RefreshAsync();

        _ = await client.Members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal("An", screen.Subject(item).Name);
    }

    [Fact]
    public async Task Load_AlwaysRefetchesMemberDirectory()
    {
        (ISocketSession client, DataRequestsScreen screen) = NewScreen(Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Running, TimeSpan.Zero));

        await screen.LoadAsync();
        await screen.LoadAsync();

        _ = await client.Members.Received(2).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_KeepsOlderLoadedPages()
    {
        List<DataSubjectRequestSnapshot> page = [];
        for (int i = 0; i < 50; i++)
        {
            page.Add(Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.FromMinutes(-i)));
        }

        DataSubjectRequestSnapshot older = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, TimeSpan.FromDays(-30));
        (ISocketSession client, DataRequestsScreen screen) = NewScreen([.. page]);
        await screen.LoadAsync();
        Assert.True(screen.HasMore);
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), page[^1].RequestId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[older])));
        await screen.LoadMoreAsync();
        Assert.Equal(51, screen.Items.Count);

        await screen.LoadAsync();

        Assert.Equal(51, screen.Items.Count);
        Assert.Equal(older.RequestId, screen.Items[^1].RequestId);
    }

    private static DataSubjectRequestSnapshot About(
        Guid member,
        DataSubjectRequestKind kind = DataSubjectRequestKind.Export,
        DataSubjectRequestStatus status = DataSubjectRequestStatus.Completed,
        TimeSpan requested = default)
        => new(Guid.CreateVersion7(), kind, status, member, Ms(requested), Ms(TimeSpan.FromDays(15) + requested), 0, 0, false);

    private static (OpStatus, MemberProfileSnapshot?) Profile(Guid member, string name)
        => (OpStatus.Ok, new MemberProfileSnapshot(member, name, string.Empty, string.Empty, string.Empty, MemberGender.Unspecified, 0, 0, 0, Guid.Empty, Guid.Empty));

    private static void Serve(ISocketSession client, OpStatus list, params DataSubjectRequestSnapshot[] items)
    {
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)items)));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((list, (IReadOnlyList<AdminMemberSnapshot>)[])));
        _ = client.Members.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(Profile(call.ArgAt<Guid>(0), "Ai")));
    }

    private static DataRequestsScreen Open(ISocketSession client, TimeProvider? time = null, SubjectProfiles? profiles = null, Func<string, bool>? can = null)
        => new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, can ?? (static _ => true), time ?? new FakeTimeProvider(s_now), profiles);

    private static int Lookups(ISocketSession client) => FakeMemberDirectory.Lookups(client.Members);

    private static DataSubjectRequestSnapshot[] Many(int count)
        => [.. Enumerable.Range(0, count).Select(static i => About(Guid.CreateVersion7(), requested: TimeSpan.FromMinutes(-i)))];

    [Theory]
    [InlineData("status")]
    [InlineData("rejection")]
    [InlineData("right")]
    public async Task ListRefused_EachSubjectIsAskedOnce_AndReadsRight(string refusal)
    {
        DataSubjectRequestSnapshot named = About(Guid.CreateVersion7());
        DataSubjectRequestSnapshot disabled = About(Guid.CreateVersion7());
        DataSubjectRequestSnapshot erased = About(Guid.CreateVersion7(), DataSubjectRequestKind.MemberErasure);
        DataSubjectRequestSnapshot failed = About(Guid.CreateVersion7());
        DataSubjectRequestSnapshot dropped = About(Guid.CreateVersion7());
        DataSubjectRequestSnapshot again = About(named.SubjectMemberId);
        DataSubjectRequestSnapshot contact = About(Guid.Empty, DataSubjectRequestKind.ContactErasure);
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, named, disabled, erased, failed, dropped, again, contact);
        if (refusal == "rejection")
        {
            _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)>(
                new RequestRejectedException(ProtocolReason.UNAUTHORIZED, ProtocolAdvice.NONE, 0x1010, 1, TimeSpan.Zero, 0)));
        }

        _ = client.Members.GetMemberProfileAsync(named.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Profile(named.SubjectMemberId, "An")));
        _ = client.Members.GetMemberProfileAsync(disabled.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Profile(disabled.SubjectMemberId, "Bình")));
        _ = client.Members.GetMemberProfileAsync(erased.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Profile(erased.SubjectMemberId, string.Empty)));
        _ = client.Members.GetMemberProfileAsync(failed.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.Fault, null)));
        _ = client.Members.GetMemberProfileAsync(dropped.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<(OpStatus, MemberProfileSnapshot?)>(new IOException("down")));
        using DataRequestsScreen screen = Open(client, can: refusal == "right" ? static n => n != AdminPermissions.MemberRead : null);

        await screen.LoadAsync();
        await screen.RefreshAsync();
        await screen.RefreshAsync();

        Assert.Equal(new SubjectLabel(SubjectState.Named, "An"), screen.Subject(named));
        Assert.Equal(new SubjectLabel(SubjectState.Named, "Bình"), screen.Subject(disabled));
        Assert.Equal(SubjectState.Erased, screen.Subject(erased).State);
        Assert.Equal(SubjectState.Unavailable, screen.Subject(failed).State);
        Assert.Equal(SubjectState.Unavailable, screen.Subject(dropped).State);
        Assert.Null(screen.ErrorKey);
        Assert.Equal(5, Lookups(client));
        _ = await client.Members.Received(refusal == "right" ? 0 : 1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListRefused_AnExplicitLoadAsksForTheListAgain_ButNoProfileTwice()
    {
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, item);
        using DataRequestsScreen screen = Open(client);

        await screen.LoadAsync();
        await screen.LoadAsync();

        _ = await client.Members.Received(2).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal(1, Lookups(client));
    }

    [Fact]
    public async Task Subject_WhileTheListAndTheProfileAreOut_IsLoading()
    {
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, item);
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> list = new();
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> profile = new();
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(list.Task);
        _ = client.Members.GetMemberProfileAsync(item.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(profile.Task);
        using DataRequestsScreen screen = Open(client);
        int changes = 0;
        screen.Changed += () => changes++;

        Task load = screen.LoadAsync();
        Assert.Equal(SubjectState.Loading, screen.Subject(item).State);
        Assert.Equal(0, Lookups(client));
        list.SetResult((OpStatus.Forbidden, []));
        await load.ConfigureAwait(true);
        Assert.Equal(SubjectState.Loading, screen.Subject(item).State);

        profile.SetResult(Profile(item.SubjectMemberId, "An"));
        await PortalPageHarness.UntilAsync(() => changes == 1);

        Assert.Equal("An", screen.Subject(item).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListFailedAndNeverRead_SaysNotAvailable_AndAsksNoProfile(bool thrown)
    {
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Fault, item);
        if (thrown)
        {
            _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromException<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)>(new IOException("down")));
        }

        using DataRequestsScreen screen = Open(client);

        await screen.LoadAsync();

        Assert.Equal(SubjectState.Unavailable, screen.Subject(item).State);
        Assert.Equal(0, Lookups(client));
    }

    [Fact]
    public async Task ListAllowed_OnlyAMemberItDoesNotHoldCostsAProfile()
    {
        DataSubjectRequestSnapshot listed = About(s_member);
        DataSubjectRequestSnapshot gone = About(Guid.CreateVersion7(), DataSubjectRequestKind.MemberErasure);
        DataSubjectRequestSnapshot missing = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Ok, listed, gone, missing);
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)
        [
            new(s_member, "An", "an@acme.vn", MemberStatus.Active, false, [], 0, 0, 0),
            new(gone.SubjectMemberId, string.Empty, string.Empty, MemberStatus.Disabled, false, [], 0, 0, 0),
        ])));
        using DataRequestsScreen screen = Open(client);

        await screen.LoadAsync();

        Assert.Equal("An", screen.Subject(listed).Name);
        Assert.Equal(SubjectState.Erased, screen.Subject(gone).State);
        Assert.Equal("Ai", screen.Subject(missing).Name);
        Assert.Equal(1, Lookups(client));
        _ = await client.Members.Received(1).GetMemberProfileAsync(missing.SubjectMemberId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MoreSubjectsThanTheLimit_AreNamedOverTime_AcrossVisits()
    {
        DataSubjectRequestSnapshot[] items = Many(25);
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, items);
        FakeTimeProvider time = new(s_now);
        SubjectProfiles profiles = new();
        using (DataRequestsScreen first = Open(client, time, profiles))
        {
            await first.LoadAsync();
            Assert.Equal(SubjectProfiles.Budget, Lookups(client));
        }

        using DataRequestsScreen screen = Open(client, time, profiles);
        await screen.LoadAsync();
        time.Advance(SubjectProfiles.Window - TimeSpan.FromSeconds(1));
        Assert.Equal(10, Lookups(client));
        Assert.Equal(SubjectState.Loading, screen.Subject(items[^1]).State);

        time.Advance(TimeSpan.FromSeconds(1));
        await PortalPageHarness.UntilAsync(() => Lookups(client) == 20);
        await PortalPageHarness.UntilAsync(() =>
        {
            time.Advance(TimeSpan.FromSeconds(1));
            return Lookups(client) == 25;
        });

        await PortalPageHarness.UntilAsync(() => items.All(i => screen.Subject(i).State == SubjectState.Named));
        Assert.Null(screen.ErrorKey);
    }

    [Fact]
    public async Task ReturningWhileAProfileIsOut_WaitsForItInsteadOfAskingAgain()
    {
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, item);
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> late = new();
        _ = client.Members.GetMemberProfileAsync(item.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(late.Task);
        SubjectProfiles profiles = new();
        DataRequestsScreen left = Open(client, profiles: profiles);
        await left.LoadAsync();
        left.Dispose();

        using DataRequestsScreen screen = Open(client, profiles: profiles);
        int changes = 0;
        screen.Changed += () => changes++;
        await screen.LoadAsync();
        late.SetResult(Profile(item.SubjectMemberId, "An"));
        await PortalPageHarness.UntilAsync(() => changes == 1);

        Assert.Equal("An", screen.Subject(item).Name);
        Assert.Equal(1, Lookups(client));
    }

    [Fact]
    public async Task LeavingThePage_EndsTheAsking()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, Many(25));
        FakeTimeProvider time = new(s_now);
        DataRequestsScreen screen = Open(client, time);
        await screen.LoadAsync();

        screen.Dispose();
        time.Advance(SubjectProfiles.Window);
        await Task.Delay(50);

        Assert.Equal(10, Lookups(client));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerLimitReached_WaitsAndAsksAgain_WithoutAnError(bool thrown)
    {
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, item);
        Task<(OpStatus, MemberProfileSnapshot?)> limited = thrown
            ? Task.FromException<(OpStatus, MemberProfileSnapshot?)>(
                new RequestRejectedException(ProtocolReason.RATE_LIMITED, ProtocolAdvice.NONE, 0x101A, 1, TimeSpan.Zero, 0))
            : Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.RateLimited, null));
        _ = client.Members.GetMemberProfileAsync(item.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(limited, Task.FromResult(Profile(item.SubjectMemberId, "An")));
        FakeTimeProvider time = new(s_now);
        using DataRequestsScreen screen = Open(client, time);

        await screen.LoadAsync();
        Assert.Equal(SubjectState.Loading, screen.Subject(item).State);
        Assert.Equal(1, Lookups(client));

        time.Advance(SubjectProfiles.Window);
        await PortalPageHarness.UntilAsync(() => screen.Subject(item).State == SubjectState.Named);

        Assert.Equal(2, Lookups(client));
        Assert.Null(screen.ErrorKey);
    }

    [Fact]
    public async Task ErasureThatCompletes_ReadsTheProfileAgain_Once()
    {
        DataSubjectRequestSnapshot running = About(Guid.CreateVersion7(), DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running);
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, running);
        using DataRequestsScreen screen = Open(client);
        await screen.LoadAsync();
        Assert.Equal("Ai", screen.Subject(running).Name);

        DataSubjectRequestSnapshot done = running with { Status = DataSubjectRequestStatus.Completed };
        Serve(client, OpStatus.Forbidden, done);
        _ = client.Members.GetMemberProfileAsync(running.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Profile(running.SubjectMemberId, string.Empty)));
        await screen.RefreshAsync();
        await screen.RefreshAsync();

        Assert.Equal(SubjectState.Erased, screen.Subject(done).State);
        Assert.Equal(2, Lookups(client));
    }

    [Fact]
    public async Task ErasureThatCompletesWhileTheProfileIsOut_DropsTheLateName()
    {
        DataSubjectRequestSnapshot running = About(Guid.CreateVersion7(), DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running);
        ISocketSession client = Substitute.For<ISocketSession>();
        Serve(client, OpStatus.Forbidden, running);
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> late = new();
        _ = client.Members.GetMemberProfileAsync(running.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(late.Task, Task.FromResult(Profile(running.SubjectMemberId, string.Empty)));
        using DataRequestsScreen screen = Open(client);
        await screen.LoadAsync();

        Serve(client, OpStatus.Forbidden, running with { Status = DataSubjectRequestStatus.Completed });
        _ = client.Members.GetMemberProfileAsync(running.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Profile(running.SubjectMemberId, string.Empty)));
        await screen.RefreshAsync();
        late.SetResult(Profile(running.SubjectMemberId, "An"));

        await PortalPageHarness.UntilAsync(() => screen.Subject(running).State != SubjectState.Loading);
        Assert.Equal(SubjectState.Erased, screen.Subject(running).State);
    }

    private static async Task<DataRequestsScreen> OpenWithOlderPageAsync(
        ISocketSession client, FakeTimeProvider time, DataSubjectRequestSnapshot[] first, DataSubjectRequestSnapshot older)
    {
        Serve(client, OpStatus.Forbidden, first);
        DataRequestsScreen screen = Open(client, time);
        await screen.LoadAsync().ConfigureAwait(true);

        // Stands for a page past the ones a load reads: only "load more" lists it.
        ServeOlder(client, first[^1].RequestId, OpStatus.Ok, older);
        await PortalPageHarness.UntilAsync(() =>
        {
            time.Advance(TimeSpan.FromSeconds(1));
            return first.All(i => screen.Subject(i).State == SubjectState.Named);
        }).ConfigureAwait(true);
        time.Advance(SubjectProfiles.Window);
        return screen;
    }

    [Fact]
    public async Task ListRefused_SubjectsOfAnOlderPageAreNamed()
    {
        DataSubjectRequestSnapshot older = About(Guid.CreateVersion7(), requested: TimeSpan.FromDays(-30));
        ISocketSession client = Substitute.For<ISocketSession>();
        using DataRequestsScreen screen = await OpenWithOlderPageAsync(client, new FakeTimeProvider(s_now), Many(50), older);

        await screen.LoadMoreAsync();

        Assert.Equal(SubjectState.Named, screen.Subject(older).State);
        Assert.Equal(51, Lookups(client));
    }

    [Fact]
    public async Task ErasureListedOnAnOlderPage_DropsANameReadBefore()
    {
        DataSubjectRequestSnapshot[] first = Many(50);
        DataSubjectRequestSnapshot older = About(first[0].SubjectMemberId, DataSubjectRequestKind.MemberErasure, requested: TimeSpan.FromDays(-30));
        ISocketSession client = Substitute.For<ISocketSession>();
        using DataRequestsScreen screen = await OpenWithOlderPageAsync(client, new FakeTimeProvider(s_now), first, older);
        _ = client.Members.GetMemberProfileAsync(older.SubjectMemberId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Profile(older.SubjectMemberId, string.Empty)));

        await screen.LoadMoreAsync();

        Assert.Equal(SubjectState.Erased, screen.Subject(first[0]).State);
    }

    [Fact]
    public async Task Answers_BelongToTheSignIn()
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"])));
        DataSubjectRequestSnapshot item = About(Guid.CreateVersion7());
        Serve(session, OpStatus.Forbidden, item);
        FakeSocketSessionFactory factory = new();
        factory.Enqueue(session);
        InMemoryVault vault = new() { Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner") };
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", factory, vault, new RecordingLock(), new FakeTimeProvider(), InMemoryServerKeyStore.ConfiguredTrust(options));
        await using ConfiguredAsyncDisposable scope = admin.ConfigureAwait(true);
        await admin.StartAsync();
        using DataRequestsScreen screen = Open(session, profiles: SubjectProfiles.Of(admin));
        await screen.LoadAsync();

        using DataRequestsScreen next = Open(session, profiles: SubjectProfiles.Of(admin));
        await next.LoadAsync();
        Assert.Equal(1, Lookups(session));
        Assert.Equal("Ai", next.Subject(item).Name);

        DataSubjectRequestSnapshot slow = About(Guid.CreateVersion7());
        Serve(session, OpStatus.Forbidden, item, slow);
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> late = new();
        _ = session.Members.GetMemberProfileAsync(slow.SubjectMemberId, Arg.Any<CancellationToken>()).Returns(late.Task);
        using DataRequestsScreen live = new(
            () => admin.Compliance, () => admin.Members, () => admin.ChannelAccounts, admin.Can, profiles: SubjectProfiles.Of(admin));
        await live.LoadAsync();

        await admin.SignOutAsync();
        await Task.Run(() => late.SetResult(Profile(slow.SubjectMemberId, "An"))).ConfigureAwait(true);

        Assert.Equal(SubjectState.Loading, live.Subject(item).State);
        Assert.Equal(SubjectState.Loading, live.Subject(slow).State);
    }

    [Theory]
    [InlineData(AdminPermissions.ExportMember, true, true)]
    [InlineData(AdminPermissions.ExportMember, false, false)]
    [InlineData(AdminPermissions.EraseMember, true, true)]
    [InlineData(AdminPermissions.MemberRead, true, false)]
    public void CustomerRequest_NeedsThePageAndTheRightToReadConversations(string right, bool conversations, bool shown)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        using DataRequestsScreen screen = Open(client, can: n => n == right || (conversations && n == AdminPermissions.ConversationRead));

        Assert.Equal(shown, screen.CanRequestForCustomer);
    }

    [Fact]
    public void View_RequiresExportOrErasePermission()
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        using DataRequestsScreen none = new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static _ => false);
        using DataRequestsScreen erase = new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static n => n == AdminPermissions.EraseMember);

        Assert.False(none.CanView);
        Assert.True(erase.CanView);
    }

    [Fact]
    public async Task OpenGroupSender_AccountListCannotBeSent_OpensTheDialogWithTheNetworkError()
    {
        (ISocketSession client, DataRequestsScreen screen) = NewScreen();
        _ = client.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ListChannelAccountsOutcome>(new IOException("down")));

        await screen.OpenGroupSenderAsync();

        Assert.True(screen.GroupSender.IsOpen);
        Assert.Empty(screen.GroupSender.Accounts);
        Assert.Equal(ScreenErrors.Network, screen.GroupSender.ErrorKey);
    }

    [Fact]
    public async Task OpenGroupSender_AccountListRefused_ShowsTheStatusError()
    {
        (ISocketSession client, DataRequestsScreen screen) = NewScreen();
        _ = client.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Forbidden, [], false)));

        await screen.OpenGroupSenderAsync();

        Assert.True(screen.GroupSender.IsOpen);
        Assert.Equal("Error_Forbidden", screen.GroupSender.ErrorKey);
    }

    [Fact]
    public async Task Poll_RefreshesEveryTenSecondsWhileActive_AndStopsOnDispose()
    {
        DataSubjectRequestSnapshot running = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Running, TimeSpan.Zero);
        ISocketSession client = Substitute.For<ISocketSession>();
        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[running])));
        FakeTimeProvider time = new(s_now);
        DataRequestsScreen screen = new(() => client.Compliance, () => client.Members, () => client.ChannelAccounts, static n => n != AdminPermissions.MemberRead, time);
        TaskCompletionSource polled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.Changed += () => polled.TrySetResult();
        await screen.LoadAsync();

        time.Advance(TimeSpan.FromSeconds(10));
        await polled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        screen.Dispose();
        time.Advance(TimeSpan.FromSeconds(30));

        _ = await client.Compliance.Received(2).ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void KindStatusAndSize_MapToKeysThatExistInBothLanguages()
    {
        List<string> keys = [];
        foreach (DataSubjectRequestKind kind in Enum.GetValues<DataSubjectRequestKind>())
        {
            keys.Add(DataRequestsScreen.KindKey(kind));
            if (DataRequestsScreen.SubjectKey(kind) is { } subject)
            {
                keys.Add(subject);
            }
        }

        keys.AddRange(Enum.GetValues<DataSubjectRequestStatus>().Select(DataRequestsScreen.StatusKey));

        foreach (string file in new[] { "Resources/Strings.resx", "Resources/Strings.en.resx" })
        {
            HashSet<string> texts = [.. XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data").Select(static d => d.Attribute("name")!.Value)];
            Assert.All(keys, key => Assert.Contains(key, texts));
        }

        Assert.Equal("danger", DataRequestsScreen.StatusBadge(DataSubjectRequestStatus.Blocked));
        Assert.Equal("1 KB", DataRequestsScreen.FormatSize(10));
        Assert.Equal("1.5 MB", DataRequestsScreen.FormatSize(1536 * 1024));
    }
}
