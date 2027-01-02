// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Workspace.Abstractions;

/// <summary>Where the signed-in member is signed in.</summary>
public interface IDeviceSessionWorkspaceSession
{
    /// <summary>
    /// Lists where the signed-in member is signed in. Offline and refused are answers, not exceptions.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<DeviceSessionItem> Sessions)> ListOwnDeviceSessionsAsync(CancellationToken ct = default);

    /// <summary>Signs one of the member's own devices out. Offline and refused are answers, not exceptions.</summary>
    Task<OpStatus> RevokeOwnDeviceSessionAsync(Guid deviceSessionId, CancellationToken ct = default);
}
