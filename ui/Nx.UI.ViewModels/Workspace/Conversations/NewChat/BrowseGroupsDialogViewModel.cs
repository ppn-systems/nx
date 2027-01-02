// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>
/// The dialog that finds public groups: the first page when it opens, a search shortly after typing stops, more rows on
/// demand, and joining or opening a group. An answer to an older text is dropped. Nothing of the list is stored.
/// </summary>
public sealed partial class BrowseGroupsDialogViewModel : ObservableObject
{
    /// <summary>The permission node the dialog and its entry points ask for.</summary>
    internal const string Permission = "chat.channel.join_public";

    /// <summary>Longest text one search can carry.</summary>
    public const int MaxQueryLength = ComposerLimits.RoomName;

    private readonly IRoomDirectoryWorkspaceSession _directory;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<CancellationToken, Task> _reloadRooms;
    private readonly Func<Guid, Task> _openGroup;
    private readonly HashSet<Guid> _ids = [];
    private CancellationTokenSource? _inFlight;
    private Guid _asked;
    private string _query = string.Empty;
    private bool _hasMore;

    /// <summary>Initializes a new <see cref="BrowseGroupsDialogViewModel"/>.</summary>
    /// <param name="directory">Lists the open groups and joins one.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="reloadRooms">Reads the room list again after a join.</param>
    /// <param name="openGroup">Navigates into a group the member is in.</param>
    /// <param name="time">Clock of the search delay; the system clock when null.</param>
    public BrowseGroupsDialogViewModel(
        IRoomDirectoryWorkspaceSession directory,
        LocalizationService localization,
        Func<CancellationToken, Task> reloadRooms,
        Func<Guid, Task> openGroup,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(reloadRooms);
        ArgumentNullException.ThrowIfNull(openGroup);
        _directory = directory;
        _loc = localization;
        _reloadRooms = reloadRooms;
        _openGroup = openGroup;
        _time = time ?? TimeProvider.System;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Why the group was not joined, or that this is not known.</summary>
    public ActionNotice Notice { get; }

    /// <summary>The groups of the pages read so far, in the server's order.</summary>
    public ObservableRangeList<BrowseGroupItemViewModel> Groups { get; } = [];

    /// <summary>True when the dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Part of the group name searched for.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>True while a search is waiting to be sent or for its answer.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True when the last search got no usable answer; never shown together with "no group".</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    /// <summary>True when the server answered that no group matches.</summary>
    [ObservableProperty]
    public partial bool HasNoGroups { get; set; }

    /// <summary>Completes when the search started last has been applied or dropped.</summary>
    /// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
    public Task Settled { get; private set; } = Task.CompletedTask;

    partial void OnSearchQueryChanged(string value)
    {
        string query = (value ?? string.Empty).Trim();
        if (query.Length > MaxQueryLength)
        {
            query = query[..MaxQueryLength];
        }

        if (!this.IsOpen || query == _query)
        {
            return;
        }

        _query = query;
        // Not Clear: typing keeps the dialog the same place, so a join on its way is still answered here.
        this.Notice.Text = string.Empty;
        _ = this.StartAsync(Guid.Empty, delayed: true);
    }

    [RelayCommand]
    private Task OpenAsync()
    {
        this.IsOpen = false;
        this.SearchQuery = string.Empty;
        _query = string.Empty;
        this.Notice.Clear();
        this.Groups.Clear();
        _ids.Clear();
        this.IsOpen = true;
        return this.StartAsync(Guid.Empty, delayed: false);
    }

    [RelayCommand]
    private void Close()
    {
        this.Abandon();
        this.Notice.Clear();
        this.IsLoading = false;
        this.IsOpen = false;
    }

    /// <summary>Reads the next page; nothing happens while one is on its way, after a failure or on the last page.</summary>
    [RelayCommand]
    private Task LoadMoreAsync()
        => !this.IsOpen || this.IsLoading || this.HasFailed || !_hasMore || this.Groups.Count == 0
            ? Task.CompletedTask
            : this.StartAsync(this.Groups[^1].RoomId, delayed: false);

    /// <summary>Asks again for the page that failed.</summary>
    [RelayCommand]
    private Task RetryAsync()
        => !this.IsOpen || !this.HasFailed ? Task.CompletedTask : this.StartAsync(_asked, delayed: false);

    // One join at a time: the command of every row is this one, so the others wait too.
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SelectAsync(BrowseGroupItemViewModel? group)
    {
        if (group is null || !this.IsOpen)
        {
            return;
        }

        if (group.IsJoined)
        {
            await this.EnterAsync(group.RoomId).ConfigureAwait(true);
            return;
        }

        int turn = this.Notice.Turn;
        bool refused = false;
        bool joined = await this.Notice
            .RunAsync(
                () => _directory.JoinPublicChannelAsync(group.RoomId, CancellationToken.None),
                status =>
                {
                    refused = true;
                    return status == OpStatus.RateLimited ? null : _loc.BrowseGroupsJoinRefused;
                })
            .ConfigureAwait(true);
        if (!joined)
        {
            // Refused: the list was out of date, so it is read again.
            if (refused && turn == this.Notice.Turn)
            {
                _ = this.StartAsync(Guid.Empty, delayed: false);
            }

            return;
        }

        await this.ReloadRoomsAsync().ConfigureAwait(true);
        if (turn == this.Notice.Turn)
        {
            await this.EnterAsync(group.RoomId).ConfigureAwait(true);
        }
    }

    private async Task EnterAsync(Guid roomId)
    {
        this.Close();
        _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    await _openGroup(roomId).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);
    }

