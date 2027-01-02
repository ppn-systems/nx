// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>
/// State of <c>/staff-reminders</c>: what is due, or what is hidden for now, page by page. The names live here and go
/// when the page is left.
/// </summary>
public sealed class StaffReminderListScreen
{
    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly StaffReminderWatch _watch;
    private readonly ListLoad _load = new();
    private readonly ScreenCommand _command = new();
    private readonly List<StaffReminder> _rows = [];
    private int _generation;

    /// <summary>Initializes with nothing read.</summary>
    /// <param name="client">Accessor of the live client.</param>
    /// <param name="watch">The figures of the shell, read again after a change.</param>
    public StaffReminderListScreen(Func<IStaffRecordSocketClient?> client, StaffReminderWatch watch)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(watch);
        _client = client;
        _watch = watch;
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the items read, the one due first at the top.</summary>
    public IReadOnlyList<StaffReminder> Rows => _rows;

    /// <summary>Gets the server's date as <c>yyyymmdd</c>, of the last page read.</summary>
    public int Today { get; private set; }

    /// <summary>
    /// The rows under their headings, in the order read. The days are counted from the server's date, the organization's
    /// day as the server has it, never from the clock of the browser.
    /// </summary>
    public IReadOnlyList<StaffReminderGroup> Groups
    {
        get
        {
            List<StaffReminderGroup> groups = [];
            foreach (IGrouping<StaffReminderAge, StaffReminder> group in _rows.GroupBy(this.Age).OrderBy(static g => g.Key))
            {
                groups.Add(new StaffReminderGroup(group.Key, [.. group]));
            }

            return groups;
        }
    }

    /// <summary>Days from the server's date to the row's date; negative once it has passed.</summary>
    public int DaysLeft(StaffReminder row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return StaffDates.Read(row.DueDate) is { } due && StaffDates.Read(this.Today) is { } today
            ? due.DayNumber - today.DayNumber
            : 0;
    }

    /// <summary>
    /// Whether every row of this group is read: the list is ordered by date, so only the last group can go on in the
    /// next part. A count is said only then.
    /// </summary>
    public bool IsWhole(StaffReminderAge age)
        => !this.HasMore || (_rows.Count > 0 && age < this.Age(_rows[^1]));

    /// <summary>Gets a value indicating whether the hidden items are shown.</summary>
    public bool HiddenOnly { get; private set; }

    /// <summary>Gets a value indicating whether more items follow.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets a value indicating whether a page is being read.</summary>
    public bool IsLoading => _load.IsLoading;

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool IsLoaded => _load.IsLoaded;

    /// <summary>Gets the localization key of why the list could not be read, or null.</summary>
    public string? ErrorKey => _load.ErrorKey;

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the localization key of why the last change was refused, or null.</summary>
    public string? ActionErrorKey { get; private set; }

    /// <summary>Reads the first page.</summary>
    public Task LoadAsync(CancellationToken ct = default) => this.ReadAsync(after: null, ct);

    /// <summary>Reads the page after the items shown.</summary>
    public Task LoadMoreAsync(CancellationToken ct = default)
        => this.HasMore && !this.IsLoading && _rows.Count > 0 ? this.ReadAsync(_rows[^1], ct) : Task.CompletedTask;

    /// <summary>Turns to the hidden items, or back.</summary>
    public Task ShowHiddenAsync(bool hidden, CancellationToken ct = default)
    {
        if (hidden == this.HiddenOnly)
        {
            return Task.CompletedTask;
        }

        this.Forget();
        this.HiddenOnly = hidden;
        return this.LoadAsync(ct);
    }

    /// <summary>Hides a reminder for a while, or shows a hidden one again; then reads the list and the figures again.</summary>
    public async Task SetHiddenAsync(StaffReminder row, bool hidden, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        IStaffRecordSocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return;
        }

        int generation = _generation;
        this.ActionErrorKey = null;
        bool done = await _command.RunAsync(
            () => client.SetReminderHiddenAsync(row.RecordId, row.Kind, row.DueDate, hidden, ct),
            key => this.ActionErrorKey = key,
            ct,
            status => status == OpStatus.Stale ? "Reminders_Error_Stale" : ScreenErrors.ForStatus(status),
            () => this.Changed?.Invoke()).ConfigureAwait(false);
        if (generation != _generation)
        {
            return;
        }

        this.Changed?.Invoke();
        // Refused or not, what is shown may no longer be so.
        _ = done;
        await Task.WhenAll(this.LoadAsync(ct), _watch.RefreshAsync()).ConfigureAwait(false);
    }

    /// <summary>Drops everything from memory; an answer still on its way changes nothing.</summary>
    public void Forget()
    {
        _generation++;
        _load.Reset();
        _rows.Clear();
        this.Today = 0;
        this.HasMore = false;
        this.ActionErrorKey = null;
        this.Changed?.Invoke();
    }

    // The term of keeping starts on its date, so on that day it is already over.
    private StaffReminderAge Age(StaffReminder row)
    {
        int days = this.DaysLeft(row);
        return days < 0 || (days == 0 && row.Kind == StaffReminderKind.Retention) ? StaffReminderAge.Over
            : days <= 7 ? StaffReminderAge.Week
            : days <= 30 ? StaffReminderAge.Month
            : StaffReminderAge.Later;
    }

    private async Task ReadAsync(StaffReminder? after, CancellationToken ct)
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !_watch.CanSee)
        {
            return;
        }

        StaffReminderPageQuery query = after is null
            ? new StaffReminderPageQuery(HiddenOnly: this.HiddenOnly)
            : new StaffReminderPageQuery(StaffReminderKind.NotGiven, this.HiddenOnly, after.DueDate, after.RecordId, after.Kind);
        Task running = _load.RunAsync(
            () => client.ListRemindersAsync(query, ct),
            static reply => reply.Status,
            reply =>
            {
                if (after is null)
                {
                    _rows.Clear();
                }

                _rows.AddRange(reply.List!.Rows);
                this.HasMore = reply.List.HasMore;
                this.Today = reply.List.Today;
            },
            ct);
        this.Changed?.Invoke();
        await running.ConfigureAwait(false);
        this.Changed?.Invoke();
    }
}

/// <summary>How soon a reminder is due, the most urgent first.</summary>
public enum StaffReminderAge
{
    /// <summary>The date has passed.</summary>
    Over,

    /// <summary>Due today or within 7 days.</summary>
    Week,

    /// <summary>Due within 30 days.</summary>
    Month,

    /// <summary>Due later than that.</summary>
    Later,
}

/// <summary>The reminders of one heading.</summary>
public sealed record StaffReminderGroup(StaffReminderAge Age, IReadOnlyList<StaffReminder> Rows);
