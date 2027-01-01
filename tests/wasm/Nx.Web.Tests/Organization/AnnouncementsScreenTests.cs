// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Organizations;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Session;
using NSubstitute;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class AnnouncementsScreenTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone("utc+7", TimeSpan.FromHours(7), "utc+7", "utc+7");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 1, 0, 0, TimeSpan.Zero);

    private readonly IAnnouncementSocketClient _client = Substitute.For<IAnnouncementSocketClient>();

    private static ManagedAnnouncementSnapshot Row(AnnouncementState state, int startsInDays = 0, string title = "Nghỉ lễ")
        => new(Guid.CreateVersion7(), title, "Nội dung", AnnouncementLevel.Normal, s_now.AddDays(startsInDays), s_now.AddDays(startsInDays + 3),
            state, "Trần Thị Bình", false, 4, s_now);

    private void Answer(bool hasMore, params ManagedAnnouncementSnapshot[] rows)
        => _client.ListAnnouncementsAsync(Arg.Any<ManagedAnnouncementSnapshot?>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<ManagedAnnouncementSnapshot>)rows, hasMore));

    private AnnouncementsScreen Create(bool may = true)
        => new(() => _client, node => may && node == AdminPermissions.AnnouncementManage, new FakeTimeProvider(s_now), s_zone);

    private static AnnouncementsScreen Filled(AnnouncementsScreen screen, string title = "Họp phụ huynh", string body = "Phòng 2")
    {
        screen.OpenCreate();
        screen.Draft!.Title = title;
        screen.Draft.Body = body;
        screen.Draft.EndText = "2026-12-30T17:00";
        return screen;
    }

    [Theory]
    [InlineData(AnnouncementEnd.OneDay, 1)]
    [InlineData(AnnouncementEnd.ThreeDays, 3)]
    [InlineData(AnnouncementEnd.OneWeek, 7)]
    public void EndOf_CountsTheChosenDaysFromTheStart(AnnouncementEnd end, int days)
    {
        using AnnouncementsScreen screen = this.Create();
        screen.OpenCreate();
        screen.Draft!.End = end;
        screen.Draft.StartsNow = true;

        Assert.Equal(s_now.AddDays(days), screen.EndOf(screen.Draft));

        // 2026-12-26 08:00 in the reader's zone.
        screen.Draft.StartsNow = false;
        screen.Draft.StartText = "2026-12-26T08:00";
        Assert.Equal(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(7)).AddDays(days), screen.EndOf(screen.Draft));
    }

    [Fact]
    public void EndOf_AnOwnDate_IsThatDate_AndANewDraftLastsAWeek()
    {
        using AnnouncementsScreen screen = this.Create();
        screen.OpenCreate();
        Assert.Equal(AnnouncementEnd.OneWeek, screen.Draft!.End);

        screen.Draft.EndText = "2026-12-30T17:00";

        Assert.Equal(AnnouncementEnd.OwnDate, screen.Draft.End);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 17, 0, 0, TimeSpan.FromHours(7)), screen.EndOf(screen.Draft));
    }

    [Fact]
    public async Task Load_AsksOnce_AndSortsByState()
    {
        this.Answer(false, Row(AnnouncementState.Planned, 2), Row(AnnouncementState.Active), Row(AnnouncementState.Ended, -9), Row(AnnouncementState.Withdrawn, -1));
        using AnnouncementsScreen screen = this.Create();

        await screen.LoadAsync();

        _ = Assert.Single(screen.Planned);
        _ = Assert.Single(screen.Active);
        Assert.Equal(2, screen.Past.Count);
        _ = await _client.Received(1).ListAnnouncementsAsync(null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Load_WhenTheServerRefuses_OffersTheReasonAndKeepsNothing()
    {
        _ = _client.ListAnnouncementsAsync(Arg.Any<ManagedAnnouncementSnapshot?>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Forbidden, (IReadOnlyList<ManagedAnnouncementSnapshot>)[], false));
        using AnnouncementsScreen screen = this.Create(may: false);

        await screen.LoadAsync();

        Assert.False(screen.IsLoaded);
        Assert.Equal("Error_Forbidden", screen.ListErrorKey);
        Assert.False(screen.CanManage);
    }

    [Fact]
    public async Task LoadMore_ContinuesAfterTheLastRow()
    {
        ManagedAnnouncementSnapshot first = Row(AnnouncementState.Ended, -5);
        this.Answer(true, first);
        using AnnouncementsScreen screen = this.Create();
        await screen.LoadAsync();
        this.Answer(false, Row(AnnouncementState.Ended, -20));

        await screen.LoadMoreAsync();

        Assert.Equal(2, screen.Past.Count);
        Assert.False(screen.HasMore);
        _ = await _client.Received(1).ListAnnouncementsAsync(first, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadMore_SaysThatOlderOnesAreComing_UntilALoadTakesOver()
    {
        this.Answer(true, Row(AnnouncementState.Ended, -5));
        using AnnouncementsScreen screen = this.Create();
        await screen.LoadAsync();
        TaskCompletionSource<(OpStatus, IReadOnlyList<ManagedAnnouncementSnapshot>, bool)> older = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _client.ListAnnouncementsAsync(Arg.Any<ManagedAnnouncementSnapshot?>(), Arg.Any<CancellationToken>()).Returns(older.Task);

        Task more = screen.LoadMoreAsync();

        Assert.True(screen.IsLoadingMore);
        Assert.False(screen.IsLoading);

        this.Answer(false, Row(AnnouncementState.Active));
        await screen.LoadAsync();

        Assert.False(screen.IsLoadingMore);
        older.SetResult((OpStatus.Ok, [Row(AnnouncementState.Ended, -20)], false));
        await more.ConfigureAwait(true);
        Assert.False(screen.IsLoadingMore);
        Assert.Empty(screen.Past);
    }

    [Theory]
    [InlineData("  ", "x", "2026-12-30T17:00", "Announcements_Error_Title")]
    [InlineData("t", "x", "", "Announcements_Error_End")]
    [InlineData("t", "x", "2026-12-23T07:00", "Announcements_Error_EndBeforeStart")]
    [InlineData("t", "x", "2027-04-30T07:00", "Announcements_Error_TooLong")]
    public void Preview_ExplainsWhatCannotBeSent(string title, string body, string end, string expected)
    {
        using AnnouncementsScreen screen = this.Create();
        _ = Filled(screen, title, body);
        screen.Draft!.EndText = end;

        Assert.False(screen.ShowPreview());

        Assert.Equal(expected, screen.EditorErrorKey);
        Assert.Null(screen.Preview);
    }

    [Fact]
    public void Preview_RefusesATitleOrTextOverItsLimit()
    {
        using AnnouncementsScreen screen = this.Create();
        _ = Filled(screen, new string('a', AnnouncementsScreen.MaxTitleLength + 1));
        Assert.False(screen.ShowPreview());
        Assert.Equal("Announcements_Error_Title", screen.EditorErrorKey);

        _ = Filled(screen, "t", new string('a', AnnouncementsScreen.MaxBodyLength + 1));
        Assert.False(screen.ShowPreview());
        Assert.Equal("Announcements_Error_Body", screen.EditorErrorKey);
    }

    [Fact]
    public async Task Send_NeedsThePreviewFirst_AndReadsTimesInTheBrowsersZone()
    {
        this.Answer(false);
        _ = _client.CreateAnnouncementAsync(Arg.Any<AnnouncementText>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        using AnnouncementsScreen screen = this.Create();
        _ = Filled(screen, "  Nghỉ Tết Nguyên đán  ", "Dòng một\r\nDòng hai");
        screen.Draft!.IsImportant = true;

        Assert.False(await screen.SendAsync());
        Assert.True(screen.ShowPreview());
        Assert.True(await screen.SendAsync());

        _ = await _client.Received(1).CreateAnnouncementAsync(
            new AnnouncementText("Nghỉ Tết Nguyên đán", "Dòng một\nDòng hai", AnnouncementLevel.Important, null, new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero)),
            Arg.Any<CancellationToken>());
        Assert.Null(screen.Draft);
    }

    [Fact]
    public async Task Send_TheSixthAtOnce_KeepsTheEditorAndSaysWhy()
    {
        _ = _client.CreateAnnouncementAsync(Arg.Any<AnnouncementText>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Conflict);
        using AnnouncementsScreen screen = this.Create();
        _ = Filled(screen);
        _ = screen.ShowPreview();

        Assert.False(await screen.SendAsync());

        Assert.Equal("Announcements_Error_Limit", screen.EditorErrorKey);
        Assert.Equal("Họp phụ huynh", screen.Draft!.Title);
    }

    [Fact]
    public async Task Correcting_OneThatHasStartedMeanwhile_SaysSoAndReloads()
    {
        ManagedAnnouncementSnapshot planned = Row(AnnouncementState.Planned, 2);
        this.Answer(false, planned);
        _ = _client.UpdateAnnouncementAsync(planned.AnnouncementId, Arg.Any<AnnouncementText>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Stale);
        using AnnouncementsScreen screen = this.Create();
        screen.OpenEdit(planned);
        Assert.Equal("2026-12-25T08:00", screen.Draft!.StartText);
        Assert.True(screen.ShowPreview());

        Assert.False(await screen.SendAsync());

        Assert.Equal("Announcements_Error_Stale", screen.EditorErrorKey);
        _ = await _client.Received(1).ListAnnouncementsAsync(null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correcting_OneThatSomebodyElseCorrected_KeepsTheTypedTextAndSaysSo()
    {
        ManagedAnnouncementSnapshot planned = Row(AnnouncementState.Planned, 2);
        ManagedAnnouncementSnapshot theirs = planned with { Title = "Của người khác", UpdatedAt = s_now.AddMinutes(1) };
        this.Answer(false, theirs);
        _ = _client.UpdateAnnouncementAsync(planned.AnnouncementId, Arg.Any<AnnouncementText>(), planned.UpdatedAt, Arg.Any<CancellationToken>()).Returns(OpStatus.Stale);
        _ = _client.UpdateAnnouncementAsync(planned.AnnouncementId, Arg.Any<AnnouncementText>(), theirs.UpdatedAt, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        using AnnouncementsScreen screen = this.Create();
        screen.OpenEdit(planned);
        screen.Draft!.Title = "Của tôi";
        Assert.True(screen.ShowPreview());

        Assert.False(await screen.SendAsync());

        Assert.Equal("Announcements_Error_Changed", screen.EditorErrorKey);
        Assert.Equal("Của tôi", screen.Draft!.Title);
        Assert.Equal("Của người khác", Assert.Single(screen.Planned).Title);

        // Sending again, having been told, replaces their version.
        Assert.True(await screen.SendAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirming_EndsOrWithdraws_WhatWasAsked(bool withdraw)
    {
        ManagedAnnouncementSnapshot active = Row(AnnouncementState.Active);
        this.Answer(false);
        _ = _client.EndAnnouncementAsync(active.AnnouncementId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = _client.WithdrawAnnouncementAsync(active.AnnouncementId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        using AnnouncementsScreen screen = this.Create();
        if (withdraw)
        {
            screen.RequestWithdraw(active);
        }
        else
        {
            screen.RequestEnd(active);
        }

        Assert.True(await screen.ConfirmPendingAsync());

        _ = await _client.Received(withdraw ? 0 : 1).EndAnnouncementAsync(active.AnnouncementId, Arg.Any<CancellationToken>());
        _ = await _client.Received(withdraw ? 1 : 0).WithdrawAnnouncementAsync(active.AnnouncementId, Arg.Any<CancellationToken>());
        Assert.Null(screen.Pending);
    }

    [Fact]
    public async Task AChangePush_AsksThePageToLoadAgain()
    {
        Action? push = null;
        _ = _client.SubscribeAnnouncementsChanged(Arg.Do<Action>(a => push = a)).Returns(Substitute.For<IDisposable>());
        this.Answer(false);
        using AnnouncementsScreen screen = this.Create();
        int raised = 0;
        screen.Changed += () => raised++;
        await screen.LoadAsync();

        push!();

        Assert.Equal(1, raised);
    }
}
