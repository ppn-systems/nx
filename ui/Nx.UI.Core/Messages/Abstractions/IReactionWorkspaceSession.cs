// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Messages.Abstractions;

/// <summary>Reactions to the messages of internal rooms and of customer conversations.</summary>
public interface IReactionWorkspaceSession
{
    /// <summary>
    /// Toggles an emoji reaction on a message. The reactions are the new ones on <see cref="OpStatus.Ok"/>; a refusal is
    /// its status, and a call that got no answer throws.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default);
}
