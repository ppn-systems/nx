// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.People;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity;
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

/// <summary>
/// The numbered list of people, searched, filtered and ordered by the server, for readers of staff records and of accounts
/// alike. Held in memory only. Another question empties it; another page, size or order keeps the rows shown until the
/// answer is there. An answer to an earlier question, or one that arrives after <see cref="Clear"/>, changes nothing.
/// </summary>
public sealed class PeoplePagesScreen
{
    /// <summary>The most people "all who match" chooses.</summary>
    public const int MaxChosenAtOnce = 500;

    private const int CursorStep = 100;
    private const string ByName = "name";
    private const string ByDepartment = "department";
    private const string ByStart = "start";
    private const string BySignIn = "signin";

    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly LoadSequence _loads = new();
    private readonly PageState _page = new(ByName, false, ByName, ByDepartment, ByStart, BySignIn);
    private List<PersonRow> _rows = [];
    private (StaffListFilter, string, string, int, int, string, bool)? _asked;
    private int _typed;

    /// <summary>Initializes the screen.</summary>
    public PeoplePagesScreen(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, TimeProvider time)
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

    /// <summary>Raised when the filter, the search or the department changed: the rows stand for another question.</summary>
    public event Action? Narrowed;

    /// <summary>Gets the filters that stand in the address.</summary>
    public StaffListFilter Filter { get; private set; } = new();

    /// <summary>Gets the typed search text; never part of an address.</summary>
    public string Search { get; private set; } = string.Empty;

    /// <summary>Gets the chosen department, or empty; never part of an address.</summary>
    public string Department { get; private set; } = string.Empty;

    /// <summary>Gets the rows of the page shown.</summary>
    public IReadOnlyList<PersonRow> Rows => _rows;

    /// <summary>Gets how many people match.</summary>
    public PagedTotal Total { get; private set; } = new(0, false);

    /// <summary>Gets the departments of the organization's records.</summary>
    public IReadOnlyList<string> Departments { get; private set; } = [];

    /// <summary>Gets the page of the rows shown, from 1.</summary>
    public int ShownPage { get; private set; } = 1;

    /// <summary>Gets the size of the page of the rows shown.</summary>
    public int ShownSize { get; private set; } = PageState.DefaultSize;

    /// <summary>Gets the word of the order asked for.</summary>
    public string Order => this.Allowed(_page.Order) ? _page.Order : ByName;

    /// <summary>Gets a value indicating whether the order runs from the last to the first.</summary>
    public bool Descending => this.Allowed(_page.Order) && _page.Descending;

    /// <summary>Gets a value indicating whether a page is on its way.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether an answer arrived for the present question.</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Gets the localization key of why the last request got no usable answer, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets today as the server counts it.</summary>
    public int Today => StaffDates.Today(_time);

    /// <summary>Gets a value indicating whether anything narrows the list.</summary>
    public bool IsFiltered => this.Search.Trim().Length > 0 || this.Department.Length > 0 || this.Filter != new StaffListFilter();

    /// <summary>Gets the choice of sign-in the list is asked with: one the caller has no right to is everybody.</summary>
    public PeopleSignInFilter AppliedSignIn
    {
        get
        {
            bool administers = AdminRights.CanListAccounts(_can);
            return this.Filter.SignIn switch
            {
                PeopleSignInFilter.All => PeopleSignInFilter.All,
                PeopleSignInFilter.NoSignIn => this.ReadsRecords ? PeopleSignInFilter.NoSignIn : PeopleSignInFilter.All,
                PeopleSignInFilter.Elevated => administers && _can(AdminPermissions.RoleRead) ? PeopleSignInFilter.Elevated : PeopleSignInFilter.All,
                PeopleSignInFilter.NotYetIn or PeopleSignInFilter.Locked or PeopleSignInFilter.Unseen30Days
                    or PeopleSignInFilter.Unseen90Days or PeopleSignInFilter.RoleEnding => administers ? this.Filter.SignIn : PeopleSignInFilter.All,
                _ => PeopleSignInFilter.All,
            };
        }
    }

