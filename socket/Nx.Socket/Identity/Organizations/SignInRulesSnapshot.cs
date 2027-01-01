// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Identity.Organizations;

/// <summary>The organization's sign-in rules.</summary>
/// <param name="MinPasswordLength">Shortest password that can be set.</param>
/// <param name="SessionIdleDays">Days without use after which a session ends.</param>
/// <param name="SessionMaxDays">Days after sign-in at which a session ends at the latest.</param>
/// <param name="MaxDevices">Devices per member at the same time; <c>0</c> is no limit.</param>
public readonly record struct SignInRulesSnapshot(int MinPasswordLength, int SessionIdleDays, int SessionMaxDays, int MaxDevices);
