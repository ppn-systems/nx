// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms.Search;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomMessageSearchFilterTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d5a1");
    private static readonly Guid s_selfId = Guid.Parse("01930000-0000-7000-8000-00000000d5a2");
    private static readonly Guid s_otherId = Guid.Parse("01930000-0000-7000-8000-00000000d5a3");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // Two hours ahead of UTC, three in summer; the summer clock starts at midnight and ends at one.
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.CreateCustomTimeZone(
        "test",
        TimeSpan.FromHours(2),
        "test",
        "test",
        "test summer",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(2026, 1, 1),
                new DateTime(2026, 12, 31),
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 8),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1)),
        ]);

    private sealed record Sent(Guid RoomId, string Query, Guid? SenderId, DateTimeOffset? From, DateTimeOffset? To, MessageSearchCursor? Before);

    private sealed class Harness
    {
        public List<Sent> Calls { get; } = [];

        public List<ConversationMemberItem> Members { get; } =
        [
            new() { MemberId = s_selfId, DisplayName = "Lê Minh" },
            new() { MemberId = s_otherId, DisplayName = "Đặng Quốc Việt" },
        ];

        public int Hits { get; set; }

        public ChatMessageItem[]? Rows { get; set; }

        public RoomMessageSearchViewModel Vm { get; }

        public Harness()
        {
            IWorkspaceSession session = TestSessions.Substitute();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "scope",
                Server = null!,
                OrganizationId = Guid.CreateVersion7(),
                OrganizationName = "Trường A",
                MemberId = s_selfId,
                DisplayName = "Lê Minh",
            });
            _ = session.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
                .ReturnsForAnyArgs(call =>
                {
                    this.Calls.Add(new Sent(
                        call.ArgAt<Guid>(0),
                        call.ArgAt<string>(1),
                        call.ArgAt<Guid?>(2),
                        call.ArgAt<DateTimeOffset?>(3),
                        call.ArgAt<DateTimeOffset?>(4),
                        call.ArgAt<MessageSearchCursor?>(6)));
                    ChatMessageItem[] rows = this.Rows ?? [.. Enumerable.Range(0, this.Hits).Select(i => Row($"hit {i}", null, i))];
                    return Task.FromResult(new MessageSearchPage(OpStatus.Ok, rows));
                });
            FakeActiveRoomContext context = new()
            {
                ActiveRoomId = s_roomId,
                ActiveRoom = new ConversationRoomItem
                {
                    RoomId = s_roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                },
            };
            MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
            FakeTimeProvider time = new(s_now);
            time.SetLocalTimeZone(s_zone);
            this.Vm = new RoomMessageSearchViewModel(session, new LocalizationService(), time, context, jump, () => this.Members);
        }

        public Task SearchAsync() => this.Vm.ExecuteCommand.ExecuteAsync(null);

        public void ChooseSender(Guid? id)
        {
            this.Vm.RefreshSenders();
            this.Vm.Filters.SelectedSender = this.Vm.Filters.SenderOptions.Single(o => o.SenderId == id);
        }

        public void ChooseTime(SharedMediaTimeRange range)
            => this.Vm.Filters.SelectedTime = this.Vm.Filters.TimeOptions.Single(o => o.Range == range);
    }

    private static ChatMessageItem Row(string body, ChatAttachmentPreview? attachment, int age = 0)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_roomId,
            RoomSeq = 100 - age,
            SenderId = s_otherId,
            SenderName = "Việt",
            Body = body,
            Attachment = attachment,
            CreatedAtUtc = s_now.AddMinutes(-age - 1),
        };

    private static DateTime? Day(string? day)
        => day is null ? null : DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0, int second = 0, int millisecond = 0)
        => new(2026, month, day, hour, minute, second, millisecond, TimeSpan.Zero);

    [Fact]
    public async Task SenderAlone_SearchesWithoutText()
    {
        Harness h = new();
        h.ChooseSender(s_otherId);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal([new Sent(s_roomId, string.Empty, s_otherId, null, null, null)], h.Calls);
    }

    [Theory]
    [InlineData(SharedMediaTimeRange.Last7Days, 2026, 12, 11)]
    [InlineData(SharedMediaTimeRange.Last30Days, 2026, 11, 18)]
    [InlineData(SharedMediaTimeRange.Last3Months, 2026, 9, 18)]
    public async Task PresetAlone_SearchesFromThatInstant(SharedMediaTimeRange range, int year, int month, int day)
    {
        Harness h = new();
        h.ChooseTime(range);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal([new Sent(s_roomId, string.Empty, null, new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero), null, null)], h.Calls);
    }

    [Fact]
    public async Task ShortTextBesideAFilter_IsLeftOut_AndTheHintSaysSoWhileResultsShow()
    {
        Harness h = new() { Hits = 1 };
        LocalizationService loc = new();
        Assert.Equal(loc.SearchMinLengthHint, h.Vm.HintText);
        h.ChooseSender(s_selfId);
        Assert.Equal(loc.SearchByFiltersHint, h.Vm.HintText);
        List<string?> changed = [];
        h.Vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        h.Vm.Query = " a ";
        Assert.Contains(nameof(h.Vm.HintText), changed);
        Assert.Contains(nameof(h.Vm.ShowHint), changed);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal(string.Empty, Assert.Single(h.Calls).Query);
        Assert.Equal(loc.SearchShortTextLeftOutHint, h.Vm.HintText);
        Assert.True(h.Vm.ShowHint);

        h.Vm.Query = "ab";
        Assert.False(h.Vm.ShowHint);
    }

    [Fact]
    public async Task BothFiltersAndText_AreAllSent_AndAFilterAloneDoesNotSearch()
    {
        Harness h = new();
        h.ChooseSender(s_otherId);
        h.ChooseTime(SharedMediaTimeRange.Last7Days);
        Assert.Empty(h.Calls);
        h.Vm.Query = "báo cáo";

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal([new Sent(s_roomId, "báo cáo", s_otherId, s_now.AddDays(-7), null, null)], h.Calls);
    }

    [Fact]
    public async Task CustomWithoutADay_IsNoFilter()
    {
        Harness h = new();
        h.ChooseTime(SharedMediaTimeRange.Custom);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomDays_ReachFromTheFirstStartToTheLastEnd_AcrossAClockChange(bool reversed)
    {
        Harness h = new();
        h.ChooseTime(SharedMediaTimeRange.Custom);
        DateTime winter = new(2026, 3, 1);
        DateTime summer = new(2026, 3, 9);
        h.Vm.Filters.CustomFrom = reversed ? summer : winter;
        h.Vm.Filters.CustomTo = reversed ? winter : summer;

        await h.SearchAsync().ConfigureAwait(true);

        Sent sent = Assert.Single(h.Calls);
        Assert.Equal(Utc(2, 28, 22), sent.From);
        Assert.Equal(Utc(3, 9, 20, 59, 59, 999), sent.To);
    }

    [Fact]
    public async Task CustomDays_WhereMidnightIsSkippedOrComesTwice_StartAtTheFirstInstantOfTheDay()
    {
        Harness h = new();
        h.ChooseTime(SharedMediaTimeRange.Custom);

        // 8 March has no 00:00: the day starts at 01:00 summer time.
        h.Vm.Filters.CustomFrom = new DateTime(2026, 3, 8);
        await h.SearchAsync().ConfigureAwait(true);
        // 1 November has 00:00 twice: the day starts at the first.
        h.Vm.Filters.CustomFrom = new DateTime(2026, 11, 1);
        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal([Utc(3, 7, 22), Utc(10, 31, 21)], h.Calls.Select(c => c.From!.Value));
        Assert.All(h.Calls, c => Assert.Null(c.To));
    }

    // A picker takes typed dates, so the ends of the calendar can reach a search.
    [Theory]
    [InlineData(null, "9999-12-31")]
    [InlineData("0001-01-01", null)]
    [InlineData(null, "1960-05-01")]
    public async Task CustomDays_AtTheEdges_SearchAndKeepTheirBound(string? from, string? to)
    {
        Harness h = new();
        h.ChooseTime(SharedMediaTimeRange.Custom);
        h.Vm.Filters.CustomFrom = Day(from);
        h.Vm.Filters.CustomTo = Day(to);

        await h.SearchAsync().ConfigureAwait(true);

        Sent sent = Assert.Single(h.Calls);
        Assert.Equal(from is not null, sent.From is not null);
        Assert.Equal(to is not null, sent.To is not null);

        // Positive on the wire: zero and below read as no bound.
        Assert.True((sent.From ?? sent.To)!.Value.ToUnixTimeMilliseconds() > 0);
    }

    [Fact]
    public async Task LoadMore_KeepsTheFiltersOfItsSearch()
    {
        Harness h = new() { Hits = RoomMessageSearchViewModel.PageSize };
        h.ChooseSender(s_otherId);
        h.ChooseTime(SharedMediaTimeRange.Custom);
        h.Vm.Filters.CustomFrom = new DateTime(2026, 12, 1);
        h.Vm.Filters.CustomTo = new DateTime(2026, 12, 10);
        h.Vm.Query = "xx";
        await h.SearchAsync().ConfigureAwait(true);

        h.ChooseSender(s_selfId);
        h.ChooseTime(SharedMediaTimeRange.All);
        h.Vm.Query = "yy";
        await h.Vm.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(2, h.Calls.Count);
        _ = Assert.NotNull(h.Calls[1].Before);
        Assert.Equal(h.Calls[0], h.Calls[1] with { Before = null });
    }

    [Fact]
    public void Senders_AreAllThenMeThenTheMembersByName_FilteredWithoutAccents()
    {
        Harness h = new();
        LocalizationService loc = new();
        h.Members.Add(new ConversationMemberItem { MemberId = Guid.CreateVersion7(), DisplayName = "Bùi An" });

        h.Vm.RefreshSenders();

        Assert.Equal(
            [loc.MediaStorageSenderAllOption, loc.MediaStorageSenderYouOption, "Bùi An", "Đặng Quốc Việt"],
            h.Vm.Filters.SenderOptions.Select(o => o.Label));
        Assert.Equal(s_selfId, h.Vm.Filters.SenderOptions[1].SenderId);

        h.Vm.Filters.SenderQuery = "dang quoc";
        Assert.Equal(s_otherId, Assert.Single(h.Vm.Filters.VisibleSenderOptions).SenderId);
    }

    [Fact]
    public async Task Reset_ClearsTheFiltersAndTheMembersOffered()
    {
        Harness h = new();
        h.ChooseSender(s_otherId);
        h.ChooseTime(SharedMediaTimeRange.Last7Days);

        h.Vm.Reset();
        h.Vm.Query = "xx";
        await h.SearchAsync().ConfigureAwait(true);

        Assert.Null(Assert.Single(h.Vm.Filters.SenderOptions).SenderId);
        Assert.Equal([new Sent(s_roomId, "xx", null, null, null, null)], h.Calls);
    }

    [Theory]
    [InlineData("ảnh.png", "image/png", "ảnh.png", null)]
    [InlineData("", "image/png", null, "PreviewImageAttachment")]
    [InlineData("", "video/mp4", null, "PreviewVideoAttachment")]
    [InlineData("", "application/pdf", null, "PreviewFileAttachment")]
    public async Task HitWithoutText_ShowsItsFileNameOrItsKind(string fileName, string contentType, string? shown, string? key)
    {
        Harness h = new() { Rows = [Row(string.Empty, ChatAttachmentPreview.Create(Guid.CreateVersion7(), fileName, contentType, 3))] };
        h.ChooseSender(s_otherId);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal(shown ?? new LocalizationService().Get(key!), Assert.Single(h.Vm.Results).Snippet);
    }

    [Fact]
    public async Task HitWithTextAndAFile_ShowsTheText()
    {
        Harness h = new() { Rows = [Row("xem tệp này", ChatAttachmentPreview.Create(Guid.CreateVersion7(), "a.pdf", "application/pdf", 3))] };
        h.ChooseSender(s_otherId);

        await h.SearchAsync().ConfigureAwait(true);

        Assert.Equal("xem tệp này", Assert.Single(h.Vm.Results).Snippet);
    }
}
