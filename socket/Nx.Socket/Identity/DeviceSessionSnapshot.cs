// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable device session row returned by <c>ListMemberDeviceSessions</c>.
/// </summary>
public sealed record DeviceSessionSnapshot(
    Guid DeviceSessionId,
    string DeviceName,
    long CreatedAtUnixMs,
    long LastSeenAtUnixMs,
    bool IsCurrent);