    private async Task ReloadRoomsAsync()
        => _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    await _reloadRooms(CancellationToken.None).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);

    private void Abandon()
    {
        _inFlight?.Cancel();
        _inFlight = null;
    }

    private Task StartAsync(Guid after, bool delayed)
    {
        this.Abandon();
        CancellationTokenSource current = new();
        _inFlight = current;
        _asked = after;
        _hasMore = false;
        this.IsLoading = true;
        this.HasFailed = false;
        this.HasNoGroups = false;
        this.Settled = this.RunAsync(_query, after, delayed, current);
        return this.Settled;
    }

    private async Task RunAsync(string query, Guid after, bool delayed, CancellationTokenSource current)
    {
        try
        {
            if (delayed)
            {
                await Task.Delay(MemberSearch.Debounce, _time, current.Token).ConfigureAwait(true);
            }

            PublicChannelPage page = await _directory
                .ListPublicChannelsAsync(query, after, current.Token)
                .ConfigureAwait(true);
            if (!ReferenceEquals(_inFlight, current))
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                this.Fail(after);
                return;
            }

            this.Apply(page, after);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            // A newer text or the closing of the dialog replaced this search.
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            SessionCallGuard.Record(ex);
            if (ReferenceEquals(_inFlight, current))
            {
                this.Fail(after);
            }
        }
    }

    private void Apply(PublicChannelPage page, Guid after)
    {
        if (after == Guid.Empty)
        {
            this.Groups.Clear();
            _ids.Clear();
        }

        for (int i = 0; i < page.Channels.Count; i++)
        {
            PublicChannelItem channel = page.Channels[i];
            if (_ids.Add(channel.RoomId))
            {
                this.Groups.Add(new BrowseGroupItemViewModel(
                    channel,
                    _loc.Format(channel.MemberCount == 1 ? nameof(LocalizationService.MemberCountSingularFormat) : nameof(LocalizationService.MemberCountFormat), channel.MemberCount),
                    channel.IsJoined ? _loc.BrowseGroupsOpen : _loc.BrowseGroupsJoin));
            }
        }

        _hasMore = page.HasMore && page.Channels.Count > 0;
        this.IsLoading = false;
        this.HasNoGroups = this.Groups.Count == 0 && !_hasMore;
    }

    // Rows of an earlier text are not an answer to this one; rows of earlier pages of this text are.
    private void Fail(Guid after)
    {
        if (after == Guid.Empty)
        {
            this.Groups.Clear();
            _ids.Clear();
        }

        this.IsLoading = false;
        this.HasFailed = true;
    }
}
