// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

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
    public async Task List_RendersQueue_NewestFirst_WithOverdueBadge()
    {
        DataSubjectRequestSnapshot newest = Item(DataSubjectRequestKind.Export, DataSubjectRequestStatus.Queued, TimeSpan.Zero);
        DataSubjectRequestSnapshot older = Item(DataSubjectRequestKind.MemberErasure, DataSubjectRequestStatus.Running, TimeSpan.FromDays(-20), overdue: true);
        (_, DataRequestsScreen screen) = NewScreen(newest, older);

        await screen.LoadAsync();

        Assert.Equal([newest.RequestId, older.RequestId], [.. screen.Items.Select(static i => i.RequestId)]);
        Assert.False(screen.Items[0].IsOverdue);
        Assert.True(screen.Items[1].IsOverdue);
        Assert.Equal("An", screen.SubjectName(newest));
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
            .Returns(Task.FromResult((OpStatus.Ok, (DataSubjectExportDownloadSnapshot?)new DataSubjectExportDownloadSnapshot("https://example.test/x", 1, "f.zip"))));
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
        Assert.Equal("An", screen.SubjectName(running));

        _ = client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<DataSubjectRequestSnapshot>)[WithStatus(running, DataSubjectRequestStatus.Completed)])));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[])));
        await screen.RefreshAsync();

        _ = await client.Members.Received(2).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Null(screen.SubjectName(running));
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
        Assert.Equal("An", screen.SubjectName(running));

        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[])));
        await screen.RefreshAsync();

        _ = await client.Members.Received(3).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Null(screen.SubjectName(running));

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
        Assert.Equal("An", screen.SubjectName(item));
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
