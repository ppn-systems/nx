// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Models;

/// <summary>Local proof that the member acknowledged a notice version on this device; holds two integers and nothing else.</summary>
/// <param name="Version">Acknowledged notice version.</param>
/// <param name="AcknowledgedAtUnixMs">Acknowledgement time, Unix milliseconds (UTC).</param>
public sealed record PrivacyAckRecord(int Version, long AcknowledgedAtUnixMs);
