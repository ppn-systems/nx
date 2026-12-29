// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

public sealed class SharedMediaTabViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_lan = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_binh = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid s_me = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    private static SharedMediaEntryViewModel Entry(string name, DateTimeOffset at, Guid sender, string senderName, bool mine = false, string label = "1 KB", SharedMediaKind kind = SharedMediaKind.Other, int senderColorIndex = 0)
        => new(
            new SharedMediaEntryContent
            {
                MessageId = Guid.NewGuid(),
                ObjectId = Guid.NewGuid(),
                FileName = name,
                SizeLabel = label,
                SenderName = senderName,
                TimestampText = string.Empty,
                SenderId = sender,
                IsMine = mine,
                CreatedAtUtc = at,
                Kind = kind,
                SenderColorIndex = senderColorIndex,
            },
            new SharedMediaRowActions
            {
                JumpToMessage = static _ => { },
                Download = static (_, _) => System.Threading.Tasks.Task.FromResult(true),
            });

    private static SharedMediaTabViewModel Tab(bool search = true, LocalizationService? loc = null, bool typeFilter = true, FakeTimeProvider? time = null)
        => new(loc ?? new LocalizationService(), time ?? new FakeTimeProvider(s_now), search, typeFilter);

    private static FakeTimeProvider TimeIn(TimeSpan offset)
    {
        FakeTimeProvider time = new(s_now);
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("test", offset, "test", "test"));
        return time;
    }

    private static List<SharedMediaEntryViewModel> Items(SharedMediaTabViewModel t)
        => [.. t.Groups.SelectMany(g => g.Items)];

    [Theory]
    [InlineData(1, 9999, 1)]
    [InlineData(9999, 1, 1)]
    [InlineData(1, 1900, 0)]
    public void CustomDaysAtTheEndsOfTheCalendar_StillFilter(int fromYear, int toYear, int shown)
    {
        SharedMediaTabViewModel tab = Tab(time: TimeIn(TimeSpan.FromHours(7)));
        tab.SetSource([Entry("a.txt", s_now, Guid.NewGuid(), "An")]);
        tab.SelectedTime = tab.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Custom);

        tab.CustomFrom = new DateTime(fromYear, 1, 1);
        tab.CustomTo = new DateTime(toYear, 12, 31);

        Assert.Equal(shown, tab.Groups.Sum(static g => g.Items.Count));
    }

    [Fact]
    public void SetSource_GroupsByLocalDate_NewestGroupFirst_KeepingItemOrder()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel a = Entry("a", s_now, s_lan, "Lan");
        SharedMediaEntryViewModel b = Entry("b", s_now.AddHours(-1), s_lan, "Lan");
        SharedMediaEntryViewModel c = Entry("c", s_now.AddDays(-1), s_lan, "Lan");
        SharedMediaEntryViewModel d = Entry("d", s_now.AddDays(-5), s_lan, "Lan");
        t.SetSource([a, b, c, d]);

        Assert.Equal(3, t.Groups.Count);
        Assert.Equal([a, b], t.Groups[0].Items);
        Assert.Equal([c], t.Groups[1].Items);
        Assert.Equal([d], t.Groups[2].Items);
    }

    [Fact]
    public void SetSource_GroupHeaders_UseFormatDateHeader()
    {
        LocalizationService loc = new();
        SharedMediaTabViewModel t = Tab(loc: loc);
        DateTimeOffset older = s_now.AddDays(-9);
        t.SetSource([Entry("a", s_now, s_lan, "Lan"), Entry("b", s_now.AddDays(-1), s_lan, "Lan"), Entry("c", older, s_lan, "Lan")]);

        Assert.Equal(RelativeTimeFormatter.FormatDateHeader(s_now, s_now, loc), t.Groups[0].Header);
        Assert.Equal(RelativeTimeFormatter.FormatDateHeader(s_now.AddDays(-1), s_now, loc), t.Groups[1].Header);
        Assert.Equal(RelativeTimeFormatter.FormatDateHeader(older, s_now, loc), t.Groups[2].Header);
    }

    [Fact]
    public void Query_OnFilesTab_FiltersByFileName_IgnoringCaseAndAccents()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel hit = Entry("Báo_cáo_Quý_4.pdf", s_now, s_lan, "Lan");
        t.SetSource([hit, Entry("Ke_hoach.pdf", s_now, s_lan, "Lan")]);

        t.Query = "BAO cao";

        Assert.Equal([hit], Items(t));
    }

    [Fact]
    public void Query_OnLinksTab_MatchesUrlAndHost()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel link = Entry("https://example.com/path", s_now, s_lan, "Lan", label: "example.com");
        SharedMediaEntryViewModel other = Entry("https://other.net/x", s_now, s_lan, "Lan", label: "other.net");
        t.SetSource([link, other]);

        t.Query = "path";
        Assert.Equal([link], Items(t));

        t.Query = "other.net";
        Assert.Equal([other], Items(t));
    }

    [Fact]
    public void Query_OnPhotosTab_IsIgnoredBecauseSearchIsNotSupported()
    {
        SharedMediaTabViewModel t = Tab(search: false);
        t.SetSource([Entry("a.png", s_now, s_lan, "Lan")]);

        t.Query = "zzz";

        Assert.False(t.SupportsSearch);
        _ = Assert.Single(Items(t));
    }

    [Fact]
    public void SenderFilter_KeepsOnlyThatSender_AndOptionsListYouFirstThenByName()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel binh = Entry("a", s_now, s_binh, "Bình");
        SharedMediaEntryViewModel mine = Entry("b", s_now, s_me, "Tôi", mine: true);
        SharedMediaEntryViewModel lan = Entry("c", s_now, s_lan, "An");
        t.SetSource([binh, mine, lan, Entry("d", s_now, s_lan, "An")]);

        Assert.Equal(
            [null, s_me, s_lan, s_binh],
            t.SenderOptions.Select(o => o.SenderId).ToArray());
        Assert.True(t.SenderOptions[1].IsMine);
        Assert.Equal(new LocalizationService().MediaStorageSenderYouOption, t.SenderOptions[1].Label);

        t.SelectedSender = t.SenderOptions[3];

        Assert.Equal([binh], Items(t));
    }

    [Fact]
    public void SenderFilter_ResetsToAll_WhenSelectedSenderDisappearsFromNewSource()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a", s_now, s_binh, "Bình"), Entry("b", s_now, s_lan, "An")]);
        t.SelectedSender = t.SenderOptions.Single(o => o.SenderId == s_binh);

        t.SetSource([Entry("c", s_now, s_lan, "An")]);

        Assert.Null(t.SelectedSender.SenderId);
        _ = Assert.Single(Items(t));
    }

    [Theory]
    [InlineData(SharedMediaTimeRange.Last7Days)]
    [InlineData(SharedMediaTimeRange.Last30Days)]
    [InlineData(SharedMediaTimeRange.Last3Months)]
    public void TimeFilter_Last7Days_Last30Days_Last3Months_UseInclusiveCutoffs(SharedMediaTimeRange range)
    {
        DateTimeOffset cutoff = range switch
        {
            SharedMediaTimeRange.Last7Days => s_now.AddDays(-7),
            SharedMediaTimeRange.Last30Days => s_now.AddDays(-30),
            SharedMediaTimeRange.Last3Months => s_now.AddMonths(-3),
            SharedMediaTimeRange.All => throw new ArgumentOutOfRangeException(nameof(range)),
            SharedMediaTimeRange.Custom => throw new ArgumentOutOfRangeException(nameof(range)),
            _ => throw new ArgumentOutOfRangeException(nameof(range)),
        };
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel atCutoff = Entry("a", cutoff, s_lan, "Lan");
        SharedMediaEntryViewModel older = Entry("b", cutoff.AddSeconds(-1), s_lan, "Lan");
        t.SetSource([atCutoff, older]);

        t.SelectedTime = t.TimeOptions.Single(o => o.Range == range);

        Assert.Equal([atCutoff], Items(t));
    }

    [Fact]
    public void CombinedFilters_AreAnded()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel hit = Entry("report.pdf", s_now, s_lan, "Lan");
        t.SetSource([hit, Entry("report.pdf", s_now, s_binh, "Bình"), Entry("report.pdf", s_now.AddDays(-20), s_lan, "Lan"), Entry("other.pdf", s_now, s_lan, "Lan")]);

        t.Query = "report";
        t.SelectedSender = t.SenderOptions.Single(o => o.SenderId == s_lan);
        t.SelectedTime = t.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Last7Days);

        Assert.Equal([hit], Items(t));
    }

    [Fact]
    public void ClearFilters_RestoresAllGroups()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a.pdf", s_now, s_lan, "Lan"), Entry("b.pdf", s_now.AddDays(-20), s_binh, "Bình")]);
        t.Query = "a";
        t.SelectedSender = t.SenderOptions[1];
        t.SelectedTime = t.TimeOptions[1];

        t.ClearFiltersCommand.Execute(null);

        Assert.Equal(string.Empty, t.Query);
        Assert.Null(t.SelectedSender.SenderId);
        Assert.Equal(SharedMediaTimeRange.All, t.SelectedTime.Range);
        Assert.Equal(2, Items(t).Count);
        Assert.False(t.IsFiltered);
    }

    [Fact]
    public void HasItems_HasMatches_IsFiltered_FlagsAndNotifications()
    {
        SharedMediaTabViewModel t = Tab();
        List<string?> raised = [];
        t.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(t.HasItems);
        Assert.False(t.HasMatches);

        t.SetSource([Entry("a.pdf", s_now, s_lan, "Lan")]);
        Assert.True(t.HasItems);
        Assert.True(t.HasMatches);
        Assert.False(t.IsFiltered);
        Assert.Contains(nameof(SharedMediaTabViewModel.HasItems), raised);
        Assert.Contains(nameof(SharedMediaTabViewModel.HasMatches), raised);

        raised.Clear();
        t.Query = "zzz";
        Assert.True(t.IsFiltered);
        Assert.False(t.HasMatches);
        Assert.Contains(nameof(SharedMediaTabViewModel.IsFiltered), raised);
        Assert.Contains(nameof(SharedMediaTabViewModel.HasMatches), raised);
    }

    [Fact]
    public void NoMatches_KeepsHasItemsTrueAndGroupsEmpty()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a.pdf", s_now, s_lan, "Lan")]);

        t.Query = "nope";

        Assert.True(t.HasItems);
        Assert.False(t.HasMatches);
        Assert.True(t.HasNoMatches);
        Assert.Empty(t.Groups);
    }

    [Fact]
    public void TypeFilter_OnFilesTab_KeepsOnlyThatKind_AndAllRestoresEverything()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel pdf = Entry("a.pdf", s_now, s_lan, "Lan", kind: SharedMediaKind.Pdf);
        SharedMediaEntryViewModel word = Entry("b.docx", s_now, s_lan, "Lan", kind: SharedMediaKind.Word);
        SharedMediaEntryViewModel ppt = Entry("c.pptx", s_now, s_lan, "Lan", kind: SharedMediaKind.PowerPoint);
        SharedMediaEntryViewModel xls = Entry("d.xlsx", s_now, s_lan, "Lan", kind: SharedMediaKind.Excel);
        SharedMediaEntryViewModel other = Entry("e.zip", s_now, s_lan, "Lan");
        SharedMediaEntryViewModel[] all = [pdf, word, ppt, xls, other];
        t.SetSource(all);

        foreach ((SharedMediaKind kind, SharedMediaEntryViewModel expected) in new[]
        {
            (SharedMediaKind.Pdf, pdf), (SharedMediaKind.Word, word), (SharedMediaKind.PowerPoint, ppt), (SharedMediaKind.Excel, xls),
        })
        {
            t.SelectedType = t.TypeOptions.Single(o => o.Kind == kind);
            SharedMediaEntryViewModel kept = Assert.Single(Items(t));
            Assert.Same(expected, kept);
        }

        t.SelectedType = t.TypeOptions[0];
        Assert.Equal(all, Items(t));
    }

    [Fact]
    public void TypeFilter_IsIgnored_WhenTheTabDoesNotSupportIt()
    {
        SharedMediaTabViewModel t = Tab(typeFilter: false);
        t.SetSource([Entry("a.pdf", s_now, s_lan, "Lan", kind: SharedMediaKind.Pdf), Entry("b.zip", s_now, s_lan, "Lan")]);

        t.SelectedType = t.TypeOptions.Single(o => o.Kind == SharedMediaKind.Word);

        Assert.False(t.SupportsTypeFilter);
        Assert.Equal(2, Items(t).Count);
        Assert.False(t.IsFiltered);
    }

    [Fact]
    public void TypeOptions_AreAllPdfWordPowerPointExcel_InThatOrder()
    {
        SharedMediaTabViewModel t = Tab();

        Assert.Equal(
            [null, SharedMediaKind.Pdf, SharedMediaKind.Word, SharedMediaKind.PowerPoint, SharedMediaKind.Excel],
            t.TypeOptions.Select(o => o.Kind).ToArray());
        Assert.Same(t.TypeOptions[0], t.SelectedType);
    }

    [Fact]
    public void TypeFilter_CombinesWithQuerySenderAndTime_AndClearFiltersResetsIt()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel hit = Entry("report.pdf", s_now, s_lan, "Lan", kind: SharedMediaKind.Pdf);
        t.SetSource([
            hit,
            Entry("report.docx", s_now, s_lan, "Lan", kind: SharedMediaKind.Word),
            Entry("report.pdf", s_now, s_binh, "Bình", kind: SharedMediaKind.Pdf),
            Entry("report.pdf", s_now.AddDays(-20), s_lan, "Lan", kind: SharedMediaKind.Pdf)]);

        t.Query = "report";
        t.SelectedSender = t.SenderOptions.Single(o => o.SenderId == s_lan);
        t.SelectedTime = t.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Last7Days);
        t.SelectedType = t.TypeOptions.Single(o => o.Kind == SharedMediaKind.Pdf);

        Assert.Equal([hit], Items(t));
        Assert.True(t.IsFiltered);

        t.ClearFiltersCommand.Execute(null);

        Assert.Equal(4, Items(t).Count);
        Assert.Same(t.TypeOptions[0], t.SelectedType);
        Assert.False(t.IsFiltered);

        t.SelectedType = t.TypeOptions[1];
        Assert.True(t.IsFiltered);
    }

    private static SharedMediaTabViewModel CustomTab(out SharedMediaEntryViewModel[] entries)
    {
        SharedMediaTabViewModel t = Tab(time: TimeIn(TimeSpan.FromHours(7)));
        entries =
        [
            Entry("a", new DateTimeOffset(2026, 12, 19, 17, 0, 0, TimeSpan.Zero), s_lan, "Lan"),
            Entry("b", new DateTimeOffset(2026, 12, 19, 16, 59, 59, TimeSpan.Zero), s_lan, "Lan"),
            Entry("c", new DateTimeOffset(2026, 12, 17, 17, 0, 0, TimeSpan.Zero), s_lan, "Lan"),
            Entry("d", new DateTimeOffset(2026, 12, 17, 16, 59, 59, TimeSpan.Zero), s_lan, "Lan"),
        ];
        t.SetSource(entries);
        t.SelectedTime = t.TimeOptions[^1];
        return t;
    }

    [Fact]
    public void CustomRange_BothBoundsAreInclusiveLocalDays()
    {
        SharedMediaTabViewModel t = CustomTab(out SharedMediaEntryViewModel[] e);

        t.CustomFrom = new DateTime(2026, 12, 18);
        t.CustomTo = new DateTime(2026, 12, 19);

        Assert.Equal([e[1], e[2]], Items(t));
        Assert.Equal(SharedMediaTimeRange.Custom, t.TimeOptions[^1].Range);
    }

    [Fact]
    public void CustomRange_OpenEnded_FromOnly_ToOnly_AndEmptyCustomRestrictsNothing()
    {
        SharedMediaTabViewModel t = CustomTab(out SharedMediaEntryViewModel[] e);
        Assert.Equal(4, Items(t).Count);

        t.CustomFrom = new DateTime(2026, 12, 19, 23, 0, 0);
        Assert.Equal([e[0], e[1]], Items(t));

        t.CustomFrom = null;
        t.CustomTo = new DateTime(2026, 12, 18);
        Assert.Equal([e[2], e[3]], Items(t));
    }

    [Fact]
    public void CustomRange_SwappedBounds_AreNormalized()
    {
        SharedMediaTabViewModel t = CustomTab(out SharedMediaEntryViewModel[] e);

        t.CustomFrom = new DateTime(2026, 12, 19);
        t.CustomTo = new DateTime(2026, 12, 18);

        Assert.Equal([e[1], e[2]], Items(t));
    }

    [Fact]
    public void CustomRange_IgnoredWhenAPresetIsSelected_ButValuesAreKept()
    {
        SharedMediaTabViewModel t = CustomTab(out _);
        t.CustomFrom = new DateTime(2026, 12, 18);
        t.CustomTo = new DateTime(2026, 12, 18);

        t.SelectedTime = t.TimeOptions[0];

        Assert.Equal(4, Items(t).Count);
        Assert.Equal(new DateTime(2026, 12, 18), t.CustomFrom);
        Assert.Equal(new DateTime(2026, 12, 18), t.CustomTo);
        Assert.False(t.IsFiltered);
    }

    [Fact]
    public void IsCustomRange_RaisesPropertyChanged_WhenSelectingTheCustomOption()
    {
        SharedMediaTabViewModel t = Tab();
        List<string?> raised = [];
        t.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.False(t.IsCustomRange);

        t.SelectedTime = t.TimeOptions[^1];

        Assert.True(t.IsCustomRange);
        Assert.Contains(nameof(SharedMediaTabViewModel.IsCustomRange), raised);
    }

    [Fact]
    public void ClearFilters_ResetsCustomDatesTypeAndSenderQuery()
    {
        SharedMediaTabViewModel t = CustomTab(out _);
        t.CustomFrom = new DateTime(2026, 12, 18);
        t.CustomTo = new DateTime(2026, 12, 19);
        t.SelectedType = t.TypeOptions[1];
        t.SenderQuery = "zzz";

        t.ClearFiltersCommand.Execute(null);

        Assert.Null(t.CustomFrom);
        Assert.Null(t.CustomTo);
        Assert.Same(t.TypeOptions[0], t.SelectedType);
        Assert.Equal(string.Empty, t.SenderQuery);
        Assert.False(t.IsCustomRange);
    }

    [Fact]
    public void IsFiltered_Custom_OnlyWhenADateIsSet()
    {
        SharedMediaTabViewModel t = CustomTab(out _);
        Assert.False(t.IsFiltered);

        t.CustomTo = new DateTime(2026, 12, 19);
        Assert.True(t.IsFiltered);

        t.CustomTo = null;
        Assert.False(t.IsFiltered);
    }

    [Fact]
    public void Grouping_UsesTheTimeProviderLocalZone()
    {
        SharedMediaTabViewModel t = Tab(time: TimeIn(TimeSpan.FromHours(7)));
        SharedMediaEntryViewModel a = Entry("a", new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero), s_lan, "Lan");
        SharedMediaEntryViewModel b = Entry("b", new DateTimeOffset(2026, 12, 19, 5, 0, 0, TimeSpan.Zero), s_lan, "Lan");
        SharedMediaEntryViewModel c = Entry("c", new DateTimeOffset(2026, 12, 18, 16, 0, 0, TimeSpan.Zero), s_lan, "Lan");

        t.SetSource([b, a, c]);

        Assert.Equal(2, t.Groups.Count);
        Assert.Equal([b, a], t.Groups[0].Items);
        Assert.Equal([c], t.Groups[1].Items);
    }

    [Fact]
    public void SenderSearch_UnaccentedMatch_FiltersVisibleOptions_WithoutChangingTheSelectionOrRows()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a", s_now, s_binh, "Bình"), Entry("b", s_now, s_me, "Tôi", mine: true), Entry("c", s_now, s_lan, "An")]);
        SharedMediaSenderOption selected = t.SelectedSender;
        Assert.Equal(4, t.VisibleSenderOptions.Count);

        t.SenderQuery = "binh";
        Assert.Equal(["Bình"], [.. t.VisibleSenderOptions.Select(o => o.Label)]);

        t.SenderQuery = "BAN";
        Assert.Equal([new LocalizationService().MediaStorageSenderYouOption], [.. t.VisibleSenderOptions.Select(o => o.Label)]);

        t.SenderQuery = "zzz";
        Assert.True(t.HasNoVisibleSenders);

        Assert.Same(selected, t.SelectedSender);
        Assert.Equal(3, Items(t).Count);

        t.SenderQuery = "  ";
        Assert.Equal(4, t.VisibleSenderOptions.Count);
        Assert.False(t.HasNoVisibleSenders);
    }

    [Fact]
    public void SenderSearch_IsResetBySelectSender_AndSelectSenderFiltersTheRows()
    {
        SharedMediaTabViewModel t = Tab();
        SharedMediaEntryViewModel binh = Entry("a", s_now, s_binh, "Bình");
        t.SetSource([binh, Entry("c", s_now, s_lan, "An")]);
        t.SenderQuery = "binh";

        t.SelectSenderCommand.Execute(t.VisibleSenderOptions[0]);

        Assert.Equal(s_binh, t.SelectedSender.SenderId);
        Assert.Equal(string.Empty, t.SenderQuery);
        Assert.Equal(3, t.VisibleSenderOptions.Count);
        Assert.Equal([binh], Items(t));
    }

    [Fact]
    public void SelectSender_Null_IsIgnored()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a", s_now, s_binh, "Bình")]);
        t.SenderQuery = "x";

        t.SelectSenderCommand.Execute(null);

        Assert.Null(t.SelectedSender.SenderId);
        Assert.Equal("x", t.SenderQuery);
    }

    [Fact]
    public void SenderOptions_CarryInitialsAndColorIndex()
    {
        SharedMediaTabViewModel t = Tab();
        t.SetSource([Entry("a", s_now, s_binh, "Lê Thảo Vy", senderColorIndex: 3), Entry("b", s_now, s_me, "Tôi Là", mine: true, senderColorIndex: 5)]);

        SharedMediaSenderOption all = t.SenderOptions[0];
        SharedMediaSenderOption you = t.SenderOptions[1];
        SharedMediaSenderOption vy = t.SenderOptions[2];

        Assert.False(all.HasAvatar);
        Assert.Equal(string.Empty, all.Initials);
        Assert.True(you.HasAvatar);
        Assert.Equal(5, you.ColorIndex);
        Assert.Equal("TV", vy.Initials);
        Assert.Equal(3, vy.ColorIndex);
    }
}
