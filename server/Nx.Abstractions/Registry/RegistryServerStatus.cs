// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Current server activation status returned by the tenant registry.
/// </summary>
/// <param name="Status">Activation status.</param>
/// <param name="CheckedAt">Timestamp when the tenant registry evaluated the status (UTC).</param>
public sealed record RegistryServerStatus(RegistryServerStatusKind Status, DateTimeOffset CheckedAt);
