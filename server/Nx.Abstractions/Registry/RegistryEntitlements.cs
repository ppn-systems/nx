// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Registry;

/// <summary>
/// Commercial plan entitlements returned by the tenant registry for an organization.
/// </summary>
/// <param name="MaxSeats">Maximum licensed active member seats.</param>
/// <param name="OmnichannelEnabled">Whether omnichannel inbox connectors are licensed.</param>
/// <param name="RetentionDays">Maximum message retention window in days.</param>
public sealed record RegistryEntitlements(int MaxSeats, bool OmnichannelEnabled, int RetentionDays);
