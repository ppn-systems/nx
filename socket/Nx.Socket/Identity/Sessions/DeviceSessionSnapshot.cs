// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Identity.Sessions;

/// <summary>
/// Immutable device session row returned by <c>ListMemberDeviceSessions</c>.
/// </summary>
public sealed record DeviceSessionSnapshot(
    Guid DeviceSessionId,
    string DeviceName,
    long CreatedAtUnixMs,
    long LastSeenAtUnixMs,
    bool IsCurrent);
