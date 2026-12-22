// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Push;

namespace Nx.FCM.Providers;

/// <summary>Result of one send. <paramref name="Code"/> is a short machine-readable code, never provider text or tokens.</summary>
internal readonly record struct PushSendResult(PushDeviceOutcome Outcome, int StatusCode, string Code, TimeSpan? RetryAfter = null)
{
    public static PushSendResult Accepted(int status) => new(PushDeviceOutcome.Accepted, status, "ok");
}
