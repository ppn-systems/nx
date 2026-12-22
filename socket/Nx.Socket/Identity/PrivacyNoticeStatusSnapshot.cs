// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Identity;

/// <summary>
/// The caller's privacy-notice acknowledgement state returned by <c>GetPrivacyNoticeStatus</c>.
/// </summary>
/// <param name="CurrentVersion">The notice version the server currently requires.</param>
/// <param name="AcknowledgedVersion">The caller's latest acknowledged version; <c>0</c> when never.</param>
/// <param name="AcknowledgedAt">When the latest acknowledgement was recorded, or <see langword="null"/> when never.</param>
public sealed record PrivacyNoticeStatusSnapshot(int CurrentVersion, int AcknowledgedVersion, DateTimeOffset? AcknowledgedAt)
{
    /// <summary>True when the caller has not acknowledged the current notice version.</summary>
    public bool NeedsAcknowledgement => this.AcknowledgedVersion < this.CurrentVersion;
}
