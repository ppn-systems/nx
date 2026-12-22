// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Models;

/// <summary>Server answer about a member's privacy notice acknowledgement.</summary>
/// <param name="CurrentVersion">Notice version the server currently requires.</param>
/// <param name="AcknowledgedVersion">Highest version this member acknowledged (<c>0</c> = none).</param>
public sealed record PrivacyNoticeStatus(int CurrentVersion, int AcknowledgedVersion);
