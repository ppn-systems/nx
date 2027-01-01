// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// The "search people" part of every place of the portal that picks or lists members: the first page when it opens, a
/// search shortly after typing stops, more rows on demand, and the loading, nobody and failed states. An answer to an
/// older text is dropped.
/// </summary>
public sealed class MemberSearch : IDisposable
{
    /// <summary>Rows of one page in a picker.</summary>
    public const int PickerPageSize = 30;

    /// <summary>How long typing has to pause before a search is sent.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly Func<IMemberSocketClient?> _client;
    private readonly TimeProvider _time;
    private readonly int _pageSize;
    private readonly List<OrganizationMemberSnapshot> _results = [];
    private readonly HashSet<Guid> _ids = [];
    private CancellationTokenSource? _inFlight;
    private (string SortName, Guid MemberId)? _next;
    private (string SortName, Guid MemberId)? _asked;

    /// <summary>Initializes a closed search.</summary>
    public MemberSearch(Func<IMemberSocketClient?> client, TimeProvider? time = null, int pageSize = PickerPageSize)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _time = time ?? TimeProvider.System;
        _pageSize = pageSize;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the search is in use.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the text as typed.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>Gets the members of the pages read so far, in the server's order.</summary>
    public IReadOnlyList<OrganizationMemberSnapshot> Results => _results;

    /// <summary>Gets a value indicating whether a search is waiting to be sent or for its answer.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of why the last search got no usable answer, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the last refusal was for lack of the right, so asking again cannot help.</summary>
    public bool IsForbidden { get; private set; }

    /// <summary>Gets a value indicating whether the server answered that nobody matches.</summary>
    public bool HasNoMatches { get; private set; }

    /// <summary>Gets a value indicating whether another page can be asked for.</summary>
    public bool HasMore => _next is not null;

    /// <summary>Gets a value indicating whether a first page arrived since the search was opened.</summary>
    public bool HasAnswer { get; private set; }

    /// <summary>Completes when the search started last has been applied or dropped.</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Starts over with <paramref name="query"/>: asks for its first page at once.</summary>
    public Task OpenAsync(string query = "")
    {
        this.IsOpen = true;
        this.Query = query ?? string.Empty;
        this.HasAnswer = false;
        _results.Clear();
        _ids.Clear();
        return this.StartAsync(cursor: null, delayed: false);
    }

    /// <summary>Stops the running search; its answer is not applied.</summary>
    public void Close()
    {
        if (!this.IsOpen)
        {
            return;
        }

        this.IsOpen = false;
        this.Query = string.Empty;
        this.Abandon();
        this.IsLoading = false;
        this.ErrorKey = null;
        this.HasNoMatches = false;
        this.HasAnswer = false;
        _next = null;
        _results.Clear();
        _ids.Clear();
        this.RaiseChanged();
    }

    /// <summary>Searches for <paramref name="text"/> once typing pauses.</summary>
    public void SetQuery(string? text)
    {
        string query = text ?? string.Empty;
        if (!this.IsOpen || query == this.Query)
        {
            return;
        }

        bool same = Sent(query) == Sent(this.Query);
        this.Query = query;
        if (same)
        {
            this.RaiseChanged();
            return;
        }

        _ = this.StartAsync(cursor: null, delayed: true);
    }

    /// <summary>Reads the next page; nothing happens while one is on its way, after a failure or on the last page.</summary>
    public Task LoadMoreAsync()
        => !this.IsOpen || this.IsLoading || this.ErrorKey is not null || _next is null
            ? Task.CompletedTask
            : this.StartAsync(_next, delayed: false);

    /// <summary>Asks again for the page that failed.</summary>
    public Task RetryAsync()
        => !this.IsOpen || this.ErrorKey is null ? Task.CompletedTask : this.StartAsync(_asked, delayed: false);

    /// <inheritdoc />
    public void Dispose()
    {
        this.Changed = null;
        this.Abandon();
    }

    private static string Sent(string query)
    {
        string text = query.Trim();
        return text.Length > SearchOrganizationMembers.MaxQuery ? text[..SearchOrganizationMembers.MaxQuery] : text;
    }

    private void Abandon()
    {
        _inFlight?.Cancel();
        _inFlight?.Dispose();
        _inFlight = null;
    }

    private Task StartAsync((string SortName, Guid MemberId)? cursor, bool delayed)
    {
        this.Abandon();
        CancellationTokenSource current = new();
        _inFlight = current;
        _asked = cursor;
        _next = null;
        this.IsLoading = true;
        this.ErrorKey = null;
        this.IsForbidden = false;
        this.HasNoMatches = false;
        this.RaiseChanged();
        this.Settled = this.RunAsync(Sent(this.Query), cursor, delayed, current);
        return this.Settled;
    }

    private async Task RunAsync(string query, (string SortName, Guid MemberId)? cursor, bool delayed, CancellationTokenSource current)
    {
        // Read before the first await: a newer search disposes the source.
        CancellationToken token = current.Token;
        try
        {
            if (delayed)
            {
                await Task.Delay(Debounce, _time, token).ConfigureAwait(false);
            }

            IMemberSocketClient? client = _client();
            if (client is null)
            {
                this.Fail(cursor, ScreenErrors.Network);
                return;
            }

            MemberSearchSnapshot page = await client
                .SearchOrganizationMembersAsync(query, _pageSize, cursor?.SortName ?? string.Empty, cursor?.MemberId ?? Guid.Empty, token)
                .ConfigureAwait(false);
            if (!ReferenceEquals(_inFlight, current))
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                this.IsForbidden = page.Status == OpStatus.Forbidden;
                this.Fail(cursor, ScreenErrors.ForStatus(page.Status));
                return;
            }

            this.Apply(page, cursor is null);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            // A newer text or the closing of the place replaced this search.
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, token))
        {
            if (ReferenceEquals(_inFlight, current))
            {
                this.IsForbidden = ScreenErrors.IsForbidden(ex);
                this.Fail(cursor, ScreenErrors.ForException(ex));
            }
        }
    }

    private void Apply(MemberSearchSnapshot page, bool first)
    {
        if (first)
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

        _next = page.HasMore ? (page.NextSortName, page.NextMemberId) : null;
        this.HasAnswer = true;
        this.IsLoading = false;
        this.HasNoMatches = _results.Count == 0 && _next is null;
        this.RaiseChanged();
    }

    // Rows of an earlier text are not an answer to this one; rows of earlier pages of this text are.
    private void Fail((string SortName, Guid MemberId)? cursor, string errorKey)
    {
        if (cursor is null)
        {
            _results.Clear();
            _ids.Clear();
        }

        this.IsLoading = false;
        this.ErrorKey = errorKey;
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
