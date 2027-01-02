// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Sessions;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>
/// State of <c>/sessions</c> and of the devices part of <c>/members/{id}</c>: the device sessions of one member and their revocation.
/// </summary>
public sealed class DeviceSessionsScreen
{
    private readonly ScreenCommand _command = new();
    private readonly Func<IDeviceSessionSocketClient?> _client;
    private readonly Guid _memberId;
    private readonly Func<Task> _signOut;
    private readonly LoadSequence _loads = new();
    private readonly List<DeviceSessionRevokeFailure> _failures = [];

    /// <summary>
    /// Pause between two revocations of <see cref="RevokeAllAsync"/>. The handler allows ten a second, so five a second
    /// stays inside the limit however long the list is.
    /// </summary>
    public static readonly TimeSpan RevokeSpacing = TimeSpan.FromMilliseconds(200);

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live device-session client.</param>
    /// <param name="memberId">The member whose devices are shown.</param>
    /// <param name="signOut">Signs the portal out; called when the current device session is revoked.</param>
    public DeviceSessionsScreen(Func<IDeviceSessionSocketClient?> client, Guid memberId, Func<Task> signOut)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(signOut);
        _client = client;
        _memberId = memberId;
        _signOut = signOut;
    }

    /// <summary>Gets the device sessions.</summary>
    public IReadOnlyList<DeviceSessionSnapshot> Rows { get; private set; } = [];

    /// <summary>Gets the sessions in the order the own devices page lists them: this device first.</summary>
    public IReadOnlyList<DeviceSessionSnapshot> ThisDeviceFirst => [.. this.Rows.OrderByDescending(static r => r.IsCurrent)];

    /// <summary>Gets how many sessions other than the one in use are listed.</summary>
    public int Others => this.Rows.Count(static r => !r.IsCurrent);

    /// <summary>Gets a value indicating whether the question before ending every other session is open.</summary>
    public bool IsAskingOthers { get; private set; }

    /// <summary>Asks before every session but the one in use is ended.</summary>
    public void RequestRevokeOthers()
    {
        if (!this.IsBusy && this.Others > 0)
        {
            this.IsAskingOthers = true;
        }
    }

    /// <summary>Closes that question.</summary>
    public void CancelRevokeOthers() => this.IsAskingOthers = false;

    /// <summary>
    /// Ends every listed session but the one in use, <see cref="RevokeSpacing"/> apart, like <see cref="RevokeAllAsync"/>.
    /// True when none was left running.
    /// </summary>
    public async Task<bool> RevokeOthersAsync(TimeProvider time, Action progressed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(progressed);
        if (this.IsBusy || this.Others == 0)
        {
            this.IsAskingOthers = false;
            return false;
        }

        await this.RevokeEachAsync([.. this.Rows.Where(static r => !r.IsCurrent)], time, progressed, ct).ConfigureAwait(false);
        this.IsAskingOthers = false;
        return !this.HasFailures;
    }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a revoke request, or a run over all of them, is in flight.</summary>
    public bool IsBusy => _command.IsBusy || this.IsRevokingAll;

    /// <summary>Gets a value indicating whether <see cref="RevokeAllAsync"/> is running.</summary>
    public bool IsRevokingAll { get; private set; }

    /// <summary>Gets how many sessions the running or last <see cref="RevokeAllAsync"/> has dealt with.</summary>
    public int RevokeDone { get; private set; }

    /// <summary>Gets how many sessions the running or last <see cref="RevokeAllAsync"/> was asked to end.</summary>
    public int RevokeTotal { get; private set; }

    /// <summary>Gets the sessions the last <see cref="RevokeAllAsync"/> could not end.</summary>
    public IReadOnlyList<DeviceSessionRevokeFailure> Failures => _failures;

    /// <summary>Gets a value indicating whether the last <see cref="RevokeAllAsync"/> left a session running.</summary>
    public bool HasFailures => _failures.Count > 0;

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the session waiting to be confirmed for revocation, or null.</summary>
    public DeviceSessionSnapshot? PendingRevoke { get; private set; }

    /// <summary>Gets the localization key of why the confirmed revocation failed, or null.</summary>
    public string? RevokeErrorKey { get; private set; }

    /// <summary>Asks for confirmation before <paramref name="row"/> is revoked.</summary>
    public void RequestRevoke(DeviceSessionSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!this.IsBusy)
        {
            this.RevokeErrorKey = null;
            this.PendingRevoke = row;
        }
    }

    /// <summary>Closes the confirmation.</summary>
    public void CancelRevoke() => this.PendingRevoke = null;

    /// <summary>Revokes the confirmed session. A failure keeps the confirmation open and says why in it.</summary>
    public async Task<bool> ConfirmRevokeAsync(CancellationToken ct = default)
    {
        if (this.PendingRevoke is not { } row || this.IsBusy)
        {
            return false;
        }

        this.RevokeErrorKey = null;
        if (await this.RevokeAsync(row, ct).ConfigureAwait(false))
        {
            this.PendingRevoke = null;
            return true;
        }

        // The list itself loaded: the reason belongs to the question, not to the table. A question closed while the
        // request was in flight cannot say it, so it stays over the table.
        if (this.PendingRevoke is not null)
        {
            this.RevokeErrorKey = this.ErrorKey;
            this.ErrorKey = null;
        }

        return false;
    }

    /// <summary>Loads the device sessions.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IDeviceSessionSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                (OpStatus status, IReadOnlyList<DeviceSessionSnapshot> sessions) = await client
                    .ListMemberDeviceSessionsAsync(_memberId, ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    this.Rows = sessions;
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Revokes <paramref name="row"/>. Revoking the current device session signs the portal out.</summary>
    public async Task<bool> RevokeAsync(DeviceSessionSnapshot row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        IDeviceSessionSocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return false;
        }

        _failures.Clear();
        if (!await _command.RunAsync(
            () => client.RevokeDeviceSessionAsync(_memberId, row.DeviceSessionId, ct),
            k => this.ErrorKey = k,
            ct).ConfigureAwait(false))
        {
            return false;
        }

        this.Remove(row.DeviceSessionId);
        if (row.IsCurrent)
        {
            await _signOut().ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Ends the listed sessions of another member one after another, <see cref="RevokeSpacing"/> apart. A session the server
    /// no longer knows counts as ended. The rest are kept and named in <see cref="Failures"/>.
    /// </summary>
    /// <param name="time">Time source of the pause between two requests.</param>
    /// <param name="progressed">Called before the first request and after each one.</param>
    /// <param name="ct">The caller's token.</param>
    public Task RevokeAllAsync(TimeProvider time, Action progressed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(progressed);
        return this.IsBusy || this.Rows.Count == 0 ? Task.CompletedTask : this.RevokeEachAsync([.. this.Rows], time, progressed, ct);
    }

    private async Task RevokeEachAsync(DeviceSessionSnapshot[] targets, TimeProvider time, Action progressed, CancellationToken ct)
    {
        _failures.Clear();
        this.ErrorKey = null;
        this.RevokeDone = 0;
        this.RevokeTotal = targets.Length;
        this.IsRevokingAll = true;
        try
        {
            progressed();
            for (int i = 0; i < targets.Length; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(RevokeSpacing, time, ct).ConfigureAwait(false);
                }

                DeviceSessionSnapshot row = targets[i];
                string? error = await this.TryRevokeAsync(row, ct).ConfigureAwait(false);
                if (error is null)
                {
                    this.Remove(row.DeviceSessionId);
                }
                else
                {
                    _failures.Add(new DeviceSessionRevokeFailure(row.DeviceName, error));
                }

                this.RevokeDone = i + 1;
                progressed();
            }
        }
        finally
        {
            this.IsRevokingAll = false;
        }
    }

    private async Task<string?> TryRevokeAsync(DeviceSessionSnapshot row, CancellationToken ct)
    {
        // Read for each request: a reconnect in the middle of the run replaces the client.
        IDeviceSessionSocketClient? client = _client();
        if (client is null)
        {
            return ScreenErrors.Network;
        }

        try
        {
            OpStatus status = await client.RevokeDeviceSessionAsync(_memberId, row.DeviceSessionId, ct).ConfigureAwait(false);
            return status is OpStatus.Ok or OpStatus.NotFound ? null : ScreenErrors.ForStatus(status);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            return ScreenErrors.ForException(ex);
        }
    }

    // By id: a reload during a request replaces the row instances.
    private void Remove(Guid deviceSessionId)
        => this.Rows = [.. this.Rows.Where(r => r.DeviceSessionId != deviceSessionId)];
}