    /// <summary>Returns the address of the page shown: filters, order, size and page, never typed text.</summary>
    public string Address() => _page.Write("members" + this.AddressFilter().ToQueryString(), this.HasFreeText);

    // The list of accounts knows nothing of who works here: its address names the choice alone, as a shared link does.
    private StaffListFilter AddressFilter()
        => this.ReadsRecords
            ? this.Filter
            : this.Filter with
            {
                Employment = this.Filter.SignIn == PeopleSignInFilter.All ? StaffEmploymentFilter.Working : StaffEmploymentFilter.All,
            };

    /// <summary>Takes filters, order, size and page from <paramref name="relative"/> and reads them, unless shown already.</summary>
    public Task ShowAsync(string relative, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(relative);
        StaffListFilter filter = StaffListFilter.FromAddress(relative);
        _page.Read(relative, this.HasFreeText);
        bool other = filter != this.Filter;
        this.Filter = filter;
        if (other)
        {
            this.Narrow();
        }

        return _asked == this.Present() && (this.HasLoaded || this.IsLoading) ? Task.CompletedTask : this.LoadAsync(ct);
    }

    /// <summary>Applies <paramref name="filter"/>, from page 1.</summary>
    public Task ApplyAsync(StaffListFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter == this.Filter)
        {
            return Task.CompletedTask;
        }

