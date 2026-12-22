// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of <c>/members/{id}/sessions</c> and <c>/sessions</c>: the device sessions of one member and their revocation.
/// </summary>
public sealed class SessionsScreen
{
    private readonly Func<IDeviceSessionSocketClient?> _client;
    private readonly Guid _memberId;
    private readonly Func<Task> _signOut;
    private readonly LoadSequence _loads = new();

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live device-session client.</param>
    /// <param name="memberId">The member whose devices are shown.</param>
    /// <param name="signOut">Signs the portal out; called when the current device session is revoked.</param>
    public SessionsScreen(Func<IDeviceSessionSocketClient?> client, Guid memberId, Func<Task> signOut)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(signOut);
        _client = client;
        _memberId = memberId;
        _signOut = signOut;
    }

    /// <summary>Gets the device sessions.</summary>
    public IReadOnlyList<DeviceSessionSnapshot> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a revoke request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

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
            }).ConfigureAwait(false);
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

        this.IsBusy = true;
        this.ErrorKey = null;
        try
        {
            OpStatus status = await client.RevokeDeviceSessionAsync(_memberId, row.DeviceSessionId, ct).ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            List<DeviceSessionSnapshot> remaining = [.. this.Rows];
            _ = remaining.Remove(row);
            this.Rows = remaining;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }

        if (row.IsCurrent)
        {
            await _signOut().ConfigureAwait(false);
        }

        return true;
    }
}
