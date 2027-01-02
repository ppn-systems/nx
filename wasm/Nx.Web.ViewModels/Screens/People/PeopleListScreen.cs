// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// The list of people, searched, filtered and ordered by the server, a page at a time. Held in memory only. Another
/// question empties it; reading the same question again keeps the rows until the answer is there and reads as many pages
/// as were shown. An answer to an earlier question, or one that arrives after <see cref="Clear"/>, changes nothing.
/// </summary>
public sealed class PeopleListScreen
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly LoadSequence _loads = new();
    private List<PersonRow> _rows = [];
    private PeopleCursor? _next;
    private int _pages;
    private int _typed;

    /// <summary>Initializes the screen.</summary>
    public PeopleListScreen(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _time = time;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the filters.</summary>
    public StaffListFilter Filter { get; private set; } = new();

    /// <summary>Gets the typed search text.</summary>
    public string Search { get; private set; } = string.Empty;

    /// <summary>Gets the rows of the pages read so far.</summary>
    public IReadOnlyList<PersonRow> Rows => _rows;

    /// <summary>Gets a value indicating whether the server has more rows than shown.</summary>
    public bool HasMore => _next is not null;

    /// <summary>Gets a value indicating whether a first page is on its way.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a further page is on its way.</summary>
    public bool IsLoadingMore { get; private set; }

    /// <summary>Gets a value indicating whether a first page arrived for the present question.</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Gets the localization key of why the last request got no usable answer, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets today as the server counts it.</summary>
    public int Today => StaffDates.Today(_time);

    /// <summary>Applies <paramref name="filter"/> and reads the first page, unless it is shown already.</summary>
    public Task ShowAsync(StaffListFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter == this.Filter && (this.HasLoaded || this.IsLoading))
        {
            return Task.CompletedTask;
        }

        this.Filter = filter;
        this.Empty();
        return this.LoadAsync(ct);
    }

    /// <summary>Searches for <paramref name="text"/> once typing pauses.</summary>
    public async Task SetSearchAsync(string? text, CancellationToken ct = default)
    {
        string query = text ?? string.Empty;
        if (query == this.Search)
        {
            return;
        }

        this.Search = query;
        int typed = ++_typed;
        await Task.Delay(MemberSearch.Debounce, _time, ct).ConfigureAwait(false);
        if (typed == _typed)
        {
            this.Empty();
            await this.LoadAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the present question again, as many pages as are shown.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        this.IsLoadingMore = false;
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                this.Changed?.Invoke();
                int wanted = Math.Max(1, _pages);
                List<PersonRow> rows = [];
                PeopleCursor? next = null;
                int read = 0;
                do
                {
                    (OpStatus status, PeoplePage? page) = await client.ListPeopleAsync(this.Query(next), ct).ConfigureAwait(false);
                    if (!_loads.IsCurrent(ticket) || !_can(AdminPermissions.StaffRecordRead))
                    {
                        return;
                    }

                    if (status != OpStatus.Ok || page is null)
                    {
                        this.ErrorKey = ScreenErrors.ForStatus(status);
                        return;
                    }

                    Append(rows, page);
                    next = page.Next;
                    read++;
                }
                while (read < wanted && next is not null);

                _rows = rows;
                _next = next;
                _pages = read;
                this.HasLoaded = true;
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Reads the next page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || _next is not { } after || this.IsLoading || this.IsLoadingMore || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoadingMore = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                this.Changed?.Invoke();
                (OpStatus status, PeoplePage? page) = await client.ListPeopleAsync(this.Query(after), ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket) || !_can(AdminPermissions.StaffRecordRead))
                {
                    return;
                }

                if (status != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                List<PersonRow> rows = [.. _rows];
                Append(rows, page);
                _rows = rows;
                _next = page.Next;
                _pages++;
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Drops everything from memory.</summary>
    public void Clear()
    {
        _typed++;
        this.Search = string.Empty;
        this.Empty();
        this.ErrorKey = null;
    }

    // Rows of another question are no answer to this one.
    private void Empty()
    {
        _ = _loads.Begin();
        _rows = [];
        _next = null;
        _pages = 0;
        this.HasLoaded = false;
        this.IsLoading = false;
        this.IsLoadingMore = false;
    }

    // A choice the caller may not use counts as "all" and is not sent: the server would refuse the whole list.
    private PeopleSignInFilter SignIn
    {
        get
        {
            PeopleSignInFilter choice = this.Filter.SignIn;
            return choice is PeopleSignInFilter.All or PeopleSignInFilter.NoSignIn
                || (AdminRights.CanListAccounts(_can) && (choice != PeopleSignInFilter.Elevated || _can(AdminPermissions.RoleRead)))
                ? choice
                : PeopleSignInFilter.All;
        }
    }

    private PeopleQuery Query(PeopleCursor? after)
        => new(
            this.Search.Trim(),
            this.Filter.Employment,
            this.Filter.MissingOnly,
            this.Filter.ExpiringDays,
            this.Filter.RetentionOver && this.Filter.Employment != StaffEmploymentFilter.Working,
            SignIn: this.SignIn,
            After: after);

    private static void Append(List<PersonRow> rows, PeoplePage page)
    {
        foreach (PersonRow row in page.People)
        {
            if (rows.TrueForAll(o => o.RecordId != row.RecordId || o.AccountMemberId != row.AccountMemberId))
            {
                rows.Add(row);
            }
        }
    }
}
