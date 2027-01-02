// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>The quick replies of customer conversations: the member's own and the shared ones.</summary>
public interface IQuickReplyWorkspaceSession
{
    /// <summary>Raised when the quick-reply catalog changed on the server and was re-listed.</summary>
    event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged;

    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>
    /// Creates (<see cref="Guid.Empty"/> id) or updates a canned omnichannel quick reply. Returns the re-fetched
    /// list on success and the unchanged list otherwise.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default);

    /// <summary>Deletes a canned omnichannel quick reply template by id.</summary>
    Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default);
}
