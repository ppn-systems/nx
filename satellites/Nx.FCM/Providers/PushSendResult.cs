// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.FCM.Providers;

/// <summary>Outcome class of one provider send.</summary>
internal enum PushOutcome
{
    /// <summary>Provider accepted the notification.</summary>
    Accepted,

    /// <summary>Provider reported the token dead; the device must be invalidated.</summary>
    InvalidToken,

    /// <summary>Transient failure (429, 5xx, expired credentials); retry later.</summary>
    Retry,

    /// <summary>Permanent rejection that does not mean the token is dead.</summary>
    Rejected,
}

/// <summary>Result of one send. <paramref name="Code"/> is a short machine-readable code, never provider text or tokens.</summary>
internal readonly record struct PushSendResult(PushOutcome Outcome, int StatusCode, string Code, TimeSpan? RetryAfter = null)
{
    public static PushSendResult Accepted(int status) => new(PushOutcome.Accepted, status, "ok");
}
