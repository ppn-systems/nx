// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Omnichannel;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public event Action<IReadOnlyList<QuickReplyTemplate>>? QuickRepliesChanged
    {
        add => _quickReplies.QuickRepliesChanged += value;
        remove => _quickReplies.QuickRepliesChanged -= value;
    }

    /// <inheritdoc />
    public Task<LoadQuickRepliesResult> LoadQuickRepliesAsync(CancellationToken ct = default)
        => _quickReplies.LoadQuickRepliesAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        Guid id,
        QuickReplyScope scope,
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
        => _quickReplies.UpsertQuickReplyAsync(id, scope, shortcut, title, content, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        Guid id,
        CancellationToken ct = default)
        => _quickReplies.DeleteQuickReplyAsync(id, ct);
}
