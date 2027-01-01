// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Omnichannel.Messages;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Quick replies.</summary>
public interface IQuickReplySocketClient
{
    /// <summary>Lists organization quick replies plus the caller's personal ones.</summary>
    Task<ListQuickRepliesOutcome> ListQuickRepliesAsync(CancellationToken ct = default);

    /// <summary>Creates (empty id) or updates a quick reply.</summary>
    Task<UpsertQuickReplyTemplateOutcome> UpsertQuickReplyTemplateAsync(QuickReplySnapshot draft, CancellationToken ct = default);

    /// <summary>Deletes a quick reply.</summary>
    Task<OpStatus> DeleteQuickReplyTemplateAsync(Guid quickReplyId, CancellationToken ct = default);

    /// <summary>Subscribes to quick-reply change hints (clients re-list).</summary>
    IDisposable SubscribeQuickRepliesChanged(Action<QuickReplyScope> callback);
}
