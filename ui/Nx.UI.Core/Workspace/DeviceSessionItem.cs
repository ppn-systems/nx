// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Workspace;

/// <summary>One place where the signed-in member is signed in.</summary>
/// <param name="DeviceSessionId">Identity of the sign-in, used to end it.</param>
/// <param name="DeviceName">Name the device gave; may be empty.</param>
/// <param name="SignedInAt">When the member signed in there.</param>
/// <param name="LastSeenAt">When the device was last active. The server writes it about once a day while connected.</param>
/// <param name="IsCurrent">True for the device this app runs on.</param>
public sealed record DeviceSessionItem(
    Guid DeviceSessionId,
    string DeviceName,
    DateTimeOffset SignedInAt,
    DateTimeOffset LastSeenAt,
    bool IsCurrent);
