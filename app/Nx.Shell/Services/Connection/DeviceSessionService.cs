// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Connection;

/// <summary>The device sessions of the signed-in member over the socket.</summary>
internal sealed class DeviceSessionService : IDeviceSessionWorkspaceSession
{
    private readonly IDeviceSessionSocketClient _sessions;

    public DeviceSessionService(IDeviceSessionSocketClient sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        _sessions = sessions;
    }

    public Task<(OpStatus Status, IReadOnlyList<DeviceSessionItem> Sessions)> ListOwnDeviceSessionsAsync(CancellationToken ct = default)
        => SocketCallGuard.AnsweredAsync(
            async () =>
            {
                // The empty member id stands for the caller.
                (OpStatus status, IReadOnlyList<DeviceSessionSnapshot> rows) =
                    await _sessions.ListMemberDeviceSessionsAsync(Guid.Empty, ct).ConfigureAwait(false);
                List<DeviceSessionItem> items = new(rows.Count);
                foreach (DeviceSessionSnapshot row in rows)
                {
                    items.Add(new DeviceSessionItem(
                        row.DeviceSessionId,
                        row.DeviceName,
                        DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedAtUnixMs),
                        DateTimeOffset.FromUnixTimeMilliseconds(row.LastSeenAtUnixMs),
                        row.IsCurrent));
                }

                return (status, (IReadOnlyList<DeviceSessionItem>)items);
            },
            static status => (status, (IReadOnlyList<DeviceSessionItem>)[]),
            ct);

    public Task<OpStatus> RevokeOwnDeviceSessionAsync(Guid deviceSessionId, CancellationToken ct = default)
        => SocketCallGuard.AnsweredAsync(
            () => _sessions.RevokeDeviceSessionAsync(Guid.Empty, deviceSessionId, ct),
            static status => status,
            ct);
}
