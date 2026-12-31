// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Identity.DataSubjects;

/// <summary>A member's recorded acknowledgement of one privacy-notice version.</summary>
/// <param name="Version">Acknowledged notice version.</param>
/// <param name="AcknowledgedAt">When the first acknowledgement of that version was recorded (UTC).</param>
public sealed record PrivacyAckRecord(int Version, DateTimeOffset AcknowledgedAt);