        this.Filter = filter;
        _page.Restart();
        this.Narrow();
        return this.LoadAsync(ct);
    }

    /// <summary>Drops every filter, the search and the department.</summary>
    public Task ClearFiltersAsync(CancellationToken ct = default)
    {
        _typed++;
        this.Filter = new StaffListFilter();
        this.Search = string.Empty;
        this.Department = string.Empty;
        _page.Restart();
        this.Narrow();
        return this.LoadAsync(ct);
    }

    /// <summary>Shows only the people of <paramref name="department"/>; empty for everybody.</summary>
    public Task SetDepartmentAsync(string? department, CancellationToken ct = default)
    {
        string chosen = department ?? string.Empty;
        if (chosen == this.Department)
        {
            return Task.CompletedTask;
        }

        this.Department = chosen;
        _page.Restart();
        this.Narrow();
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
            _page.Restart();
            this.Narrow();
            await this.LoadAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Shows another page.</summary>
    public Task TurnAsync(int page, CancellationToken ct = default)
    {
        _page.Turn(page);
        return this.LoadAsync(ct);
    }

    /// <summary>Changes the rows of one page and keeps the first row shown on it.</summary>
    public Task ResizeAsync(int size, CancellationToken ct = default)
    {
        _page.Resize(size);
        return this.LoadAsync(ct);
    }

    /// <summary>Orders the list, from page 1.</summary>
    public Task OrderByAsync(string order, bool descending, CancellationToken ct = default)
    {
        _page.OrderBy(order, descending);
        return this.LoadAsync(ct);
    }

    /// <summary>Returns whether the caller can order the list by the word <paramref name="order"/>.</summary>
    public bool Allowed(string order) => order switch
    {
        ByName => true,
        ByDepartment or ByStart => _can(AdminPermissions.StaffRecordRead),
        BySignIn => AdminRights.CanListAccounts(_can),
        _ => false,
    };

    /// <summary>Reads the present question.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.MayRead)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                while (true)
                {
                    (StaffListFilter Filter, string Search, string Department, int Page, int Size, string Order, bool Descending) question = this.Present();
                    _asked = question;
                    this.Changed?.Invoke();
                    (OpStatus status, PeoplePage? page) = await client
                        .ListPeopleAsync(this.Query() with { Page = question.Page, Limit = question.Size }, ct).ConfigureAwait(false);
                    if (!_loads.IsCurrent(ticket) || !this.MayRead)
                    {
                        return;
                    }

                    if (status != OpStatus.Ok || page is null)
                    {
                        this.ErrorKey = ScreenErrors.ForStatus(status);
                        _asked = null;
                        return;
                    }

                    if (_page.Correct(page.People.Count, page.Total.Total))
                    {
                        continue;
                    }

                    _rows = [.. page.People];
                    this.Total = page.Total;
                    this.Departments = page.Departments;
                    this.ShownPage = question.Page;
                    this.ShownSize = question.Size;
                    this.HasLoaded = true;
                    return;
                }
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>
    /// Reads everybody who matches the present question, by cursor, for "all who match". Null when they are more than
    /// <see cref="MaxChosenAtOnce"/>, a read failed, or the question changed meanwhile.
    /// </summary>
    public async Task<IReadOnlyList<PersonRow>?> ReadAllAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.MayRead)
        {
            return null;
        }

        (StaffListFilter Filter, string Search, string Department, int Page, int Size, string Order, bool Descending) question = this.Present();
        List<PersonRow> rows = [];
        PeopleCursor? after = null;
        for (int read = 0; read < MaxChosenAtOnce / CursorStep; read++)
        {
            PeopleQuery query = this.Query() with { Sort = PeopleSort.Name, Descending = false, Limit = CursorStep, After = after };
            (OpStatus status, PeoplePage? page) = await client.ListPeopleAsync(query, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok || page is null || !this.MayRead || question != this.Present())
            {
                return null;
            }

            rows.AddRange(page.People);
            if (page.Next is null)
            {
                return rows;
            }

            after = page.Next;
        }

        return null;
    }

    /// <summary>Drops everything from memory.</summary>
    public void Clear()
    {
        _typed++;
        this.Search = string.Empty;
        this.Department = string.Empty;
        this.Departments = [];
        this.Empty();
        this.ErrorKey = null;
    }

    private bool HasFreeText => this.Search.Trim().Length > 0 || this.Department.Length > 0;

    private bool ReadsRecords => _can(AdminPermissions.StaffRecordRead);

    private bool MayRead => _can(AdminPermissions.StaffRecordRead) || _can(AdminPermissions.MemberRead);

    // Rows of another question are no answer to this one.
    private void Narrow()
    {
        this.Empty();
        this.Narrowed?.Invoke();
    }

    private void Empty()
    {
        _ = _loads.Begin();
        _rows = [];
        _asked = null;
        this.Total = new PagedTotal(0, false);
        this.HasLoaded = false;
        this.IsLoading = false;
    }

    // Everything that makes the question, to tell whether the answer is still the one asked for.
    private (StaffListFilter Filter, string Search, string Department, int Page, int Size, string Order, bool Descending) Present()
        => (this.Filter, this.Search.Trim(), this.Department, _page.Page, _page.Size, this.Order, this.Descending);

    // A choice the caller may not use counts as "all" and is not sent: the server would refuse the whole list.
    private PeopleQuery Query()
    {
        bool records = _can(AdminPermissions.StaffRecordRead);
        StaffListFilter filter = this.Filter;
        return new PeopleQuery(
            this.Search.Trim(),
            records ? filter.Employment : StaffEmploymentFilter.All,
            records && filter.MissingOnly,
            records ? filter.ExpiringDays : 0,
            records && filter.RetentionOver && filter.Employment != StaffEmploymentFilter.Working,
            SignIn: this.AppliedSignIn)
        {
            Sort = this.Order switch
            {
                ByDepartment => PeopleSort.Department,
                ByStart => PeopleSort.StartDate,
                BySignIn => PeopleSort.LastSignIn,
                _ => PeopleSort.Name,
            },
            Descending = this.Descending,
            Department = records ? this.Department : string.Empty,
            RoleId = AdminRights.CanListAccounts(_can) && _can(AdminPermissions.RoleRead) ? filter.RoleId : Guid.Empty,
        };
    }
}
