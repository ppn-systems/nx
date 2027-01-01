// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Labels;

/// <summary>
/// Outcome returned by <c>SyncConversationLabels</c>.
/// </summary>
public sealed record SyncConversationLabelsOutcome(
    OpStatus Status,
    IReadOnlyList<ConversationLabelSnapshot> Labels)
{
    /// <summary>True when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
