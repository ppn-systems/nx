// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Notices;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notices;

/// <summary>
/// An end that passes while the list is being shown: the clock is moved from inside the change notification, on the
/// thread that shows it, so the moment falls inside the showing on every run.
/// </summary>
public sealed class AnnouncementDeadlineTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly ListSession _session = new();

    private static AnnouncementItem Item(string title, int endsInHours)
        => new(Guid.CreateVersion7(), title, "Nội dung", false, s_now.AddHours(-1), s_now.AddHours(endsInHours), false);

    [SingleThreadFact]
    public async Task AnEndThatPassesWhileALoadIsShown_IsNotMissed()
    {
        using AnnouncementsViewModel announcements = this.Create();
        _session.Rows = [Item("Một giờ", 1), Item("Cả tuần", 100)];
        this.PassOneHourWhenShown(announcements, "Một giờ");
        Task gone = ShownAsync(announcements, "Cả tuần");

        await announcements.LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        await gone.ConfigureAwait(true);

        Assert.Equal("Cả tuần", Assert.Single(announcements.Items).Title);
    }

    [SingleThreadFact]
    public async Task AnEndThatPassesWhileATickIsShown_IsNotMissed()
    {
        using AnnouncementsViewModel announcements = this.Create();
        _session.Rows = [Item("Một giờ", 1), Item("Hai giờ", 2), Item("Cả tuần", 100)];
        await announcements.LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        this.PassOneHourWhenShown(announcements, "Hai giờ");
        Task gone = ShownAsync(announcements, "Cả tuần");

        _time.Advance(TimeSpan.FromHours(1));
        await gone.ConfigureAwait(true);

        Assert.Equal("Cả tuần", Assert.Single(announcements.Items).Title);
    }

    private static Task ShownAsync(AnnouncementsViewModel announcements, string title)
    {
        TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        announcements.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AnnouncementsViewModel.Current) && announcements.Current?.Title == title)
            {
                _ = shown.TrySetResult();
            }
        };

        // The timeout only guards against a hung test.
        return shown.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private void PassOneHourWhenShown(AnnouncementsViewModel announcements, string title)
    {
        bool passed = false;
        announcements.PropertyChanged += OnShown;

        void OnShown(object? sender, PropertyChangedEventArgs e)
        {
            if (!passed && e.PropertyName == nameof(AnnouncementsViewModel.Current) && announcements.Current?.Title == title)
            {
                passed = true;
                _time.Advance(TimeSpan.FromHours(1));
            }
        }
    }

    private AnnouncementsViewModel Create()
        => new(_session, new SingleThreadUIDispatcher(), new LocalizationService(), _time);

    private sealed class ListSession : IAnnouncementWorkspaceSession
    {
        public event Action? AnnouncementsChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<AnnouncementItem> Rows { get; set; } = [];

        public Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default)
            => Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, [.. this.Rows]));

        public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
            => Task.FromResult(OpStatus.Ok);
    }
}
