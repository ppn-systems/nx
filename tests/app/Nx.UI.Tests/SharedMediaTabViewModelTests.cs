// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

public sealed class SharedMediaTabViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_lan = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_binh = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid s_me = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    private static SharedMediaEntryViewModel Entry(string name, DateTimeOffset at, Guid sender, string senderName, bool mine = false, string label = "1 KB")
        => new(
            Guid.NewGuid(), Guid.NewGuid(), name, label, senderName, string.Empty, false, null,
            static _ => { }, static (_, _) => System.Threading.Tasks.Task.CompletedTask,
            senderId: sender, isMine: mine, createdAtUtc: at);

    private static SharedMediaTabViewModel Tab(bool search = true, LocalizationService? loc = null)
        => new(loc ?? new LocalizationService(), new FakeTimeProvider(s_now), search);

    private static List<SharedMediaEntryViewModel> Items(SharedMediaTabViewModel t)
        => [.. t.Groups.SelectMany(g => g.Items)];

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
}
