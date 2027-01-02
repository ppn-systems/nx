// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private List<DeviceSessionItem>? _deviceSessions;

    private List<DeviceSessionItem> SeededDeviceSessions()
    {
        if (_deviceSessions is null)
        {
            DateTimeOffset now = _time.GetUtcNow();
            _deviceSessions =
            [
                new(Guid.CreateVersion7(), "Máy tính văn phòng", now.AddDays(-30), now, true),
                new(Guid.CreateVersion7(), "Điện thoại cá nhân", now.AddDays(-12), now.AddDays(-1), false),
                new(Guid.CreateVersion7(), string.Empty, now.AddDays(-60), now.AddDays(-20), false),
            ];
        }

        return _deviceSessions;
    }

    private FakeDeviceSessions? _deviceSessionsCalls;

    /// <inheritdoc />
    public IDeviceSessionWorkspaceSession DeviceSessions => _deviceSessionsCalls ??= new FakeDeviceSessions(this);

    private sealed class FakeDeviceSessions(FakeWorkspaceSession session) : IDeviceSessionWorkspaceSession
    {
        /// <inheritdoc />
        public Task<(OpStatus Status, IReadOnlyList<DeviceSessionItem> Sessions)> ListOwnDeviceSessionsAsync(CancellationToken ct = default)
            => Task.FromResult((OpStatus.Ok, (IReadOnlyList<DeviceSessionItem>)[.. session.SeededDeviceSessions()]));

        /// <inheritdoc />
        public Task<OpStatus> RevokeOwnDeviceSessionAsync(Guid deviceSessionId, CancellationToken ct = default)
            => Task.FromResult(session.SeededDeviceSessions().RemoveAll(s => s.DeviceSessionId == deviceSessionId) > 0 ? OpStatus.Ok : OpStatus.NotFound);
    }
}
