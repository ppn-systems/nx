// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>
/// The "search people" part of every place that picks a colleague: the first page when it opens, a search shortly after
/// typing stops, more rows on demand, and the loading, nobody and failed states. An answer to an older text is dropped.
/// </summary>
public sealed partial class MemberSearch : ObservableObject
{
    /// <summary>Longest text one search can carry.</summary>
    public const int MaxQueryLength = 100;

    /// <summary>How long typing has to pause before a search is sent.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly IMemberDirectoryWorkspaceSession _directory;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly List<ConversationMemberItem> _results = [];
    private readonly HashSet<Guid> _ids = [];
    private CancellationTokenSource? _inFlight;
    private MemberSearchCursor? _next;
    private MemberSearchCursor? _asked;
    private string _query = string.Empty;
    private bool _open;

    internal MemberSearch(IMemberDirectoryWorkspaceSession directory, LocalizationService localization, TimeProvider time, Action changed)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(changed);
        _directory = directory;
        _time = time;
        _changed = changed;
        this.L = localization;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>True while a search is waiting to be sent or for its answer.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True when the last search got no usable answer; never shown together with "nobody".</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    /// <summary>True when the server answered that nobody matches.</summary>
    [ObservableProperty]
    public partial bool HasNoMatches { get; set; }

    /// <summary>Colleagues of the pages read so far, in the server's order.</summary>
    internal IReadOnlyList<ConversationMemberItem> Results => _results;

    /// <summary>Completes when the search started last has been applied or dropped.</summary>
    /// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
    public Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Starts over with everyone: asks for the first page at once.</summary>
    internal Task OpenAsync()
    {
        _open = true;
        _query = string.Empty;
        _results.Clear();
        _ids.Clear();
        _changed();
        return this.StartAsync(cursor: null, delayed: false);
    }

    /// <summary>Stops the running search; its answer is not applied.</summary>
    internal void Close()
    {
        _open = false;
        this.Abandon();
        this.IsLoading = false;
    }

    /// <summary>Searches for <paramref name="text"/> once typing pauses.</summary>
    internal void SetQuery(string? text)
    {
        string query = (text ?? string.Empty).Trim();
        if (query.Length > MaxQueryLength)
        {
            query = query[..MaxQueryLength];
        }

        if (!_open || query == _query)
        {
            return;
        }

        _query = query;
        _ = this.StartAsync(cursor: null, delayed: true);
    }

    /// <summary>Reads the next page; nothing happens while one is on its way, after a failure or on the last page.</summary>
    [RelayCommand]
    private Task LoadMoreAsync()
        => !_open || this.IsLoading || this.HasFailed || _next is null
            ? Task.CompletedTask
            : this.StartAsync(_next, delayed: false);

    /// <summary>Asks again for the page that failed.</summary>
    [RelayCommand]
    private Task RetryAsync()
        => !_open || !this.HasFailed ? Task.CompletedTask : this.StartAsync(_asked, delayed: false);

    private void Abandon()
    {
        _inFlight?.Cancel();
        _inFlight = null;
    }

    private Task StartAsync(MemberSearchCursor? cursor, bool delayed)
    {
        this.Abandon();
        CancellationTokenSource current = new();
        _inFlight = current;
        _asked = cursor;
        _next = null;
        this.IsLoading = true;
        this.HasFailed = false;
        this.HasNoMatches = false;
        this.Settled = this.RunAsync(_query, cursor, delayed, current);
        return this.Settled;
    }

    private async Task RunAsync(string query, MemberSearchCursor? cursor, bool delayed, CancellationTokenSource current)
    {
        try
        {
            if (delayed)
            {
                await Task.Delay(Debounce, _time, current.Token).ConfigureAwait(true);
            }

            MemberSearchPage page = await _directory
                .SearchOrganizationMembersAsync(query, cursor, current.Token)
                .ConfigureAwait(true);
            if (!ReferenceEquals(_inFlight, current))
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                this.Fail(cursor);
                return;
            }

            this.Apply(page, cursor);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            // A newer text or the closing of the place replaced this search.
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            SessionCallGuard.Record(ex);
            if (ReferenceEquals(_inFlight, current))
            {
                this.Fail(cursor);
            }
        }
    }

    private void Apply(MemberSearchPage page, MemberSearchCursor? cursor)
    {
        if (cursor is null)
        {
            _results.Clear();
            _ids.Clear();
        }

        for (int i = 0; i < page.Members.Count; i++)
        {
            if (_ids.Add(page.Members[i].MemberId))
            {
                _results.Add(page.Members[i]);
            }
        }

        _next = page.Next;
        this.IsLoading = false;
        this.HasNoMatches = _results.Count == 0 && page.Next is null;
        _changed();
    }

    // Rows of an earlier text are not an answer to this one; rows of earlier pages of this text are.
    private void Fail(MemberSearchCursor? cursor)
    {
        if (cursor is null)
        {
            _results.Clear();
            _ids.Clear();
            _changed();
        }

        this.IsLoading = false;
        this.HasFailed = true;
    }
}
