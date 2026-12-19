// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Identity;

/// <summary>A member's recorded acknowledgement of one privacy-notice version.</summary>
/// <param name="Version">Acknowledged notice version.</param>
/// <param name="AcknowledgedAt">When the first acknowledgement of that version was recorded (UTC).</param>
public sealed record PrivacyAckRecord(int Version, DateTimeOffset AcknowledgedAt);
