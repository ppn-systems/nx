// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Push;

/// <summary>Stable machine-readable failure codes stored in <c>notification_outbox.last_error</c>; never provider text or tokens.</summary>
public static class PushDeliveryFailureCodes
{
    /// <summary>A transient failure; the job is re-queued with a backoff.</summary>
    public const string Retry = "retry";

    /// <summary>The retry budget was used up.</summary>
    public const string RetriesExhausted = "retries_exhausted";

    /// <summary>A provider permanently rejected the notification.</summary>
    public const string Rejected = "rejected";

    /// <summary>Every device token was reported dead.</summary>
    public const string AllTokensInvalid = "all_tokens_invalid";

    /// <summary>The recipient has no active device.</summary>
    public const string NoDevice = "no_device";

    /// <summary>No device uses an enabled provider.</summary>
    public const string ProviderDisabled = "provider_disabled";

    /// <summary>A claimed job was released after its worker went away.</summary>
    public const string StaleClaim = "stale_claim";

    /// <summary>A pending job was due for longer than the maximum age.</summary>
    public const string Expired = "expired";
}
