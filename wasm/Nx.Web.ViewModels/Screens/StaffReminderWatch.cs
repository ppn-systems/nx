// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// How much is due, for the whole app: the number of the menu, the notice of the shell and the lines of the overview.
/// One instance serves the portal. It holds figures only, never a name, and drops them when there is no connection or no
/// right. It reads again after a write that can change them, and every hour.
/// </summary>
public sealed class StaffReminderWatch : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromHours(1);

    private readonly Func<IStaffRecordSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly Func<bool> _isAdmin;
    private readonly TimeProvider _time;
    private readonly LoadSequence _loads = new();
    private (IStaffRecordSocketClient Client, bool Manages, bool Admin)? _key;
    private Task _running = Task.CompletedTask;
    private ITimer? _timer;

    /// <summary>Initializes with nothing read.</summary>
    /// <param name="client">Accessor of the live client; null while the member is not signed in or not connected.</param>
    /// <param name="can">Permission check of the signed-in member.</param>
    /// <param name="isAdmin">Whether the member is an administrator of the organization.</param>
    /// <param name="time">Time source of the hourly read.</param>
    public StaffReminderWatch(Func<IStaffRecordSocketClient?> client, Func<string, bool> can, Func<bool> isAdmin, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(isAdmin);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _isAdmin = isAdmin;
        _time = time;
    }

    /// <summary>
    /// Returns the watch of <paramref name="session"/>. It asks only while the member is signed in and connected: not on a
    /// temporary password, and not without a connection.
    /// </summary>
    public static StaffReminderWatch For(AdminSession session, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new StaffReminderWatch(
            () => session.State == AdminState.SignedIn && !session.IsOffline ? session.StaffRecords : null,
            session.Can,
            () => session.IsOrganizationAdmin,
            time);
    }

    /// <summary>Raised after any state change.</summary>
    public event Action? Changed;

    /// <summary>Gets what is due, or null while it is not known.</summary>
    public StaffReminderSummary? Summary { get; private set; }

    /// <summary>Gets a value indicating whether a read is in flight.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of why the last read failed, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the member sees reminders at all.</summary>
    public bool CanSee => AdminRights.ReadsStaff(_can);

    /// <summary>Gets a value indicating whether the member decides on terms that are over.</summary>
    public bool CanDecide => AdminRights.ManagesStaff(_can) && _isAdmin();

    /// <summary>Gets the number of the menu: everything due and not hidden; 0 also while it is not known.</summary>
    public int Count => this.Summary?.Kinds.Sum(static k => k.Due) ?? 0;

    /// <summary>Gets how many items are hidden now.</summary>
    public int Hidden => this.Summary?.Kinds.Sum(static k => k.Hidden) ?? 0;

    /// <summary>Gets how many items are over that this member can act on.</summary>
    public int Over => this.Summary?.Kinds
        .Where(k => k.Kind == StaffReminderKind.Retention ? this.CanDecide : AdminRights.ManagesStaff(_can))
        .Sum(static k => k.Over) ?? 0;

    /// <summary>Returns how many items of <paramref name="kind"/> are due and not hidden.</summary>
    public int Due(StaffReminderKind kind) => this.Summary?.Kinds.Where(k => k.Kind == kind).Sum(static k => k.Due) ?? 0;

    /// <summary>
    /// Follows the session: drops everything without a connection or the right, and reads when the connection, the right
    /// or the rank is another one than at the last read. Call whenever the session changed.
    /// </summary>
    public Task SyncAsync()
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.CanSee)
        {
            this.Drop();
            return Task.CompletedTask;
        }

        (IStaffRecordSocketClient, bool, bool) key = (client, AdminRights.ManagesStaff(_can), _isAdmin());
        if (_key == key)
        {
            return _running;
        }

        if (_key is not { } before || !ReferenceEquals(before.Client, client))
        {
            // Another connection, maybe of another account: nothing of the one before stays.
            this.Summary = null;
        }

        _key = key;
        _timer ??= _time.CreateTimer(_ => _ = this.RefreshAsync(), null, s_interval, s_interval);
        return this.RefreshAsync();
    }

    /// <summary>For a page that opens: waits for the read in flight, or starts one.</summary>
    public Task OpenedAsync()
        => _key is null ? this.SyncAsync()
            : this.IsLoading ? _running
            : this.RefreshAsync();

    /// <summary>Reads again, as after a write; an answer to an older request is dropped.</summary>
    public Task RefreshAsync()
    {
        IStaffRecordSocketClient? client = _client();
        if (client is null || !this.CanSee)
        {
            this.Drop();
            return Task.CompletedTask;
        }

        _running = this.ReadAsync(client);
        return _running;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private Task ReadAsync(IStaffRecordSocketClient client)
        => _loads.RunAsync(
            loading =>
            {
                this.IsLoading = loading;
                this.Changed?.Invoke();
            },
            error =>
            {
                this.ErrorKey = error;
                if (error is not null)
                {
                    this.Summary = null;
                }
            },
            async ticket =>
            {
                (OpStatus status, StaffReminderSummary? summary) = await client.CountRemindersAsync().ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                // Unknown is not zero: a failed read keeps no figure.
                this.Summary = status == OpStatus.Ok ? summary : null;
                this.ErrorKey = status == OpStatus.Ok ? null : ScreenErrors.ForStatus(status);
            },
            CancellationToken.None);

    private void Drop()
    {
        if (_key is null && this.Summary is null)
        {
            return;
        }

        _ = _loads.Begin();
        _key = null;
        this.Dispose();
        this.Summary = null;
        this.ErrorKey = null;
        this.IsLoading = false;
        this.Changed?.Invoke();
    }
}
