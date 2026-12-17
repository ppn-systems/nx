// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Current server activation status returned by EYC.
/// </summary>
/// <param name="Status">Activation status.</param>
/// <param name="CheckedAt">Timestamp when EYC evaluated the status (UTC).</param>
public sealed record EycServerStatus(EycServerStatusKind Status, DateTimeOffset CheckedAt);
