// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The employee list, searched, filtered and ordered by the server, a page at a time. Held in memory only. An answer to an
/// earlier question, or one that arrives after <see cref="Clear"/>, changes nothing.
/// </summary>
public sealed class StaffListScreen
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly LoadSequence _loads = new();
    private readonly List<StaffRecordRow> _rows = [];
    private string _nextName = string.Empty;
    private Guid _nextId;
    private int _typed;

    /// <summary>Initializes the screen.</summary>
    public StaffListScreen(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, TimeProvider time)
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
    public IReadOnlyList<StaffRecordRow> Rows => _rows;

    /// <summary>Gets a value indicating whether the server has more rows than shown.</summary>
    public bool HasMore { get; private set; }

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
        return this.LoadAsync(ct);
    }

    /// <summary>Sets the text the next first page is searched by.</summary>
    internal void SetSearchNow(string text)
    {
        _typed++;
        this.Search = text;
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
            await this.LoadAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the first page again.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        // Rows of another question are no answer to this one.
        this.HasLoaded = false;
        this.HasMore = false;
        this.IsLoadingMore = false;
        _rows.Clear();
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                this.Changed?.Invoke();
                (OpStatus status, StaffRecordPage? page) = await client.ListAsync(this.Query(), ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket) || !_can(AdminPermissions.StaffRecordRead))
                {
                    return;
                }

                if (status != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                this.Append(page);
                this.HasLoaded = true;
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Reads the next page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.HasMore || this.IsLoading || this.IsLoadingMore || !_can(AdminPermissions.StaffRecordRead))
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoadingMore = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                this.Changed?.Invoke();
                StaffRecordQuery query = this.Query() with { AfterName = _nextName, AfterRecordId = _nextId };
                (OpStatus status, StaffRecordPage? page) = await client.ListAsync(query, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket) || !_can(AdminPermissions.StaffRecordRead))
                {
                    return;
                }

                if (status != OpStatus.Ok || page is null)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                this.Append(page);
            },
            ct).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Drops everything from memory.</summary>
    public void Clear()
    {
        _ = _loads.Begin();
        _typed++;
        _rows.Clear();
        _nextName = string.Empty;
        _nextId = Guid.Empty;
        this.Search = string.Empty;
        this.HasMore = false;
        this.HasLoaded = false;
        this.IsLoading = false;
        this.IsLoadingMore = false;
        this.ErrorKey = null;
    }

    private StaffRecordQuery Query()
        => new(this.Search.Trim(), this.Filter.Employment, this.Filter.MissingOnly, this.Filter.ExpiringDays);

    private void Append(StaffRecordPage page)
    {
        _rows.AddRange(page.Records.Where(r => _rows.TrueForAll(o => o.RecordId != r.RecordId)));
        this.HasMore = page.HasMore;
        _nextName = page.NextName;
        _nextId = page.NextRecordId;
    }
}
